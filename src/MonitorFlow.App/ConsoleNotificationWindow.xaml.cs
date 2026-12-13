using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Services;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace MonitorFlow.App;

public sealed record ConsoleNotificationRequest(
    ActiveConsoleView ConsoleView,
    string SyncStatusText,
    string Headline,
    string VideoSpec,
    string AudioSpec,
    bool ControllerNotice = false,
    bool IsWarning = false,
    bool IsError = false,
    int DurationMs = 4200);

public sealed partial class ConsoleNotificationWindow : Window
{
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_TRANSPARENT = 0x00000020L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const long WS_EX_TOPMOST = 0x00000008L;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int SW_SHOWNOACTIVATE = 4;

    private readonly DispatcherTimer _timer;
    private bool _stackSpecs;
    private Storyboard? _activeStoryboard;
    private double _totalMs;
    private DateTimeOffset _lastTickUtc;
    private double _remainingMs;
    private IntPtr _hwnd;
    private IntPtr _anchorReferenceHwnd;
    private bool _closing;
    private bool _closed;

    public ConsoleNotificationWindow(ConsoleNotificationRequest request)
    {
        InitializeComponent();

        _totalMs = Math.Clamp(request.DurationMs, 2200, 9500);
        _remainingMs = _totalMs;
        _lastTickUtc = DateTimeOffset.UtcNow;

        ApplyPayload(request);
        ConfigureNoActivateTopmostChrome();

        RootGrid.Loaded += (_, _) =>
        {
            FitAndPositionTopCenter();
            PlayEntranceAnimation();
            if (RootGrid.XamlRoot is not null)
            {
                RootGrid.XamlRoot.Changed += (_, _) => FitAndPositionTopCenter();
            }
        };

        Closed += (_, _) =>
        {
            _closed = true;
            _timer?.Stop();
            _activeStoryboard?.Stop();
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _timer.Tick += Timer_Tick;
        _timer.Start();
    }

    public void UpdatePayload(ConsoleNotificationRequest request)
    {
        if (_closed) return;
        _closing = false;
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != _hwnd)
        {
            _anchorReferenceHwnd = fg;
        }
        _totalMs = Math.Clamp(request.DurationMs, 2200, 9500);
        _remainingMs = _totalMs;
        _lastTickUtc = DateTimeOffset.UtcNow;
        DrainBarScale.ScaleX = 1.0;

        ApplyPayload(request);
        if (RootGrid.IsLoaded)
        {
            FitAndPositionTopCenter();
            PlayEntranceAnimation();
        }
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    public void ShowWithoutStealingFocus()
    {
        if (_hwnd == IntPtr.Zero || _closed) return;
        FitAndPositionTopCenter();
        ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
    }

    private void ApplyPayload(ConsoleNotificationRequest request)
    {
        bool xbox = request.ConsoleView == ActiveConsoleView.XboxGameMode;
        bool steam = request.ConsoleView == ActiveConsoleView.SteamBigPicture;
        var color = request.IsError ? BannerVisuals.Coral : request.IsWarning ? BannerVisuals.Amber :
            xbox ? BannerVisuals.Emerald : BannerVisuals.Ice;
        var accent = new SolidColorBrush(color);
        OsdFrame.Background = BannerVisuals.Gradient(
            Color.FromArgb(255, (byte)(12 + color.R / 9), (byte)(17 + color.G / 9), (byte)(24 + color.B / 9)),
            Color.FromArgb(255, 13, 18, 28));
        Hexagon.Fill = new SolidColorBrush(BannerVisuals.Tint(color, 24));
        Hexagon.Stroke = new SolidColorBrush(BannerVisuals.Tint(color, 95));
        Edges.Stroke = Check.Stroke = Warning.Stroke = Failure.Stroke = accent;
        Check.Visibility = request.IsError || request.IsWarning ? Visibility.Collapsed : Visibility.Visible;
        Warning.Visibility = request.IsWarning && !request.IsError ? Visibility.Visible : Visibility.Collapsed;
        Failure.Visibility = request.IsError ? Visibility.Visible : Visibility.Collapsed;
        StatusLed.Fill = SyncStatusText.Foreground = accent;
        SyncStatusText.Text = request.SyncStatusText.ToUpperInvariant();
        DrainBarFill.Background = BannerVisuals.Gradient(BannerVisuals.Tint(color, 130), color);
        HeadlineText.Text = request.Headline;
        VideoSpecText.Text = request.VideoSpec;
        AudioSpecText.Text = request.AudioSpec;
        VideoIcon.Glyph = request.ControllerNotice ? "\uE7FC" : "\uE7F4";
        XboxIcon.Visibility = xbox ? Visibility.Visible : Visibility.Collapsed;
        SteamIcon.Visibility = steam ? Visibility.Visible : Visibility.Collapsed;
        PlatformLabelText.Text = xbox ? "Xbox" : steam ? "Steam" : "FrameShift";
        PlatformSub.Text = steam ? "Big Picture" : Loc.T("Hud.Game");
        _stackSpecs = request.ControllerNotice || request.VideoSpec.Length + request.AudioSpec.Length > 46;
    }

    private void PlayEntranceAnimation()
    {
        if (_closed) return;
        _activeStoryboard?.Stop();
        _activeStoryboard = BannerVisuals.Transition(OsdFrame, -14,
            check: Check.Visibility == Visibility.Visible ? CheckReveal : null);
    }

    private void PlayExitAndClose()
    {
        if (_closing || _closed) return;
        _closing = true;
        _timer.Stop();
        _activeStoryboard?.Stop();
        _activeStoryboard = BannerVisuals.Transition(OsdFrame, -10, onExit: () =>
        {
            // A new notification may have reused this window during the fade.
            if (_closing && !_closed) Close();
        });
    }

    private void ConfigureNoActivateTopmostChrome()
    {
        ExtendsContentIntoTitleBar = true;

        _anchorReferenceHwnd = GetForegroundWindow();
        _hwnd = WindowNative.GetWindowHandle(this);
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        }

        // Click-through & non-activating so games / Steam Big Picture / Xbox never lose focus
        long exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOPMOST;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle));

        FitAndPositionTopCenter();
    }

    private void FitAndPositionTopCenter()
    {
        if (_hwnd == IntPtr.Zero || _closed) return;

        WindowId windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        DisplayArea displayArea;
        if (_anchorReferenceHwnd != IntPtr.Zero && _anchorReferenceHwnd != _hwnd)
        {
            var fgWindowId = Win32Interop.GetWindowIdFromWindow(_anchorReferenceHwnd);
            displayArea = DisplayArea.GetFromWindowId(fgWindowId, DisplayAreaFallback.Primary);
        }
        else
        {
            displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
        }

        uint winDpi = GetDpiForWindow(_hwnd);
        double scale = RootGrid.XamlRoot?.RasterizationScale is > 0.5 and < 6.0
            ? RootGrid.XamlRoot.RasterizationScale
            : (winDpi >= 96 ? winDpi / 96.0 : 1.0);

        double logicalW = Math.Min(600, Math.Max(1, displayArea.WorkArea.Width / scale - 32));
        bool stacked = _stackSpecs || logicalW < 540;
        Platform.Visibility = logicalW < 440 ? Visibility.Collapsed : Visibility.Visible;
        PlatformText.Visibility = logicalW < 510 ? Visibility.Collapsed : Visibility.Visible;
        Mark.Width = logicalW < 480 ? 42 : 62;
        HeadlineText.FontSize = logicalW < 480 ? 22 : 27;
        Divider.Visibility = stacked ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumnSpan(VideoSpecText, stacked ? 4 : 1);
        Grid.SetRow(AudioIcon, stacked ? 1 : 0);
        Grid.SetColumn(AudioIcon, stacked ? 0 : 3);
        Grid.SetRow(AudioSpecText, stacked ? 1 : 0);
        Grid.SetColumn(AudioSpecText, stacked ? 1 : 4);
        Grid.SetColumnSpan(AudioSpecText, stacked ? 4 : 1);
        RootGrid.Measure(new Size(logicalW, double.PositiveInfinity));
        double logicalH = Math.Ceiling(RootGrid.DesiredSize.Height);

        int outerW = (int)Math.Round(logicalW * scale);
        int outerH = (int)Math.Round(logicalH * scale);

        int x = displayArea.WorkArea.X + (displayArea.WorkArea.Width - outerW) / 2;
        int y = displayArea.WorkArea.Y + (int)Math.Round(26 * scale);

        appWindow.Resize(new SizeInt32(outerW, outerH));
        appWindow.Move(new PointInt32(x, y));
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, outerW, outerH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private void Timer_Tick(object? sender, object e)
    {
        if (_closed || _closing) return;

        var now = DateTimeOffset.UtcNow;
        double deltaMs = Math.Clamp((now - _lastTickUtc).TotalMilliseconds, 0, 200);
        _lastTickUtc = now;

        _remainingMs = Math.Max(0, _remainingMs - deltaMs);
        DrainBarScale.ScaleX = Math.Clamp(_remainingMs / _totalMs, 0.0, 1.0);

        if (_remainingMs <= 0)
        {
            PlayExitAndClose();
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
