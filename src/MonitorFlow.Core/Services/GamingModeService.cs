using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public enum ActiveConsoleView
{
    None,
    SteamBigPicture,
    XboxGameMode
}

public interface IGamingModeService
{
    ActiveConsoleView DetectActiveConsoleView(bool detectSteamBigPicture, bool detectXboxGameMode);
}

/// <summary>
/// Detecta de forma nativa cuándo está activo Steam Big Picture Mode (registro de Valve + ventana Big Picture)
/// o Xbox App en vista consola/pantalla completa / Xbox Game Mode.
/// </summary>
public sealed class GamingModeService : IGamingModeService
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int DWMWA_CLOAKED = 14;

    private static readonly HashSet<string> XboxConsoleProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "XboxPcApp",
        "XboxPcAppFT",
        "XboxApp"
    };

    private bool _xboxViewActive;
    private IntPtr _xboxWindow;

    public GamingModeService(IGameDetectionService? _ = null)
    {
    }

    public ActiveConsoleView DetectActiveConsoleView(bool detectSteamBigPicture, bool detectXboxGameMode)
    {
        if (detectSteamBigPicture && IsSteamBigPictureActive())
        {
            return ActiveConsoleView.SteamBigPicture;
        }

        if (detectXboxGameMode && IsXboxGameModeViewActive())
        {
            return ActiveConsoleView.XboxGameMode;
        }

        return ActiveConsoleView.None;
    }

    public static bool IsSteamBigPictureWindow(string? title, string? processName)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;

        if (title.Equals("Steam Big Picture Mode", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool isSteamProcess =
            string.Equals(processName, "steamwebhelper", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "steam", StringComparison.OrdinalIgnoreCase);

        if (!isSteamProcess) return false;

        return title.Contains("Big Picture", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Big-Picture", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSteamBigPictureActive()
    {
        // 1. Official Steam registry indicator set while Big Picture Mode is active (legacy / when populated)
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", writable: false);
            if (key?.GetValue("BigPictureInForeground") is int val && val == 1)
            {
                return true;
            }
        }
        catch { }

        // 2. Visible top-level Steam Big Picture window in ANY Steam UI language
        // (e.g. "Steam Big Picture Mode", "Modo Big Picture de Steam", "Steam-Big-Picture-Modus")
        bool foundWindow = false;
        try
        {
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowShown(hwnd)) return true;

                var sb = new StringBuilder(128);
                if (GetWindowTextW(hwnd, sb, sb.Capacity) > 0)
                {
                    string title = sb.ToString();
                    if (title.Contains("Big Picture", StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("Big-Picture", StringComparison.OrdinalIgnoreCase))
                    {
                        GetWindowThreadProcessId(hwnd, out uint pid);
                        string? procName = pid != 0 ? TryGetProcessName((int)pid) : null;
                        if (IsSteamBigPictureWindow(title, procName))
                        {
                            foundWindow = true;
                            return false;
                        }
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }

        return foundWindow;
    }

    private bool IsXboxGameModeViewActive()
    {
        bool active = false;
        try
        {
            IntPtr fg = GetForegroundWindow();
            uint pid = 0;
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out pid);
            string? procName = pid != 0 ? TryGetProcessName((int)pid) : null;
            if (!string.IsNullOrWhiteSpace(procName))
            {
                var title = new StringBuilder(128);
                GetWindowTextW(fg, title, title.Capacity);
                active = IsXboxConsoleView(procName, title.ToString(), () => IsWindowCoveringMostOfMonitor(fg), _xboxViewActive);
                if (active && !string.Equals(procName, "GameBar", StringComparison.OrdinalIgnoreCase)) _xboxWindow = fg;
            }

            // A game or its launcher in front of the app doesn't close the console view, same as Big Picture
            if (!active && _xboxViewActive)
            {
                active = IsWindowShown(_xboxWindow) && IsWindowCoveringMostOfMonitor(_xboxWindow);
            }
        }
        catch { }

        _xboxViewActive = active;
        return active;
    }

    private static bool IsWindowShown(IntPtr hwnd) =>
        IsWindowVisible(hwnd) && !IsIconic(hwnd) &&
        !(DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0);

    /// <summary>
    /// Decide si la ventana en primer plano es la vista consola de Xbox. Requiere que la app ocupe casi toda la pantalla,
    /// para no activarse con la app de Xbox en una ventana normal.
    /// Game Bar (Win+G) es un panel que se abre encima de lo que haya: conserva el estado anterior, sin entrar ni salir.
    /// </summary>
    public static bool IsXboxConsoleView(string processName, string windowTitle, Func<bool> coversMonitor, bool wasActive)
    {
        if (string.Equals(processName, "GameBar", StringComparison.OrdinalIgnoreCase)) return wasActive;

        bool isXboxWindow = XboxConsoleProcesses.Contains(processName) ||
            (string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
             windowTitle.Equals("Xbox", StringComparison.OrdinalIgnoreCase));

        return isXboxWindow && coversMonitor();
    }

    private static bool IsWindowCoveringMostOfMonitor(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var wr)) return false;
        IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(hMon, ref mi)) return false;

        int winW = wr.Right - wr.Left;
        int winH = wr.Bottom - wr.Top;
        int monW = Math.Max(1, mi.rcMonitor.Right - mi.rcMonitor.Left);
        int monH = Math.Max(1, mi.rcMonitor.Bottom - mi.rcMonitor.Top);

        return winW >= monW * 0.90 && winH >= monH * 0.88;
    }

    private static string? TryGetProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}

