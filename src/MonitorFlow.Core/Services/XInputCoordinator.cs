using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed record XInputPromptRequest(
    int ControllerSlot,
    DisplayProfile TargetProfile,
    int TimeoutSeconds,
    bool AllowGamepadConfirm,
    string? CustomHeader = null,
    IReadOnlyList<DisplayProfile>? AvailableProfiles = null,
    ControllerGlyphStyle GlyphStyle = ControllerGlyphStyle.Xbox,
    IReadOnlySet<string>? UnavailableProfileIds = null,
    bool AutoConfirmOnTimeout = false,
    string? TriggerControllerDeviceId = null);

public sealed class SecondaryControllerConflictEventArgs : EventArgs
{
    public string SecondaryControllerName { get; }
    public string SecondaryTargetProfileName { get; }
    public string ActiveProfileName { get; }

    public SecondaryControllerConflictEventArgs(
        string secondaryControllerName,
        string secondaryTargetProfileName,
        string activeProfileName)
    {
        SecondaryControllerName = secondaryControllerName;
        SecondaryTargetProfileName = secondaryTargetProfileName;
        ActiveProfileName = activeProfileName;
    }
}

/// <summary>
/// Vigila conexión/desconexión de controles XInput y atajos rápidos desde el control
/// (LB + RB + View/Back o doble toque rápido en Home) para alternar entre perfiles.
/// </summary>
public sealed class XInputCoordinator
{
    private const double HomeDoubleTapWindowMs = 500.0;
    private const double HomePowerOffHoldMs = 1200.0;
    private const double HomePowerOffGraceMs = 4500.0;
    private const double ShortcutCooldownMs = 1200.0;
    private const int AutoSwitchCancelCountdownSeconds = 5;

    private readonly IXInputService _xInputService;
    private readonly IDisplayService _displayService;
    private readonly IAudioService _audioService;
    private readonly ProfileApplier _profileApplier;
    private readonly IActivityLogger _logger;
    private readonly IGameDetectionService? _gameDetectionService;
    private readonly IGamingModeService? _gamingModeService;
    private readonly SemaphoreSlim _pollLock = new(1, 1);

    public event EventHandler<string>? RevertBlockedDuringGame;
    public event EventHandler<SecondaryControllerConflictEventArgs>? SecondaryControllerProfileIgnored;

    private HashSet<int> _connectedSlots = [];
    private Dictionary<string, ControllerDeviceInfo> _connectedControllers = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;
    private bool _switchedByXInput;
    private string? _lastAppliedXInputProfileId;
    private string? _activeSessionAssignmentId;
    private string? _previousProfileId;
    private DisplayProfile? _previousCapturedSnapshot;
    private bool _promptInFlight;

    // Shortcut & Home power-off hold detection state
    private bool _wasGuideDown;
    private DateTimeOffset _guideDownSinceUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastGuidePowerOffHoldUtc = DateTimeOffset.MinValue;
    private readonly HashSet<string> _guidePowerOffDeviceIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _guidePowerOffSlots = [];
    private DateTimeOffset _lastGuideTapUtc = DateTimeOffset.MinValue;
    private bool _wasComboDown;
    private DateTimeOffset _lastShortcutTriggeredUtc = DateTimeOffset.MinValue;

    public Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;
    public bool IsSwitchedByXInput => _switchedByXInput;
    public int ConnectedControllerCount => _connectedSlots.Count;
    public bool IsPromptInFlight => _promptInFlight;

    public XInputCoordinator(
        IXInputService xInputService,
        IDisplayService displayService,
        IAudioService audioService,
        ProfileApplier profileApplier,
        IActivityLogger logger,
        IGameDetectionService? gameDetectionService = null,
        IGamingModeService? gamingModeService = null)
    {
        _xInputService = xInputService;
        _displayService = displayService;
        _audioService = audioService;
        _profileApplier = profileApplier;
        _logger = logger;
        _gameDetectionService = gameDetectionService;
        _gamingModeService = gamingModeService;
    }

    public void Initialize()
    {
        _connectedSlots = _xInputService.GetConnectedSlots().ToHashSet();
        _connectedControllers = _xInputService.GetConnectedControllers()
            .ToDictionary(c => c.DeviceId, c => c, StringComparer.OrdinalIgnoreCase);
        _initialized = true;
        int count = Math.Max(_connectedSlots.Count, _connectedControllers.Count);
        if (count > 0)
        {
            _logger.Log(ActivityLevel.Info, "XInput",
                Lang.T($"Se detectaron {count} control(es) conectados al inicio.", $"{count} controller(s) connected at startup."));
        }
    }

