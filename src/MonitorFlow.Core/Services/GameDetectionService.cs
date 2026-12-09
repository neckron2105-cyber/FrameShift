using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MonitorFlow.Core.Services;

public interface IGameDetectionService
{
    bool IsGameInForeground();
}

/// <summary>
/// Detecta si el usuario está dentro de un juego (pantalla completa exclusiva D3D/Vulkan o
/// ventana sin bordes a pantalla completa) para evitar que los atajos del control se disparen jugando.
/// </summary>
public sealed class GameDetectionService : IGameDetectionService
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int GWL_STYLE = -16;
    private const uint WS_CAPTION = 0x00C00000;

    // Procesos de escritorio / sistema / launcher / navegador que NO deben contarse como juego
    private static readonly HashSet<string> NonGameProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle",
        "System",
        "explorer",
        "dwm",
        "LockApp",
        "LogonUI",
        "ScreenClippingHost",
        "SnippingTool",
        "TextInputHost",
        "FrameShift",
        "MonitorFlow",
        "SearchHost",
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "ApplicationFrameHost",
        "Taskmgr",
        "chrome",
        "msedge",
        "msedgewebview2",
        "firefox",
        "brave",
        "opera",
        "vivaldi",
        "steam",
        "steamwebhelper",
        "playnite.desktopapp",
        "playnite.fullscreenapp",
        "discord",
        "spotify",
        "code",
        "Antigravity",
        "WindowsTerminal",
        "powershell",
        "pwsh",
        "cmd",
        "vlc",
        "mpv"
    };

    private static readonly HashSet<string> ShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow"
    };

    /// <summary>
    /// Evalúa si el estado de notificación de Windows corresponde a un juego D3D exclusivo real.
    /// QUNS_BUSY (2) se ignora deliberadamente porque Windows lo reporta en transiciones de inicio de sesión,
    /// pantalla de bloqueo, UAC y aplicaciones de escritorio maximizadas/pantalla completa.
    /// </summary>
    public static bool IsExclusiveFullscreenNotificationState(int notificationState, string? foregroundProcessName)
    {
        if (notificationState != (int)QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(foregroundProcessName))
        {
            return false;
        }

        return !NonGameProcesses.Contains(foregroundProcessName);
    }

    public bool IsGameInForeground()
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            var classSb = new StringBuilder(128);
            GetClassNameW(fg, classSb, classSb.Capacity);
            if (ShellWindowClasses.Contains(classSb.ToString()))
            {
                return false;
            }

            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == 0) return false;

            string? procName = TryGetProcessName((int)pid);
            if (string.IsNullOrWhiteSpace(procName) || NonGameProcesses.Contains(procName))
            {
                return false;
            }

            // 1. Official Windows notification state API (strictly exclusive D3D fullscreen, never QUNS_BUSY)
            if (SHQueryUserNotificationState(out var state) == 0 &&
                IsExclusiveFullscreenNotificationState((int)state, procName))
            {
                return true;
            }

            // 2. Borderless fullscreen game check (modern DX12/Vulkan games commonly use borderless fullscreen)
            if (!GetWindowRect(fg, out var winRect)) return false;

            IntPtr hMon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            var monInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfoW(hMon, ref monInfo)) return false;

            bool coversFullMonitor =
                winRect.Left <= monInfo.rcMonitor.Left + 2 &&
                winRect.Top <= monInfo.rcMonitor.Top + 2 &&
                winRect.Right >= monInfo.rcMonitor.Right - 2 &&
                winRect.Bottom >= monInfo.rcMonitor.Bottom - 2;

            if (!coversFullMonitor)
            {
                return false;
            }

            // Borderless window covering full monitor (no standard caption bar) -> treat as fullscreen game
            long style = GetWindowLongPtrW(fg, GWL_STYLE).ToInt64();
            bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
            return !hasCaption;
        }
        catch
        {
            return false;
        }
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

    private enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);
}
