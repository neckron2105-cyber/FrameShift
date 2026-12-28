using System.Runtime.InteropServices;
using MonitorFlow.Core;
using MonitorFlow.Core.Models;

namespace MonitorFlow.App.Services;

/// <summary>
/// Ventana Win32 oculta que gestiona:
/// - Icono y menú contextual de la bandeja del sistema (Shell_NotifyIconW)
/// - Notificaciones de conexión/desconexión de monitores (WM_DEVICECHANGE + WM_DISPLAYCHANGE)
/// - Atajos de teclado globales (RegisterHotKey / WM_HOTKEY)
/// </summary>
public sealed class Win32HostWindow : IDisposable
{
    private const int WM_DESTROY = 0x0002;
    private const int WM_ENDSESSION = 0x0016;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DEVICECHANGE = 0x0219;
    private const int WM_TIMER = 0x0113;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_USER = 0x0400;
    private const int WM_TRAYICON = WM_USER + 101;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;

    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int DBT_DEVNODES_CHANGED = 0x0007;

    private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;
    private const uint DBT_DEVTYP_DEVICEINTERFACE = 0x00000005;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;
    private const uint NIIF_INFO = 0x00000001;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint MF_CHECKED = 0x00000008;
    private const uint MF_UNCHECKED = 0x00000000;
    private const uint MF_GRAYED = 0x00000001;

    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_NONOTIFY = 0x0080;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint LR_DEFAULTSIZE = 0x00000040;

    public const string ActivateExistingMessageName = "FrameShift_ActivateExistingWindow_v1";
    public const string ExitInstanceMessageName = "FrameShift_ExitInstance_v1";
    private const long ENDSESSION_CLOSEAPP = 0x1;

    private const int CMD_OPEN_WINDOW = 1001;
    private const int CMD_TOGGLE_AUTOMATION = 1002;
    private const int CMD_EXIT = 1003;
    private const int CMD_REVERT_PREVIOUS = 1004;
    private const int CMD_RETRY_AUDIO = 1005;
    private const int CMD_PROFILE_BASE = 2000;
    private const int HOTKEY_ID_QUICK_SWITCH = 99;
    private const uint MOD_NOREPEAT = 0x4000;

    private const nuint TRAY_RETRY_TIMER_ID = 1;
    private const uint TRAY_RETRY_INTERVAL_MS = 2000;
    private const int TRAY_RETRY_MAX_ATTEMPTS = 30;
    internal const uint TrayIconId = 1;

    // GUID_DEVINTERFACE_MONITOR
    private static readonly Guid GuidDevinterfaceMonitor = new("E6F07B5F-EE97-4a90-B076-33F57BF4EAA7");

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private readonly WndProcDelegate _wndProcDelegate;
    private readonly string _className = $"FrameShiftHostWnd_{Guid.NewGuid():N}";
    private IntPtr _hwnd;
    private IntPtr _deviceNotifyHandle;
    private IntPtr _trayIconHandle;
    private bool _ownsTrayIconHandle;
    private uint _activateExistingMessage;
    private uint _exitInstanceMessage;
    private uint _taskbarCreatedMessage;
    private bool _trayIconAdded;
    private int _trayRetriesLeft;
    private string _trayTip = Loc.T("Tray.TipActive");
    private (string Title, string Message)? _pendingBalloon;
    private bool _disposed;

    private readonly Dictionary<int, string> _hotkeyIdToProfileId = [];
    private bool _quickSwitchHotkeyRegistered;
    public bool IsQuickSwitchHotkeyRegistered => _quickSwitchHotkeyRegistered;
    private IReadOnlyList<DisplayProfile> _menuProfiles = [];
    private HashSet<string> _unavailableProfileIds = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeProfileId;
    private bool _automationEnabled = true;
    private string? _previousProfileName;
    private string? _pendingAudioName;

    public event EventHandler<bool>? HardwareDisplayChanged;
    public event EventHandler<string>? ProfileHotkeyPressed;
    public event EventHandler? QuickSwitchHotkeyPressed;
    public event EventHandler<string>? TrayProfileSelected;
    public event EventHandler? TrayRevertPreviousRequested;
    public event EventHandler? TrayRetryAudioRequested;
    public event EventHandler? TrayOpenRequested;
    public event EventHandler? TrayToggleAutomationRequested;
    public event EventHandler? TrayExitRequested;

    public Win32HostWindow()
    {
        _wndProcDelegate = WndProc;
        _activateExistingMessage = RegisterWindowMessageW(ActivateExistingMessageName);
        _exitInstanceMessage = RegisterWindowMessageW(ExitInstanceMessageName);
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");
        CreateHiddenWindow();
        RegisterMonitorDeviceNotifications();
        InitializeTrayIcon();
    }

