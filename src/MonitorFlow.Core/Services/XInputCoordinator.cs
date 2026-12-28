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
/// Una sesión empieza cuando el control saca las pantallas de su perfil de origen y termina al volver a él.
/// </summary>
public sealed class XInputCoordinator
{
    private const double HomeDoubleTapWindowMs = 500.0;
    private const double HomePowerOffHoldMs = 1200.0;
    private const double HomePowerOffGraceMs = 4500.0;
    private const double ShortcutCooldownMs = 1200.0;
    private const int AutoSwitchCancelCountdownSeconds = 5;
    private const int MaxRevertAttempts = 3;

    // Batteries, range and loose cables cause short dropouts: a controller back this soon never left
    private static readonly TimeSpan DropoutWindow = TimeSpan.FromSeconds(10);
    // Windows can report a controller by its port first and by its real identity a moment later
    private static readonly TimeSpan IdentityWait = TimeSpan.FromSeconds(2);
    // A TV turned on together with the controller takes a while to show up
    private static readonly TimeSpan DisplayWait = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RevertRetryInterval = TimeSpan.FromSeconds(3);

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
    private bool _promptInFlight;

    // Session: _previousProfileId / _previousCapturedSnapshot are where it started and where it goes back to
    private bool _switchedByXInput;
    private string? _lastAppliedXInputProfileId;
    private string? _activeSessionAssignmentId;
    private string? _previousProfileId;
    private DisplayProfile? _previousCapturedSnapshot;

    // Connections that can't be handled yet, and controllers seen without their real identity
    private PendingConnection? _pending;
    private readonly HashSet<int> _unidentifiedSlots = [];
    private DateTimeOffset _lastIdentifiedUtc = DateTimeOffset.MinValue;
    private readonly Dictionary<string, DateTimeOffset> _recentlyGone = new(StringComparer.OrdinalIgnoreCase);

    // Going back after the last controller disconnects
    private DateTimeOffset? _controllersGoneSinceUtc;
    private bool _revertAtOnce;
    private bool _revertBlockNotified;
    private bool _revertWaitLogged;
    private int _revertAttempts;
    private DateTimeOffset _lastRevertBlockUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _nextRevertAttemptUtc = DateTimeOffset.MinValue;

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

    /// <summary>True mientras el modo consola tiene puesto su perfil y todavía tiene que volver al anterior.</summary>
    public Func<bool> ConsoleModeOwnsProfile { get; set; } = () => false;

