using System.Diagnostics;
using System.Runtime.InteropServices;
using MonitorFlow.Core.Services;

namespace MonitorFlow.App.Services;

/// <summary>
/// El desinstalador ejecuta "FrameShift.exe --uninstall-cleanup" antes de borrar los archivos: cierra esta copia
/// si está abierta y quita su inicio con Windows. Una copia portátil en otra carpeta no se toca.
/// </summary>
internal static class UninstallCleanup
{
    public const string Argument = "--uninstall-cleanup";
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    public static void Run(string executablePath)
    {
        CloseRunningCopy(executablePath);
        new StartupService().RemoveEntriesOf(executablePath);
    }

    private static void CloseRunningCopy(string executablePath)
    {
        uint exitMessage = RegisterWindowMessageW(Win32HostWindow.ExitInstanceMessageName);
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executablePath)))
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId ||
                        !string.Equals(process.MainModule?.FileName, executablePath, StringComparison.OrdinalIgnoreCase)) continue;

                    PostMessageW(HWND_BROADCAST, exitMessage, process.Id, IntPtr.Zero);
                    if (!process.WaitForExit(8000)) process.Kill();
                    process.WaitForExit(2000);
                }
                catch
                {
                    // Already closed, or it belongs to another user
                }
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
