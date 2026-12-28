using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed class ProfileAppliedEventArgs : EventArgs
{
    public DisplayProfile Profile { get; }
    public bool Success { get; }
    public string Summary { get; }
    public bool WasAutomatic { get; }
    public bool HasWarning { get; }
    public IReadOnlyList<string> MissingMonitors { get; }
    public bool DisplaySucceeded { get; }
    public bool AudioRequested { get; }
    public bool AudioSucceeded { get; }
    public string? PendingAudioTargetName { get; }

    public ProfileAppliedEventArgs(
        DisplayProfile profile,
        bool success,
        string summary,
        bool wasAutomatic,
        bool hasWarning = false,
        IReadOnlyList<string>? missingMonitors = null,
        bool displaySucceeded = true,
        bool audioRequested = false,
        bool audioSucceeded = true,
        string? pendingAudioTargetName = null)
    {
        Profile = profile;
        Success = success;
        Summary = summary;
        WasAutomatic = wasAutomatic;
        HasWarning = hasWarning;
        MissingMonitors = missingMonitors ?? [];
        DisplaySucceeded = displaySucceeded;
        AudioRequested = audioRequested;
        AudioSucceeded = audioSucceeded;
        PendingAudioTargetName = pendingAudioTargetName;
    }
}

public sealed record ProfilePreviewSession(
    DisplayProfile TargetProfile,
    string? PreviousProfileId,
    DisplayProfile PreviousCapturedSnapshot,
    OperationResult ApplyResult,
    bool AudioRequested,
    bool AudioSucceeded,
    string? PendingAudioTargetName,
    bool HasDeferredAppActions);

public sealed class ProfileApplier
{
    private readonly IDisplayService _displayService;
    private readonly IHdrService _hdrService;
    private readonly IAudioService _audioService;
    private readonly IAppActionService _appActionService;
    private readonly IActivityLogger _logger;
    private readonly IColorProfileService? _colorProfileService;
    private readonly IWindowLayoutService? _windowLayoutService;
    private readonly SemaphoreSlim _applyLock = new(1, 1);

    private const int DisplayApplyAttempts = 3;
    private const int MaxPendingAudioAttempts = 3;
    private static readonly TimeSpan PendingAudioWait = TimeSpan.FromMinutes(5);
    private DateTimeOffset _pendingAudioSinceUtc;
    private int _pendingAudioAttempts;

    public int PostDisplaySettleDelayMs { get; set; } = 450;
    public bool ProtectWindowsDisplaySettings { get; set; }
    public bool RememberWindowPositions { get; set; } = true;
    public bool IsApplying { get; private set; }
    public DateTimeOffset LastAppliedUtc { get; private set; } = DateTimeOffset.MinValue;
    public string? ActiveProfileId { get; private set; }
    public string? ActiveProfileName { get; private set; }

    // 1-click "Revert to previous profile" state
    public string? PreviousProfileId { get; private set; }
    public string? PreviousProfileName { get; private set; }
    public DisplayProfile? PreviousCapturedSnapshot { get; private set; }
    public bool CanRevertToPrevious => PreviousCapturedSnapshot is not null || !string.IsNullOrWhiteSpace(PreviousProfileId);

    // Separated Video / Audio retry state (when HDMI/AVR audio wakes up later than video)
    public string? PendingAudioDeviceId { get; private set; }
    public string? PendingAudioDeviceName { get; private set; }
    public string? PendingAudioProfileId { get; private set; }
    public string? PendingAudioProfileName { get; private set; }
    public bool HasPendingAudio =>
        !string.IsNullOrWhiteSpace(PendingAudioDeviceId) ||
        !string.IsNullOrWhiteSpace(PendingAudioDeviceName);
    public ProfileAppliedEventArgs? LastApplyStatus { get; private set; }

    public event EventHandler<ProfileAppliedEventArgs>? ProfileApplied;
    public event EventHandler<DisplayProfile>? ActiveProfilePreserved;
    public event EventHandler<OperationResult>? PendingAudioRetried;

    public void SetActiveProfileId(string? profileId, string? profileName = null)
    {
        ActiveProfileId = string.IsNullOrWhiteSpace(profileId) ? null : profileId;
        ActiveProfileName = string.IsNullOrWhiteSpace(profileName) ? null : profileName;
    }

    public void ClearPendingAudio()
    {
        PendingAudioDeviceId = null;
        PendingAudioDeviceName = null;
        PendingAudioProfileId = null;
        PendingAudioProfileName = null;
    }