public sealed class ConsoleViewChangedEventArgs : EventArgs
{
    public ActiveConsoleView PreviousView { get; }
    public ActiveConsoleView CurrentView { get; }

    public ConsoleViewChangedEventArgs(ActiveConsoleView previousView, ActiveConsoleView currentView)
    {
        PreviousView = previousView;
        CurrentView = currentView;
    }
}

/// <summary>
/// Coordina la detección automática de Steam Big Picture y Xbox Game Mode:
/// cambia de perfil si está configurado, revierte al salir y notifica a la app para usar HUD estilo consola.
/// </summary>
public sealed class GamingModeCoordinator
{
    private const int MaxRevertAttempts = 3;
    // Steam and Xbox hide or recreate their window for a moment, for example when the displays change
    private static readonly TimeSpan ExitDelay = TimeSpan.FromSeconds(3);
    // A TV turned on together with Big Picture takes a while to show up
    private static readonly TimeSpan DisplayWait = TimeSpan.FromMinutes(2);

    private readonly IGamingModeService _gamingModeService;
    private readonly IDisplayService _displayService;
    private readonly IAudioService _audioService;
    private readonly ProfileApplier _profileApplier;
    private readonly IActivityLogger _logger;
    private readonly IGameDetectionService? _gameDetectionService;
    private readonly SemaphoreSlim _pollLock = new(1, 1);

    private ActiveConsoleView _currentView = ActiveConsoleView.None;
    private ActiveConsoleView _lastProcessedAutomationView = ActiveConsoleView.None;
    private bool _switchedByGamingMode;
    private string? _previousProfileId;
    private DisplayProfile? _previousCapturedSnapshot;
    private string? _appliedTargetProfileId;
    private DateTimeOffset _lastViewSeenUtc = DateTimeOffset.MinValue;
    private DateTimeOffset? _waitingForDisplaySinceUtc;
    private string? _waitingFromProfileId;
    private bool _revertWaitLogged;
    private int _revertAttempts;

    public ActiveConsoleView CurrentView => _currentView;
    public bool IsConsoleViewActive => _currentView != ActiveConsoleView.None;
    public bool IsSwitchedByGamingMode => _switchedByGamingMode;
    public Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;

    public event EventHandler<ConsoleViewChangedEventArgs>? ConsoleViewChanged;

    public GamingModeCoordinator(
        IGamingModeService gamingModeService,
        IDisplayService displayService,
        IAudioService audioService,
        ProfileApplier profileApplier,
        IActivityLogger logger,
        IGameDetectionService? gameDetectionService = null)
    {
        _gamingModeService = gamingModeService;
        _displayService = displayService;
        _audioService = audioService;
        _profileApplier = profileApplier;
        _logger = logger;
        _gameDetectionService = gameDetectionService;
    }

