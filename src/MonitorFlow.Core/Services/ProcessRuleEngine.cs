using System.Diagnostics;
using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class ProcessService : IProcessService
{
    public IReadOnlySet<string> GetRunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                string name = NormalizeProcessName(proc.ProcessName);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
            catch
            {
                // Ignore inaccessible/exiting processes
            }
            finally
            {
                proc.Dispose();
            }
        }
        return names;
    }

    public IReadOnlyList<string> GetRunningUserAppNames()
    {
        int currentPid = Environment.ProcessId;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == currentPid) continue;
                if (proc.MainWindowHandle == IntPtr.Zero) continue;
                if (string.IsNullOrWhiteSpace(proc.MainWindowTitle)) continue;

                string name = NormalizeProcessName(proc.ProcessName);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }
        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string NormalizeProcessName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        if (trimmed.Contains('\\') || trimmed.Contains('/'))
        {
            trimmed = Path.GetFileName(trimmed);
        }
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }
        return trimmed.Trim();
    }
}

/// <summary>
/// Evalúa reglas disparadas por procesos (juegos o aplicaciones): al abrirse un proceso configurado
/// aplica su perfil destino, y al cerrarse revierte al perfil anterior o a uno específico.
/// </summary>
public sealed class ProcessRuleEngine
{
    private sealed record PreviousStateSnapshot(string? PreviousProfileId, DisplayProfile CapturedProfile);

    private readonly IProcessService _processService;
    private readonly IDisplayService _displayService;
    private readonly IAudioService _audioService;
    private readonly ProfileApplier _profileApplier;
    private readonly IActivityLogger _logger;
    private readonly SemaphoreSlim _evalLock = new(1, 1);

    private HashSet<string> _lastRunningProcesses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PreviousStateSnapshot> _activeRuleRestores = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;

    public ProcessRuleEngine(
        IProcessService processService,
        IDisplayService displayService,
        IAudioService audioService,
        ProfileApplier profileApplier,
        IActivityLogger logger)
    {
        _processService = processService;
        _displayService = displayService;
        _audioService = audioService;
        _profileApplier = profileApplier;
        _logger = logger;
    }

    public void Initialize()
    {
        _lastRunningProcesses = _processService.GetRunningProcessNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        _initialized = true;
    }

    public bool IsRuleCurrentlyActive(string ruleId) => _activeRuleRestores.ContainsKey(ruleId);