    /// <summary>
    /// True cuando la salida pendiente ya apareció en Windows y se puede elegir sin que el usuario haga nada
    /// (muchas TV y receptores tardan más en dar audio que imagen).
    /// </summary>
    public bool IsPendingAudioReady() =>
        HasPendingAudio &&
        !IsApplying &&
        _pendingAudioAttempts < MaxPendingAudioAttempts &&
        DateTimeOffset.UtcNow - _pendingAudioSinceUtc <= PendingAudioWait &&
        string.Equals(PendingAudioProfileId, ActiveProfileId, StringComparison.OrdinalIgnoreCase) &&
        _audioService.GetPlaybackDevices().Any(d =>
            string.Equals(d.Id, PendingAudioDeviceId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.Name, PendingAudioDeviceName, StringComparison.OrdinalIgnoreCase));

    public ProfileApplier(
        IDisplayService displayService,
        IHdrService hdrService,
        IAudioService audioService,
        IAppActionService appActionService,
        IActivityLogger logger,
        IColorProfileService? colorProfileService = null,
        IWindowLayoutService? windowLayoutService = null)
    {
        _displayService = displayService;
        _hdrService = hdrService;
        _audioService = audioService;
        _appActionService = appActionService;
        _logger = logger;
        _colorProfileService = colorProfileService;
        _windowLayoutService = windowLayoutService;
    }

    public Task<OperationResult> ApplyProfileAsync(
        DisplayProfile profile,
        bool wasAutomatic = false,
        CancellationToken ct = default)
        => ApplyProfileInternalAsync(profile, wasAutomatic, deferAppActions: false, recordAsPrevious: true, ct);

    /// <summary>
    /// Vuelve automáticamente a un perfil guardado o a un estado capturado. Un estado capturado no es un perfil
    /// guardado, así que al volver a él no queda ningún perfil activo.
    /// </summary>
    public async Task<OperationResult> RestoreAsync(DisplayProfile profile, bool isCapturedState, CancellationToken ct = default)
    {
        var result = await ApplyProfileAsync(profile, wasAutomatic: true, ct);
        if (result.Success && isCapturedState) SetActiveProfileId(null);
        return result;
    }

    /// <summary>
    /// Aplica pantallas y audio de prueba posponiendo la apertura/cierre de aplicaciones
    /// hasta que el usuario confirme (flujo de confirmación de 15 s).
    /// </summary>
    public async Task<ProfilePreviewSession> ApplyProfilePreviewAsync(
        DisplayProfile profile,
        CancellationToken ct = default)
    {
        string? priorId = ActiveProfileId;
        var priorAudio = _audioService.GetDefaultPlaybackDevice();
        var priorSnapshot = _displayService.CaptureCurrentProfile(
            !string.IsNullOrWhiteSpace(ActiveProfileName) ? ActiveProfileName : Lang.T("Estado previo", "Previous state"),
            priorAudio?.Id,
            priorAudio?.Name,
            includeModeAndHdrOverrides: true);

        var res = await ApplyProfileInternalAsync(profile, wasAutomatic: false, deferAppActions: true, recordAsPrevious: false, ct);
        bool hasApps = profile.AppsToClose.Any(a => a.Enabled) || profile.AppsToLaunch.Any(a => a.Enabled);
        var status = LastApplyStatus;
        return new ProfilePreviewSession(
            TargetProfile: profile,
            PreviousProfileId: priorId,
            PreviousCapturedSnapshot: priorSnapshot,
            ApplyResult: res,
            AudioRequested: status?.AudioRequested ?? false,
            AudioSucceeded: status?.AudioSucceeded ?? true,
            PendingAudioTargetName: status?.PendingAudioTargetName,
            HasDeferredAppActions: hasApps);
    }

    /// <summary>
    /// Ejecuta las acciones diferidas de abrir/cerrar apps después de que el usuario confirmó el perfil en prueba
    /// y registra el estado previo para el botón "Volver al perfil anterior".
    /// </summary>
    public async Task<OperationResult> CommitProfilePreviewAsync(
        ProfilePreviewSession session,
        CancellationToken ct = default)
    {
        PreviousProfileId = session.PreviousProfileId;
        PreviousProfileName = session.PreviousCapturedSnapshot.Name;
        PreviousCapturedSnapshot = session.PreviousCapturedSnapshot;

        var failures = new List<string>();
        var enabledCloses = session.TargetProfile.AppsToClose.Where(a => a.Enabled).ToList();
        if (enabledCloses.Count > 0)
        {
            var closeRes = await _appActionService.ExecuteCloseActionsAsync(enabledCloses, ct);
            _logger.Log(closeRes.Success ? ActivityLevel.Info : ActivityLevel.Warning, Lang.T("Aplicaciones", "Apps"), closeRes.Message);
            if (!closeRes.Success) failures.Add(Lang.T("Cierre de apps", "Closing apps"));
        }

        var enabledLaunches = session.TargetProfile.AppsToLaunch.Where(a => a.Enabled).ToList();
        if (enabledLaunches.Count > 0)
        {
            var launchRes = await _appActionService.ExecuteLaunchActionsAsync(enabledLaunches, ct);
            _logger.Log(launchRes.Success ? ActivityLevel.Info : ActivityLevel.Warning, Lang.T("Aplicaciones", "Apps"), launchRes.Message);
            if (!launchRes.Success) failures.Add(Lang.T("Apertura de apps", "Opening apps"));
        }

        return failures.Count == 0
            ? new OperationResult(true, Lang.T($"Perfil '{session.TargetProfile.Name}' confirmado.", $"Profile '{session.TargetProfile.Name}' confirmed."))
            : new OperationResult(true, Lang.T($"Perfil '{session.TargetProfile.Name}' confirmado con avisos ({string.Join(", ", failures)}).", $"Profile '{session.TargetProfile.Name}' confirmed with warnings ({string.Join(", ", failures)})."));
    }

