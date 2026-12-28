using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;

namespace MonitorFlow.App;

// Built only with -c TrayTest. Run tests/Test-TrayLifecycle.ps1 on a Windows desktop.
public partial class App
{
    private readonly TestGamepad _pad = new();

    private AppController CreateTrayTestController(DispatcherQueue dispatcher)
    {
        // A normal last-window shutdown returns 0, so require explicit completion.
        Environment.ExitCode = 1;
        var store = new ConfigStore(Path.Combine(AppContext.BaseDirectory, "tray-test.json"));
        var profile = new DisplayProfile { Name = "Tray test" };
        store.Save(new AppConfig
        {
            Profiles = [profile], // No display, audio or application actions.
            Settings = { QuickSwitchHotkey = new(), PlaySounds = false, ShowNotifications = false,
                RememberWindowPositions = false, UseWallpaperAccentColor = false },
            GamingMode = { DetectSteamBigPicture = false, DetectXboxGameMode = false },
            XInputTrigger = { IsEnabled = true, TargetProfileId = profile.Id, PromptTimeoutSeconds = 5 }
        });
        return new AppController(dispatcher, startMinimized: true, store, _pad);
    }

    private async void RunTrayTest()
    {
        try
        {
            var coordinator = Controller.XInputCoordinator;
            await WaitForAsync(() => _pad.Initialized, "initial controller scan");
            foreach (var button in new[] { XInputButtons.B, XInputButtons.None, XInputButtons.A })
            {
                _pad.Number++; // The same controller back within seconds would be a dropout, with no new prompt
                _pad.Connected = true;
                await WaitForAsync(() => coordinator.IsPromptInFlight, $"open selector ({button})");
                // Wait for the prompt to sample the released button before pressing it.
                int reads = _pad.ButtonReads;
                await WaitForAsync(() => _pad.ButtonReads >= reads + 3, "selector input loop");
                _pad.Button = button;
                await WaitForAsync(() => !coordinator.IsPromptInFlight, $"close selector ({button})");
                _pad.Button = XInputButtons.None;
                _pad.Connected = false;
                await WaitForAsync(() => coordinator.ConnectedControllerCount == 0, "disconnect");
                bool applied = Controller.ProfileApplier.ActiveProfileId == Controller.Config.XInputTrigger.TargetProfileId;
                if (applied != (button == XInputButtons.A))
                    throw new InvalidOperationException($"Unexpected profile state after {button}.");
                if (_mainWindow is not null)
                    throw new InvalidOperationException("Main window should not exist yet.");
            }

            // Some CI runners have no taskbar to add the icon to.
            if (FindWindowW("Shell_TrayWnd", null) != IntPtr.Zero) await VerifyTrayIconRecoveryAsync();
            else File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "tray-test-skipped.log"), "tray icon recovery (no taskbar)");

