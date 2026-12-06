using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Guarda y restaura las posiciones, tamaños y estados (normal/maximizado) de las ventanas
/// abiertas para cada perfil de pantallas, evitando que queden amontonadas al regresar de Modo Sala.
/// </summary>
public sealed class WindowLayoutService : IWindowLayoutService
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const int DWMWA_CLOAKED = 14;
    private const int SW_SHOWMINIMIZED = 2;
    private const int SW_SHOWMAXIMIZED = 3;
    private const int SW_SHOWNORMAL = 1;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    private sealed record SavedWindowEntry(
        IntPtr Hwnd,
        uint ProcessId,
        string ProcessName,
        string ClassName,
        WINDOWPLACEMENT Placement);

    private readonly Dictionary<string, List<SavedWindowEntry>> _layouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public bool HasSavedLayout(string profileKey)
    {
        if (string.IsNullOrWhiteSpace(profileKey)) return false;
        lock (_sync)
        {
            return _layouts.TryGetValue(profileKey, out var list) && list.Count > 0;
        }
    }

    public int CaptureLayout(string profileKey)
    {
        if (string.IsNullOrWhiteSpace(profileKey)) return 0;

        int selfPid = Environment.ProcessId;
        var captured = new List<SavedWindowEntry>();

        EnumWindows((hwnd, _) =>
        {
            if (!IsEligibleAppWindow(hwnd, selfPid, out uint pid, out string procName, out string className))
            {
                return true;
            }

            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref wp))
            {
                return true;
            }

            // Skip minimized windows so we don't pop them back up unexpectedly
            if (wp.showCmd == SW_SHOWMINIMIZED)
            {
                return true;
            }

            captured.Add(new SavedWindowEntry(hwnd, pid, procName, className, wp));
            return true;
        }, IntPtr.Zero);

        lock (_sync)
        {
            _layouts[profileKey] = captured;
        }

        return captured.Count;
    }

    public int RestoreLayout(string profileKey)
    {
        if (string.IsNullOrWhiteSpace(profileKey)) return 0;

        List<SavedWindowEntry>? saved;
        lock (_sync)
        {
            if (!_layouts.TryGetValue(profileKey, out saved) || saved.Count == 0)
            {
                return 0;
            }
            saved = saved.ToList();
        }

        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = Math.Max(640, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int vh = Math.Max(480, GetSystemMetrics(SM_CYVIRTUALSCREEN));

        int selfPid = Environment.ProcessId;
        var liveWindows = new List<(IntPtr Hwnd, uint Pid, string ProcName, string ClassName)>();

        EnumWindows((hwnd, _) =>
        {
            if (IsEligibleAppWindow(hwnd, selfPid, out uint pid, out string procName, out string className))
            {
                liveWindows.Add((hwnd, pid, procName, className));
            }
            return true;
        }, IntPtr.Zero);

        var restoredHwnds = new HashSet<IntPtr>();
        int restoredCount = 0;

        foreach (var entry in saved)
        {
            IntPtr targetHwnd = IntPtr.Zero;

            // 1. Exact HWND + PID match
            var exact = liveWindows.FirstOrDefault(w => w.Hwnd == entry.Hwnd && w.Pid == entry.ProcessId && !restoredHwnds.Contains(w.Hwnd));
            if (exact.Hwnd != IntPtr.Zero)
            {
                targetHwnd = exact.Hwnd;
            }
            else
            {
                // 2. Fallback by process + window class
                var byClass = liveWindows.FirstOrDefault(w =>
                    !restoredHwnds.Contains(w.Hwnd) &&
                    string.Equals(w.ProcName, entry.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(w.ClassName, entry.ClassName, StringComparison.OrdinalIgnoreCase));
                if (byClass.Hwnd != IntPtr.Zero)
                {
                    targetHwnd = byClass.Hwnd;
                }
            }

            if (targetHwnd == IntPtr.Zero) continue;

            var wp = entry.Placement;
            wp.rcNormalPosition = ClampRectToVirtualDesktop(wp.rcNormalPosition, vx, vy, vw, vh);
            if (wp.showCmd is not (SW_SHOWNORMAL or SW_SHOWMAXIMIZED))
            {
                wp.showCmd = SW_SHOWNORMAL;
            }

            if (SetWindowPlacement(targetHwnd, ref wp))
            {
                restoredHwnds.Add(targetHwnd);
                restoredCount++;
            }
        }

        return restoredCount;
    }

    private static RECT ClampRectToVirtualDesktop(RECT r, int vx, int vy, int vw, int vh)
    {
        int w = Math.Clamp(r.Right - r.Left, 240, vw);
        int h = Math.Clamp(r.Bottom - r.Top, 160, vh);
        int left = Math.Clamp(r.Left, vx, vx + vw - Math.Min(w, 120));
        int top = Math.Clamp(r.Top, vy, vy + vh - Math.Min(h, 80));
        return new RECT
        {
            Left = left,
            Top = top,
            Right = left + w,
            Bottom = top + h
        };
    }

    private static bool IsEligibleAppWindow(
        IntPtr hwnd,
        int selfPid,
        out uint pid,
        out string procName,
        out string className)
    {
        pid = 0;
        procName = string.Empty;
        className = string.Empty;

        if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;

        long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((exStyle & WS_EX_TOOLWINDOW) != 0) return false;

        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        int titleLen = GetWindowTextLengthW(hwnd);
        if (titleLen <= 0) return false;

        GetWindowThreadProcessId(hwnd, out pid);
        if (pid == 0 || (int)pid == selfPid) return false;

        var clsSb = new StringBuilder(128);
        GetClassNameW(hwnd, clsSb, clsSb.Capacity);
        className = clsSb.ToString();
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        try
        {
            using var p = Process.GetProcessById((int)pid);
            procName = ProcessService.NormalizeProcessName(p.ProcessName);
            return !string.IsNullOrWhiteSpace(procName);
        }
        catch
        {
            return false;
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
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

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}