    public async Task<OperationResult> RevertProfilePreviewAsync(
        ProfilePreviewSession session,
        IReadOnlyList<DisplayProfile> savedProfiles,
        CancellationToken ct = default)
    {
        DisplayProfile? savedPrevious = !string.IsNullOrWhiteSpace(session.PreviousProfileId)
            ? savedProfiles.FirstOrDefault(p => string.Equals(p.Id, session.PreviousProfileId, StringComparison.OrdinalIgnoreCase))
            : null;

        bool targetModifiedModeOrHdr = session.TargetProfile.Monitors.Any(m =>
            m.OverrideDisplaySettings ||
            m.HdrState != HdrAction.Ignore ||
            !string.IsNullOrWhiteSpace(m.HdrColorProfileName));

        // When preview touched resolution, scale, HDR, or ICC profiles, revert using the full pre-preview snapshot
        // so Windows display settings are restored accurately even if the saved profile leaves them ignored.
        // Even when using savedPrevious for display topology, always restore the actual pre-preview audio device
        // captured in PreviousCapturedSnapshot (e.g. headphones active before preview instead of profile speakers).
        DisplayProfile revertTarget;
        if (targetModifiedModeOrHdr || savedPrevious is null)
        {
            revertTarget = session.PreviousCapturedSnapshot;
        }
        else
        {
            var snapshotAudioId = session.PreviousCapturedSnapshot.DefaultAudioDeviceId;
            var snapshotAudioName = session.PreviousCapturedSnapshot.DefaultAudioDeviceName;
            bool hasCapturedAudio = !string.IsNullOrWhiteSpace(snapshotAudioId) || !string.IsNullOrWhiteSpace(snapshotAudioName);

            if (hasCapturedAudio)
            {
                var cloned = savedPrevious.Clone();
                cloned.Id = savedPrevious.Id;
                cloned.Name = savedPrevious.Name;
                cloned.DefaultAudioDeviceId = snapshotAudioId;
                cloned.DefaultAudioDeviceName = snapshotAudioName;
                revertTarget = cloned;
            }
            else
            {
                revertTarget = savedPrevious;
            }
        }

        var res = await ApplyProfileInternalAsync(revertTarget, wasAutomatic: false, deferAppActions: true, recordAsPrevious: false, ct);
        if (res.Success)
        {
            if (!string.IsNullOrWhiteSpace(session.PreviousProfileId))
            {
                ActiveProfileId = session.PreviousProfileId;
                ActiveProfileName = savedPrevious?.Name ?? revertTarget.Name;
            }
            else
            {
                ActiveProfileId = null;
                ActiveProfileName = null;
            }
        }
        return res;
    }

    /// <summary>
    /// Vuelve con 1 clic al perfil o estado anterior registrado antes del último cambio.
    /// </summary>
    public async Task<OperationResult> RevertToPreviousProfileAsync(
        IReadOnlyList<DisplayProfile> savedProfiles,
        CancellationToken ct = default)
    {
        if (!CanRevertToPrevious)
        {
            return new OperationResult(false, Lang.T("No hay un perfil anterior registrado para restaurar.", "There is no previous profile to restore."));
        }

        string? priorId = PreviousProfileId;
        string? priorName = PreviousProfileName;
        var priorSnapshot = PreviousCapturedSnapshot;

        bool revertingSameProfileEdit = !string.IsNullOrWhiteSpace(priorId) &&
            string.Equals(priorId, ActiveProfileId, StringComparison.OrdinalIgnoreCase);

        DisplayProfile? savedPrevious = !string.IsNullOrWhiteSpace(priorId)
            ? savedProfiles.FirstOrDefault(p => string.Equals(p.Id, priorId, StringComparison.OrdinalIgnoreCase))
            : null;

        // When undoing an edit/re-application of the SAME active profile (e.g. preview + confirm + save audio change),
        // prioritize the pre-edit captured snapshot rather than re-applying the newly edited profile by ID!
        DisplayProfile? target = revertingSameProfileEdit && priorSnapshot is not null
            ? priorSnapshot
            : savedPrevious ?? priorSnapshot;

        if (target is null)
        {
            return new OperationResult(false, Lang.T("El perfil anterior ya no está disponible.", "The previous profile is no longer available."));
        }

        var res = await ApplyProfileInternalAsync(target, wasAutomatic: false, deferAppActions: false, recordAsPrevious: true, ct);
        if (res.Success)
        {
            if (revertingSameProfileEdit && !string.IsNullOrWhiteSpace(priorId))
            {
                ActiveProfileId = priorId;
                ActiveProfileName = savedPrevious?.Name ?? priorName ?? target.Name;
            }
            else if (string.IsNullOrWhiteSpace(priorId))
            {
                ActiveProfileId = null;
                ActiveProfileName = null;
            }
        }
        return res;
    }