    public async Task<bool> PollAsync(AppConfig config, CancellationToken ct = default)
    {
        if (!await _evalLock.WaitAsync(0, ct))
        {
            return false;
        }

        try
        {
            if (!_initialized)
            {
                Initialize();
                return false;
            }

            if (!config.Settings.AutomationEnabled || config.ProcessRules.Count == 0 || _profileApplier.IsApplying)
            {
                if (!config.Settings.AutomationEnabled)
                {
                    _lastRunningProcesses = _processService.GetRunningProcessNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
                }
                return false;
            }

            var elapsedSinceApply = UtcNowProvider() - _profileApplier.LastAppliedUtc;
            if (elapsedSinceApply < TimeSpan.FromMilliseconds(Math.Max(0, config.Settings.CooldownMs)))
            {
                return false;
            }

            var previousRunning = _lastRunningProcesses;
            var currentRunning = _processService.GetRunningProcessNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var enabledRules = config.ProcessRules
                .Where(r => r.IsEnabled && !string.IsNullOrWhiteSpace(r.ProcessName))
                .OrderBy(r => r.Priority)
                .ToList();

            // 1. Check if any currently active process rule has been disabled or EXITED -> revert
            foreach (var activeRuleId in _activeRuleRestores.Keys.ToList())
            {
                var rule = config.ProcessRules.FirstOrDefault(r => r.Id == activeRuleId);
                if (rule is null || !rule.IsEnabled)
                {
                    _activeRuleRestores.Remove(activeRuleId);
                    if (rule is not null)
                    {
                        _logger.Log(ActivityLevel.Info, Lang.T("Reglas por App", "App rules"),
                            Lang.T($"Regla '{rule.Name}' desactivada durante la sesión; se cancela su reversión pendiente.", $"Rule '{rule.Name}' was turned off during the session; its pending revert is cancelled."));
                    }
                    continue;
                }

                string procKey = ProcessService.NormalizeProcessName(rule.ProcessName);
                if (currentRunning.Contains(procKey))
                {
                    continue; // Still running
                }

                var snapshot = _activeRuleRestores[activeRuleId];
                _activeRuleRestores.Remove(activeRuleId);

                if (rule.RevertMode == RuleRevertMode.DoNothing)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Reglas por App", "App rules"),
                        Lang.T($"Proceso '{procKey}' cerrado; regla '{rule.Name}' finalizada sin revertir.", $"Process '{procKey}' closed; rule '{rule.Name}' finished without reverting."));
                    continue;
                }

                // Respect manual profile switch: if user explicitly changed away from this rule's target profile while app was open, do not yank them back
                if (!string.IsNullOrWhiteSpace(_profileApplier.ActiveProfileId) &&
                    !string.Equals(_profileApplier.ActiveProfileId, rule.TargetProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Reglas por App", "App rules"),
                        Lang.T($"Proceso '{procKey}' cerrado; se mantiene el perfil actual elegido manualmente.", $"Process '{procKey}' closed; keeping the profile you chose manually."));
                    continue;
                }

                DisplayProfile? revertProfile = null;
                if (rule.RevertMode == RuleRevertMode.ApplySpecificProfile && !string.IsNullOrWhiteSpace(rule.RevertProfileId))
                {
                    revertProfile = config.Profiles.FirstOrDefault(p => p.Id == rule.RevertProfileId);
                }
                else if (rule.RevertMode == RuleRevertMode.RestorePreviousProfile)
                {
                    if (!string.IsNullOrWhiteSpace(snapshot.PreviousProfileId))
                    {
                        revertProfile = config.Profiles.FirstOrDefault(p => p.Id == snapshot.PreviousProfileId);
                    }
                    revertProfile ??= snapshot.CapturedProfile;
                }

                if (revertProfile is not null)
                {
                    // Remove only the exited process from _lastRunningProcesses so any newly started
                    // process in this same poll interval is still detected after cooldown.
                    _lastRunningProcesses.Remove(procKey);
                    _logger.Log(ActivityLevel.Info, Lang.T("Reglas por App", "App rules"),
                        Lang.T($"'{procKey}' cerrado → restaurando perfil '{revertProfile.Name}'.", $"'{procKey}' closed → restoring profile '{revertProfile.Name}'."));
                    await _profileApplier.RestoreAsync(revertProfile, isCapturedState: ReferenceEquals(revertProfile, snapshot.CapturedProfile), ct);
                    return true;
                }
            }

            // 2. Check for newly started matching process (always compared against previousRunning snapshot)
            foreach (var rule in enabledRules)
            {
                string procKey = ProcessService.NormalizeProcessName(rule.ProcessName);
                if (string.IsNullOrWhiteSpace(procKey)) continue;

                bool isRunningNow = currentRunning.Contains(procKey);
                bool wasRunningBefore = previousRunning.Contains(procKey);

                if (!isRunningNow || wasRunningBefore || _activeRuleRestores.ContainsKey(rule.Id))
                {
                    continue;
                }

                var targetProfile = config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
                if (targetProfile is null)
                {
                    continue;
                }

                if (string.Equals(_profileApplier.ActiveProfileId, targetProfile.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _lastRunningProcesses = currentRunning;
                    _logger.Log(ActivityLevel.Info, Lang.T("Reglas por App", "App rules"),
                        Lang.T($"'{procKey}' detectado (ya estás en '{targetProfile.Name}').", $"'{procKey}' detected (already on '{targetProfile.Name}')."));
                    return false;
                }

                string? previousProfileId = _profileApplier.ActiveProfileId;
                var currentAudio = _audioService.GetDefaultPlaybackDevice();
                var capturedBefore = _displayService.CaptureCurrentProfile(
                    Lang.T("Estado previo (App)", "Previous state (app)"),
                    currentAudio?.Id,
                    currentAudio?.Name,
                    includeModeAndHdrOverrides: false);

                _lastRunningProcesses = currentRunning;

                _logger.Log(ActivityLevel.Info, Lang.T("Reglas por App", "App rules"),
                    Lang.T($"'{procKey}' iniciado → aplicando perfil '{targetProfile.Name}'.", $"'{procKey}' started → applying profile '{targetProfile.Name}'."));
                var applyRes = await _profileApplier.ApplyProfileAsync(targetProfile, wasAutomatic: true, ct);
                if (applyRes.Success)
                {
                    _activeRuleRestores[rule.Id] = new PreviousStateSnapshot(previousProfileId, capturedBefore);
                    return true;
                }

                return false;
            }

            _lastRunningProcesses = currentRunning;
            return false;
        }
        finally
        {
            _evalLock.Release();
        }
    }
}