    /// <summary>
    /// Resuelve la asignación individual para un control (ID físico único primero, luego VID/PID si es exclusivo).
    /// </summary>
    public static ControllerProfileAssignment? FindAssignmentForController(
        IReadOnlyList<ControllerProfileAssignment> assignments,
        ControllerDeviceInfo device)
    {
        // 1. Exact hardware ID match (NonRoamableId / Bluetooth MAC / unique USB instance)
        var exact = assignments.FirstOrDefault(a =>
            a.IsEnabled &&
            !string.IsNullOrWhiteSpace(a.ControllerId) &&
            string.Equals(a.ControllerId, device.DeviceId, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        // 2. Model fallback (VID + PID) only if there isn't a conflicting exact-ID rule for the same model
        if (device.VendorId != 0 && device.ProductId != 0)
        {
            var sameModel = assignments.Where(a =>
                a.IsEnabled &&
                a.VendorId == device.VendorId &&
                a.ProductId == device.ProductId).ToList();

            if (sameModel.Count == 1 && !device.IsUniqueHardwareId)
            {
                return sameModel[0];
            }
        }

        return null;
    }

    /// <summary>
    /// Evalúa conexiones/desconexiones de controles XInput/PlayStation.
    /// promptUserAsync devuelve el DisplayProfile seleccionado (o null si fue cancelado).
    /// </summary>
    public async Task<bool> PollAsync(
        AppConfig config,
        Func<XInputPromptRequest, CancellationToken, Task<DisplayProfile?>> promptUserAsync,
        CancellationToken ct = default)
    {
        if (!await _pollLock.WaitAsync(0, ct))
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

            var now = UtcNowProvider();
            var previousSlots = _connectedSlots;
            var previousControllers = _connectedControllers;

            var currentSlots = _xInputService.GetConnectedSlots().ToHashSet();
            var currentControllers = _xInputService.GetConnectedControllers()
                .ToDictionary(c => c.DeviceId, c => c, StringComparer.OrdinalIgnoreCase);

            var newlyConnectedSlots = currentSlots.Where(s => !previousSlots.Contains(s)).OrderBy(s => s).ToList();
            var newlyDisconnectedSlots = previousSlots.Where(s => !currentSlots.Contains(s)).OrderBy(s => s).ToList();

            // Crucial disconnect-teardown guard:
            // When powering off an Xbox controller (holding Home), WinRT RawGameController drops ~100-300ms BEFORE
            // legacy xinput1_4.dll, causing GetConnectedControllers() to momentarily synthesize a fallback
            // "XINPUT_SLOT_0" (IsUniqueHardwareId=false) for a slot that was ALREADY connected!
            // Never treat a fallback controller whose slot was already connected as a newly connected device.
            var newlyConnectedControllers = currentControllers.Values
                .Where(c => !previousControllers.ContainsKey(c.DeviceId))
                .Where(c => c.IsUniqueHardwareId || !previousSlots.Contains(c.Slot))
                .ToList();

            var newlyDisconnectedControllers = previousControllers.Values
                .Where(c => !currentControllers.ContainsKey(c.DeviceId))
                .ToList();

            if (newlyConnectedSlots.Count == 0 &&
                newlyDisconnectedSlots.Count == 0 &&
                newlyConnectedControllers.Count == 0 &&
                newlyDisconnectedControllers.Count == 0)
            {
                return false;
            }

            bool hadExistingControllers = previousSlots.Count > 0 || previousControllers.Count > 0;

            // Reset stale Guide/combo state whenever all controllers disconnect OR Guide is no longer held live.
            // Without this, powering off an Xbox controller while holding Home leaves _wasGuideDown = true
            // once PollShortcutAsync stops running (ConnectedControllerCount == 0), permanently blocking
            // prompts on every subsequent power-on!
            bool noControllersNow = currentSlots.Count == 0 && currentControllers.Count == 0;
            if (noControllersNow)
            {
                if (_wasGuideDown && _guideDownSinceUtc != DateTimeOffset.MinValue &&
                    (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs)
                {
                    _lastGuidePowerOffHoldUtc = now;
                    RecordPowerOffHoldTargets(newlyDisconnectedControllers, newlyDisconnectedSlots, previousControllers, previousSlots);
                }
                _wasGuideDown = false;
                _guideDownSinceUtc = DateTimeOffset.MinValue;
                _wasComboDown = false;
            }
            else if (_wasGuideDown)
            {
                bool guideHeldLive = currentSlots.Count > 0 && _xInputService.GetAnyPressedButtons().HasFlag(XInputButtons.Guide);
                if (!guideHeldLive)
                {
                    if (_guideDownSinceUtc != DateTimeOffset.MinValue &&
                        (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs)
                    {
                        _lastGuidePowerOffHoldUtc = now;
                        RecordPowerOffHoldTargets(newlyDisconnectedControllers, newlyDisconnectedSlots, previousControllers, previousSlots);
                    }
                    _wasGuideDown = false;
                    _guideDownSinceUtc = DateTimeOffset.MinValue;
                }
            }

            bool guideLongHoldActive = (now - _lastGuidePowerOffHoldUtc).TotalMilliseconds < HomePowerOffGraceMs
                || (_wasGuideDown && _guideDownSinceUtc != DateTimeOffset.MinValue && (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs);

            if (!guideLongHoldActive)
            {
                _guidePowerOffDeviceIds.Clear();
                _guidePowerOffSlots.Clear();
            }

            _connectedSlots = currentSlots;
            _connectedControllers = currentControllers;

            if (newlyConnectedControllers.Count > 0)
            {
                foreach (var ctrl in newlyConnectedControllers)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"{ctrl.DisplayName} conectado.", $"{ctrl.DisplayName} connected."));
                }
            }
            else if (newlyConnectedSlots.Count > 0)
            {
                foreach (int slot in newlyConnectedSlots)
                {
                    var style = _xInputService.GetControllerStyle(slot);
                    string label = style == ControllerGlyphStyle.PlayStation ? Lang.T("Control PlayStation", "PlayStation controller") : Lang.T($"Control XInput #{slot + 1}", $"XInput controller #{slot + 1}");
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"{label} conectado.", $"{label} connected."));
                }
            }

            if (newlyDisconnectedControllers.Count > 0)
            {
                foreach (var ctrl in newlyDisconnectedControllers)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"{ctrl.DisplayName} desconectado.", $"{ctrl.DisplayName} disconnected."));
                }
            }
            else if (newlyDisconnectedSlots.Count > 0)
            {
                foreach (int slot in newlyDisconnectedSlots)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"Control desconectado (puerto {slot + 1}).", $"Controller disconnected (port {slot + 1})."));
                }
            }

            var trigger = config.XInputTrigger;
            if (!config.Settings.AutomationEnabled || !trigger.IsEnabled)
            {
                return false;
            }

            // 1. Handle controller connection -> per-controller profile assignment first, then global fallback.
            // Scope the 4.5s Xbox Home power-off grace ONLY to the controller/slot being powered off so a
            // genuinely different controller connecting 2 seconds later is NOT ignored.
            var eligibleNewControllers = guideLongHoldActive
                ? newlyConnectedControllers.Where(c => !IsSuppressedByPowerOffGrace(c)).ToList()
                : newlyConnectedControllers;
            var eligibleNewSlots = guideLongHoldActive
                ? newlyConnectedSlots.Where(s => !IsSlotSuppressedByPowerOffGrace(s)).ToList()
                : newlyConnectedSlots;

            bool hasGenuineNewConnection = eligibleNewControllers.Count > 0 ||
                (newlyConnectedControllers.Count == 0 && eligibleNewSlots.Count > 0);

            if (hasGenuineNewConnection && !_promptInFlight)
            {
                ControllerDeviceInfo? connectedDevice = eligibleNewControllers.FirstOrDefault();
                ControllerProfileAssignment? assignment = connectedDevice is not null
                    ? FindAssignmentForController(trigger.ControllerAssignments, connectedDevice)
                    : null;

                string? targetProfileId = !string.IsNullOrWhiteSpace(assignment?.TargetProfileId)
                    ? assignment.TargetProfileId
                    : trigger.TargetProfileId;

                var targetProfile = config.Profiles.FirstOrDefault(p => p.Id == targetProfileId);
                if (targetProfile is null)
                {
                    _logger.Log(ActivityLevel.Warning, "XInput", Lang.T("El disparador de control no tiene un perfil destino válido.", "The controller trigger has no valid target profile."));
                    return false;
                }

                if (string.Equals(_profileApplier.ActiveProfileId, targetProfile.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                int triggerSlot = connectedDevice?.Slot ?? eligibleNewSlots.FirstOrDefault();
                var glyphStyle = connectedDevice?.GlyphStyle ?? _xInputService.GetControllerStyle(triggerSlot);
                string controllerLabel = !string.IsNullOrWhiteSpace(assignment?.ControllerName)
                    ? assignment.ControllerName
                    : connectedDevice?.DisplayName
                      ?? (glyphStyle == ControllerGlyphStyle.PlayStation
                          ? Lang.T("Control PlayStation", "PlayStation controller")
                          : Lang.T($"Control XInput #{triggerSlot + 1}", $"XInput controller #{triggerSlot + 1}"));

                // Multi-controller conflict guard: if a first controller already applied profile X and is still connected,
                // do NOT override it with profile Y when a second controller connects — keep X and emit a notice!
                if (hadExistingControllers &&
                    _switchedByXInput &&
                    !string.IsNullOrWhiteSpace(_lastAppliedXInputProfileId) &&
                    string.Equals(_profileApplier.ActiveProfileId, _lastAppliedXInputProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    string activeProfileName = config.Profiles
                        .FirstOrDefault(p => string.Equals(p.Id, _lastAppliedXInputProfileId, StringComparison.OrdinalIgnoreCase))
                        ?.Name ?? _lastAppliedXInputProfileId;

                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                        Lang.T($"'{controllerLabel}' conectado (perfil '{targetProfile.Name}'), pero se mantiene '{activeProfileName}' activo del primer control.", $"'{controllerLabel}' connected (profile '{targetProfile.Name}'), but the first controller's '{activeProfileName}' stays active."));

                    SecondaryControllerProfileIgnored?.Invoke(
                        this,
                        new SecondaryControllerConflictEventArgs(controllerLabel, targetProfile.Name, activeProfileName));
                    return false;
                }

                bool autoConfirmCountdown = assignment is not null
                    ? assignment.AutoSwitchWithoutPrompt
                    : !trigger.AskConfirmation;

                if (autoConfirmCountdown)
                {
                    var liveMonitors = _displayService.GetMonitors(includeModes: false);
                    if (!ProfileValidator.AreAllEnabledMonitorsAvailable(targetProfile, liveMonitors))
                    {
                        _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                            Lang.T($"Cambio automático omitido para '{controllerLabel}': el perfil '{targetProfile.Name}' tiene una pantalla apagada o desconectada.", $"Automatic switch skipped for '{controllerLabel}': profile '{targetProfile.Name}' has a display that is off or disconnected."));
                        return false;
                    }
                }

                if (assignment is not null)
                {
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                        assignment.AutoSwitchWithoutPrompt
                            ? Lang.T($"Perfil individual automático ({AutoSwitchCancelCountdownSeconds}s para cancelar): '{controllerLabel}' → '{targetProfile.Name}'.", $"Automatic controller profile ({AutoSwitchCancelCountdownSeconds}s to cancel): '{controllerLabel}' → '{targetProfile.Name}'.")
                            : Lang.T($"Perfil individual detectado: '{controllerLabel}' → '{targetProfile.Name}'.", $"Controller profile detected: '{controllerLabel}' → '{targetProfile.Name}'."));
                }

                return await ExecutePromptAndApplyAsync(
                    config,
                    triggerSlot,
                    targetProfile,
                    askConfirmation: true,
                    customHeader: Lang.T($"{controllerLabel} conectado", $"{controllerLabel} connected"),
                    promptUserAsync,
                    ct,
                    overrideGlyphStyle: glyphStyle,
                    sessionAssignmentId: assignment?.Id,
                    autoConfirmOnTimeout: autoConfirmCountdown,
                    timeoutSecondsOverride: autoConfirmCountdown ? AutoSwitchCancelCountdownSeconds : null,
                    triggerControllerDeviceId: connectedDevice?.DeviceId);
            }

            // 2. Handle all controllers disconnected -> per-controller or global revert (with mid-game battery-death safety guard!)
            bool allDisconnected = currentSlots.Count == 0 && currentControllers.Count == 0;
            if ((newlyDisconnectedSlots.Count > 0 || newlyDisconnectedControllers.Count > 0) && allDisconnected && _switchedByXInput)
            {
                var sessionAssignment = !string.IsNullOrWhiteSpace(_activeSessionAssignmentId)
                    ? trigger.ControllerAssignments.FirstOrDefault(a => string.Equals(a.Id, _activeSessionAssignmentId, StringComparison.OrdinalIgnoreCase))
                    : null;

                bool shouldRevert = sessionAssignment is not null
                    ? sessionAssignment.RevertMode != RuleRevertMode.DoNothing
                    : trigger.RevertOnAllDisconnected;

                if (!shouldRevert)
                {
                    _switchedByXInput = false;
                    _lastAppliedXInputProfileId = null;
                    _activeSessionAssignmentId = null;
                    return false;
                }

                // Ownership check: if the user manually switched to another profile after the controller connected,
                // respect their manual choice and do NOT revert it when the controller disconnects.
                if (!string.IsNullOrWhiteSpace(_profileApplier.ActiveProfileId) &&
                    !string.IsNullOrWhiteSpace(_lastAppliedXInputProfileId) &&
                    !string.Equals(_profileApplier.ActiveProfileId, _lastAppliedXInputProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    _switchedByXInput = false;
                    _lastAppliedXInputProfileId = null;
                    _activeSessionAssignmentId = null;
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                        Lang.T("Controles desconectados; se mantiene el perfil actual elegido manualmente.", "Controllers disconnected; keeping the profile you chose manually."));
                    return false;
                }

                // Safety guard: if controller dies / disconnects during a fullscreen game or active console view,
                // NEVER yank the user's displays away mid-game! Keep _switchedByXInput = true so if they plug in
                // a cable and later disconnect cleanly on the desktop, revert still works normally.
                bool inFullscreenGame = _gameDetectionService?.IsGameInForeground() == true;
                bool inConsoleView = _gamingModeService is not null &&
                    _gamingModeService.DetectActiveConsoleView(
                        config.GamingMode.DetectSteamBigPicture,
                        config.GamingMode.DetectXboxGameMode) != ActiveConsoleView.None;

                if (trigger.ProtectRevertInGames && (inFullscreenGame || inConsoleView))
                {
                    string reason = inFullscreenGame
                        ? Lang.T("Control desconectado durante un juego (posible descarga): perfil de pantalla mantenido por seguridad.", "Controller disconnected during a game (battery may be empty): display profile kept for safety.")
                        : Lang.T("Control desconectado en vista consola: perfil de pantalla mantenido por seguridad.", "Controller disconnected in console view: display profile kept for safety.");
                    _logger.Log(ActivityLevel.Warning, Lang.T("Control", "Controller"), reason);
                    RevertBlockedDuringGame?.Invoke(this, reason);
                    return false;
                }

                string? appliedId = _lastAppliedXInputProfileId ?? trigger.TargetProfileId;
                DisplayProfile? revertProfile = ResolveDisconnectRevertProfile(config, sessionAssignment, appliedId);

                if (revertProfile is null)
                {
                    _switchedByXInput = false;
                    _lastAppliedXInputProfileId = null;
                    _activeSessionAssignmentId = null;
                    return false;
                }

                _logger.Log(ActivityLevel.Info, "XInput",
                    Lang.T($"Controles desconectados → restaurando '{revertProfile.Name}'.", $"Controllers disconnected → restoring '{revertProfile.Name}'."));
                var revertRes = await _profileApplier.ApplyProfileAsync(revertProfile, wasAutomatic: true, ct);
                if (!revertRes.Success)
                {
                    // Preserve ownership and recovery snapshot when revert fails (e.g. target display offline).
                    _logger.Log(ActivityLevel.Warning, "XInput",
                        Lang.T($"No se pudo restaurar '{revertProfile.Name}' al desconectar los controles: {revertRes.Message}", $"Could not restore '{revertProfile.Name}' when the controllers disconnected: {revertRes.Message}"));
                    return false;
                }

                bool revertedToFreeStateSnapshot = ReferenceEquals(revertProfile, _previousCapturedSnapshot) &&
                    string.IsNullOrWhiteSpace(_previousProfileId);
                if (revertedToFreeStateSnapshot)
                {
                    _profileApplier.SetActiveProfileId(null);
                }

                _switchedByXInput = false;
                _lastAppliedXInputProfileId = null;
                _activeSessionAssignmentId = null;
                return true;
            }

            return false;
        }
        finally
        {
            _pollLock.Release();
        }
    }

    /// <summary>
    /// Vigila atajos rápidos desde el control (LB + RB + View/Back o doble toque rápido en Home)
    /// para alternar entre perfiles fuera de juegos.
    /// </summary>
    public async Task<bool> PollShortcutAsync(
        AppConfig config,
        Func<XInputPromptRequest, CancellationToken, Task<DisplayProfile?>> promptUserAsync,
        CancellationToken ct = default)
    {
        var trigger = config.XInputTrigger;
        var now = UtcNowProvider();
        var buttons = _connectedSlots.Count > 0 ? _xInputService.GetAnyPressedButtons() : XInputButtons.None;

        // Always track long-holding the Xbox/PS Home button (~6s turns off the controller) so we never mistake
        // Bluetooth/HID power-off teardown flaps for a new connection or a double-tap shortcut!
        bool guideDownNow = buttons.HasFlag(XInputButtons.Guide);
        if (guideDownNow)
        {
            if (!_wasGuideDown)
            {
                _guideDownSinceUtc = now;
            }
            else if (_guideDownSinceUtc != DateTimeOffset.MinValue &&
                     (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs)
            {
                _lastGuidePowerOffHoldUtc = now;
                RecordActiveGuideHoldTargets();
            }
        }
        else if (_wasGuideDown)
        {
            if (_guideDownSinceUtc != DateTimeOffset.MinValue &&
                (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs)
            {
                _lastGuidePowerOffHoldUtc = now;
                RecordActiveGuideHoldTargets();
            }
            _guideDownSinceUtc = DateTimeOffset.MinValue;
        }

        if (!config.Settings.AutomationEnabled ||
            trigger.QuickSwitchShortcut == GamepadShortcutMode.Disabled ||
            _promptInFlight ||
            _profileApplier.IsApplying ||
            _connectedSlots.Count == 0)
        {
            _wasGuideDown = guideDownNow;
            _wasComboDown = false;
            return false;
        }

        bool triggered = false;
        string shortcutLabel = string.Empty;

        if (trigger.QuickSwitchShortcut == GamepadShortcutMode.DoubleTapHome)
        {
            if (guideDownNow && !_wasGuideDown)
            {
                bool recentlyHeldPowerOff = (now - _lastGuidePowerOffHoldUtc).TotalMilliseconds < HomePowerOffGraceMs;
                double gapMs = (now - _lastGuideTapUtc).TotalMilliseconds;
                if (!recentlyHeldPowerOff && gapMs > 40 && gapMs <= HomeDoubleTapWindowMs)
                {
                    triggered = true;
                    shortcutLabel = "Doble toque Home";
                    _lastGuideTapUtc = DateTimeOffset.MinValue;
                }
                else
                {
                    _lastGuideTapUtc = now;
                }
            }
        }
        _wasGuideDown = guideDownNow;

        if (trigger.QuickSwitchShortcut == GamepadShortcutMode.LbRbBackCombo)
        {
            bool comboDown =
                buttons.HasFlag(XInputButtons.LeftShoulder) &&
                buttons.HasFlag(XInputButtons.RightShoulder) &&
                buttons.HasFlag(XInputButtons.Back);

            if (comboDown && !_wasComboDown)
            {
                triggered = true;
                shortcutLabel = "Atajo LB + RB + View";
            }
            _wasComboDown = comboDown;
        }

        if (!triggered)
        {
            return false;
        }

        if ((now - _lastShortcutTriggeredUtc).TotalMilliseconds < ShortcutCooldownMs)
        {
            return false;
        }

        if (trigger.IgnoreShortcutInGames && _gameDetectionService?.IsGameInForeground() == true)
        {
            return false;
        }

        if (!await _pollLock.WaitAsync(0, ct))
        {
            return false;
        }

        try
        {
            _lastShortcutTriggeredUtc = now;

            DisplayProfile? nextProfile = PickToggleDestinationProfile(config);
            if (nextProfile is null)
            {
                return false;
            }

            _logger.Log(ActivityLevel.Info, "XInput",
                Lang.T($"{shortcutLabel} detectado → ofreciendo cambiar a '{nextProfile.Name}'.", $"{shortcutLabel} detected → offering to switch to '{nextProfile.Name}'."));

            int slot = _connectedSlots.OrderBy(s => s).FirstOrDefault();
            return await ExecutePromptAndApplyAsync(
                config,
                slot,
                nextProfile,
                askConfirmation: true,
                customHeader: shortcutLabel,
                promptUserAsync,
                ct);
        }
        finally
        {
            _pollLock.Release();
        }
    }

    private DisplayProfile? PickToggleDestinationProfile(AppConfig config)
    {
        var liveMonitors = _displayService.GetMonitors(includeModes: false);
        var trigger = config.XInputTrigger;
        var tvProfile = config.Profiles.FirstOrDefault(p => p.Id == trigger.TargetProfileId)
            ?? config.Profiles.FirstOrDefault();

        if (tvProfile is null) return null;

        bool currentlyOnTarget =
            string.Equals(_profileApplier.ActiveProfileId, tvProfile.Id, StringComparison.OrdinalIgnoreCase) ||
            IsProfileCurrentlyMatchingLiveMonitors(tvProfile);

        if (currentlyOnTarget)
        {
            return ResolveAlternateProfile(config, tvProfile.Id, liveMonitors) ?? _previousCapturedSnapshot;
        }

        if (ProfileValidator.AreAllEnabledMonitorsAvailable(tvProfile, liveMonitors))
        {
            return tvProfile;
        }

        // Target profile has missing monitor(s) -> skip to next available profile
        return ProfileValidator.PickNextAvailableProfile(config.Profiles, _profileApplier.ActiveProfileId, liveMonitors)
            ?? tvProfile;
    }

    private void RecordActiveGuideHoldTargets()
    {
        var slotsHoldingGuide = _connectedSlots
            .Where(s => _xInputService.GetPressedButtons(s).HasFlag(XInputButtons.Guide))
            .ToList();

        if (slotsHoldingGuide.Count == 0)
        {
            slotsHoldingGuide = _connectedSlots.ToList();
        }

        foreach (int slot in slotsHoldingGuide)
        {
            _guidePowerOffSlots.Add(slot);
        }

        foreach (var ctrl in _connectedControllers.Values)
        {
            if (slotsHoldingGuide.Contains(ctrl.Slot) || slotsHoldingGuide.Count == 0)
            {
                _guidePowerOffDeviceIds.Add(ctrl.DeviceId);
            }
        }
    }

    private void RecordPowerOffHoldTargets(
        IReadOnlyList<ControllerDeviceInfo> disconnectedControllers,
        IReadOnlyList<int> disconnectedSlots,
        IReadOnlyDictionary<string, ControllerDeviceInfo> previousControllers,
        IReadOnlySet<int> previousSlots)
    {
        if (disconnectedControllers.Count > 0)
        {
            foreach (var c in disconnectedControllers)
            {
                _guidePowerOffDeviceIds.Add(c.DeviceId);
                if (c.Slot >= 0) _guidePowerOffSlots.Add(c.Slot);
            }
        }
        else if (_guidePowerOffDeviceIds.Count == 0)
        {
            foreach (var c in previousControllers.Values)
            {
                _guidePowerOffDeviceIds.Add(c.DeviceId);
            }
        }

        if (disconnectedSlots.Count > 0)
        {
            foreach (int slot in disconnectedSlots)
            {
                _guidePowerOffSlots.Add(slot);
            }
        }
        else if (_guidePowerOffSlots.Count == 0)
        {
            foreach (int slot in previousSlots)
            {
                _guidePowerOffSlots.Add(slot);
            }
        }
    }

    private bool IsSuppressedByPowerOffGrace(ControllerDeviceInfo device)
    {
        if (_guidePowerOffDeviceIds.Contains(device.DeviceId))
        {
            return true;
        }

        // Synthesized slot fallback (e.g. XINPUT_SLOT_0) on the slot that just powered off
        if (!device.IsUniqueHardwareId && _guidePowerOffSlots.Contains(device.Slot))
        {
            return true;
        }

        // Slot-only environment with no unique device IDs recorded
        if (_guidePowerOffDeviceIds.Count == 0 && _guidePowerOffSlots.Contains(device.Slot))
        {
            return true;
        }

        return false;
    }

    private bool IsSlotSuppressedByPowerOffGrace(int slot)
    {
        if (_guidePowerOffSlots.Count == 0 && _guidePowerOffDeviceIds.Count == 0)
        {
            return true;
        }

        return _guidePowerOffSlots.Contains(slot);
    }

    /// <summary>
    /// Resolves the revert target when all controllers disconnect:
    /// 1) Explicit revert profile configured on the assignment or global trigger,
    /// 2) Previous active profile before the controller switched,
    /// 3) Captured pre-switch snapshot (for free state).
    /// Never picks an unrelated profile merely by list position.
    /// </summary>
    private DisplayProfile? ResolveDisconnectRevertProfile(
        AppConfig config,
        ControllerProfileAssignment? sessionAssignment,
        string? appliedId)
    {
        var trigger = config.XInputTrigger;

        if (sessionAssignment is not null)
        {
            if (sessionAssignment.RevertMode == RuleRevertMode.ApplySpecificProfile &&
                !string.IsNullOrWhiteSpace(sessionAssignment.RevertProfileId))
            {
                return config.Profiles.FirstOrDefault(p =>
                    string.Equals(p.Id, sessionAssignment.RevertProfileId, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(_previousProfileId) &&
                !string.Equals(_previousProfileId, appliedId, StringComparison.OrdinalIgnoreCase))
            {
                var prev = config.Profiles.FirstOrDefault(p =>
                    string.Equals(p.Id, _previousProfileId, StringComparison.OrdinalIgnoreCase));
                if (prev is not null)
                {
                    return prev;
                }
            }

            if (!string.IsNullOrWhiteSpace(trigger.RevertProfileId) &&
                !string.Equals(trigger.RevertProfileId, appliedId, StringComparison.OrdinalIgnoreCase))
            {
                var explicitGlobalRevert = config.Profiles.FirstOrDefault(p =>
                    string.Equals(p.Id, trigger.RevertProfileId, StringComparison.OrdinalIgnoreCase));
                if (explicitGlobalRevert is not null)
                {
                    return explicitGlobalRevert;
                }
            }

            return _previousCapturedSnapshot;
        }

        if (!string.IsNullOrWhiteSpace(trigger.RevertProfileId) &&
            !string.Equals(trigger.RevertProfileId, appliedId, StringComparison.OrdinalIgnoreCase))
        {
            var explicitRevert = config.Profiles.FirstOrDefault(p =>
                string.Equals(p.Id, trigger.RevertProfileId, StringComparison.OrdinalIgnoreCase));
            if (explicitRevert is not null)
            {
                return explicitRevert;
            }
        }

        if (!string.IsNullOrWhiteSpace(_previousProfileId) &&
            !string.Equals(_previousProfileId, appliedId, StringComparison.OrdinalIgnoreCase))
        {
            var prev = config.Profiles.FirstOrDefault(p =>
                string.Equals(p.Id, _previousProfileId, StringComparison.OrdinalIgnoreCase));
            if (prev is not null)
            {
                return prev;
            }
        }

        return _previousCapturedSnapshot;
    }

    private DisplayProfile? ResolveAlternateProfile(
        AppConfig config,
        string? excludeProfileId,
        IReadOnlyList<MonitorInfo>? liveMonitors = null)
    {
        liveMonitors ??= _displayService.GetMonitors(includeModes: false);
        var trigger = config.XInputTrigger;
        if (!string.IsNullOrWhiteSpace(trigger.RevertProfileId))
        {
            var explicitRevert = config.Profiles.FirstOrDefault(p => p.Id == trigger.RevertProfileId);
            if (explicitRevert is not null &&
                !string.Equals(explicitRevert.Id, excludeProfileId, StringComparison.OrdinalIgnoreCase) &&
                ProfileValidator.AreAllEnabledMonitorsAvailable(explicitRevert, liveMonitors))
            {
                return explicitRevert;
            }
        }

        if (!string.IsNullOrWhiteSpace(_previousProfileId) &&
            !string.Equals(_previousProfileId, excludeProfileId, StringComparison.OrdinalIgnoreCase))
        {
            var prev = config.Profiles.FirstOrDefault(p => p.Id == _previousProfileId);
            if (prev is not null && ProfileValidator.AreAllEnabledMonitorsAvailable(prev, liveMonitors))
            {
                return prev;
            }
        }

        return config.Profiles.FirstOrDefault(p =>
                   !string.Equals(p.Id, excludeProfileId, StringComparison.OrdinalIgnoreCase) &&
                   ProfileValidator.AreAllEnabledMonitorsAvailable(p, liveMonitors))
            ?? config.Profiles.FirstOrDefault(p => !string.Equals(p.Id, excludeProfileId, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsProfileCurrentlyMatchingLiveMonitors(DisplayProfile profile)
    {
        var enabledEntries = profile.Monitors.Where(m => m.Action == MonitorAction.Enable).ToList();
        if (enabledEntries.Count == 0) return false;

        var liveActive = _displayService.GetMonitors(includeModes: false).Where(m => m.IsActive).ToList();
        if (liveActive.Count != enabledEntries.Count) return false;

        return enabledEntries.All(e => MonitorMatchResolver.FindMonitorForEntry(e, liveActive, profile.Monitors) is not null);
    }

    /// <summary>
    /// Verifica si el control específico que inició el cambio automático sigue conectado físicamente,
    /// incluso si otro control diferente está conectado al mismo tiempo.
    /// </summary>
    public static bool IsTriggerControllerConnected(
        IXInputService xInputService,
        string? triggerDeviceId,
        int triggerSlot)
    {
        var liveControllers = xInputService.GetConnectedControllers();
        if (!string.IsNullOrWhiteSpace(triggerDeviceId))
        {
            if (liveControllers.Any(c =>
                string.Equals(c.DeviceId, triggerDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (triggerDeviceId.StartsWith("XINPUT_SLOT_", StringComparison.OrdinalIgnoreCase) &&
                liveControllers.Count == 0 &&
                triggerSlot >= 0)
            {
                return xInputService.GetConnectedSlots().Contains(triggerSlot);
            }

            return false;
        }

        return triggerSlot >= 0 && xInputService.GetConnectedSlots().Contains(triggerSlot);
    }

    private async Task<bool> ExecutePromptAndApplyAsync(
        AppConfig config,
        int slot,
        DisplayProfile initialProfile,
        bool askConfirmation,
        string customHeader,
        Func<XInputPromptRequest, CancellationToken, Task<DisplayProfile?>> promptUserAsync,
        CancellationToken ct,
        ControllerGlyphStyle? overrideGlyphStyle = null,
        string? sessionAssignmentId = null,
        bool autoConfirmOnTimeout = false,
        int? timeoutSecondsOverride = null,
        string? triggerControllerDeviceId = null)
    {
        var trigger = config.XInputTrigger;
        DisplayProfile? chosenProfile = initialProfile;

        if (askConfirmation)
        {
            _promptInFlight = true;
            try
            {
                var liveMonitors = _displayService.GetMonitors(includeModes: false);
                var unavailableIds = ProfileValidator.GetUnavailableProfileIds(config.Profiles, liveMonitors);
                var targetForPrompt = unavailableIds.Contains(initialProfile.Id)
                    ? (ProfileValidator.PickNextAvailableProfile(config.Profiles, _profileApplier.ActiveProfileId, liveMonitors) ?? initialProfile)
                    : initialProfile;

                int effectiveTimeout = timeoutSecondsOverride is > 0
                    ? Math.Clamp(timeoutSecondsOverride.Value, 3, 60)
                    : Math.Clamp(trigger.PromptTimeoutSeconds, 5, 60);

                var request = new XInputPromptRequest(
                    ControllerSlot: slot,
                    TargetProfile: targetForPrompt,
                    TimeoutSeconds: effectiveTimeout,
                    AllowGamepadConfirm: trigger.AllowGamepadConfirm || autoConfirmOnTimeout,
                    CustomHeader: customHeader,
                    AvailableProfiles: config.Profiles.ToList(),
                    GlyphStyle: overrideGlyphStyle ?? _xInputService.GetControllerStyle(slot),
                    UnavailableProfileIds: unavailableIds,
                    AutoConfirmOnTimeout: autoConfirmOnTimeout,
                    TriggerControllerDeviceId: triggerControllerDeviceId);

                chosenProfile = await promptUserAsync(request, ct);
            }
            finally
            {
                _promptInFlight = false;
                _lastShortcutTriggeredUtc = UtcNowProvider();
            }
        }

        if (chosenProfile is null)
        {
            _logger.Log(ActivityLevel.Info, "XInput",
                Lang.T($"Cambio de perfil cancelado por el usuario.", "Profile switch cancelled by the user."));
            return false;
        }

        // Guard: if the specific controller that triggered the auto-switch countdown disconnected
        // before confirmation completed (even if another controller remains connected), abort cleanly!
        if (autoConfirmOnTimeout &&
            !IsTriggerControllerConnected(_xInputService, triggerControllerDeviceId, slot))
        {
            _connectedSlots = _xInputService.GetConnectedSlots().ToHashSet();
            _connectedControllers = _xInputService.GetConnectedControllers()
                .ToDictionary(c => c.DeviceId, c => c, StringComparer.OrdinalIgnoreCase);
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T("Cambio automático cancelado: el control que inició la cuenta regresiva se desconectó.", "Automatic switch cancelled: the controller that started the countdown disconnected."));
            return false;
        }

        var currentAudio = _audioService.GetDefaultPlaybackDevice();
        _previousProfileId = _profileApplier.ActiveProfileId;
        _previousCapturedSnapshot = _displayService.CaptureCurrentProfile(
            Lang.T("Estado previo (XInput)", "Previous state (XInput)"),
            currentAudio?.Id,
            currentAudio?.Name,
            includeModeAndHdrOverrides: false);

        var res = await _profileApplier.ApplyProfileAsync(chosenProfile, wasAutomatic: true, ct);
        if (res.Success)
        {
            _switchedByXInput = string.Equals(chosenProfile.Id, initialProfile.Id, StringComparison.OrdinalIgnoreCase);
            _lastAppliedXInputProfileId = chosenProfile.Id;
            _activeSessionAssignmentId = _switchedByXInput ? sessionAssignmentId : null;
            return true;
        }

        return false;
    }
}