    /// <summary>
    /// Reintenta únicamente la salida de audio HDMI/AVR pendiente sin volver a aplicar ni parpadear las pantallas.
    /// </summary>
    public async Task<OperationResult> RetryPendingAudioAsync(CancellationToken ct = default)
    {
        if (!HasPendingAudio)
        {
            return new OperationResult(true, Lang.T("No hay ninguna salida de audio pendiente.", "There is no pending audio output."));
        }

        string primaryTarget = !string.IsNullOrWhiteSpace(PendingAudioDeviceId)
            ? PendingAudioDeviceId!
            : PendingAudioDeviceName!;
        string displayLabel = PendingAudioDeviceName ?? primaryTarget;

        var audioRes = await _audioService.SetDefaultPlaybackDeviceAsync(primaryTarget, retryTimeoutMs: 3000, ct);
        if (!audioRes.Success &&
            !string.IsNullOrWhiteSpace(PendingAudioDeviceName) &&
            !string.Equals(primaryTarget, PendingAudioDeviceName, StringComparison.OrdinalIgnoreCase))
        {
            audioRes = await _audioService.SetDefaultPlaybackDeviceAsync(PendingAudioDeviceName, retryTimeoutMs: 2000, ct);
        }

        if (audioRes.Success)
        {
            ClearPendingAudio();
            string okMsg = Lang.T($"Audio cambiado correctamente a '{displayLabel}'.", $"Audio changed to '{displayLabel}'.");
            _logger.Log(ActivityLevel.Success, "Audio", okMsg);
            var okRes = new OperationResult(true, okMsg);
            PendingAudioRetried?.Invoke(this, okRes);
            return okRes;
        }

        _pendingAudioAttempts++;
        string warnMsg = Lang.T($"Audio HDMI aún pendiente: '{displayLabel}' todavía no aparece en Windows.", $"HDMI audio still pending: '{displayLabel}' is not showing up in Windows yet.");
        _logger.Log(ActivityLevel.Warning, "Audio", warnMsg);
        var failRes = new OperationResult(false, warnMsg);
        PendingAudioRetried?.Invoke(this, failRes);
        return failRes;
    }