    private sealed class PendingConnection
    {
        public ControllerDeviceInfo? Device { get; set; }
        public int Slot { get; set; }
        public DateTimeOffset SinceUtc { get; init; }
        public string? ActiveProfileId { get; set; }
        public bool WaitedForConsoleMode { get; set; }
        public bool HadExistingControllers { get; init; }
        public bool DisplayWaitLogged { get; set; }
    }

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
        ReadConnectedControllers();
        _unidentifiedSlots.Clear();
        if (_connectedControllers.Count == 0) _unidentifiedSlots.UnionWith(_connectedSlots);
        TrackUnidentifiedSlots();
        _initialized = true;
        int count = Math.Max(_connectedSlots.Count, _connectedControllers.Count);
        if (count > 0)
        {
            _logger.Log(ActivityLevel.Info, "XInput",
                Lang.T($"Se detectaron {count} control(es) conectados al inicio.", $"{count} controller(s) connected at startup."));
        }
    }

    private void ReadConnectedControllers()
    {
        _connectedSlots = _xInputService.GetConnectedSlots().ToHashSet();
        _connectedControllers = _xInputService.GetConnectedControllers()
            .ToDictionary(c => c.DeviceId, c => c, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resuelve la asignación individual para un control: primero por ID exacto y después por modelo (VID/PID),
    /// porque Windows cambia el ID con el puerto USB o el receptor. Por modelo solo cuentan las asignaciones cuyo
    /// control no está conectado, y solo si no hay duda de qué hacer (una, o varias que hacen lo mismo).
    /// </summary>
    public static ControllerProfileAssignment? FindAssignmentForController(
        IReadOnlyList<ControllerProfileAssignment> assignments,
        ControllerDeviceInfo device,
        IEnumerable<ControllerDeviceInfo>? connectedControllers = null)
    {
        var exact = assignments.FirstOrDefault(a =>
            a.IsEnabled &&
            !string.IsNullOrWhiteSpace(a.ControllerId) &&
            string.Equals(a.ControllerId, device.DeviceId, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;

        if (device.VendorId == 0 || device.ProductId == 0) return null;

        var connectedIds = (connectedControllers ?? []).Select(c => c.DeviceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sameModel = assignments.Where(a =>
            a.IsEnabled &&
            a.VendorId == device.VendorId &&
            a.ProductId == device.ProductId &&
            !connectedIds.Contains(a.ControllerId)).ToList();

        return sameModel.Select(a => (a.TargetProfileId, a.AutoSwitchWithoutPrompt, a.RevertMode, a.RevertProfileId)).Distinct().Count() == 1
            ? sameModel[0]
            : null;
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
            TrackConnectionChanges(config.XInputTrigger, now);

            bool noControllersNow = _connectedSlots.Count == 0 && _connectedControllers.Count == 0;
            if (!noControllersNow)
            {
                _controllersGoneSinceUtc = null;
                _revertBlockNotified = _revertWaitLogged = false;
                _revertAttempts = 0;
                _lastRevertBlockUtc = _nextRevertAttemptUtc = DateTimeOffset.MinValue;
            }
            else if (_controllersGoneSinceUtc is null)
            {
                _controllersGoneSinceUtc = now;
                _revertAtOnce = IsPoweringOffWithHome(now);
            }

            if (!config.Settings.AutomationEnabled || !config.XInputTrigger.IsEnabled)
            {
                _pending = null;
                if (noControllersNow) EndSession(); // Resuming automation later must not move the displays by surprise
                return false;
            }

            if (_pending is { } pending)
            {
                return await HandlePendingConnectionAsync(pending, config, now, promptUserAsync, ct);
            }

            return noControllersNow && _switchedByXInput && await RevertAfterDisconnectAsync(config, now, ct);
        }
        finally
        {
            _pollLock.Release();
        }
    }

    /// <summary>Compara los controles de ahora con los de la lectura anterior y deja en _pending la conexión por atender.</summary>
    private void TrackConnectionChanges(XInputTriggerSettings trigger, DateTimeOffset now)
    {
        var previousSlots = _connectedSlots;
        var previousControllers = _connectedControllers;
        ReadConnectedControllers();

        var newSlots = _connectedSlots.Where(s => !previousSlots.Contains(s)).OrderBy(s => s).ToList();
        var goneSlots = previousSlots.Where(s => !_connectedSlots.Contains(s)).OrderBy(s => s).ToList();

        // Crucial disconnect-teardown guard:
        // When powering off an Xbox controller (holding Home), WinRT RawGameController drops ~100-300ms BEFORE
        // legacy xinput1_4.dll, causing GetConnectedControllers() to momentarily synthesize a fallback
        // "XINPUT_SLOT_0" (IsUniqueHardwareId=false) for a slot that was ALREADY connected!
        // Never treat a fallback controller whose slot was already connected as a newly connected device.
        var newControllers = _connectedControllers.Values
            .Where(c => !previousControllers.ContainsKey(c.DeviceId))
            .Where(c => c.IsUniqueHardwareId || !previousSlots.Contains(c.Slot))
            .ToList();
        var goneControllers = previousControllers.Values
            .Where(c => !_connectedControllers.ContainsKey(c.DeviceId))
            .ToList();

        if (newSlots.Count == 0 && goneSlots.Count == 0 && newControllers.Count == 0 && goneControllers.Count == 0)
        {
            return;
        }

        TrackHomeHold(goneControllers, goneSlots, previousControllers, previousSlots, now);
        bool poweringOff = IsPoweringOffWithHome(now);
        if (!poweringOff)
        {
            _guidePowerOffDeviceIds.Clear();
            _guidePowerOffSlots.Clear();
        }

        TrackDisconnections(goneControllers, goneSlots, poweringOff, now);
        TrackConnections(trigger, newControllers, newSlots, previousSlots.Count > 0 || previousControllers.Count > 0, poweringOff, now);
        TrackUnidentifiedSlots();
    }

    private bool IsPoweringOffWithHome(DateTimeOffset now) =>
        (now - _lastGuidePowerOffHoldUtc).TotalMilliseconds < HomePowerOffGraceMs ||
        (_wasGuideDown && _guideDownSinceUtc != DateTimeOffset.MinValue &&
         (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs);

    /// <summary>
    /// Reset stale Guide/combo state whenever all controllers disconnect OR Guide is no longer held live.
    /// Without this, powering off an Xbox controller while holding Home leaves _wasGuideDown = true
    /// once PollShortcutAsync stops running (ConnectedControllerCount == 0), permanently blocking
    /// prompts on every subsequent power-on!
    /// </summary>
    private void TrackHomeHold(
        IReadOnlyList<ControllerDeviceInfo> goneControllers,
        IReadOnlyList<int> goneSlots,
        IReadOnlyDictionary<string, ControllerDeviceInfo> previousControllers,
        IReadOnlySet<int> previousSlots,
        DateTimeOffset now)
    {
        bool noControllersNow = _connectedSlots.Count == 0 && _connectedControllers.Count == 0;
        if (_wasGuideDown)
        {
            bool heldLive = _connectedSlots.Count > 0 && _xInputService.GetAnyPressedButtons().HasFlag(XInputButtons.Guide);
            if (heldLive) return;

            if (_guideDownSinceUtc != DateTimeOffset.MinValue &&
                (now - _guideDownSinceUtc).TotalMilliseconds >= HomePowerOffHoldMs)
            {
                _lastGuidePowerOffHoldUtc = now;
                RecordPowerOffHoldTargets(goneControllers, goneSlots, previousControllers, previousSlots);
            }
            _wasGuideDown = false;
            _guideDownSinceUtc = DateTimeOffset.MinValue;
        }

        if (noControllersNow) _wasComboDown = false;
    }

    private void TrackDisconnections(
        IReadOnlyList<ControllerDeviceInfo> goneControllers,
        IReadOnlyList<int> goneSlots,
        bool poweringOff,
        DateTimeOffset now)
    {
        foreach (var controller in goneControllers)
        {
            if (!HasIdentity(controller) && _connectedSlots.Contains(controller.Slot)) continue; // Now listed by its real identity

            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"{controller.DisplayName} desconectado.", $"{controller.DisplayName} disconnected."));
            if (string.Equals(_pending?.Device?.DeviceId, controller.DeviceId, StringComparison.OrdinalIgnoreCase))
            {
                _pending = null; // Never answered: it counts as new when it comes back
            }
            else if (!poweringOff || !IsSuppressedByPowerOffGrace(controller))
            {
                _recentlyGone[controller.DeviceId] = now;
            }
        }

        if (goneControllers.Count > 0) return;

        foreach (int slot in goneSlots)
        {
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"Control desconectado (puerto {slot + 1}).", $"Controller disconnected (port {slot + 1})."));
            if (_pending is { Device: null } && _pending.Slot == slot)
            {
                _pending = null;
            }
            else if (!poweringOff || !IsSlotSuppressedByPowerOffGrace(slot))
            {
                _recentlyGone[SlotKey(slot)] = now;
            }
        }
    }

    private void TrackConnections(
        XInputTriggerSettings trigger,
        IReadOnlyList<ControllerDeviceInfo> newControllers,
        IReadOnlyList<int> newSlots,
        bool hadExistingControllers,
        bool poweringOff,
        DateTimeOffset now)
    {
        var candidates = new List<ControllerDeviceInfo>();
        foreach (var controller in newControllers)
        {
            if (HasIdentity(controller))
            {
                _lastIdentifiedUtc = now;
                if (TakeUnidentifiedSlot(controller.Slot, anySlot: newSlots.Count == 0) is { } knownSlot)
                {
                    // Same controller as before, now with a name: never a second connection
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"Control identificado: {controller.DisplayName}.", $"Controller identified: {controller.DisplayName}."));
                    bool wasDropout = TakeDropout(controller.DeviceId, now);
                    if (_pending is { } waiting && !HasIdentity(waiting.Device) && waiting.Slot == knownSlot)
                    {
                        if (wasDropout)
                        {
                            _pending = null;
                        }
                        else
                        {
                            waiting.Device = controller;
                            waiting.Slot = controller.Slot;
                        }
                    }
                    continue;
                }
            }

            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"{controller.DisplayName} conectado.", $"{controller.DisplayName} connected."));

            // Scope the 4.5s Xbox Home power-off grace ONLY to the controller/slot being powered off so a
            // genuinely different controller connecting 2 seconds later is NOT ignored.
            if (poweringOff && IsSuppressedByPowerOffGrace(controller)) continue;
            if (TakeDropout(controller.DeviceId, now)) continue;
            candidates.Add(controller);
        }

        if (candidates.Count > 0)
        {
            var device = candidates.FirstOrDefault(c => FindAssignmentForController(trigger.ControllerAssignments, c, _connectedControllers.Values) is not null)
                ?? candidates[0];
            StartPending(device, device.Slot);
            return;
        }

        // A port without a listed controller is a new one only if there are more ports than controllers
        // (the port of a controller that was just identified can show up a moment later)
        if (newControllers.Count > 0 ||
            newSlots.Count == 0 ||
            _connectedSlots.Count <= _connectedControllers.Count ||
            now - _lastIdentifiedUtc < IdentityWait)
        {
            return;
        }

        foreach (int slot in newSlots)
        {
            string label = SlotLabel(slot, _xInputService.GetControllerStyle(slot));
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"), Lang.T($"{label} conectado.", $"{label} connected."));
            _unidentifiedSlots.Add(slot);
            if (poweringOff && IsSlotSuppressedByPowerOffGrace(slot)) continue;
            if (TakeDropout(SlotKey(slot), now)) continue;
            StartPending(null, slot);
            return;
        }

        void StartPending(ControllerDeviceInfo? device, int slot) => _pending = new PendingConnection
        {
            Device = device,
            Slot = slot,
            SinceUtc = now,
            ActiveProfileId = _profileApplier.ActiveProfileId,
            HadExistingControllers = hadExistingControllers
        };
    }

    private static bool HasIdentity(ControllerDeviceInfo? controller) =>
        controller is not null && (controller.IsUniqueHardwareId || controller.VendorId != 0);

    private static string SlotKey(int slot) => $"XINPUT_SLOT_{slot}";

    private static string SlotLabel(int slot, ControllerGlyphStyle style) => style == ControllerGlyphStyle.PlayStation
        ? Lang.T("Control PlayStation", "PlayStation controller")
        : Lang.T($"Control XInput #{slot + 1}", $"XInput controller #{slot + 1}");

    private bool TakeDropout(string key, DateTimeOffset now) =>
        _recentlyGone.Remove(key, out var goneAt) && now - goneAt <= DropoutWindow;

    private int? TakeUnidentifiedSlot(int slot, bool anySlot)
    {
        if (_unidentifiedSlots.Remove(slot)) return slot;
        if (!anySlot || _unidentifiedSlots.Count == 0) return null;
        int first = _unidentifiedSlots.First();
        _unidentifiedSlots.Remove(first);
        return first;
    }

    private void TrackUnidentifiedSlots()
    {
        _unidentifiedSlots.IntersectWith(_connectedSlots);
        _unidentifiedSlots.UnionWith(_connectedControllers.Values.Where(c => !HasIdentity(c)).Select(c => c.Slot));
    }

    private bool IsConsoleViewActive(AppConfig config) =>
        _gamingModeService is not null &&
        _gamingModeService.DetectActiveConsoleView(
            config.GamingMode.DetectSteamBigPicture,
            config.GamingMode.DetectXboxGameMode) != ActiveConsoleView.None;

    /// <summary>Atiende un control recién conectado: perfil propio primero, después el general.</summary>
    private async Task<bool> HandlePendingConnectionAsync(
        PendingConnection pending,
        AppConfig config,
        DateTimeOffset now,
        Func<XInputPromptRequest, CancellationToken, Task<DisplayProfile?>> promptUserAsync,
        CancellationToken ct)
    {
        var trigger = config.XInputTrigger;
        var device = pending.Device;
        var waited = now - pending.SinceUtc;
        bool stillConnected = (device is not null && _connectedControllers.ContainsKey(device.DeviceId)) ||
            (!HasIdentity(device) && _connectedSlots.Contains(pending.Slot));

        // Console mode is closing: let it go back first, so the session starts from the right place
        if (stillConnected && waited <= DisplayWait && ConsoleModeOwnsProfile() && !IsConsoleViewActive(config))
        {
            pending.WaitedForConsoleMode = true;
            return false;
        }
        if (pending.WaitedForConsoleMode)
        {
            pending.WaitedForConsoleMode = false;
            pending.ActiveProfileId = _profileApplier.ActiveProfileId;
        }

        // A profile picked in the meantime wins
        if (!stillConnected ||
            !string.Equals(_profileApplier.ActiveProfileId, pending.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _pending = null;
            return false;
        }

        if (_profileApplier.IsApplying) return false;

        if (!HasIdentity(device))
        {
            bool afterDropout = _recentlyGone.Values.Any(goneAt => now - goneAt <= DropoutWindow);
            if (waited < IdentityWait && (afterDropout || trigger.ControllerAssignments.Any(a => a.IsEnabled))) return false;
            if (afterDropout)
            {
                _pending = null;
                return false;
            }
        }

        var glyphStyle = device?.GlyphStyle ?? _xInputService.GetControllerStyle(pending.Slot);
        var assignment = device is null
            ? null
            : FindAssignmentForController(trigger.ControllerAssignments, device, _connectedControllers.Values);
        string label = !string.IsNullOrWhiteSpace(assignment?.ControllerName)
            ? assignment.ControllerName
            : device?.DisplayName ?? SlotLabel(pending.Slot, glyphStyle);

        // Never interrupt a game, and let console mode keep its own profile
        if (trigger.IgnoreShortcutInGames && _gameDetectionService?.IsGameInForeground() == true)
        {
            _pending = null;
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T($"'{label}' conectado durante un juego: las pantallas no cambian.", $"'{label}' connected during a game: displays stay as they are."));
            return false;
        }

        if (config.GamingMode.AutoSwitchProfile && IsConsoleViewActive(config))
        {
            _pending = null;
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T($"'{label}' conectado en modo consola: se mantiene el perfil del modo consola.", $"'{label}' connected in console mode: the console mode profile stays."));
            return false;
        }

        string? targetProfileId = !string.IsNullOrWhiteSpace(assignment?.TargetProfileId)
            ? assignment.TargetProfileId
            : trigger.TargetProfileId;
        var targetProfile = config.Profiles.FirstOrDefault(p => p.Id == targetProfileId);
        if (targetProfile is null)
        {
            _pending = null;
            _logger.Log(ActivityLevel.Warning, "XInput", Lang.T("El disparador de control no tiene un perfil destino válido.", "The controller trigger has no valid target profile."));
            return false;
        }

        if (string.Equals(_profileApplier.ActiveProfileId, targetProfile.Id, StringComparison.OrdinalIgnoreCase))
        {
            _pending = null;
            return false;
        }

        // Multi-controller conflict guard: if a first controller already applied profile X and is still connected,
        // do NOT override it with profile Y when a second controller connects — keep X and emit a notice!
        if (pending.HadExistingControllers &&
            _switchedByXInput &&
            !string.IsNullOrWhiteSpace(_lastAppliedXInputProfileId) &&
            string.Equals(_profileApplier.ActiveProfileId, _lastAppliedXInputProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _pending = null;
            string activeProfileName = config.Profiles
                .FirstOrDefault(p => string.Equals(p.Id, _lastAppliedXInputProfileId, StringComparison.OrdinalIgnoreCase))
                ?.Name ?? _lastAppliedXInputProfileId;

            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T($"'{label}' conectado (perfil '{targetProfile.Name}'), pero se mantiene '{activeProfileName}' activo del primer control.", $"'{label}' connected (profile '{targetProfile.Name}'), but the first controller's '{activeProfileName}' stays active."));

            SecondaryControllerProfileIgnored?.Invoke(
                this,
                new SecondaryControllerConflictEventArgs(label, targetProfile.Name, activeProfileName));
            return false;
        }

        bool autoSwitch = assignment?.AutoSwitchWithoutPrompt ?? !trigger.AskConfirmation;

        // Turning the TV on after the controller is normal: wait for it instead of losing the switch
        var liveMonitors = _displayService.GetMonitors(includeModes: false);
        if (!ProfileValidator.AreAllEnabledMonitorsAvailable(targetProfile, liveMonitors))
        {
            var alternative = autoSwitch
                ? null
                : ProfileValidator.PickNextAvailableProfile(config.Profiles, _profileApplier.ActiveProfileId, liveMonitors);
            if (alternative is null ||
                string.Equals(alternative.Id, _profileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
            {
                if (waited > DisplayWait)
                {
                    _pending = null;
                }
                else if (!pending.DisplayWaitLogged)
                {
                    pending.DisplayWaitLogged = true;
                    _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                        Lang.T($"'{label}' conectado, pero el perfil '{targetProfile.Name}' tiene una pantalla apagada o desconectada. Si se enciende en los próximos {DisplayWait.TotalMinutes:0} minutos, se hará el cambio.", $"'{label}' connected, but profile '{targetProfile.Name}' has a display that is off or disconnected. If it turns on in the next {DisplayWait.TotalMinutes:0} minutes, the switch will go ahead."));
                }
                return false;
            }
        }

        // Wheels, flight sticks and some modes of generic controllers expose no buttons: the prompt is for keyboard and mouse then
        bool buttonsReadable = _connectedSlots.Count > 0;
        if (!buttonsReadable && waited < IdentityWait) return false;

        _pending = null;
        if (assignment is not null)
        {
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                autoSwitch
                    ? Lang.T($"Perfil individual automático ({AutoSwitchCancelCountdownSeconds}s para cancelar): '{label}' → '{targetProfile.Name}'.", $"Automatic controller profile ({AutoSwitchCancelCountdownSeconds}s to cancel): '{label}' → '{targetProfile.Name}'.")
                    : Lang.T($"Perfil individual detectado: '{label}' → '{targetProfile.Name}'.", $"Controller profile detected: '{label}' → '{targetProfile.Name}'."));
        }

        return await ExecutePromptAndApplyAsync(
            config,
            pending.Slot,
            targetProfile,
            Lang.T($"{label} conectado", $"{label} connected"),
            promptUserAsync,
            ct,
            fromConnection: true,
            startsSession: true,
            assignment,
            glyphStyle,
            autoSwitch,
            device?.DeviceId,
            buttonsReadable);
    }

    /// <summary>
    /// Vuelve al perfil de origen cuando ya no queda ningún control: al momento si se apagó con Home, y si no
    /// después de unos segundos, por si fue un corte. Durante un juego o en vista consola espera a que terminen.
    /// </summary>
    private async Task<bool> RevertAfterDisconnectAsync(AppConfig config, DateTimeOffset now, CancellationToken ct)
    {
        var trigger = config.XInputTrigger;
        var assignment = string.IsNullOrWhiteSpace(_activeSessionAssignmentId)
            ? null
            : trigger.ControllerAssignments.FirstOrDefault(a => string.Equals(a.Id, _activeSessionAssignmentId, StringComparison.OrdinalIgnoreCase));
        bool shouldRevert = assignment is not null
            ? assignment.RevertMode != RuleRevertMode.DoNothing
            : trigger.RevertOnAllDisconnected;

        // Safety guard: if the controller dies during a fullscreen game or active console view, NEVER yank the
        // user's displays away mid-game. The way back stays pending until the game and the console view are closed.
        if (shouldRevert && trigger.ProtectRevertInGames)
        {
            bool inGame = _gameDetectionService?.IsGameOpen() == true;
            if (inGame || IsConsoleViewActive(config))
            {
                _lastRevertBlockUtc = now;
                if (!_revertBlockNotified)
                {
                    _revertBlockNotified = true;
                    string reason = inGame
                        ? Lang.T("Control desconectado durante un juego (posible descarga): perfil de pantalla mantenido por seguridad.", "Controller disconnected during a game (battery may be empty): display profile kept for safety.")
                        : Lang.T("Control desconectado en vista consola: perfil de pantalla mantenido por seguridad.", "Controller disconnected in console view: display profile kept for safety.");
                    _logger.Log(ActivityLevel.Warning, Lang.T("Control", "Controller"), reason);
                    RevertBlockedDuringGame?.Invoke(this, reason);
                }
                return false;
            }

            if (now - _lastRevertBlockUtc < DropoutWindow) return false;
        }

        if (!_revertAtOnce && now - _controllersGoneSinceUtc < DropoutWindow) return false;
        if (_profileApplier.IsApplying || now < _nextRevertAttemptUtc) return false;

        if (!shouldRevert)
        {
            EndSession();
            return false;
        }

        // Ownership check: if the user manually switched to another profile after the controller connected,
        // respect their manual choice and do NOT revert it when the controller disconnects.
        if (!OwnsActiveProfile())
        {
            EndSession();
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T("Controles desconectados; se mantiene el perfil actual elegido manualmente.", "Controllers disconnected; keeping the profile you chose manually."));
            return false;
        }

        var revertProfile = ResolveDisconnectRevertProfile(config, assignment, _lastAppliedXInputProfileId ?? trigger.TargetProfileId);
        if (revertProfile is null ||
            string.Equals(revertProfile.Id, _profileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
        {
            EndSession();
            return false;
        }

        if (_revertAttempts >= MaxRevertAttempts) return false;
        _nextRevertAttemptUtc = now + RevertRetryInterval;

        if (!ProfileValidator.HasAvailableEnabledMonitor(revertProfile, _displayService.GetMonitors(includeModes: false)))
        {
            // Preserve ownership and recovery snapshot until one of its displays is back
            if (!_revertWaitLogged)
            {
                _revertWaitLogged = true;
                _logger.Log(ActivityLevel.Warning, "XInput",
                    Lang.T($"Controles desconectados: '{revertProfile.Name}' se restaurará cuando su pantalla esté disponible.", $"Controllers disconnected: '{revertProfile.Name}' will be restored when its display is available."));
            }
            return false;
        }

        _logger.Log(ActivityLevel.Info, "XInput",
            Lang.T($"Controles desconectados → restaurando '{revertProfile.Name}'.", $"Controllers disconnected → restoring '{revertProfile.Name}'."));
        var result = await _profileApplier.RestoreAsync(revertProfile, isCapturedState: ReferenceEquals(revertProfile, _previousCapturedSnapshot), ct);
        if (!result.Success)
        {
            _revertAttempts++;
            _logger.Log(ActivityLevel.Warning, "XInput",
                Lang.T($"No se pudo restaurar '{revertProfile.Name}' al desconectar los controles: {result.Message}", $"Could not restore '{revertProfile.Name}' when the controllers disconnected: {result.Message}"));
            return false;
        }

        EndSession();
        return true;
    }

    private bool OwnsActiveProfile() =>
        _switchedByXInput &&
        (string.IsNullOrWhiteSpace(_profileApplier.ActiveProfileId) ||
         string.IsNullOrWhiteSpace(_lastAppliedXInputProfileId) ||
         string.Equals(_profileApplier.ActiveProfileId, _lastAppliedXInputProfileId, StringComparison.OrdinalIgnoreCase));

    private void EndSession()
    {
        _switchedByXInput = false;
        _lastAppliedXInputProfileId = null;
        _activeSessionAssignmentId = null;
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

            DisplayProfile? nextProfile = PickToggleDestinationProfile(config, out bool leavingTarget);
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
                shortcutLabel,
                promptUserAsync,
                ct,
                fromConnection: false,
                startsSession: !leavingTarget, // Leaving the TV is the way back, not a new session to undo later
                assignment: _connectedControllers.Count == 1
                    ? FindAssignmentForController(trigger.ControllerAssignments, _connectedControllers.Values.First())
                    : null);
        }
        finally
        {
            _pollLock.Release();
        }
    }

    private DisplayProfile? PickToggleDestinationProfile(AppConfig config, out bool leavingTarget)
    {
        leavingTarget = false;
        var liveMonitors = _displayService.GetMonitors(includeModes: false);
        var trigger = config.XInputTrigger;
        var tvProfile = config.Profiles.FirstOrDefault(p => p.Id == trigger.TargetProfileId)
            ?? config.Profiles.FirstOrDefault();

        if (tvProfile is null) return null;

        leavingTarget =
            string.Equals(_profileApplier.ActiveProfileId, tvProfile.Id, StringComparison.OrdinalIgnoreCase) ||
            IsProfileCurrentlyMatchingLiveMonitors(tvProfile);

        if (leavingTarget)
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

        // Where this session started or, without one, the profile that was active before this one
        string? previousId = _switchedByXInput ? _previousProfileId : _profileApplier.PreviousProfileId ?? _previousProfileId;
        if (!string.IsNullOrWhiteSpace(previousId) &&
            !string.Equals(previousId, excludeProfileId, StringComparison.OrdinalIgnoreCase))
        {
            var prev = config.Profiles.FirstOrDefault(p => p.Id == previousId);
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

            // Known only by its port: the real identity can replace that ID while the prompt is open
            if (triggerDeviceId.StartsWith("XINPUT_SLOT_", StringComparison.OrdinalIgnoreCase) && triggerSlot >= 0)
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
        string customHeader,
        Func<XInputPromptRequest, CancellationToken, Task<DisplayProfile?>> promptUserAsync,
        CancellationToken ct,
        bool fromConnection,
        bool startsSession,
        ControllerProfileAssignment? assignment = null,
        ControllerGlyphStyle? glyphStyle = null,
        bool autoConfirmOnTimeout = false,
        string? triggerControllerDeviceId = null,
        bool buttonsReadable = true)
    {
        var trigger = config.XInputTrigger;
        string? activeProfileId = _profileApplier.ActiveProfileId;
        DisplayProfile? chosenProfile;

        _promptInFlight = true;
        try
        {
            var liveMonitors = _displayService.GetMonitors(includeModes: false);
            var unavailableIds = ProfileValidator.GetUnavailableProfileIds(config.Profiles, liveMonitors);
            var targetForPrompt = unavailableIds.Contains(initialProfile.Id)
                ? (ProfileValidator.PickNextAvailableProfile(config.Profiles, activeProfileId, liveMonitors) ?? initialProfile)
                : initialProfile;

            var request = new XInputPromptRequest(
                ControllerSlot: slot,
                TargetProfile: targetForPrompt,
                TimeoutSeconds: autoConfirmOnTimeout ? AutoSwitchCancelCountdownSeconds : Math.Clamp(trigger.PromptTimeoutSeconds, 5, 60),
                AllowGamepadConfirm: buttonsReadable && (trigger.AllowGamepadConfirm || autoConfirmOnTimeout),
                CustomHeader: customHeader,
                AvailableProfiles: config.Profiles.ToList(),
                GlyphStyle: glyphStyle ?? _xInputService.GetControllerStyle(slot),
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

        // Guard: if the specific controller that triggered the prompt disconnected before anyone answered (even if
        // another controller remains connected), abort cleanly. Its connection counts as new when it comes back.
        if (fromConnection &&
            (autoConfirmOnTimeout || chosenProfile is null) &&
            !IsTriggerControllerConnected(_xInputService, triggerControllerDeviceId, slot))
        {
            ReadConnectedControllers();
            TrackUnidentifiedSlots();
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T("Cambio de perfil cancelado: el control se desconectó antes de confirmar.", "Profile switch cancelled: the controller disconnected before confirming."));
            return false;
        }

        if (chosenProfile is null)
        {
            _logger.Log(ActivityLevel.Info, "XInput",
                Lang.T("Sin cambio de perfil: el aviso se cerró sin confirmar.", "No profile change: the prompt closed without confirmation."));
            return false;
        }

        if (autoConfirmOnTimeout &&
            !string.Equals(_profileApplier.ActiveProfileId, activeProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _logger.Log(ActivityLevel.Info, Lang.T("Control", "Controller"),
                Lang.T("Cambio automático cancelado: el perfil cambió durante la cuenta regresiva.", "Automatic switch cancelled: the profile changed during the countdown."));
            return false;
        }

        // The session keeps the place where it started, however many times the profile changes from the controller
        activeProfileId = _profileApplier.ActiveProfileId;
        bool continuesSession = OwnsActiveProfile();
        DisplayProfile? snapshot = null;
        if (!continuesSession)
        {
            var currentAudio = _audioService.GetDefaultPlaybackDevice();
            snapshot = _displayService.CaptureCurrentProfile(
                Lang.T("Estado previo (XInput)", "Previous state (XInput)"),
                currentAudio?.Id,
                currentAudio?.Name,
                includeModeAndHdrOverrides: false);
        }

        var res = await _profileApplier.ApplyProfileAsync(chosenProfile, wasAutomatic: true, ct);
        if (!res.Success) return false;

        if (!continuesSession)
        {
            EndSession();
            if (!startsSession || string.Equals(chosenProfile.Id, activeProfileId, StringComparison.OrdinalIgnoreCase)) return true;

            _previousProfileId = activeProfileId;
            _previousCapturedSnapshot = snapshot;
            _switchedByXInput = true;
            _activeSessionAssignmentId = assignment?.Id;
        }
        else if (fromConnection)
        {
            _activeSessionAssignmentId = assignment?.Id;
        }
        _lastAppliedXInputProfileId = chosenProfile.Id;

        // Back where it started, or already where it would end: nothing left to restore
        string? revertProfileId = assignment is null
            ? trigger.RevertProfileId
            : assignment.RevertMode == RuleRevertMode.ApplySpecificProfile ? assignment.RevertProfileId : null;
        bool isReturn = string.Equals(chosenProfile.Id, revertProfileId, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(chosenProfile.Id, assignment?.TargetProfileId ?? trigger.TargetProfileId, StringComparison.OrdinalIgnoreCase);
        if (isReturn || string.Equals(chosenProfile.Id, _previousProfileId, StringComparison.OrdinalIgnoreCase))
        {
            EndSession();
        }

        return true;
    }
}
