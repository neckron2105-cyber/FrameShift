using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class RuleEngine
{
    private sealed record PreviousStateSnapshot(string? PreviousProfileId, DisplayProfile CapturedProfile, string AppliedProfileId);

    /// <summary>
    /// Ventana en la que una pantalla estable que desaparece y vuelve se considera un parpadeo
    /// (reinicio del driver, renegociación DP/HDMI) y no un encendido real.
    /// </summary>
    private static readonly TimeSpan BlipWindow = TimeSpan.FromSeconds(10);

    private readonly IDisplayService _displayService;
    private readonly IAudioService _audioService;
    private readonly ProfileApplier _profileApplier;
    private readonly IActivityLogger _logger;
    private readonly SemaphoreSlim _evalLock = new(1, 1);

    private Dictionary<string, MonitorInfo> _knownPhysicalMonitors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PreviousStateSnapshot> _activeRuleRestores = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _presentSinceUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _stableVanishedAtUtc = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;
    private bool _displayQueryFailing;

    public Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;

    public event EventHandler? KnownMonitorsUpdated;

    public RuleEngine(
        IDisplayService displayService,
        IAudioService audioService,
        ProfileApplier profileApplier,
        IActivityLogger logger)
    {
        _displayService = displayService;
        _audioService = audioService;
        _profileApplier = profileApplier;
        _logger = logger;
    }

    public void Initialize(AppConfig config)
    {
        if (!TryReadMonitors(out var monitors))
        {
            // Without a valid baseline every monitor would look "newly connected" later; retry on the next evaluation.
            _initialized = false;
            return;
        }

        _knownPhysicalMonitors = monitors
            .Where(m => m.IsAvailable)
            .ToDictionary(m => m.MonitorId, m => m, StringComparer.OrdinalIgnoreCase);

        // Monitors already present at startup count as stable
        _stableVanishedAtUtc.Clear();
        _presentSinceUtc.Clear();
        foreach (string id in _knownPhysicalMonitors.Keys)
        {
            _presentSinceUtc[id] = DateTimeOffset.MinValue;
        }

        if (MergeKnownMonitors(config, monitors))
        {
            KnownMonitorsUpdated?.Invoke(this, EventArgs.Empty);
        }

        _initialized = true;
        _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"),
            Lang.T($"Iniciado con {_knownPhysicalMonitors.Count} pantalla(s) física(s) detectada(s).", $"Started with {_knownPhysicalMonitors.Count} physical display(s) detected."));
    }

    public bool IsRuleCurrentlyActive(string ruleId) => _activeRuleRestores.ContainsKey(ruleId);

    private bool TryReadMonitors(out IReadOnlyList<MonitorInfo> monitors)
    {
        bool ok = _displayService.TryGetMonitors(includeModes: false, out monitors);
        if (ok == _displayQueryFailing)
        {
            _displayQueryFailing = !ok;
            _logger.Log(ok ? ActivityLevel.Info : ActivityLevel.Warning, Lang.T("Motor de Reglas", "Rule engine"), ok
                ? Lang.T("Windows vuelve a informar del estado de las pantallas; reglas reanudadas.", "Windows is reporting display status again; rules resumed.")
                : Lang.T("Windows no pudo informar del estado de las pantallas; se conserva el último estado conocido.", "Windows could not report display status; keeping the last known state."));
        }
        return ok;
    }

    /// <summary>
    /// Actualiza el historial de presencia y devuelve las pantallas recién conectadas que solo parpadearon.
    /// Solo cuenta como parpadeo si la pantalla llevaba estable más que la ventana: una TV que conecta,
    /// cae y vuelve mientras arranca sigue tratándose como un encendido real.
    /// </summary>
    private HashSet<string> TrackPresence(IReadOnlyList<MonitorInfo> connected, IReadOnlyList<MonitorInfo> disconnected)
    {
        var now = UtcNowProvider();
        var blips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in connected)
        {
            if (_stableVanishedAtUtc.Remove(m.MonitorId, out var vanishedAt) && now - vanishedAt <= BlipWindow)
            {
                blips.Add(m.MonitorId); // keeps its original _presentSinceUtc, so repeated flapping stays a blip
            }
            else
            {
                _presentSinceUtc[m.MonitorId] = now;
            }
        }

        foreach (var m in disconnected)
        {
            if (_presentSinceUtc.TryGetValue(m.MonitorId, out var since) && now - since >= BlipWindow)
            {
                _stableVanishedAtUtc[m.MonitorId] = now;
            }
        }

        return blips;
    }

    /// <summary>
    /// Evalúa cambios físicos (conexión/encendido y desconexión/apagado) y dispara o revierte reglas.
    /// Si ninguna regla aplica y KeepActiveProfileOnHardwareChange está activado, protege el perfil activo
    /// para que conectar o desconectar otra pantalla no lo altere.
    /// Devuelve true si se ejecutó alguna acción.
    /// </summary>
    public async Task<bool> EvaluateHardwareChangeAsync(
        AppConfig config,
        CancellationToken ct = default,
        bool isDeviceHotplugEvent = false)
    {
        await _evalLock.WaitAsync(ct);
        try
        {
            if (!_initialized)
            {
                Initialize(config);
                return false;
            }

            if (_profileApplier.IsApplying)
            {
                return false;
            }

            var elapsedSinceApply = UtcNowProvider() - _profileApplier.LastAppliedUtc;
            if (elapsedSinceApply < TimeSpan.FromMilliseconds(Math.Max(0, config.Settings.CooldownMs)))
            {
                return false;
            }

            if (!TryReadMonitors(out var currentMonitors))
            {
                return false; // Keep the baseline: a failed query says nothing about the physical monitors
            }

            if (MergeKnownMonitors(config, currentMonitors))
            {
                KnownMonitorsUpdated?.Invoke(this, EventArgs.Empty);
            }

            var currentPhysical = currentMonitors
                .Where(m => m.IsAvailable)
                .ToDictionary(m => m.MonitorId, m => m, StringComparer.OrdinalIgnoreCase);

            var newlyConnected = currentPhysical.Values
                .Where(m => !_knownPhysicalMonitors.ContainsKey(m.MonitorId))
                .ToList();

            var newlyDisconnected = _knownPhysicalMonitors.Values
                .Where(m => !currentPhysical.ContainsKey(m.MonitorId))
                .ToList();

            bool physicalTopologyChanged = newlyConnected.Count > 0 || newlyDisconnected.Count > 0;

            if (!physicalTopologyChanged && !isDeviceHotplugEvent)
            {
                return false;
            }

            // Update baseline immediately so subsequent events diff accurately
            _knownPhysicalMonitors = currentPhysical;
            var blips = TrackPresence(newlyConnected, newlyDisconnected);

            foreach (var m in newlyConnected)
            {
                _logger.Log(ActivityLevel.Info, "Hardware", blips.Contains(m.MonitorId)
                    ? Lang.T($"Pantalla de vuelta tras un parpadeo: {m.FriendlyName} ({m.OutputTechnology}); no dispara reglas de encendido.", $"Display back after a brief dropout: {m.FriendlyName} ({m.OutputTechnology}); it doesn't trigger power-on rules.")
                    : Lang.T($"Pantalla encendida/conectada: {m.FriendlyName} ({m.OutputTechnology}).", $"Display turned on/connected: {m.FriendlyName} ({m.OutputTechnology})."));
            }

            foreach (var m in newlyDisconnected)
            {
                _logger.Log(ActivityLevel.Info, "Hardware", Lang.T($"Pantalla apagada/desconectada: {m.FriendlyName} ({m.OutputTechnology}).", $"Display turned off/disconnected: {m.FriendlyName} ({m.OutputTechnology})."));
            }

            if (!config.Settings.AutomationEnabled)
            {
                if (physicalTopologyChanged)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"), Lang.T("Automatización pausada; cambios ignorados.", "Automation paused; changes ignored."));
                }
                return false;
            }

            if (physicalTopologyChanged)
            {
                var enabledRules = config.Rules
                    .Where(r => r.IsEnabled)
                    .OrderBy(r => r.Priority)
                    .ToList();

                // 1. Check if any currently active MonitorConnected rule should REVERT because its trigger monitor disconnected
                foreach (var rule in enabledRules.Where(r =>
                             r.TriggerEvent == RuleTriggerEvent.MonitorConnected &&
                             _activeRuleRestores.ContainsKey(r.Id)))
                {
                    var disconnected = MonitorMatchResolver.FindMonitorForTarget(
                        rule.TriggerMonitorId,
                        rule.TriggerEdidManufactureId,
                        rule.TriggerEdidProductCodeId,
                        newlyDisconnected,
                        allLiveContext: currentPhysical.Values.ToList());

                    if (disconnected is null)
                    {
                        continue;
                    }

                    var snapshot = _activeRuleRestores[rule.Id];
                    _activeRuleRestores.Remove(rule.Id);

                    if (rule.RevertMode == RuleRevertMode.DoNothing)
                    {
                        _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"),
                            Lang.T($"Regla '{rule.Name}' finalizada al apagarse '{disconnected.FriendlyName}' (sin revertir).", $"Rule '{rule.Name}' finished when '{disconnected.FriendlyName}' turned off (no revert)."));
                        continue;
                    }

                    // Respect manual profile switch made by the user after this rule fired
                    if (!string.IsNullOrWhiteSpace(_profileApplier.ActiveProfileId) &&
                        !string.IsNullOrWhiteSpace(snapshot.AppliedProfileId) &&
                        !string.Equals(_profileApplier.ActiveProfileId, snapshot.AppliedProfileId, StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"),
                            Lang.T($"Regla '{rule.Name}' finalizada al apagarse '{disconnected.FriendlyName}'; se mantiene el perfil elegido manualmente.", $"Rule '{rule.Name}' finished when '{disconnected.FriendlyName}' turned off; keeping the profile you chose manually."));
                        continue;
                    }

                    if (rule.DelayMs > 0)
                    {
                        await Task.Delay(rule.DelayMs, ct);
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
                        // This disconnect undid the rule, so if the monitor returns the rule must be able to fire again
                        _stableVanishedAtUtc.Remove(disconnected.MonitorId);

                        _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"),
                            Lang.T($"Revirtiendo regla '{rule.Name}' → aplicando '{revertProfile.Name}'.", $"Reverting rule '{rule.Name}' → applying '{revertProfile.Name}'."));
                        var revRes = await _profileApplier.RestoreAsync(revertProfile, isCapturedState: ReferenceEquals(revertProfile, snapshot.CapturedProfile), ct);
                        return revRes.Success;
                    }
                }

                // 2. Check MonitorConnected trigger rules (ignoring monitors that merely blinked)
                var genuinelyConnected = newlyConnected.Where(m => !blips.Contains(m.MonitorId)).ToList();
                foreach (var rule in enabledRules.Where(r => r.TriggerEvent == RuleTriggerEvent.MonitorConnected))
                {
                    var triggerMatch = MonitorMatchResolver.FindMonitorForTarget(
                        rule.TriggerMonitorId,
                        rule.TriggerEdidManufactureId,
                        rule.TriggerEdidProductCodeId,
                        genuinelyConnected,
                        allLiveContext: currentPhysical.Values.ToList());

                    if (triggerMatch is null) continue;

                    var targetProfile = config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
                    if (targetProfile is null)
                    {
                        _logger.Log(ActivityLevel.Warning, Lang.T("Motor de Reglas", "Rule engine"),
                            Lang.T($"La regla '{rule.Name}' apunta a un perfil inexistente.", $"Rule '{rule.Name}' points to a missing profile."));
                        continue;
                    }

                    // Capture previous state before switching (excluding the newly connected monitor so rollback restores prior setup)
                    string? previousProfileId = _profileApplier.ActiveProfileId;
                    var currentAudio = _audioService.GetDefaultPlaybackDevice();
                    var capturedBefore = _displayService.CaptureCurrentProfile(
                        Lang.T("Estado previo automático", "Automatic previous state"),
                        currentAudio?.Id,
                        currentAudio?.Name);

                    // Ensure the trigger monitor itself is marked Disconnect on rollback if it wasn't active yet
                    var capturedEntry = MonitorMatchResolver.FindEntryForMonitor(triggerMatch, capturedBefore.Monitors, [triggerMatch]);
                    if (capturedEntry is not null)
                    {
                        capturedEntry.Action = MonitorAction.Disconnect;
                        capturedEntry.IsPrimary = false;
                    }

                    if (rule.DelayMs > 0)
                    {
                        await Task.Delay(rule.DelayMs, ct);
                    }

                    _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"),
                        Lang.T($"Regla '{rule.Name}' disparada por '{triggerMatch.FriendlyName}' → aplicando '{targetProfile.Name}'.", $"Rule '{rule.Name}' triggered by '{triggerMatch.FriendlyName}' → applying '{targetProfile.Name}'."));
                    var applyRes = await _profileApplier.ApplyProfileAsync(targetProfile, wasAutomatic: true, ct);
                    if (applyRes.Success)
                    {
                        _activeRuleRestores[rule.Id] = new PreviousStateSnapshot(previousProfileId, capturedBefore, targetProfile.Id);
                        return true;
                    }

                    return false;
                }

                // 3. Check standalone MonitorDisconnected trigger rules
                foreach (var rule in enabledRules.Where(r => r.TriggerEvent == RuleTriggerEvent.MonitorDisconnected))
                {
                    var triggerMatch = MonitorMatchResolver.FindMonitorForTarget(
                        rule.TriggerMonitorId,
                        rule.TriggerEdidManufactureId,
                        rule.TriggerEdidProductCodeId,
                        newlyDisconnected,
                        allLiveContext: currentPhysical.Values.ToList());

                    if (triggerMatch is null) continue;

                    var targetProfile = config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
                    if (targetProfile is null) continue;

                    if (rule.DelayMs > 0)
                    {
                        await Task.Delay(rule.DelayMs, ct);
                    }

                    _logger.Log(ActivityLevel.Info, Lang.T("Motor de Reglas", "Rule engine"),
                        Lang.T($"Regla '{rule.Name}' disparada al desconectarse '{triggerMatch.FriendlyName}' → aplicando '{targetProfile.Name}'.", $"Rule '{rule.Name}' triggered when '{triggerMatch.FriendlyName}' disconnected → applying '{targetProfile.Name}'."));
                    var applyRes = await _profileApplier.ApplyProfileAsync(targetProfile, wasAutomatic: true, ct);
                    return applyRes.Success;
                }
            }

            // 4. Ninguna regla automática se disparó: proteger el perfil activo para que
            // conectar/desconectar o despertar otro monitor no altere el perfil puesto.
            if (config.Settings.KeepActiveProfileOnHardwareChange)
            {
                return await TryPreserveActiveProfileAsync(config, currentMonitors, ct);
            }

            return false;
        }
        finally
        {
            _evalLock.Release();
        }
    }

    private async Task<bool> TryPreserveActiveProfileAsync(
        AppConfig config,
        IReadOnlyList<MonitorInfo> currentMonitors,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_profileApplier.ActiveProfileId))
        {
            return false;
        }

        var activeProfile = config.Profiles.FirstOrDefault(p =>
            string.Equals(p.Id, _profileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase));

        if (activeProfile is null)
        {
            return false;
        }

        if (!ProfileValidator.ValidateProfile(activeProfile).Success)
        {
            return false;
        }

        // Seguridad crítica: nunca intentar restaurar el perfil si NINGUNA de sus pantallas activas está disponible
        // físicamente (ej. el usuario desenchufó su único monitor activo y Windows hizo respaldo a otro).
        if (!ProfileValidator.HasAvailableEnabledMonitor(activeProfile, currentMonitors))
        {
            _logger.Log(ActivityLevel.Warning, Lang.T("Protección de Perfil", "Profile protection"),
                Lang.T($"No se restauró '{activeProfile.Name}' porque ninguna de sus pantallas activas está conectada; se mantiene el respaldo de Windows para evitar pantalla negra.", $"'{activeProfile.Name}' was not restored because none of its active displays is connected; keeping the Windows fallback to avoid a black screen."));
            return false;
        }

        bool displayDiverged = ProfileValidator.HasDisplayTopologyDiverged(activeProfile, currentMonitors);
        bool audioDiverged = HasAudioDiverged(activeProfile);

        if (!displayDiverged && !audioDiverged)
        {
            return false;
        }

        var res = await _profileApplier.EnforceActiveProfileDisplayStateAsync(
            activeProfile,
            restoreDisplays: displayDiverged,
            restoreAudio: audioDiverged,
            ct);

        return res.Success;
    }

    private bool HasAudioDiverged(DisplayProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceId) &&
            string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName))
        {
            return false;
        }

        var currentAudio = _audioService.GetDefaultPlaybackDevice();
        if (currentAudio is null)
        {
            return false;
        }

        bool matchesId = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceId) &&
            string.Equals(currentAudio.Id, profile.DefaultAudioDeviceId, StringComparison.OrdinalIgnoreCase);

        bool matchesName = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName) &&
            string.Equals(currentAudio.Name, profile.DefaultAudioDeviceName, StringComparison.OrdinalIgnoreCase);

        if (matchesId || matchesName)
        {
            return false;
        }

        // Only restore audio if the target audio output is actually present right now
        var availableDevices = _audioService.GetPlaybackDevices();
        return availableDevices.Any(d =>
            (!string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceId) &&
             string.Equals(d.Id, profile.DefaultAudioDeviceId, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName) &&
             string.Equals(d.Name, profile.DefaultAudioDeviceName, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool MergeKnownMonitors(AppConfig config, IReadOnlyList<MonitorInfo> liveMonitors)
    {
        bool changed = false;
        foreach (var live in liveMonitors)
        {
            if (string.IsNullOrWhiteSpace(live.MonitorId)) continue;

            var existing = config.KnownMonitors.FirstOrDefault(k =>
                string.Equals(k.MonitorId, live.MonitorId, StringComparison.OrdinalIgnoreCase));

            if (existing is null)
            {
                config.KnownMonitors.Add(new KnownMonitorRecord
                {
                    MonitorId = live.MonitorId,
                    FriendlyName = live.FriendlyName,
                    EdidManufactureId = live.EdidManufactureId,
                    EdidProductCodeId = live.EdidProductCodeId,
                    OutputTechnology = live.OutputTechnology,
                    LastSeenUtc = DateTimeOffset.UtcNow
                });
                changed = true;
            }
            else if (existing.FriendlyName != live.FriendlyName || existing.OutputTechnology != live.OutputTechnology)
            {
                existing.FriendlyName = live.FriendlyName;
                existing.OutputTechnology = live.OutputTechnology;
                existing.LastSeenUtc = DateTimeOffset.UtcNow;
                changed = true;
            }
        }

        return changed;
    }
}