    public void UpdateTrayState(
        IReadOnlyList<DisplayProfile> profiles,
        string? activeProfileId,
        bool automationEnabled,
        string? previousProfileName = null,
        string? pendingAudioName = null,
        IReadOnlySet<string>? unavailableProfileIds = null)
    {
        _menuProfiles = profiles.ToList();
        _unavailableProfileIds = unavailableProfileIds is not null
            ? new HashSet<string>(unavailableProfileIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _activeProfileId = activeProfileId;
        _automationEnabled = automationEnabled;
        _previousProfileName = previousProfileName;
        _pendingAudioName = pendingAudioName;

        _trayTip = automationEnabled
            ? Loc.T("Tray.TipActive")
            : Loc.T("Tray.TipPaused");

        if (_trayIconAdded)
        {
            var nid = CreateBaseNotifyIconData();
            nid.uFlags = NIF_TIP;
            nid.szTip = _trayTip;
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
    }

    public void ShowBalloonNotification(string title, string message)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!_trayIconAdded)
        {
            _pendingBalloon = (title, message); // Shown as soon as the taskbar accepts the icon
            return;
        }

        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NIF_INFO;
        nid.szInfoTitle = title.Length > 63 ? title[..63] : title;
        nid.szInfo = message.Length > 255 ? message[..255] : message;
        nid.dwInfoFlags = NIIF_INFO;
        Shell_NotifyIconW(NIM_MODIFY, ref nid);
    }

    public List<string> RegisterProfileHotkeys(IEnumerable<DisplayProfile> profiles, HotkeyBinding? quickSwitchHotkey = null)
    {
        UnregisterAllHotkeys();
        var failed = new List<string>();

        if (quickSwitchHotkey is { IsValid: true })
        {
            if (RegisterHotKey(_hwnd, HOTKEY_ID_QUICK_SWITCH, quickSwitchHotkey.Modifiers | MOD_NOREPEAT, quickSwitchHotkey.VirtualKey))
            {
                _quickSwitchHotkeyRegistered = true;
            }
            else
            {
                failed.Add(Lang.T($"Selector rápido ({quickSwitchHotkey.DisplayText})", $"Quick switcher ({quickSwitchHotkey.DisplayText})"));
            }
        }

        int nextId = 100;

        foreach (var profile in profiles)
        {
            if (profile.Hotkey is null || !profile.Hotkey.IsValid) continue;

            int id = nextId++;
            if (RegisterHotKey(_hwnd, id, profile.Hotkey.Modifiers | MOD_NOREPEAT, profile.Hotkey.VirtualKey))
            {
                _hotkeyIdToProfileId[id] = profile.Id;
            }
            else
            {
                failed.Add($"{profile.Name} ({profile.Hotkey.DisplayText})");
            }
        }

        return failed;
    }

    public void UnregisterAllHotkeys()
    {
        if (_hwnd == IntPtr.Zero) return;

        if (_quickSwitchHotkeyRegistered)
        {
            UnregisterHotKey(_hwnd, HOTKEY_ID_QUICK_SWITCH);
            _quickSwitchHotkeyRegistered = false;
        }

        foreach (int id in _hotkeyIdToProfileId.Keys)
        {
            UnregisterHotKey(_hwnd, id);
        }
        _hotkeyIdToProfileId.Clear();
    }

    private void CreateHiddenWindow()
    {
        IntPtr hInstance = GetModuleHandleW(null);
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = hInstance,
            lpszClassName = _className
        };

        RegisterClassExW(ref wc);

        // Top-level hidden tool window so it receives WM_DISPLAYCHANGE & WM_DEVICECHANGE
        // reliably without appearing in Alt-Tab or stealing MainWindowHandle.
        const uint WS_EX_TOOLWINDOW = 0x00000080;
        _hwnd = CreateWindowExW(
            WS_EX_TOOLWINDOW,
            _className,
            "MonitorFlowHost",
            0,
            0, 0, 0, 0,
            IntPtr.Zero,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
    }