    private async Task<OperationResult> ApplyProfileInternalAsync(
        DisplayProfile profile,
        bool wasAutomatic,
        bool deferAppActions,
        bool recordAsPrevious,
        CancellationToken ct)
    {
        await _applyLock.WaitAsync(ct);
        IsApplying = true;
        try
        {
            string sourceTag = wasAutomatic ? Lang.T("Regla automática", "Automatic rule") : "Manual";
            var validation = ProfileValidator.ValidateProfile(profile);
            if (!validation.Success)
            {
                _logger.Log(ActivityLevel.Error, Lang.T("Validación", "Validation"), validation.Message);
                var failArgs = new ProfileAppliedEventArgs(profile, false, validation.Message, wasAutomatic, displaySucceeded: false);
                LastApplyStatus = failArgs;
                ProfileApplied?.Invoke(this, failArgs);
                return validation;
            }

            // Capture departing state BEFORE changing displays so 1-click "Revert to previous" always works
            string? departingProfileId = ActiveProfileId;
            string? departingProfileName = ActiveProfileName;
            DisplayProfile? departingSnapshot = null;
            if (recordAsPrevious && !string.Equals(departingProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
            {
                var priorAudio = _audioService.GetDefaultPlaybackDevice();
                departingSnapshot = _displayService.CaptureCurrentProfile(
                    !string.IsNullOrWhiteSpace(departingProfileName) ? departingProfileName : Lang.T("Estado previo", "Previous state"),
                    priorAudio?.Id,
                    priorAudio?.Name,
                    includeModeAndHdrOverrides: false);
            }

            _logger.Log(ActivityLevel.Info, Lang.T("Perfiles", "Profiles"), Lang.T($"Aplicando perfil '{profile.Name}' ({sourceTag})...", $"Applying profile '{profile.Name}' ({sourceTag})..."));

            var notes = new List<string>();

            // 1. Apply display topology (respecting global ProtectWindowsDisplaySettings lock if enabled)
            var effectiveMonitors = ProtectWindowsDisplaySettings
                ? profile.Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    MonitorFriendlyName = m.MonitorFriendlyName,
                    EdidManufactureId = m.EdidManufactureId,
                    EdidProductCodeId = m.EdidProductCodeId,
                    Action = m.Action,
                    IsPrimary = m.IsPrimary,
                    OverrideDisplaySettings = false,
                    HdrState = HdrAction.Ignore,
                    HdrColorProfileName = null
                }).ToList()
                : profile.Monitors;

            bool hasDisplayChanges = effectiveMonitors.Any(m => m.Action != MonitorAction.Ignore);
            bool hasPostDisplayOverrides = effectiveMonitors.Any(m =>
                m.Action != MonitorAction.Disconnect &&
                ((m.OverrideDisplaySettings && m.DpiScalePercent is > 0) ||
                 m.HdrState != HdrAction.Ignore ||
                 !string.IsNullOrWhiteSpace(m.HdrColorProfileName)));

            bool settledAfterDisplay = false;
            List<string> missingMonitorNames = [];
            if (hasDisplayChanges)
            {
                // Detect any Enable monitors in the profile that are currently powered off / disconnected
                var preApplyMonitors = _displayService.GetMonitors(includeModes: false);
                var missingEntries = ProfileValidator.GetUnavailableEnabledMonitors(profile, preApplyMonitors);
                missingMonitorNames = missingEntries
                    .Select(e => string.IsNullOrWhiteSpace(e.MonitorFriendlyName) ? e.MonitorId : e.MonitorFriendlyName)
                    .ToList();

                if (missingEntries.Count > 0 && !ProfileValidator.HasAvailableEnabledMonitor(profile, preApplyMonitors))
                {
                    string missingText = missingMonitorNames.Count == 1
                        ? Lang.T($"No se pudo aplicar '{profile.Name}': la pantalla '{missingMonitorNames[0]}' no está disponible (apagada o desconectada).", $"Could not apply '{profile.Name}': display '{missingMonitorNames[0]}' is not available (off or disconnected).")
                        : Lang.T($"No se pudo aplicar '{profile.Name}': las pantallas {string.Join(", ", missingMonitorNames)} no están disponibles (apagadas o desconectadas).", $"Could not apply '{profile.Name}': displays {string.Join(", ", missingMonitorNames)} are not available (off or disconnected).");

                    _logger.Log(ActivityLevel.Warning, Lang.T("Pantallas", "Displays"), missingText);
                    ProfileApplied?.Invoke(this, new ProfileAppliedEventArgs(profile, false, missingText, wasAutomatic, hasWarning: true, missingMonitorNames));
                    return new OperationResult(false, missingText);
                }

                // Save current window positions for the departing profile before changing displays
                if (RememberWindowPositions && _windowLayoutService is not null)
                {
                    string departingKey = !string.IsNullOrWhiteSpace(ActiveProfileId) ? ActiveProfileId : "__free";
                    if (!string.Equals(departingKey, profile.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        _windowLayoutService.CaptureLayout(departingKey);
                    }
                }

                var displayRes = _displayService.ApplyDisplayConfiguration(effectiveMonitors);
                for (int attempt = 1; !displayRes.Success && attempt < DisplayApplyAttempts; attempt++)
                {
                    // Windows rejects changes for a moment while a display wakes up or a previous change settles
                    _logger.Log(ActivityLevel.Info, Lang.T("Pantallas", "Displays"), Lang.T($"{displayRes.Message} Reintentando...", $"{displayRes.Message} Retrying..."));
                    await Task.Delay(PostDisplaySettleDelayMs * 2, ct);
                    displayRes = _displayService.ApplyDisplayConfiguration(effectiveMonitors);
                }
                if (!displayRes.Success)
                {
                    _logger.Log(ActivityLevel.Error, Lang.T("Pantallas", "Displays"), displayRes.Message);
                    ProfileApplied?.Invoke(this, new ProfileAppliedEventArgs(profile, false, displayRes.Message, wasAutomatic));
                    return displayRes;
                }

                notes.Add(displayRes.Message);
                _logger.Log(ActivityLevel.Success, Lang.T("Pantallas", "Displays"), displayRes.Message);

                bool needsSettle = hasPostDisplayOverrides ||
                    (RememberWindowPositions && _windowLayoutService?.HasSavedLayout(profile.Id) == true);
                if (needsSettle && PostDisplaySettleDelayMs > 0)
                {
                    await Task.Delay(PostDisplaySettleDelayMs, ct);
                    settledAfterDisplay = true;
                }
            }

            var partialFailures = new List<string>();

            // 2. Apply DPI scale and HDR ONLY on monitors that explicitly requested an override
            if (hasPostDisplayOverrides)
            {
                var refreshedMonitors = _displayService.GetMonitors(includeModes: false);
                var activeRefreshed = refreshedMonitors.Where(m => m.IsActive).ToList();
                foreach (var entry in effectiveMonitors)
                {
                    if (entry.Action == MonitorAction.Disconnect) continue;

                    var live = MonitorMatchResolver.FindMonitorForEntry(entry, activeRefreshed, effectiveMonitors);
                    if (live is null) continue;

                    if (entry.OverrideDisplaySettings &&
                        entry.DpiScalePercent is > 0 &&
                        entry.DpiScalePercent.Value != live.DpiScalePercent)
                    {
                        var dpiRes = _displayService.SetDpiScale(live, entry.DpiScalePercent.Value);
                        _logger.Log(dpiRes.Success ? ActivityLevel.Info : ActivityLevel.Warning, Lang.T("Escala DPI", "DPI scaling"), dpiRes.Message);
                        if (!dpiRes.Success) partialFailures.Add($"DPI ({live.FriendlyName})");
                    }

                    if (entry.HdrState != HdrAction.Ignore)
                    {
                        bool desiredHdr = entry.HdrState == HdrAction.Enable;
                        if (live.HdrEnabled != desiredHdr)
                        {
                            var hdrRes = _hdrService.SetHdrState(live, desiredHdr);
                            _logger.Log(hdrRes.Success ? ActivityLevel.Success : ActivityLevel.Warning, "HDR", hdrRes.Message);
                            if (!hdrRes.Success) partialFailures.Add($"HDR ({live.FriendlyName})");
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(entry.HdrColorProfileName) &&
                        _colorProfileService is not null &&
                        !string.Equals(live.CurrentHdrColorProfile, entry.HdrColorProfileName, StringComparison.OrdinalIgnoreCase))
                    {
                        var colorRes = _colorProfileService.SetDefaultHdrProfile(live, entry.HdrColorProfileName);
                        _logger.Log(colorRes.Success ? ActivityLevel.Success : ActivityLevel.Warning, Lang.T("Perfil HDR", "HDR profile"), colorRes.Message);
                        if (!colorRes.Success) partialFailures.Add(Lang.T($"Perfil ICC ({live.FriendlyName})", $"ICC profile ({live.FriendlyName})"));
                    }
                }
            }

            // 2b. Restore remembered window positions for the target profile
            if (hasDisplayChanges && RememberWindowPositions && _windowLayoutService?.HasSavedLayout(profile.Id) == true)
            {
                if (!settledAfterDisplay && PostDisplaySettleDelayMs > 0)
                {
                    await Task.Delay(PostDisplaySettleDelayMs, ct);
                }

                int restored = _windowLayoutService.RestoreLayout(profile.Id);
                if (restored > 0)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Ventanas", "Windows"),
                        Lang.T($"Se restauró la posición de {restored} ventana(s) para '{profile.Name}'.", $"Restored the position of {restored} window(s) for '{profile.Name}'."));
                }
            }

            // 3. Switch default audio playback device (if configured)
            string? audioTarget = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceId)
                ? profile.DefaultAudioDeviceId
                : profile.DefaultAudioDeviceName;

            bool audioRequested = !string.IsNullOrWhiteSpace(audioTarget);
            bool audioSucceeded = true;
            string? pendingAudioLabel = null;

            if (audioRequested)
            {
                var audioRes = await _audioService.SetDefaultPlaybackDeviceAsync(audioTarget!, retryTimeoutMs: 4500, ct);
                if (!audioRes.Success &&
                    !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName) &&
                    !string.Equals(audioTarget, profile.DefaultAudioDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    audioRes = await _audioService.SetDefaultPlaybackDeviceAsync(profile.DefaultAudioDeviceName, retryTimeoutMs: 1500, ct);
                }

                audioSucceeded = audioRes.Success;
                _logger.Log(audioRes.Success ? ActivityLevel.Success : ActivityLevel.Warning, "Audio", audioRes.Message);
                notes.Add(audioRes.Message);
                if (!audioRes.Success)
                {
                    pendingAudioLabel = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName)
                        ? profile.DefaultAudioDeviceName
                        : audioTarget;
                    PendingAudioDeviceId = profile.DefaultAudioDeviceId;
                    PendingAudioDeviceName = pendingAudioLabel;
                    PendingAudioProfileId = profile.Id;
                    PendingAudioProfileName = profile.Name;
                    _pendingAudioSinceUtc = DateTimeOffset.UtcNow;
                    _pendingAudioAttempts = 0;
                    partialFailures.Add(Lang.T($"Audio pendiente ({pendingAudioLabel})", $"Audio pending ({pendingAudioLabel})"));
                }
                else
                {
                    ClearPendingAudio();
                }
            }
            else
            {
                ClearPendingAudio();
            }

