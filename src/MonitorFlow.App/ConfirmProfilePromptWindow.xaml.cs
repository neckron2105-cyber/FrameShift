using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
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
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    private const long WS_EX_TOPMOST = 0x00000008L;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const int SW_SHOWNOACTIVATE = 4;
    private const double HoldToConfirmDurationMs = 2000.0;

    private readonly IXInputService _xInputService;
    private readonly ISoundService _soundService;
    private readonly Func<bool> _playSoundsProvider;
    private readonly XInputPromptRequest _request;
    private readonly List<DisplayProfile> _profiles;
    private readonly HashSet<string> _unavailableProfileIds;
    private readonly bool _isPlayStation;
    private readonly bool _autoConfirmOnTimeout;
    private readonly bool _takesFocus;
    private readonly string? _initialActiveProfileId;
    private readonly SolidColorBrush _accent;
    private Storyboard? _windowMotion;
    private Storyboard? _profileMotion;
    private int _currentIndex;

    private readonly TaskCompletionSource<DisplayProfile?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _tickTimer;
    private readonly double _totalTimeoutMs;

    private DateTimeOffset _lastTickUtc;
    private double _remainingTimeoutMs;
    private double _holdElapsedMs;

    private IntPtr _hwnd;
    private IntPtr _anchorReferenceHwnd;
    private int _targetX;
    private int _targetY;
    private int _targetW;
    private int _targetH;
    private bool _waitingForInitialRelease;
    private bool _wasCycleComboDown;
    private bool _wasDpadLeftDown;
    private bool _wasDpadRightDown;
    private bool _completed;
    private bool _windowClosed;
    private DisplayProfile? _selection;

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
        // Xbox controllers can be read in the background. Windows may not deliver native PlayStation input
        // to a window without focus, so with only those connected the selector takes it.
        var slots = xInputService.GetConnectedSlots();
        _takesFocus = !request.AllowGamepadConfirm ||
            (slots.Count > 0 && slots.All(s => s >= XInputService.PlayStationSlotBase));
        _initialActiveProfileId = App.Controller.ProfileApplier.ActiveProfileId;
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
        _accent = new SolidColorBrush(_isPlayStation ? BannerVisuals.Violet : BannerVisuals.Ice);
        if (Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported())
            SystemBackdrop = new DesktopAcrylicBackdrop();

        ConfirmGlyphText.Text = _isPlayStation ? "×" : "A";
        CancelGlyphText.Text = _isPlayStation ? "○" : "B";
        ConfirmGlyphBadge.Background = HoldProgressArc.Stroke = _accent;
        ConfirmButton.Background = BannerVisuals.Gradient(
            BannerVisuals.Tint(_accent.Color, 68), BannerVisuals.Tint(_accent.Color, 32));
        ConfirmButton.BorderBrush = new SolidColorBrush(BannerVisuals.Tint(_accent.Color, 145));
        CancelButtonLabel.Text = Loc.T("Hud.Cancel");
        ConfirmButtonLabel.Text = Loc.T(_autoConfirmOnTimeout || !request.AllowGamepadConfirm
            ? "Hud.SwitchNow" : "Hud.SwitchHold");
        if (!request.AllowGamepadConfirm)
        {
            ConfirmGlyphContainer.Visibility = CancelGlyphBadge.Visibility = Visibility.Collapsed;
            SourceIcon.Glyph = "\uE765";
        }

        int count = _profiles.Count(p => !_unavailableProfileIds.Contains(p.Id));
        Navigation.Visibility = _profiles.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PreviousButton.IsEnabled = NextButton.IsEnabled = count > 1;
        AutomationProperties.SetName(PreviousButton, Loc.T("Hud.Previous"));
        AutomationProperties.SetName(NextButton, Loc.T("Hud.Next"));
        ToolTipService.SetToolTip(PreviousButton, Loc.T("Hud.Previous"));
        ToolTipService.SetToolTip(NextButton, Loc.T(request.AllowGamepadConfirm
            ? (_isPlayStation ? "Hud.HintPsMulti" : "Hud.HintXboxMulti") : "Hud.HintKeyboardMulti"));
        ToolTipService.SetToolTip(ConfirmButton, Loc.T(_autoConfirmOnTimeout
            ? (_isPlayStation ? "Hud.HintAutoCancelPs" : "Hud.HintAutoCancelXbox")
            : !request.AllowGamepadConfirm ? "Hud.HintKeyboardSingle"
            : _isPlayStation ? "Hud.HintPsSingle" : "Hud.HintXboxSingle"));
        BuildProfileMenu();

        RefreshDisplayedProfile();
        ConfigureWindowChromeAndPosition();

        RootGrid.Loaded += (_, _) =>
        {
            FitWindowToContentAndAnchor();
            _windowMotion = BannerVisuals.Transition(OuterFrame, 12);
            if (_takesFocus)
            {
                (_autoConfirmOnTimeout || !IsCurrentProfileSelectable ? CancelButton : ConfirmButton).Focus(FocusState.Programmatic);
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
        _wasDpadLeftDown = initialButtons.HasFlag(XInputButtons.DPadLeft);
        _wasDpadRightDown = initialButtons.HasFlag(XInputButtons.DPadRight);

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _tickTimer.Tick += TickTimer_Tick;
        Closed += (_, _) =>
        {
            _windowClosed = true;
            _completed = true;
            _tickTimer.Stop();
            _profileMotion?.Stop();
            _windowMotion?.Stop();
            // Keep the single-prompt lock until the exit animation has closed this window.
            _tcs.TrySetResult(_selection);
        };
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

        int direction = index > _currentIndex ? 1 : -1;
        _currentIndex = index;
        _remainingTimeoutMs = _totalTimeoutMs;
        ResetHoldState();
        RefreshDisplayedProfile();

        _profileMotion?.Stop();
        _profileMotion = BannerVisuals.Transition(ProfileDetails, 16 * direction, horizontal: true);

        if (playSound && _playSoundsProvider())
        {
            _soundService.Play(AppSoundEffect.ProfileCycle);
        }
    }

    public void ShowTopmost()
    {
        if (_completed || _windowClosed) return;

        if (!_takesFocus && _hwnd != IntPtr.Zero)
        {
            // Keep focus on Steam Big Picture / active game so Steam Input does NOT switch
            // the controller out of Big Picture/XInput mode while the floating selector is visible.
            // Mouse clicks still work because WS_EX_TRANSPARENT is NOT set.
            FitWindowToContentAndAnchor();
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
            SetWindowPos(_hwnd, HWND_TOPMOST, _targetX, _targetY, _targetW, _targetH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            return;
        }

        Activate();
        if (_hwnd != IntPtr.Zero)
        {
            SetWindowPos(_hwnd, HWND_TOPMOST, _targetX, _targetY, _targetW, _targetH, SWP_SHOWWINDOW);
            SetForegroundWindow(_hwnd);
        }
        (_autoConfirmOnTimeout || !IsCurrentProfileSelectable ? CancelButton : ConfirmButton).Focus(FocusState.Programmatic);
    }

    private void PreviousButton_Click(object sender, RoutedEventArgs e) => CycleToPreviousProfile();
    private void NextButton_Click(object sender, RoutedEventArgs e) => CycleToNextProfile();

    private void BuildProfileMenu()
    {
        for (int i = 0; i < _profiles.Count; i++)
        {
            int position = i;
            var profile = _profiles[i];
            bool available = !_unavailableProfileIds.Contains(profile.Id);
            var item = new MenuFlyoutItem
            {
                Text = available ? profile.Name : $"{profile.Name} · {Loc.T("Hud.Unavailable")}",
                IsEnabled = available
            };
            item.Click += (_, _) => SelectProfileIndex(position, playSound: true);
            ProfileMenu.Items.Add(item);
        }
    }

    private void RefreshDisplayedProfile()
    {
        var profile = CurrentProfile;
        bool available = IsCurrentProfileSelectable;
        var tint = available ? _accent : new SolidColorBrush(BannerVisuals.Amber);
        SourceIcon.Foreground = HeaderText.Foreground = tint;
        TimeoutBar.Background = BannerVisuals.Gradient(BannerVisuals.Tint(tint.Color, 130), tint.Color);
        TimeoutScale.ScaleX = 1;
        CountdownText.Text = $"{Math.Ceiling(_remainingTimeoutMs / 1000)} s";
        HeaderText.Text = Loc.T(!available ? "Hud.Unavailable" : _autoConfirmOnTimeout ? "Hud.Auto"
            : !_request.AllowGamepadConfirm || string.IsNullOrWhiteSpace(_request.CustomHeader) ? "Hud.Pick"
            : _isPlayStation ? "Hud.PlayStation" : "Hud.Xbox").ToUpperInvariant();
        ToolTipService.SetToolTip(HeaderText, _request.CustomHeader ?? HeaderText.Text);
        ProfileNameText.Text = profile.Name;
        ToolTipService.SetToolTip(ProfileNameText, profile.Name);
        ProfilePicker.Content = $"{_currentIndex + 1:00} / {_profiles.Count:00}";
        AutomationProperties.SetName(ProfilePicker, $"{Loc.T("Hud.Pick")} · {profile.Name}");
        ConfirmButton.IsEnabled = available;
        AudioSummaryText.Text = !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName)
            ? profile.DefaultAudioDeviceName
            : App.Controller.CurrentAudioDevices.FirstOrDefault(a => a.Id == profile.DefaultAudioDeviceId)?.Name
                ?? Loc.T("Hud.AudioNone");
        ToolTipService.SetToolTip(AudioSummaryText, AudioSummaryText.Text);
        RenderScreens(profile);
        if (RootGrid.IsLoaded) FitWindowToContentAndAnchor();
    }

    private void RenderScreens(DisplayProfile profile)
    {
        Screens.Children.Clear();
        var entries = profile.Monitors.Where(m => m.Action != MonitorAction.Ignore).ToList();
        var primary = entries.FirstOrDefault(m => m.Action == MonitorAction.Enable && m.IsPrimary)
            ?? entries.FirstOrDefault(m => m.Action == MonitorAction.Enable);
        var live = App.Controller.CurrentMonitors.Where(m => m.IsAvailable).ToList();
        IReadOnlyList<MonitorProfileEntry> missing = IsCurrentProfileSelectable
            ? [] : ProfileValidator.GetUnavailableEnabledMonitors(profile, live);
        VideoSummaryText.Foreground = missing.Count > 0 ? new SolidColorBrush(BannerVisuals.Amber)
            : new SolidColorBrush(Color.FromArgb(255, 210, 223, 238));
        if (missing.Count > 0)
            VideoSummaryText.Text = Loc.F("Monitors.ProfileMissingTip",
                string.Join(", ", missing.Select(m => m.MonitorFriendlyName)));
        else if (primary is null)
            VideoSummaryText.Text = Loc.T(entries.Count == 0 ? "Hud.VideoNone" : "Hud.Disconnect");
        else
        {
            var monitor = MonitorMatchResolver.FindMonitorForEntry(primary, live, profile.Monitors);
            bool allow = !App.Controller.Config.Settings.ProtectWindowsDisplaySettings;
            bool mode = allow && primary.OverrideDisplaySettings;
            bool hdr = allow && primary.HdrState != HdrAction.Ignore
                ? primary.HdrState == HdrAction.Enable : monitor?.HdrEnabled == true;
            string spec = BannerVisuals.VideoMode(
                mode ? primary.Width ?? monitor?.Width : monitor?.Width,
                mode ? primary.Height ?? monitor?.Height : monitor?.Height,
                mode ? primary.RefreshRateHz ?? monitor?.RefreshRateHz : monitor?.RefreshRateHz, hdr);
            var name = monitor?.FriendlyName ?? primary.MonitorFriendlyName;
            VideoSummaryText.Text = string.IsNullOrEmpty(spec) ? name : $"{name} · {spec}";
        }
        ToolTipService.SetToolTip(VideoSummaryText, VideoSummaryText.Text);

        // Center the primary panel. Keep the remaining displays in profile order.
        if (primary is not null)
        {
            entries.Remove(primary);
            entries.Insert(entries.Count / 2, primary);
        }
        foreach (var entry in entries)
        {
            var screen = new ProfileScreen { VerticalAlignment = VerticalAlignment.Center };
            screen.SetState(entry.MonitorFriendlyName, _accent.Color, entry.Action == MonitorAction.Enable,
                entry == primary, missing.Contains(entry));
            Screens.Children.Add(screen);
        }
    }

    private void ConfigureWindowChromeAndPosition()
    {
        ExtendsContentIntoTitleBar = true;

        // Capture the foreground window BEFORE creating/activating this prompt so on multi-monitor
        // setups (e.g. Steam Big Picture on Monitor 2) we anchor to the active monitor.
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

        if (!_takesFocus && _hwnd != IntPtr.Zero)
        {
            long exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
        }

        FitWindowToContentAndAnchor();
    }

    private void FitWindowToContentAndAnchor()
    {
        if (_hwnd == IntPtr.Zero || _completed || _windowClosed) return;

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

        // Clamp logical width so even at 250%-300% scaling on a TV the toast fits comfortably
        double maxLogicalW = Math.Max(1.0, (displayArea.WorkArea.Width / scale) - 32.0);
        double logicalW = Math.Min(526.0, maxLogicalW);
        bool compact = logicalW < 440;
        Body.Padding = compact ? new Thickness(10, 12, 10, 13) : new Thickness(20, 15, 20, 16);
        DiagramView.Visibility = Screens.Children.Count == 0 || logicalW < 365 ? Visibility.Collapsed : Visibility.Visible;
        DiagramView.Width = Math.Min(logicalW * 0.35, Screens.Children.Count == 1 ? 120 : 184);
        ProfileNameText.FontSize = compact ? 25 : 31;
        CancelButton.Padding = new Thickness(compact ? 7 : 14, 0, compact ? 7 : 14, 0);
        CancelGlyphBadge.Visibility = compact || !_request.AllowGamepadConfirm ? Visibility.Collapsed : Visibility.Visible;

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
            Finish(selectedProfile: null, playCancelSound: true);
            return;
        }

        // Another rule or the user already changed the profile: the countdown no longer makes sense
        if (_autoConfirmOnTimeout &&
            !string.Equals(App.Controller.ProfileApplier.ActiveProfileId, _initialActiveProfileId, StringComparison.OrdinalIgnoreCase))
        {
            Finish(selectedProfile: null, playCancelSound: false);
            return;
        }

        bool holdingConfirm = false;
        var buttons = _xInputService.GetAnyPressedButtons();

        // Pressing LB+RB+View (or L1+R1+Share on PlayStation) or D-Pad Left/Right cycles profiles!
        bool cycleComboDown = IsCycleComboPressed(buttons);
        bool dpadLeftDown = buttons.HasFlag(XInputButtons.DPadLeft);
        bool dpadRightDown = buttons.HasFlag(XInputButtons.DPadRight);

        if (cycleComboDown && !_wasCycleComboDown && _profiles.Count > 1)
        {
            CycleToNextProfile();
        }
        else if (_request.AllowGamepadConfirm && dpadRightDown && !_wasDpadRightDown && _profiles.Count > 1)
        {
            CycleToNextProfile();
        }
        else if (_request.AllowGamepadConfirm && dpadLeftDown && !_wasDpadLeftDown && _profiles.Count > 1)
        {
            CycleToPreviousProfile();
        }
        _wasCycleComboDown = cycleComboDown;
        _wasDpadLeftDown = dpadLeftDown;
        _wasDpadRightDown = dpadRightDown;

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
                    Finish(selectedProfile: null, playCancelSound: true);
                    return;
                }

                if (buttons.HasFlag(XInputButtons.A) && IsCurrentProfileSelectable)
                {
                    Finish(selectedProfile: CurrentProfile, playCancelSound: false);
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

                    if (_holdElapsedMs >= HoldToConfirmDurationMs)
                    {
                        Finish(selectedProfile: CurrentProfile, playCancelSound: false);
                        return;
                    }
                }
                else
                {
                    ResetHoldState();

                    // B (Xbox) / Circle ○ (PlayStation) cancels immediately with soft chime
                    if (buttons.HasFlag(XInputButtons.B))
                    {
                        Finish(selectedProfile: null, playCancelSound: true);
                        return;
                    }
                }
            }
        }

        if (!holdingConfirm)
        {
            _remainingTimeoutMs = Math.Max(0, _remainingTimeoutMs - deltaMs);
            TimeoutScale.ScaleX = Math.Clamp(_remainingTimeoutMs / _totalTimeoutMs, 0, 1);
            int secsRemaining = (int)Math.Ceiling(_remainingTimeoutMs / 1000.0);
            CountdownText.Text = $"{secsRemaining} s";

            if (_remainingTimeoutMs <= 0)
            {
                if (_autoConfirmOnTimeout &&
                    IsCurrentProfileSelectable &&
                    XInputCoordinator.IsTriggerControllerConnected(_xInputService, _request.TriggerControllerDeviceId, _request.ControllerSlot))
                {
                    Finish(selectedProfile: CurrentProfile, playCancelSound: false);
                }
                else
                {
                    Finish(selectedProfile: null, playCancelSound: false);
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
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsCurrentProfileSelectable) return;
        Finish(selectedProfile: CurrentProfile, playCancelSound: false);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) =>
        Finish(selectedProfile: null, playCancelSound: true);

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            if (IsCurrentProfileSelectable)
            {
                Finish(selectedProfile: CurrentProfile, playCancelSound: false);
            }
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Finish(selectedProfile: null, playCancelSound: true);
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

    private void Finish(DisplayProfile? selectedProfile, bool playCancelSound)
    {
        if (_completed) return;
        _completed = true;
        _tickTimer.Stop();

        if (playCancelSound && _playSoundsProvider())
        {
            _soundService.Play(AppSoundEffect.PromptCancelled);
        }

        _profileMotion?.Stop();
        _selection = selectedProfile;
        RootGrid.IsHitTestVisible = false;
        _windowMotion?.Stop();
        _windowMotion = BannerVisuals.Transition(OuterFrame, 8, onExit: () =>
        {
            if (!_windowClosed) Close();
        });
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
