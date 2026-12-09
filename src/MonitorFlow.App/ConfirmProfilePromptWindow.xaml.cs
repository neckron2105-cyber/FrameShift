using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace MonitorFlow.App;

public sealed partial class ConfirmProfilePromptWindow : Window
{
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const double HoldToConfirmDurationMs = 2000.0;

    private readonly IXInputService _xInputService;
    private readonly ISoundService _soundService;
    private readonly Func<bool> _playSoundsProvider;
    private readonly XInputPromptRequest _request;
    private readonly List<DisplayProfile> _profiles;
    private readonly HashSet<string> _unavailableProfileIds;
    private readonly bool _isPlayStation;
    private readonly bool _autoConfirmOnTimeout;
    private int _currentIndex;

    private readonly TaskCompletionSource<DisplayProfile?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _tickTimer;
    private readonly double _totalTimeoutMs;

    private DateTimeOffset _lastTickUtc;
    private double _remainingTimeoutMs;
    private double _holdElapsedMs;

    private IntPtr _hwnd;
    private int _targetX;
    private int _targetY;
    private int _targetW;
    private int _targetH;
    private bool _waitingForInitialRelease;
    private bool _wasCycleComboDown;
    private bool _completed;

    public Task<DisplayProfile?> ResultTask => _tcs.Task;
    public DisplayProfile CurrentProfile => _profiles[_currentIndex];

    public ConfirmProfilePromptWindow(
        IXInputService xInputService,
        ISoundService soundService,
        Func<bool> playSoundsProvider,
        XInputPromptRequest request)
    {
        _xInputService = xInputService;
        _soundService = soundService;
        _playSoundsProvider = playSoundsProvider;
        _request = request;
        _isPlayStation = request.GlyphStyle == ControllerGlyphStyle.PlayStation;
        _autoConfirmOnTimeout = request.AutoConfirmOnTimeout;
        _totalTimeoutMs = Math.Clamp(request.TimeoutSeconds, 3, 60) * 1000.0;
        _remainingTimeoutMs = _totalTimeoutMs;
        _lastTickUtc = DateTimeOffset.UtcNow;

        _profiles = request.AvailableProfiles is { Count: > 0 }
            ? request.AvailableProfiles.ToList()
            : [request.TargetProfile];

        _unavailableProfileIds = request.UnavailableProfileIds is not null
            ? new HashSet<string>(request.UnavailableProfileIds, StringComparer.OrdinalIgnoreCase)
            : ProfileValidator.GetUnavailableProfileIds(_profiles, App.Controller.CurrentMonitors);

        _currentIndex = _profiles.FindIndex(p => string.Equals(p.Id, request.TargetProfile.Id, StringComparison.OrdinalIgnoreCase));
        if (_currentIndex < 0)
        {
            _profiles.Insert(0, request.TargetProfile);
            _currentIndex = 0;
        }

        // If the requested initial profile has an offline/missing monitor, skip straight to the first available profile
        if (_unavailableProfileIds.Contains(_profiles[_currentIndex].Id))
        {
            int fallbackIdx = ProfileValidator.FindNextSelectableProfileIndex(_profiles, _currentIndex, direction: +1, _unavailableProfileIds);
            if (fallbackIdx >= 0)
            {
                _currentIndex = fallbackIdx;
            }
        }

        InitializeComponent();
        OuterFrame.RequestedTheme = App.Controller.ThemeService.EffectiveElementTheme;

        int selectableCount = _profiles.Count(p => !_unavailableProfileIds.Contains(p.Id));

        // Adapt button glyphs to Xbox (A / B) or PlayStation (✕ / ○)
        ConfirmGlyphText.Text = _isPlayStation ? "✕" : "A";
        CancelGlyphText.Text = _isPlayStation ? "○" : "B";
        CancelButtonLabel.Text = _autoConfirmOnTimeout ? Loc.T("Hud.CancelSwitch") : Loc.T("Hud.Cancel");

        if (_autoConfirmOnTimeout)
        {
            ConfirmButtonLabel.Text = Loc.T("Hud.SwitchNow");
            CancelButton.BorderBrush = new SolidColorBrush(Color.FromArgb(200, 245, 158, 11));
            ShortcutHintText.Text = _isPlayStation ? Loc.T("Hud.HintAutoCancelPs") : Loc.T("Hud.HintAutoCancelXbox");
        }
        else if (!request.AllowGamepadConfirm)
        {
            ConfirmButtonLabel.Text = Loc.T("Hud.SwitchNow");
            ConfirmGlyphContainer.Visibility = Visibility.Collapsed;
            ShortcutHintText.Text = selectableCount > 1 ? Loc.T("Hud.HintKeyboardMulti") : Loc.T("Hud.HintKeyboardSingle");
        }
        else
        {
            ConfirmButtonLabel.Text = Loc.T("Hud.SwitchHold");
            ShortcutHintText.Text = selectableCount > 1
                ? (_isPlayStation ? Loc.T("Hud.HintPsMulti") : Loc.T("Hud.HintXboxMulti"))
                : (_isPlayStation ? Loc.T("Hud.HintPsSingle") : Loc.T("Hud.HintXboxSingle"));
        }

        RefreshDisplayedProfile();
        ConfigureWindowChromeAndPosition();

        RootGrid.Loaded += (_, _) =>
        {
            FitWindowToContentAndAnchor();
            if (_autoConfirmOnTimeout)
            {
                CancelButton.Focus(FocusState.Programmatic);
            }
            else
            {
                ConfirmButton.Focus(FocusState.Programmatic);
            }
            if (RootGrid.XamlRoot is not null)
            {
                RootGrid.XamlRoot.Changed += (_, _) => FitWindowToContentAndAnchor();
            }
        };

        var initialButtons = _xInputService.GetAnyPressedButtons();
        _waitingForInitialRelease = request.AllowGamepadConfirm &&
            (initialButtons & (XInputButtons.A | XInputButtons.B)) != 0;
        _wasCycleComboDown = IsCycleComboPressed(initialButtons);

        Closed += (_, _) => Finish(selectedProfile: null, playCancelSound: false, closeWindow: false);

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _tickTimer.Tick += TickTimer_Tick;
        _tickTimer.Start();
    }

