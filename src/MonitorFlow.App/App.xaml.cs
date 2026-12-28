using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorFlow.App.Services;

namespace MonitorFlow.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\FrameShift_SingleInstance_Mutex";
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    public static AppController Controller { get; private set; } = null!;
    public static IntPtr MainWindowHandle { get; internal set; }
    private static MainWindow? s_mainWindow;
    private MainWindow? _mainWindow;
    private Mutex? _singleInstanceMutex;
    private bool _isExplicitExit;

    public static void ShowNotification(InfoBarSeverity severity, string message, string? title = null)
    {
        s_mainWindow?.ShowToast(severity, message, title);
    }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FrameShift");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "crash.log"),
                    $"{DateTimeOffset.Now:O}\nMSG: {e.Message}\nTYPE: {e.Exception?.GetType().FullName}\nHR: 0x{e.Exception?.HResult:X8}\nSTACK:\n{e.Exception?.StackTrace}\nFULL:\n{e.Exception}\n");
            }
            catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        bool startMinimized = Environment.GetCommandLineArgs()
            .Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
#if TRAYTEST
        Controller = CreateTrayTestController(dispatcher);
        dispatcher.TryEnqueue(RunTrayTest);
#else
        if (Environment.GetCommandLineArgs().Contains(UninstallCleanup.Argument, StringComparer.OrdinalIgnoreCase))
        {
            UninstallCleanup.Run(Environment.ProcessPath!);
            Exit();
            return;
        }

        bool createdNew;
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out createdNew);
        if (!createdNew)
        {
            // Another MonitorFlow instance is already running: bring its window out of tray and exit cleanly
            uint msg = RegisterWindowMessageW(Win32HostWindow.ActivateExistingMessageName);
            if (msg != 0)
            {
                PostMessageW(HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
            }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Exit();
            return;
        }
        Controller = new AppController(dispatcher, startMinimized);
#endif

        bool previewSteam = Environment.GetCommandLineArgs()
            .Any(a => string.Equals(a, "--preview-console-steam", StringComparison.OrdinalIgnoreCase));
        bool previewXbox = Environment.GetCommandLineArgs()
            .Any(a => string.Equals(a, "--preview-console-xbox", StringComparison.OrdinalIgnoreCase));
        bool previewWarn = Environment.GetCommandLineArgs()
            .Any(a => string.Equals(a, "--preview-console-warn", StringComparison.OrdinalIgnoreCase));
        bool previewPrompt = Environment.GetCommandLineArgs()
            .Any(a => string.Equals(a, "--preview-prompt", StringComparison.OrdinalIgnoreCase));

        Controller.OpenMainWindowRequested += (_, _) => dispatcher.TryEnqueue(ShowMainWindow);
        Controller.ExitAppRequested += (_, _) => dispatcher.TryEnqueue(ExitApplication);

        if (startMinimized)
        {
            // The Win32 tray host doesn't count as a XAML window. A temporary HUD
            // can be the only XAML window until the user opens the main window.
            DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        }
        else
        {
            EnsureMainWindowCreated();
            _mainWindow!.Activate();
        }

        if (previewSteam)
        {
            dispatcher.TryEnqueue(() => Controller.TestConsoleNotification(Core.Services.ActiveConsoleView.SteamBigPicture));
        }
        else if (previewXbox)
        {
            dispatcher.TryEnqueue(() => Controller.TestConsoleNotification(Core.Services.ActiveConsoleView.XboxGameMode));
        }
        else if (previewWarn)
        {
            dispatcher.TryEnqueue(() => Controller.TestConsoleNotification(Core.Services.ActiveConsoleView.XboxGameMode, simulateOfflineWarning: true));
        }
        else if (previewPrompt)
        {
            dispatcher.TryEnqueue(() => _ = Controller.TestXInputPromptAsync());
        }
    }

    private void EnsureMainWindowCreated()
    {
        if (_mainWindow is not null) return;

        _mainWindow = new MainWindow();
        // The main window now handles hiding to tray or closing the app.
        DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
        s_mainWindow = _mainWindow;
        _mainWindow.ClosingRequested += (_, cancelArgs) =>
        {
            if (!_isExplicitExit && Controller.Config.Settings.MinimizeToTrayOnClose)
            {
                cancelArgs.Cancel = true;
                _mainWindow.HideToTray();
            }
            else
            {
                Controller.Dispose();
            }
        };
    }

    private void ShowMainWindow()
    {
        EnsureMainWindowCreated();
        Controller.RefreshDevices(includeModes: true);
        _mainWindow!.RestoreFromTray();
    }

    public void ExitApplication()
    {
        _isExplicitExit = true;
        Controller.Dispose();
        _mainWindow?.Close();
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        Exit();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
}