            // 4. Close configured apps (deferred in 15s test/preview mode until confirmed)
            var enabledCloseActions = profile.AppsToClose.Where(a => a.Enabled).ToList();
            if (!deferAppActions && enabledCloseActions.Count > 0)
            {
                var closeRes = await _appActionService.ExecuteCloseActionsAsync(enabledCloseActions, ct);
                _logger.Log(closeRes.Success ? ActivityLevel.Info : ActivityLevel.Warning, Lang.T("Aplicaciones", "Apps"), closeRes.Message);
                if (!closeRes.Success) partialFailures.Add(Lang.T("Cierre de apps", "Closing apps"));
            }

            // 5. Launch configured apps (deferred in 15s test/preview mode until confirmed)
            var enabledLaunchActions = profile.AppsToLaunch.Where(a => a.Enabled).ToList();
            if (!deferAppActions && enabledLaunchActions.Count > 0)
            {
                var launchRes = await _appActionService.ExecuteLaunchActionsAsync(enabledLaunchActions, ct);
                _logger.Log(launchRes.Success ? ActivityLevel.Info : ActivityLevel.Warning, Lang.T("Aplicaciones", "Apps"), launchRes.Message);
                if (!launchRes.Success) partialFailures.Add(Lang.T("Apertura de apps", "Opening apps"));
            }