    private bool IsCurrentProfileSelectable =>
        _profiles.Count > 0 && !_unavailableProfileIds.Contains(CurrentProfile.Id);

    public void CycleToNextProfile()
    {
        if (_completed || _profiles.Count <= 1) return;

        int next = ProfileValidator.FindNextSelectableProfileIndex(_profiles, _currentIndex, direction: +1, _unavailableProfileIds);
        if (next >= 0 && next != _currentIndex)
        {
            SelectProfileIndex(next, playSound: true);
        }
    }

    public void CycleToPreviousProfile()
    {
        if (_completed || _profiles.Count <= 1) return;

        int prev = ProfileValidator.FindNextSelectableProfileIndex(_profiles, _currentIndex, direction: -1, _unavailableProfileIds);
        if (prev >= 0 && prev != _currentIndex)
        {
            SelectProfileIndex(prev, playSound: true);
        }
    }

    private void SelectProfileIndex(int index, bool playSound)
    {
        if (_completed || index < 0 || index >= _profiles.Count || index == _currentIndex) return;
        if (_unavailableProfileIds.Contains(_profiles[index].Id)) return;

        _currentIndex = index;
        _remainingTimeoutMs = _totalTimeoutMs;
        ResetHoldState();
        RefreshDisplayedProfile();

        if (playSound && _playSoundsProvider())
        {
            _soundService.Play(AppSoundEffect.ProfileCycle);
        }
    }

    public void ShowTopmost()
    {
        Activate();
        if (_hwnd != IntPtr.Zero)
        {
            SetWindowPos(_hwnd, HWND_TOPMOST, _targetX, _targetY, _targetW, _targetH, SWP_SHOWWINDOW);
            SetForegroundWindow(_hwnd);
        }
        ConfirmButton.Focus(FocusState.Programmatic);
    }

