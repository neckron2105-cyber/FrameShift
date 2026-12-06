using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Text;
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

public enum ConsoleMonitorSlotState
{
    Active,
    Standby,
    Offline
}

public sealed record ConsoleNotificationMonitorSlot(
    string ShortName,
    string PortLabel,
    string StatusTag,
    ConsoleMonitorSlotState State,
    bool IsPrimary = false,
    bool IsUltrawide = false);

public sealed record ConsoleNotificationRequest(
    ActiveConsoleView ConsoleView,
    string PlatformLabel,
    string SyncStatusText,
    string Headline,
    string VideoSpec,
    string AudioSpec,
    string? ShortcutText,
    IReadOnlyList<ConsoleNotificationMonitorSlot> Monitors,
    bool IsWarning = false,
    bool IsError = false,
    int DurationMs = 4200);

/// <summary>
/// Aviso HUD estilo Hardware OSD Telemetry (Variante 2C):
/// barra de telemetría superior con LED parpadeante, apertura animada tipo persiana,
/// mapa CAD en vivo de monitores con puertos (DP-1, DP-2, HDMI-1), click-through y sin robar foco.
/// </summary>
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
    private readonly List<FrameworkElement> _syncAnimatedSlots = [];
    private Storyboard? _activeStoryboard;
    private double _totalMs;
    private DateTimeOffset _lastTickUtc;
    private double _remainingMs;
    private IntPtr _hwnd;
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
        var palette = App.Controller.DynamicAccent.CurrentPalette;
        Color accent = request.IsError
            ? Color.FromArgb(255, 239, 68, 68)
            : request.IsWarning
                ? Color.FromArgb(255, 245, 158, 11)
                : request.ConsoleView switch
                {
                    ActiveConsoleView.XboxGameMode => Color.FromArgb(255, 16, 185, 129), // Xbox Emerald
                    ActiveConsoleView.SteamBigPicture => Color.FromArgb(255, 56, 189, 248), // Steam Cyan
                    _ => palette.Accent
                };

        var accentBrush = new SolidColorBrush(accent);

        StatusLed.Background = accentBrush;
        SyncStatusText.Foreground = accentBrush;
        DrainBarFill.Background = accentBrush;

        OsdFrame.BorderBrush = request.IsError
            ? new SolidColorBrush(Color.FromArgb(165, 239, 68, 68))
            : request.IsWarning
                ? new SolidColorBrush(Color.FromArgb(165, 245, 158, 11))
                : new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));

        PlatformLabelText.Text = request.PlatformLabel.ToUpperInvariant();
        SyncStatusText.Text = request.SyncStatusText.ToUpperInvariant();

        if (!string.IsNullOrWhiteSpace(request.ShortcutText))
        {
            ShortcutText.Text = request.ShortcutText.ToUpperInvariant();
            ShortcutText.Visibility = Visibility.Visible;
        }
        else
        {
            ShortcutText.Visibility = Visibility.Collapsed;
        }

        HeadlineText.Text = request.Headline.ToUpperInvariant();
        VideoLabelText.Text = Loc.T("Console.VideoSignalLabel");
        AudioLabelText.Text = Loc.T("Console.AudioOutputLabel");
        VideoSpecText.Text = string.IsNullOrWhiteSpace(request.VideoSpec) ? "—" : request.VideoSpec.ToUpperInvariant();
        AudioSpecText.Text = string.IsNullOrWhiteSpace(request.AudioSpec) ? "—" : request.AudioSpec.ToUpperInvariant();

        BuildCadMonitorMap(request.Monitors);
    }

    private void BuildCadMonitorMap(IReadOnlyList<ConsoleNotificationMonitorSlot> monitors)
    {
        MonitorTopologyPanel.Children.Clear();
        _syncAnimatedSlots.Clear();

        if (monitors.Count == 0)
        {
            TopologyDivider.Visibility = Visibility.Collapsed;
            return;
        }

        TopologyDivider.Visibility = Visibility.Visible;

        foreach (var mon in monitors.Take(4))
        {
            var stack = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom
            };

            double boxW = mon.IsUltrawide ? 64 : (mon.IsPrimary ? 58 : 48);
            double boxH = mon.IsUltrawide ? 34 : (mon.IsPrimary ? 38 : 32);

            (Brush bg, Brush border, Brush fg, double tagOpacity, double borderThick) = mon.State switch
            {
                ConsoleMonitorSlotState.Active => (
                    (Brush)new SolidColorBrush(Color.FromArgb(255, 250, 250, 250)),
                    new SolidColorBrush(Colors.White),
                    new SolidColorBrush(Color.FromArgb(255, 9, 9, 11)),
                    0.72,
                    1.5),
                ConsoleMonitorSlotState.Offline => (
                    new SolidColorBrush(Color.FromArgb(255, 43, 26, 4)),
                    new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
                    new SolidColorBrush(Color.FromArgb(255, 251, 191, 36)),
                    0.90,
                    1.5),
                _ => (
                    new SolidColorBrush(Color.FromArgb(255, 20, 20, 24)),
                    new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                    new SolidColorBrush(Color.FromArgb(92, 255, 255, 255)),
                    0.72,
                    1.0)
            };

            var innerStack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 1
            };

            innerStack.Children.Add(new TextBlock
            {
                Text = mon.ShortName.ToUpperInvariant(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = fg,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            if (!string.IsNullOrWhiteSpace(mon.StatusTag))
            {
                innerStack.Children.Add(new TextBlock
                {
                    Text = mon.StatusTag.ToUpperInvariant(),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 8.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = fg,
                    Opacity = tagOpacity,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            var screenBox = new Border
            {
                Width = boxW,
                Height = boxH,
                CornerRadius = new CornerRadius(2),
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(borderThick),
                Child = innerStack,
                RenderTransform = new TranslateTransform()
            };

            stack.Children.Add(screenBox);

            stack.Children.Add(new TextBlock
            {
                Text = mon.PortLabel.ToUpperInvariant(),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 9,
                CharacterSpacing = 45,
                Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            if (mon.State is ConsoleMonitorSlotState.Active or ConsoleMonitorSlotState.Offline)
            {
                _syncAnimatedSlots.Add(screenBox);
            }

            MonitorTopologyPanel.Children.Add(stack);
        }
    }

    private void PlayEntranceAnimation()
    {
        if (_closed) return;

        _activeStoryboard?.Stop();
        var sb = new Storyboard();
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        // 1. Hardware OSD shutter reveal + crisp vertical snap (320ms)
        var fadeIn = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = easeOut
        };
        Storyboard.SetTarget(fadeIn, OsdFrame);
        Storyboard.SetTargetProperty(fadeIn, "Opacity");
        sb.Children.Add(fadeIn);

        var slideY = new DoubleAnimation
        {
            From = -14.0,
            To = 0.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(320)),
            EasingFunction = easeOut
        };
        Storyboard.SetTarget(slideY, OsdTransform);
        Storyboard.SetTargetProperty(slideY, "TranslateY");
        sb.Children.Add(slideY);

        var scaleY = new DoubleAnimation
        {
            From = 0.84,
            To = 1.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(320)),
            EasingFunction = easeOut
        };
        Storyboard.SetTarget(scaleY, OsdTransform);
        Storyboard.SetTargetProperty(scaleY, "ScaleY");
        sb.Children.Add(scaleY);

        // 2. Status LED crisp double-blink (hardware lock indicator)
        var ledBlink = new DoubleAnimationUsingKeyFrames();
        ledBlink.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(0), Value = 1.0 });
        ledBlink.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(140), Value = 0.18 });
        ledBlink.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(280), Value = 1.0 });
        ledBlink.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(420), Value = 0.18 });
        ledBlink.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(560), Value = 1.0 });
        Storyboard.SetTarget(ledBlink, StatusLed);
        Storyboard.SetTargetProperty(ledBlink, "Opacity");
        sb.Children.Add(ledBlink);

        // 3. Active/offline CAD monitor boxes lock upward into sync
        for (int i = 0; i < _syncAnimatedSlots.Count; i++)
        {
            var slot = _syncAnimatedSlots[i];
            var delay = TimeSpan.FromMilliseconds(120 + i * 55);

            var slotY = new DoubleAnimation
            {
                From = 6.0,
                To = 0.0,
                BeginTime = delay,
                Duration = new Duration(TimeSpan.FromMilliseconds(260)),
                EasingFunction = easeOut
            };
            Storyboard.SetTarget(slotY, slot.RenderTransform);
            Storyboard.SetTargetProperty(slotY, "Y");
            sb.Children.Add(slotY);

            var slotOp = new DoubleAnimation
            {
                From = 0.25,
                To = 1.0,
                BeginTime = delay,
                Duration = new Duration(TimeSpan.FromMilliseconds(240)),
                EasingFunction = easeOut
            };
            Storyboard.SetTarget(slotOp, slot);
            Storyboard.SetTargetProperty(slotOp, "Opacity");
            sb.Children.Add(slotOp);
        }

        _activeStoryboard = sb;
        sb.Begin();
    }

    private void PlayExitAndClose()
    {
        if (_closing || _closed) return;
        _closing = true;
        _timer.Stop();
        _activeStoryboard?.Stop();

        var sb = new Storyboard();
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };

        var fadeOut = new DoubleAnimation
        {
            To = 0.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = easeIn
        };
        Storyboard.SetTarget(fadeOut, OsdFrame);
        Storyboard.SetTargetProperty(fadeOut, "Opacity");
        sb.Children.Add(fadeOut);

        var slideOut = new DoubleAnimation
        {
            To = -10.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = easeIn
        };
        Storyboard.SetTarget(slideOut, OsdTransform);
        Storyboard.SetTargetProperty(slideOut, "TranslateY");
        sb.Children.Add(slideOut);

        sb.Completed += (_, _) =>
        {
            if (!_closed)
            {
                _closed = true;
                try { Close(); } catch { }
            }
        };

        _activeStoryboard = sb;
        sb.Begin();
    }

    private void ConfigureNoActivateTopmostChrome()
    {
        ExtendsContentIntoTitleBar = true;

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
        var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);

        uint winDpi = GetDpiForWindow(_hwnd);
        double scale = RootGrid.XamlRoot?.RasterizationScale is > 0.5 and < 6.0
            ? RootGrid.XamlRoot.RasterizationScale
            : (winDpi >= 96 ? winDpi / 96.0 : 1.0);

        double maxLogicalW = Math.Max(460.0, (displayArea.WorkArea.Width / scale) - 48.0);
        double logicalW = Math.Min(700.0, maxLogicalW);

        RootGrid.Measure(new Size(logicalW - 2.0, double.PositiveInfinity));
        double measuredH = RootGrid.DesiredSize.Height + 10.0;
        double logicalH = measuredH > 100.0 ? Math.Ceiling(measuredH) : 140.0;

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