            if (recordAsPrevious && departingSnapshot is not null)
            {
                PreviousProfileId = departingProfileId;
                PreviousProfileName = !string.IsNullOrWhiteSpace(departingProfileName)
                    ? departingProfileName
                    : departingSnapshot.Name;
                PreviousCapturedSnapshot = departingSnapshot;
            }

            ActiveProfileId = profile.Id;
            ActiveProfileName = profile.Name;
            LastAppliedUtc = DateTimeOffset.UtcNow;

            bool partialWarning = missingMonitorNames.Count > 0 || partialFailures.Count > 0;
            var warningSegments = new List<string>();
            if (missingMonitorNames.Count == 1)
            {
                warningSegments.Add(Lang.T($"'{missingMonitorNames[0]}' no está disponible (apagada o desconectada)", $"'{missingMonitorNames[0]}' is not available (off or disconnected)"));
            }
            else if (missingMonitorNames.Count > 1)
            {
                warningSegments.Add(Lang.T($"{string.Join(", ", missingMonitorNames)} no están disponibles (apagadas o desconectadas)", $"{string.Join(", ", missingMonitorNames)} are not available (off or disconnected)"));
            }
            if (partialFailures.Count > 0)
            {
                warningSegments.Add(string.Join(", ", partialFailures));
            }

            string summary = (audioRequested && !audioSucceeded && missingMonitorNames.Count == 0 && partialFailures.Count == 1)
                ? Lang.T($"Imagen activa en '{profile.Name}'. Audio HDMI pendiente ('{pendingAudioLabel}').", $"Video active on '{profile.Name}'. HDMI audio pending ('{pendingAudioLabel}').")
                : partialWarning
                    ? Lang.T($"Perfil '{profile.Name}' aplicado parcialmente: {string.Join("; ", warningSegments)}.", $"Profile '{profile.Name}' partially applied: {string.Join("; ", warningSegments)}.")
                    : Lang.T($"Perfil '{profile.Name}' aplicado correctamente.", $"Profile '{profile.Name}' applied.");