    /// <summary>
    /// Registra el estado inicial de vista consola al arrancar la aplicación para evitar
    /// cambios de perfil espurios durante el inicio de sesión de Windows.
    /// </summary>
    public void Initialize(AppConfig config)
    {
        var gm = config.GamingMode;
        var initial = _gamingModeService.DetectActiveConsoleView(gm.DetectSteamBigPicture, gm.DetectXboxGameMode);
        _currentView = initial;
        _lastProcessedAutomationView = initial;
        _lastViewSeenUtc = UtcNowProvider();
    }

    /// <summary>La vista sigue activa mientras haya un juego abierto delante y durante unos segundos después de desaparecer.</summary>
    private ActiveConsoleView DetectView(GamingModeSettings gm, DateTimeOffset now)
    {
        var detected = _gamingModeService.DetectActiveConsoleView(gm.DetectSteamBigPicture, gm.DetectXboxGameMode);
        if (detected != ActiveConsoleView.None || _currentView == ActiveConsoleView.None)
        {
            _lastViewSeenUtc = now;
            return detected;
        }

        if (_gameDetectionService?.IsGameOpen() == true) _lastViewSeenUtc = now;
        return now - _lastViewSeenUtc < ExitDelay ? _currentView : ActiveConsoleView.None;
    }