            var originalLanguage = Loc.ConfiguredLanguage;
            foreach (var language in new[] { AppLanguage.Spanish, AppLanguage.English })
            {
                Loc.SetLanguage(language);
                await VerifyBannersAsync();
            }
            Loc.SetLanguage(originalLanguage);
            ShowMainWindow();
            if (DispatcherShutdownMode != DispatcherShutdownMode.OnLastWindowClose)
                throw new InvalidOperationException("Main window did not restore normal close behavior.");
            const uint WM_CLOSE = 0x0010;
            PostMessageW(MainWindowHandle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            await WaitForAsync(() => !_mainWindow!.Visible, "hide to tray");
            ShowMainWindow();
            await WaitForAsync(() => _mainWindow!.Visible, "restore from tray");
            await VerifyPagesAsync();
            Environment.ExitCode = 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "tray-test-error.log"), ex.ToString());
        }
        finally
        {
            ExitApplication();
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string className, string? windowName);

    private static async Task VerifyTrayIconRecoveryAsync()
    {
        var host = Controller.HostWindow;
        await WaitForAsync(() => TrayIconExists(host.Handle), "initial tray icon");

        // Explorer restart: the icon is gone and the shell announces the new taskbar.
        RemoveTrayIcon(host.Handle);
        PostMessageW(host.Handle, RegisterWindowMessageW("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        await WaitForAsync(() => TrayIconExists(host.Handle), "tray icon after TaskbarCreated");

        // The same message arrives on DPI changes while the icon still exists. It must stay usable.
        host.AddTrayIconWithRetry();
        if (!host.IsTrayIconAdded) throw new InvalidOperationException("Existing tray icon was reported as missing.");

        // Early logon: the taskbar rejects the icon at first and the timer adds it later.
        RemoveTrayIcon(host.Handle);
        host.ScheduleTrayRetry();
        await WaitForAsync(() => TrayIconExists(host.Handle), "tray icon after retry");
    }

    private static bool TrayIconExists(IntPtr hwnd)
    {
        var id = new NotifyIconIdentifier
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NotifyIconIdentifier>(),
            Hwnd = hwnd,
            Id = Win32HostWindow.TrayIconId
        };
        return Shell_NotifyIconGetRect(ref id, out _) == 0;
    }

    private static void RemoveTrayIcon(IntPtr hwnd)
    {
        Controller.HostWindow.RemoveTrayIcon();
        if (TrayIconExists(hwnd)) throw new InvalidOperationException("Tray icon could not be removed for the test.");
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint Size;
        public IntPtr Hwnd;
        public uint Id;
        public Guid Guid;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IconRect
    {
        public int Left, Top, Right, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out IconRect rect);

    private async Task VerifyBannersAsync()
    {
        // These windows render the fixtures directly. No profile is sent to the applier.
        var tv = new DisplayProfile
        {
            Name = Loc.IsEnglish ? "Living Room" : "Modo Sala",
            DefaultAudioDeviceName = "Denon AVR · HDMI",
            Monitors =
            [
                new() { MonitorId = "desk", Action = MonitorAction.Disconnect },
                new() { MonitorId = "tv", MonitorFriendlyName = "TV OLED", Action = MonitorAction.Enable,
                    IsPrimary = true, OverrideDisplaySettings = true, Width = 3840, Height = 2160,
                    RefreshRateHz = 120, HdrState = HdrAction.Enable },
                new() { MonitorId = "side", Action = MonitorAction.Disconnect }
            ]
        };
        var other = new DisplayProfile { Name = "Desk" };
        var offline = new DisplayProfile { Name = "Offline" };
        var request = new XInputPromptRequest(0, tv, 15, true, "Xbox", [other, tv, offline],
            UnavailableProfileIds: new HashSet<string> { offline.Id });
        bool protect = Controller.Config.Settings.ProtectWindowsDisplaySettings;
        Controller.Config.Settings.ProtectWindowsDisplaySettings = false;
        var prompt = new ConfirmProfilePromptWindow(_pad, Controller.SoundService, () => false, request);
        prompt.ShowTopmost();
        await CaptureAsync(prompt, "controller-prompt");
        prompt.CycleToNextProfile();
        if (prompt.CurrentProfile != other) throw new InvalidOperationException("Offline profile not skipped.");
        prompt.CycleToPreviousProfile();
        if (prompt.CurrentProfile != tv) throw new InvalidOperationException("Previous profile not selected.");
        prompt.Close();
        if (await prompt.ResultTask is not null) throw new InvalidOperationException("Unexpected confirmation.");
        var pad = new TestGamepad { Connected = true };
        var automatic = new ConfirmProfilePromptWindow(pad, Controller.SoundService, () => false, request with
        {
            GlyphStyle = ControllerGlyphStyle.PlayStation, CustomHeader = "PlayStation",
            AutoConfirmOnTimeout = true, TriggerControllerDeviceId = $"test-{pad.Number}", TimeoutSeconds = 5
        });
        automatic.ShowTopmost();
        await CaptureAsync(automatic, "controller-auto");
        if (automatic.ResultTask.IsCompleted) throw new InvalidOperationException("Countdown ended early.");
        pad.Connected = false;
        await WaitForAsync(() => automatic.ResultTask.IsCompleted, "disconnect during auto switch");
        if (await automatic.ResultTask is not null) throw new InvalidOperationException("Applied after disconnect.");
        Controller.Config.Settings.ProtectWindowsDisplaySettings = protect;

        var hud = new ConsoleNotificationRequest(ActiveConsoleView.XboxGameMode, Loc.T("Hud.ProfileActive"),
            tv.Name, "4K · 120 Hz · HDR", tv.DefaultAudioDeviceName, DurationMs: 2200);
        var osd = new ConsoleNotificationWindow(hud);
        bool closed = false;
        osd.Closed += (_, _) => closed = true;
        osd.ShowWithoutStealingFocus();
        await CaptureAsync(osd, "osd-xbox");
        const long noActivateAndTransparent = 0x08000000L | 0x20L;
        var styles = GetWindowLongPtrW(WinRT.Interop.WindowNative.GetWindowHandle(osd), -20).ToInt64();
        if ((styles & noActivateAndTransparent) != noActivateAndTransparent)
            throw new InvalidOperationException("OSD can activate or intercept input.");
        osd.UpdatePayload(hud with { ConsoleView = ActiveConsoleView.SteamBigPicture });
        await CaptureAsync(osd, "osd-steam");
        osd.UpdatePayload(hud with { IsWarning = true, SyncStatusText = Loc.T("Hud.Partial"),
            AudioSpec = Loc.T("Hud.AudioPending") });
        await CaptureAsync(osd, "osd-warning");
        osd.UpdatePayload(hud with { IsError = true, SyncStatusText = Loc.T("Hud.Failure") });
        await CaptureAsync(osd, "osd-error");
        await WaitForAsync(() => closed, "OSD auto close");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);

    private static async Task CaptureAsync(Window window, string name)
    {
        await Task.Delay(550);
        var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await bitmap.RenderAsync(window.Content);
        var px = await bitmap.GetPixelsAsync();
        using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, name + (Loc.IsEnglish ? ".png" : "-es.png")));
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
            Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream.AsRandomAccessStream());
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth,
            (uint)bitmap.PixelHeight, 96, 96, px.ToArray());
        await encoder.FlushAsync();
    }

    private static async Task WaitForAsync(Func<bool> condition, string step)
    {
        long deadline = Environment.TickCount64 + 12000;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline) throw new TimeoutException(step);
            await Task.Delay(30);
        }
    }

    private sealed class TestGamepad : IXInputService
    {
        public volatile bool Initialized;
        public volatile bool Connected;
        public volatile XInputButtons Button;
        public volatile int Number;
        public int ButtonReads;

        public IReadOnlyList<int> GetConnectedSlots() => Connected ? [0] : [];
        public IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers()
        {
            bool connected = Connected;
            Initialized = true;
            return connected ? [new($"test-{Number}", "Xbox", 0, 0, 0, ControllerGlyphStyle.Xbox, true)] : [];
        }
        public ControllerGlyphStyle GetControllerStyle(int slot) => ControllerGlyphStyle.Xbox;
        public XInputButtons GetPressedButtons(int slot) => Button;
        public XInputButtons GetAnyPressedButtons()
        {
            Interlocked.Increment(ref ButtonReads);
            return Button;
        }
    }
}