            _logger.Log(partialWarning ? ActivityLevel.Warning : ActivityLevel.Success, Lang.T("Perfiles", "Profiles"), summary);
            var appliedArgs = new ProfileAppliedEventArgs(
                profile,
                true,
                summary,
                wasAutomatic,
                hasWarning: partialWarning,
                missingMonitors: missingMonitorNames,
                displaySucceeded: true,
                audioRequested: audioRequested,
                audioSucceeded: audioSucceeded,
                pendingAudioTargetName: pendingAudioLabel);
            LastApplyStatus = appliedArgs;
            if (!deferAppActions)
            {
                ProfileApplied?.Invoke(this, appliedArgs);
            }
            return new OperationResult(true, summary);
        }
        catch (OperationCanceledException)
        {
            return new OperationResult(false, Lang.T("Aplicación de perfil cancelada.", "Applying the profile was cancelled."));
        }
        catch (Exception ex)
        {
            string err = Lang.T($"Error inesperado al aplicar perfil '{profile.Name}': {ex.Message}", $"Unexpected error applying profile '{profile.Name}': {ex.Message}");
            _logger.Log(ActivityLevel.Error, Lang.T("Perfiles", "Profiles"), err);
            ProfileApplied?.Invoke(this, new ProfileAppliedEventArgs(profile, false, err, wasAutomatic));
            return new OperationResult(false, err);
        }
        finally
        {
            IsApplying = false;
            LastAppliedUtc = DateTimeOffset.UtcNow;
            _applyLock.Release();
        }
    }

    /// <summary>
    /// Re-aplica únicamente la topología de pantallas y/o audio del perfil activo cuando un evento físico
    /// (conexión/desconexión de otro monitor) hizo que Windows alterara el estado activo.
    /// No relanza ni cierra aplicaciones ni altera ActiveProfileId.
    /// </summary>
    public async Task<OperationResult> EnforceActiveProfileDisplayStateAsync(
        DisplayProfile profile,
        bool restoreDisplays,
        bool restoreAudio,
        CancellationToken ct = default)
    {
        if (!restoreDisplays && !restoreAudio)
        {
            return new OperationResult(true, Lang.T("El perfil activo ya coincide con el estado actual.", "The active profile already matches the current state."));
        }

        await _applyLock.WaitAsync(ct);
        IsApplying = true;
        try
        {
            var validation = ProfileValidator.ValidateProfile(profile);
            if (!validation.Success)
            {
                _logger.Log(ActivityLevel.Warning, Lang.T("Protección de Perfil", "Profile protection"), validation.Message);
                return validation;
            }

            if (restoreDisplays)
            {
                // Preserve exact Windows modes (topology + primary only) so hotplug never alters resolution/Hz/HDR
                var topologyEntries = profile.Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    MonitorFriendlyName = m.MonitorFriendlyName,
                    EdidManufactureId = m.EdidManufactureId,
                    EdidProductCodeId = m.EdidProductCodeId,
                    Action = m.Action,
                    IsPrimary = m.IsPrimary,
                    OverrideDisplaySettings = false,
                    HdrState = HdrAction.Ignore,
                    HdrColorProfileName = null
                }).ToList();

                var displayRes = _displayService.ApplyDisplayConfiguration(topologyEntries);
                if (!displayRes.Success)
                {
                    _logger.Log(ActivityLevel.Warning, Lang.T("Protección de Perfil", "Profile protection"), displayRes.Message);
                    return displayRes;
                }
            }

            bool audioRestoreFailed = false;
            if (restoreAudio)
            {
                string? audioTarget = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceId)
                    ? profile.DefaultAudioDeviceId
                    : profile.DefaultAudioDeviceName;

                if (!string.IsNullOrWhiteSpace(audioTarget))
                {
                    var audioRes = await _audioService.SetDefaultPlaybackDeviceAsync(audioTarget, retryTimeoutMs: 2000, ct);
                    if (!audioRes.Success &&
                        !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName) &&
                        !string.Equals(audioTarget, profile.DefaultAudioDeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        audioRes = await _audioService.SetDefaultPlaybackDeviceAsync(profile.DefaultAudioDeviceName, retryTimeoutMs: 1200, ct);
                    }

                    if (!audioRes.Success)
                    {
                        audioRestoreFailed = true;
                        _logger.Log(ActivityLevel.Warning, Lang.T("Protección de Perfil", "Profile protection"), audioRes.Message);
                    }
                }
            }

            LastAppliedUtc = DateTimeOffset.UtcNow;
            if (audioRestoreFailed && !restoreDisplays)
            {
                return new OperationResult(false, Lang.T($"No se pudo restaurar el audio del perfil activo '{profile.Name}'.", $"Could not restore the audio of the active profile '{profile.Name}'."));
            }

            string detail = restoreDisplays && restoreAudio && !audioRestoreFailed
                ? Lang.T("pantallas y audio", "displays and audio")
                : restoreDisplays ? Lang.T("pantallas", "displays") : "audio";
            string msg = audioRestoreFailed
                ? Lang.T($"Perfil activo '{profile.Name}' protegido parcialmente (pantallas restauradas, pero falló la restauración de audio).", $"Active profile '{profile.Name}' partially protected (displays restored, but restoring audio failed).")
                : Lang.T($"Perfil activo '{profile.Name}' protegido tras evento de conexión/desconexión ({detail} restaurado).", $"Active profile '{profile.Name}' protected after a connect/disconnect event ({detail} restored).");
            _logger.Log(audioRestoreFailed ? ActivityLevel.Warning : ActivityLevel.Info, Lang.T("Protección de Perfil", "Profile protection"), msg);
            ActiveProfilePreserved?.Invoke(this, profile);
            return new OperationResult(true, msg);
        }
        catch (OperationCanceledException)
        {
            return new OperationResult(false, Lang.T("Restauración de perfil cancelada.", "Restoring the profile was cancelled."));
        }
        catch (Exception ex)
        {
            string err = Lang.T($"No se pudo proteger el perfil activo '{profile.Name}': {ex.Message}", $"Could not protect the active profile '{profile.Name}': {ex.Message}");
            _logger.Log(ActivityLevel.Warning, Lang.T("Protección de Perfil", "Profile protection"), err);
            return new OperationResult(false, err);
        }
        finally
        {
            IsApplying = false;
            LastAppliedUtc = DateTimeOffset.UtcNow;
            _applyLock.Release();
        }
    }
}