    private void RegisterMonitorDeviceNotifications()
    {
        if (_hwnd == IntPtr.Zero) return;

        var filter = new DEV_BROADCAST_DEVICEINTERFACE
        {
            dbcc_size = Marshal.SizeOf<DEV_BROADCAST_DEVICEINTERFACE>(),
            dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE,
            dbcc_classguid = GuidDevinterfaceMonitor
        };

        IntPtr buffer = Marshal.AllocHGlobal(filter.dbcc_size);
        try
        {
            Marshal.StructureToPtr(filter, buffer, false);
            _deviceNotifyHandle = RegisterDeviceNotificationW(_hwnd, buffer, DEVICE_NOTIFY_WINDOW_HANDLE);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void InitializeTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FrameShift.ico");
        if (File.Exists(iconPath))
        {
            _trayIconHandle = LoadImageW(IntPtr.Zero, iconPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
            _ownsTrayIconHandle = _trayIconHandle != IntPtr.Zero;
        }

        if (_trayIconHandle == IntPtr.Zero)
        {
            _trayIconHandle = LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
        }

        AddTrayIconWithRetry();
    }

    /// <summary>
    /// Añade el icono y, si la barra de tareas aún no está lista (inicio de sesión, Explorador reiniciándose),
    /// lo reintenta durante un minuto. Después basta con el mensaje TaskbarCreated.
    /// </summary>
    internal void AddTrayIconWithRetry()
    {
        if (TryAddTrayIcon())
        {
            KillTimer(_hwnd, TRAY_RETRY_TIMER_ID);
        }
        else
        {
            ScheduleTrayRetry();
        }
    }

    internal void ScheduleTrayRetry()
    {
        _trayRetriesLeft = TRAY_RETRY_MAX_ATTEMPTS;
        SetTimer(_hwnd, TRAY_RETRY_TIMER_ID, TRAY_RETRY_INTERVAL_MS, IntPtr.Zero);
    }

    internal void RemoveTrayIcon()
    {
        if (!_trayIconAdded) return;
        var nid = CreateBaseNotifyIconData();
        Shell_NotifyIconW(NIM_DELETE, ref nid);
        _trayIconAdded = false;
    }

    private bool TryAddTrayIcon()
    {
        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        nid.uCallbackMessage = WM_TRAYICON;
        nid.hIcon = _trayIconHandle;
        nid.szTip = _trayTip;

        // NIM_ADD also fails when the icon already exists (TaskbarCreated is sent on DPI changes too,
        // and a slow shell can add it after timing out); NIM_MODIFY tells both cases apart.
        _trayIconAdded = Shell_NotifyIconW(NIM_ADD, ref nid) || Shell_NotifyIconW(NIM_MODIFY, ref nid);

        if (_trayIconAdded && _pendingBalloon is { } balloon)
        {
            _pendingBalloon = null;
            ShowBalloonNotification(balloon.Title, balloon.Message);
        }
        return _trayIconAdded;
    }

    private NOTIFYICONDATAW CreateBaseNotifyIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = TrayIconId
    };

    internal IntPtr Handle => _hwnd;
    internal bool IsTrayIconAdded => _trayIconAdded;

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_activateExistingMessage != 0 && msg == _activateExistingMessage)
        {
            TrayOpenRequested?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        if (_exitInstanceMessage != 0 && msg == _exitInstanceMessage && wParam == Environment.ProcessId)
        {
            TrayExitRequested?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
        {
            // Explorer restarted and forgot every icon
            AddTrayIconWithRetry();
            return IntPtr.Zero;
        }

        switch (msg)
        {
            case WM_TIMER when (nuint)(nint)wParam == TRAY_RETRY_TIMER_ID:
                if (TryAddTrayIcon() || --_trayRetriesLeft <= 0)
                {
                    KillTimer(_hwnd, TRAY_RETRY_TIMER_ID);
                }
                return IntPtr.Zero;

            case WM_DISPLAYCHANGE:
                HardwareDisplayChanged?.Invoke(this, false);
                break;

            case WM_DEVICECHANGE:
                int evt = (int)wParam.ToInt64();
                if (evt is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE or DBT_DEVNODES_CHANGED)
                {
                    HardwareDisplayChanged?.Invoke(this, true);
                }
                break;

            case WM_HOTKEY:
                int hotkeyId = (int)wParam.ToInt64();
                if (hotkeyId == HOTKEY_ID_QUICK_SWITCH)
                {
                    QuickSwitchHotkeyPressed?.Invoke(this, EventArgs.Empty);
                }
                else if (_hotkeyIdToProfileId.TryGetValue(hotkeyId, out string? profileId))
                {
                    ProfileHotkeyPressed?.Invoke(this, profileId);
                }
                break;

            case WM_TRAYICON:
                int trayMsg = (int)(lParam.ToInt64() & 0xFFFF);
                if (trayMsg is WM_LBUTTONDBLCLK or WM_LBUTTONUP)
                {
                    TrayOpenRequested?.Invoke(this, EventArgs.Empty);
                }
                else if (trayMsg is WM_RBUTTONUP or WM_CONTEXTMENU)
                {
                    ShowTrayContextMenu();
                }
                break;

            case WM_ENDSESSION when wParam != IntPtr.Zero && (lParam.ToInt64() & ENDSESSION_CLOSEAPP) != 0:
                // The installer is about to replace the files (Restart Manager). Without this it waits 30 seconds.
                TrayExitRequested?.Invoke(this, EventArgs.Empty);
                return IntPtr.Zero;

            case WM_DESTROY:
                break;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowTrayContextMenu()
    {
        IntPtr hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;

        try
        {
            if (_menuProfiles.Count > 0)
            {
                for (int i = 0; i < _menuProfiles.Count; i++)
                {
                    var p = _menuProfiles[i];
                    bool isUnavailable = _unavailableProfileIds.Contains(p.Id);
                    uint flags = MF_STRING
                        | (string.Equals(p.Id, _activeProfileId, StringComparison.OrdinalIgnoreCase) ? MF_CHECKED : MF_UNCHECKED)
                        | (isUnavailable ? MF_GRAYED : 0u);
                    string label = isUnavailable
                        ? $"{p.Name}   ({Loc.T("Hud.Unavailable")})"
                        : p.Hotkey is { IsValid: true }
                            ? $"{p.Name}   ({p.Hotkey.DisplayText})"
                            : p.Name;
                    AppendMenuW(hMenu, flags, (UIntPtr)(CMD_PROFILE_BASE + i), label);
                }
            }
            else
            {
                AppendMenuW(hMenu, MF_STRING | MF_GRAYED, UIntPtr.Zero, Loc.T("Tray.NoProfiles"));
            }

            if (!string.IsNullOrWhiteSpace(_previousProfileName) || !string.IsNullOrWhiteSpace(_pendingAudioName))
            {
                AppendMenuW(hMenu, MF_SEPARATOR, UIntPtr.Zero, null);
                if (!string.IsNullOrWhiteSpace(_previousProfileName))
                {
                    AppendMenuW(hMenu, MF_STRING, (UIntPtr)CMD_REVERT_PREVIOUS, Loc.F("Tray.RevertPrevious", _previousProfileName));
                }
                if (!string.IsNullOrWhiteSpace(_pendingAudioName))
                {
                    AppendMenuW(hMenu, MF_STRING, (UIntPtr)CMD_RETRY_AUDIO, Loc.F("Tray.RetryAudio", _pendingAudioName));
                }
            }

            AppendMenuW(hMenu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(hMenu, MF_STRING | (_automationEnabled ? MF_CHECKED : MF_UNCHECKED), (UIntPtr)CMD_TOGGLE_AUTOMATION, Loc.T("Tray.AutomationActive"));
            AppendMenuW(hMenu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(hMenu, MF_STRING, (UIntPtr)CMD_OPEN_WINDOW, Loc.T("Tray.Open"));
            AppendMenuW(hMenu, MF_STRING, (UIntPtr)CMD_EXIT, Loc.T("Tray.Exit"));

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            int selected = TrackPopupMenuEx(hMenu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            PostMessageW(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);

            if (selected == CMD_OPEN_WINDOW)
            {
                TrayOpenRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (selected == CMD_REVERT_PREVIOUS)
            {
                TrayRevertPreviousRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (selected == CMD_RETRY_AUDIO)
            {
                TrayRetryAudioRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (selected == CMD_TOGGLE_AUTOMATION)
            {
                TrayToggleAutomationRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (selected == CMD_EXIT)
            {
                TrayExitRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (selected >= CMD_PROFILE_BASE && selected < CMD_PROFILE_BASE + _menuProfiles.Count)
            {
                var chosen = _menuProfiles[selected - CMD_PROFILE_BASE];
                TrayProfileSelected?.Invoke(this, chosen.Id);
            }
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        UnregisterAllHotkeys();
        KillTimer(_hwnd, TRAY_RETRY_TIMER_ID);

        RemoveTrayIcon();

        if (_trayIconHandle != IntPtr.Zero && _ownsTrayIconHandle)
        {
            DestroyIcon(_trayIconHandle);
            _trayIconHandle = IntPtr.Zero;
            _ownsTrayIconHandle = false;
        }

        if (_deviceNotifyHandle != IntPtr.Zero)
        {
            UnregisterDeviceNotification(_deviceNotifyHandle);
            _deviceNotifyHandle = IntPtr.Zero;
        }

        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        UnregisterClassW(_className, GetModuleHandleW(null));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEV_BROADCAST_DEVICEINTERFACE
    {
        public int dbcc_size;
        public uint dbcc_devicetype;
        public uint dbcc_reserved;
        public Guid dbcc_classguid;
        public char dbcc_name;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
        IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr RegisterDeviceNotificationW(IntPtr hRecipient, IntPtr NotificationFilter, uint Flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterDeviceNotification(IntPtr Handle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(IntPtr hWnd, nuint nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool KillTimer(IntPtr hWnd, nuint uIDEvent);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