    public async Task<bool> PollAsync(AppConfig config, CancellationToken ct = default)
    {
        if (!await _pollLock.WaitAsync(0, ct))
        {
            return false;
        }

        try
        {
            var gm = config.GamingMode;
            var now = UtcNowProvider();
            var detected = DetectView(gm, now);

            if (detected != _currentView)
            {
                var previous = _currentView;
                _currentView = detected;
                ConsoleViewChanged?.Invoke(this, new ConsoleViewChangedEventArgs(previous, detected));

                if (detected != ActiveConsoleView.None)
                {
                    string label = detected == ActiveConsoleView.SteamBigPicture ? "Steam Big Picture" : "Xbox Game Mode";
                    _logger.Log(ActivityLevel.Info, Lang.T("Modo Consola", "Console mode"), Lang.T($"{label} detectado.", $"{label} detected."));
                }
                else if (previous != ActiveConsoleView.None)
                {
                    string prevLabel = previous == ActiveConsoleView.SteamBigPicture ? "Steam Big Picture" : "Xbox Game Mode";
                    _logger.Log(ActivityLevel.Info, Lang.T("Modo Consola", "Console mode"), Lang.T($"{prevLabel} cerrado.", $"{prevLabel} closed."));
                }
            }

            // Leaving the console profile by any other means is a choice: closing the console view has nothing left to undo
            if (_switchedByGamingMode &&
                !string.IsNullOrWhiteSpace(_profileApplier.ActiveProfileId) &&
                !string.Equals(_profileApplier.ActiveProfileId, _appliedTargetProfileId, StringComparison.OrdinalIgnoreCase))
            {
                _switchedByGamingMode = false;
                _appliedTargetProfileId = null;
            }

            // No pending automation transition if detected view matches last processed automation state
            if (detected == _lastProcessedAutomationView)
            {
                _waitingForDisplaySinceUtc = null;
                _revertWaitLogged = false;
                _revertAttempts = 0;
                return false;
            }

            if (!config.Settings.AutomationEnabled || !gm.AutoSwitchProfile)
            {
                _lastProcessedAutomationView = detected;
                return false;
            }

            // Defer transition (keep _lastProcessedAutomationView unchanged) while applying or inside cooldown
            if (_profileApplier.IsApplying)
            {
                return false;
            }

            var elapsed = now - _profileApplier.LastAppliedUtc;
            if (elapsed < TimeSpan.FromMilliseconds(Math.Max(0, config.Settings.CooldownMs)))
            {
                return false;
            }

            var previousAutomated = _lastProcessedAutomationView;

            // Entered console view -> apply target profile
            if (detected != ActiveConsoleView.None && previousAutomated == ActiveConsoleView.None)
            {
                var target = config.Profiles.FirstOrDefault(p => p.Id == gm.TargetProfileId)
                    ?? ProfileSuggestions.FindConsoleProfile(config.Profiles);

                if (target is null)
                {
                    _lastProcessedAutomationView = detected;
                    return false;
                }

                if (string.Equals(_profileApplier.ActiveProfileId, target.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _lastProcessedAutomationView = detected;
                    return false;
                }

                if (IsWaitingForDisplay(target, now))
                {
                    return false;
                }

                if (_waitingForDisplaySinceUtc is not null &&
                    (!ProfileValidator.HasAvailableEnabledMonitor(target, _displayService.GetMonitors(includeModes: false)) ||
                     !string.Equals(_waitingFromProfileId, _profileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase) ||
                     _gameDetectionService?.IsGameInForeground() == true))
                {
                    // It took too long, another profile was chosen or a game is already running: leave the displays alone
                    _lastProcessedAutomationView = detected;
                    return false;
                }

                var currentAudio = _audioService.GetDefaultPlaybackDevice();
                _previousProfileId = _profileApplier.ActiveProfileId;
                _previousCapturedSnapshot = _displayService.CaptureCurrentProfile(
                    Lang.T("Estado previo (Modo Consola)", "Previous state (console mode)"),
                    currentAudio?.Id,
                    currentAudio?.Name,
                    includeModeAndHdrOverrides: false);

                var res = await _profileApplier.ApplyProfileAsync(target, wasAutomatic: true, ct);
                _lastProcessedAutomationView = detected;
                if (res.Success)
                {
                    _switchedByGamingMode = true;
                    _appliedTargetProfileId = target.Id;
                    return true;
                }

                return false;
            }

            // Switched between Steam Big Picture <-> Xbox Game Mode directly: already processed
            if (detected != ActiveConsoleView.None)
            {
                _lastProcessedAutomationView = detected;
                return false;
            }

            // Exited console view -> optional revert.
            // _lastProcessedAutomationView changes only when it is done, so a display that is still asleep gets another chance.
            var revertProfile = _switchedByGamingMode && gm.RevertOnExit
                ? ResolveRevertProfile(config)
                : null;

            if (revertProfile is null)
            {
                FinishExit();
                return false;
            }

            if (!ProfileValidator.HasAvailableEnabledMonitor(revertProfile, _displayService.GetMonitors(includeModes: false)))
            {
                if (!_revertWaitLogged)
                {
                    _revertWaitLogged = true;
                    _logger.Log(ActivityLevel.Warning, Lang.T("Modo Consola", "Console mode"),
                        Lang.T($"'{revertProfile.Name}' se restaurará cuando su pantalla esté disponible.", $"'{revertProfile.Name}' will be restored when its display is available."));
                }
                return false;
            }

            var revertResult = await _profileApplier.RestoreAsync(revertProfile, isCapturedState: ReferenceEquals(revertProfile, _previousCapturedSnapshot), ct);
            if (revertResult.Success || ++_revertAttempts >= MaxRevertAttempts)
            {
                FinishExit();
            }
            return revertResult.Success;
        }
        finally
        {
            _pollLock.Release();
        }
    }

    private bool IsWaitingForDisplay(DisplayProfile target, DateTimeOffset now)
    {
        if (ProfileValidator.HasAvailableEnabledMonitor(target, _displayService.GetMonitors(includeModes: false))) return false;

        if (_waitingForDisplaySinceUtc is null)
        {
            _waitingForDisplaySinceUtc = now;
            _waitingFromProfileId = _profileApplier.ActiveProfileId;
            _logger.Log(ActivityLevel.Info, Lang.T("Modo Consola", "Console mode"),
                Lang.T($"La pantalla de '{target.Name}' está apagada o desconectada. Si se enciende en los próximos {DisplayWait.TotalMinutes:0} minutos, se hará el cambio.", $"The display of '{target.Name}' is off or disconnected. If it turns on in the next {DisplayWait.TotalMinutes:0} minutes, the switch will go ahead."));
        }
        return now - _waitingForDisplaySinceUtc <= DisplayWait;
    }

    private DisplayProfile? ResolveRevertProfile(AppConfig config)
    {
        string? explicitId = config.GamingMode.RevertProfileId;
        return (string.IsNullOrWhiteSpace(explicitId) ? null : config.Profiles.FirstOrDefault(p => p.Id == explicitId))
            ?? (string.IsNullOrWhiteSpace(_previousProfileId) ? null : config.Profiles.FirstOrDefault(p => p.Id == _previousProfileId))
            ?? _previousCapturedSnapshot;
    }

    private void FinishExit()
    {
        _lastProcessedAutomationView = ActiveConsoleView.None;
        _switchedByGamingMode = false;
        _appliedTargetProfileId = null;
    }
}