    private void RefreshDisplayedProfile()
    {
        RenderProfileTabs();
        RenderMiniMonitorDiagram(CurrentProfile);

        var profile = CurrentProfile;
        ConfirmButton.IsEnabled = IsCurrentProfileSelectable;
        AudioSummaryText.Text = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName)
            ? Loc.F("Hud.AudioPrefix", profile.DefaultAudioDeviceName)
            : Loc.T("Hud.AudioNone");

        if (RootGrid.IsLoaded)
        {
            FitWindowToContentAndAnchor();
        }
    }

    private void RenderProfileTabs()
    {
        ProfileTabsPanel.Children.Clear();
        var palette = App.Controller.DynamicAccent.CurrentPalette;

        var liveMonitors = App.Controller.CurrentMonitors;

        for (int i = 0; i < _profiles.Count; i++)
        {
            int capturedIdx = i;
            var prof = _profiles[i];
            bool isUnavailable = _unavailableProfileIds.Contains(prof.Id);
            bool isSelected = i == _currentIndex && !isUnavailable;

            var tab = new Button
            {
                Content = isUnavailable ? $"{prof.Name} ⚠" : prof.Name,
                IsEnabled = !isUnavailable,
                Opacity = isUnavailable ? 0.45 : 1.0,
                FontSize = 12,
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
                Padding = new Thickness(10, 4, 10, 4),
                MinHeight = 0,
                MinWidth = 0,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(isSelected
                    ? palette.AccentSoft
                    : Colors.Transparent),
                BorderBrush = new SolidColorBrush(isSelected
                    ? palette.AccentBorder
                    : isUnavailable
                        ? Color.FromArgb(95, 245, 158, 11)
                        : Colors.Transparent),
                BorderThickness = new Thickness(1),
                Foreground = isSelected
                    ? (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
                    : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            };

            if (isUnavailable)
            {
                var missing = ProfileValidator.GetUnavailableEnabledMonitors(prof, liveMonitors);
                if (missing.Count > 0)
                {
                    string missingNames = string.Join(", ", missing.Select(e =>
                        string.IsNullOrWhiteSpace(e.MonitorFriendlyName) ? e.MonitorId : e.MonitorFriendlyName));
                    ToolTipService.SetToolTip(tab, Loc.F("Monitors.ProfileMissingTip", missingNames));
                }
            }
            else
            {
                tab.Click += (_, _) => SelectProfileIndex(capturedIdx, playSound: true);
            }

            ProfileTabsPanel.Children.Add(tab);
        }
    }

    private void RenderMiniMonitorDiagram(DisplayProfile profile)
    {
        MiniDiagramGrid.Children.Clear();
        MiniDiagramGrid.ColumnDefinitions.Clear();
        var palette = App.Controller.DynamicAccent.CurrentPalette;

        var monitors = profile.Monitors
            .Where(m => m.Action != MonitorAction.Ignore)
            .OrderByDescending(m => m.Action == MonitorAction.Enable && m.IsPrimary)
            .ThenByDescending(m => m.Action == MonitorAction.Enable)
            .ToList();

        if (monitors.Count == 0)
        {
            MiniDiagramGrid.Children.Add(new TextBlock
            {
                Text = Loc.F("Hud.NoDisplayChanges", profile.Name),
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        bool isLight = App.Controller.ThemeService.IsLightTheme;
        var availableLive = App.Controller.CurrentMonitors.Where(l => l.IsAvailable).ToList();

        for (int i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            bool active = m.Action == MonitorAction.Enable;
            bool primary = active && m.IsPrimary;
            bool isPhysicallyUnavailable = active &&
                MonitorMatchResolver.FindMonitorForEntry(m, availableLive, profile.Monitors) is null;

            MiniDiagramGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(primary ? 1.35 : 1.0, GridUnitType.Star)
            });

            var card = new Border
            {
                Height = 56,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Background = new SolidColorBrush(isPhysicallyUnavailable
                    ? Color.FromArgb(isLight ? (byte)28 : (byte)34, 245, 158, 11)
                    : primary
                        ? Color.FromArgb(isLight ? (byte)30 : (byte)40, palette.Accent.R, palette.Accent.G, palette.Accent.B)
                        : active
                            ? (isLight ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 26, 29, 36))
                            : (isLight ? Color.FromArgb(255, 241, 245, 249) : Color.FromArgb(255, 19, 21, 25))),
                BorderBrush = new SolidColorBrush(isPhysicallyUnavailable
                    ? Color.FromArgb(215, 245, 158, 11)
                    : primary
                        ? palette.Accent
                        : active
                            ? (isLight ? Color.FromArgb(255, 203, 213, 225) : Color.FromArgb(255, 75, 85, 99))
                            : (isLight ? Color.FromArgb(255, 226, 232, 240) : Color.FromArgb(255, 43, 48, 58))),
                BorderThickness = new Thickness(primary || isPhysicallyUnavailable ? 1.5 : 1.0),
                Opacity = active ? 1.0 : 0.5
            };

            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 2
            };

            string shortName = string.IsNullOrWhiteSpace(m.MonitorFriendlyName) ? "Display" : m.MonitorFriendlyName;
            stack.Children.Add(new TextBlock
            {
                Text = isPhysicallyUnavailable ? $"⚠ {shortName}" : (primary ? $"{shortName} ★" : shortName),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = active
                    ? (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
                    : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            stack.Children.Add(new TextBlock
            {
                Text = isPhysicallyUnavailable
                    ? Loc.T("Hud.Unavailable")
                    : (primary ? Loc.T("Hud.Primary") : (active ? Loc.T("Hud.Active") : Loc.T("Hud.Standby"))),
                FontSize = 10,
                Foreground = isPhysicallyUnavailable
                    ? new SolidColorBrush(Color.FromArgb(255, 245, 158, 11))
                    : primary
                        ? new SolidColorBrush(palette.AccentText)
                        : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                HorizontalAlignment = HorizontalAlignment.Center
            });

            card.Child = stack;
            Grid.SetColumn(card, i);
            MiniDiagramGrid.Children.Add(card);
        }
    }

    private void ConfigureWindowChromeAndPosition()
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

        FitWindowToContentAndAnchor();
    }

    private void FitWindowToContentAndAnchor()
    {
        if (_hwnd == IntPtr.Zero || _completed) return;

        WindowId windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);

        uint winDpi = GetDpiForWindow(_hwnd);
        double scale = RootGrid.XamlRoot?.RasterizationScale is > 0.5 and < 6.0
            ? RootGrid.XamlRoot.RasterizationScale
            : (winDpi >= 96 ? winDpi / 96.0 : 1.0);

        // Clamp logical width so even at 250%-300% scaling on a TV the toast fits comfortably
        double maxLogicalW = Math.Max(340.0, (displayArea.WorkArea.Width / scale) - 32.0);
        double logicalW = Math.Min(466.0, maxLogicalW);

        // Measure the exact XAML height (note: use appWindow.Resize, NOT ResizeClient, because
        // ResizeClient adds ~31px of hidden SM_CYCAPTION when ExtendsContentIntoTitleBar = true!)
        RootGrid.Measure(new Size(logicalW - 2.0, double.PositiveInfinity));
        double measuredH = RootGrid.DesiredSize.Height + 2.0;
        double logicalH = measuredH > 80.0 ? Math.Ceiling(measuredH) : 210.0;

        int outerW = (int)Math.Round(logicalW * scale);
        int outerH = (int)Math.Round(logicalH * scale);

        appWindow.Resize(new SizeInt32(outerW, outerH));
        _targetW = outerW;
        _targetH = outerH;

        int margin = (int)Math.Round(18 * scale);
        _targetX = Math.Max(displayArea.WorkArea.X, displayArea.WorkArea.X + displayArea.WorkArea.Width - _targetW - margin);
        _targetY = Math.Max(displayArea.WorkArea.Y, displayArea.WorkArea.Y + displayArea.WorkArea.Height - _targetH - margin);
        appWindow.Move(new PointInt32(_targetX, _targetY));
    }

    private static bool IsCycleComboPressed(XInputButtons buttons) =>
        buttons.HasFlag(XInputButtons.LeftShoulder) &&
        buttons.HasFlag(XInputButtons.RightShoulder) &&
        buttons.HasFlag(XInputButtons.Back);

    private void UpdateRadialHoldArc(double fraction)
    {
        fraction = Math.Clamp(fraction, 0.0, 1.0);
        if (fraction <= 0.005)
        {
            HoldProgressArc.Visibility = Visibility.Collapsed;
            HoldProgressArc.Data = null;
            return;
        }

        // Clockwise arc around center (14, 14) with radius 12.6 inside 28x28 grid
        const double cx = 14.0;
        const double cy = 14.0;
        const double r = 12.6;

        double clamped = Math.Min(fraction, 0.999);
        double angleRad = (clamped * 2.0 * Math.PI) - (Math.PI / 2.0);

        var startPt = new Point(cx, cy - r);
        var endPt = new Point(cx + r * Math.Cos(angleRad), cy + r * Math.Sin(angleRad));

        var figure = new PathFigure
        {
            StartPoint = startPt,
            IsClosed = false,
            IsFilled = false
        };

        figure.Segments.Add(new ArcSegment
        {
            Point = endPt,
            Size = new Size(r, r),
            IsLargeArc = clamped > 0.5,
            SweepDirection = SweepDirection.Clockwise
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        HoldProgressArc.Data = geometry;
        HoldProgressArc.Visibility = Visibility.Visible;
    }

    private void TickTimer_Tick(object? sender, object e)
    {
        if (_completed) return;

        var now = DateTimeOffset.UtcNow;
        double deltaMs = Math.Clamp((now - _lastTickUtc).TotalMilliseconds, 0, 250);
        _lastTickUtc = now;

        // If the specific controller that triggered the auto-switch countdown disconnects mid-countdown
        // (even while another controller remains connected), cancel immediately and close the overlay!
        if (_autoConfirmOnTimeout &&
            !XInputCoordinator.IsTriggerControllerConnected(_xInputService, _request.TriggerControllerDeviceId, _request.ControllerSlot))
        {
            Finish(selectedProfile: null, playCancelSound: true, closeWindow: true);
            return;
        }

        bool holdingConfirm = false;
        var buttons = _xInputService.GetAnyPressedButtons();

        // Pressing LB+RB+View (or L1+R1+Share on PlayStation) cycles to the next profile tab!
        bool cycleComboDown = IsCycleComboPressed(buttons);
        if (cycleComboDown && !_wasCycleComboDown && _profiles.Count > 1)
        {
            CycleToNextProfile();
        }
        _wasCycleComboDown = cycleComboDown;

        if (_request.AllowGamepadConfirm)
        {
            if (_waitingForInitialRelease)
            {
                if ((buttons & (XInputButtons.A | XInputButtons.B)) == 0)
                {
                    _waitingForInitialRelease = false;
                }
            }
            else if (_autoConfirmOnTimeout)
            {
                // Auto-switch countdown mode: B / ○ cancels immediately; A / ✕ applies immediately without waiting
                if (buttons.HasFlag(XInputButtons.B))
                {
                    Finish(selectedProfile: null, playCancelSound: true, closeWindow: true);
                    return;
                }

                if (buttons.HasFlag(XInputButtons.A) && IsCurrentProfileSelectable)
                {
                    Finish(selectedProfile: CurrentProfile, playCancelSound: false, closeWindow: true);
                    return;
                }
            }
            else
            {
                // ONLY A (Xbox) / Cross ✕ (PlayStation) confirms — held for 2.0 seconds (only when profile is available)
                if (buttons.HasFlag(XInputButtons.A) && IsCurrentProfileSelectable)
                {
                    holdingConfirm = true;
                    _holdElapsedMs += deltaMs;
                    double fraction = Math.Clamp(_holdElapsedMs / HoldToConfirmDurationMs, 0.0, 1.0);
                    UpdateRadialHoldArc(fraction);

                    double secsLeft = Math.Max(0, (HoldToConfirmDurationMs - _holdElapsedMs) / 1000.0);
                    ConfirmButtonLabel.Text = Loc.F("Hud.Confirming", secsLeft);
                    ConfirmButton.BorderBrush = new SolidColorBrush(App.Controller.DynamicAccent.CurrentPalette.Accent);

                    if (_holdElapsedMs >= HoldToConfirmDurationMs)
                    {
                        Finish(selectedProfile: CurrentProfile, playCancelSound: false, closeWindow: true);
                        return;
                    }
                }
                else
                {
                    ResetHoldState();

                    // B (Xbox) / Circle ○ (PlayStation) cancels immediately with soft chime
                    if (buttons.HasFlag(XInputButtons.B))
                    {
                        Finish(selectedProfile: null, playCancelSound: true, closeWindow: true);
                        return;
                    }
                }
            }
        }

        if (!holdingConfirm)
        {
            _remainingTimeoutMs = Math.Max(0, _remainingTimeoutMs - deltaMs);
            TimeoutProgressBar.Value = Math.Clamp((_remainingTimeoutMs / _totalTimeoutMs) * 100.0, 0, 100);
            int secsRemaining = (int)Math.Ceiling(_remainingTimeoutMs / 1000.0);
            CountdownText.Text = _autoConfirmOnTimeout ? $"→ {secsRemaining}s" : $"{secsRemaining}s";

            if (_remainingTimeoutMs <= 0)
            {
                if (_autoConfirmOnTimeout &&
                    IsCurrentProfileSelectable &&
                    XInputCoordinator.IsTriggerControllerConnected(_xInputService, _request.TriggerControllerDeviceId, _request.ControllerSlot))
                {
                    Finish(selectedProfile: CurrentProfile, playCancelSound: false, closeWindow: true);
                }
                else
                {
                    Finish(selectedProfile: null, playCancelSound: false, closeWindow: true);
                }
            }
        }
    }

    private void ResetHoldState()
    {
        if (_holdElapsedMs <= 0) return;

        _holdElapsedMs = 0;
        UpdateRadialHoldArc(0);
        ConfirmButtonLabel.Text = _request.AllowGamepadConfirm ? Loc.T("Hud.SwitchHold") : Loc.T("Hud.SwitchNow");
        ConfirmButton.BorderBrush = (Brush)Application.Current.Resources["GraphiteBorderBrush"];
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsCurrentProfileSelectable) return;
        Finish(selectedProfile: CurrentProfile, playCancelSound: false, closeWindow: true);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) =>
        Finish(selectedProfile: null, playCancelSound: true, closeWindow: true);

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            if (IsCurrentProfileSelectable)
            {
                Finish(selectedProfile: CurrentProfile, playCancelSound: false, closeWindow: true);
            }
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Finish(selectedProfile: null, playCancelSound: true, closeWindow: true);
        }
        else if (e.Key is VirtualKey.Right or VirtualKey.Tab)
        {
            e.Handled = true;
            CycleToNextProfile();
        }
        else if (e.Key == VirtualKey.Left)
        {
            e.Handled = true;
            CycleToPreviousProfile();
        }
    }

    private void Finish(DisplayProfile? selectedProfile, bool playCancelSound, bool closeWindow)
    {
        if (_completed) return;
        _completed = true;
        _tickTimer.Stop();

        if (playCancelSound && _playSoundsProvider())
        {
            _soundService.Play(AppSoundEffect.PromptCancelled);
        }

        _tcs.TrySetResult(selectedProfile);

        if (closeWindow)
        {
            try { Close(); } catch { }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
