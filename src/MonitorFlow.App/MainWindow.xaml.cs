using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MonitorFlow.App.Pages;
using MonitorFlow.App.Services;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace MonitorFlow.App;

public sealed class WindowClosingEventArgs : EventArgs
{
    public bool Cancel { get; set; }
}

public sealed partial class MainWindow : Window
{
    private readonly AppWindow _appWindow;
    private string _activeNavTag = "monitors";
    private string? _lastToastKey;
    private DateTimeOffset _lastToastUtc = DateTimeOffset.MinValue;

    public event EventHandler<WindowClosingEventArgs>? ClosingRequested;

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        App.MainWindowHandle = hwnd;
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        _appWindow.Title = "FrameShift";
        _appWindow.Resize(new SizeInt32(1200, 790));
        if (_appWindow.Presenter is OverlappedPresenter overlapped)
        {
            overlapped.PreferredMinimumWidth = 880;
            overlapped.PreferredMinimumHeight = 620;
        }

        // Style window caption buttons cleanly for Graphite Pro dark bar
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            var tb = _appWindow.TitleBar;
            tb.ButtonBackgroundColor = Colors.Transparent;
            tb.ButtonInactiveBackgroundColor = Colors.Transparent;
            tb.ButtonForegroundColor = Color.FromArgb(255, 229, 231, 235);
            tb.ButtonHoverBackgroundColor = Color.FromArgb(255, 38, 42, 51);
            tb.ButtonHoverForegroundColor = Colors.White;
            tb.ButtonPressedBackgroundColor = Color.FromArgb(255, 48, 53, 64);
        }

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FrameShift.ico");
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }

        string logoPngPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FrameShiftLogo.png");
        if (File.Exists(logoPngPath))
        {
            TitleLogoImage.Source = new BitmapImage(new Uri(logoPngPath));
        }

        PopulateShellIcons();

        _appWindow.Closing += AppWindow_Closing;

        App.Controller.StateChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateHeaderStatus);
        App.Controller.ThemeService.ThemeChanged += (_, isLight) => DispatcherQueue.TryEnqueue(() => ApplyWindowTheme(isLight));
        Loc.LanguageChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyLocalizationAndReloadPage);

        App.Controller.ProfileApplier.ProfileApplied += (_, args) =>
        {
            var severity = !args.Success
                ? InfoBarSeverity.Error
                : args.HasWarning
                    ? InfoBarSeverity.Warning
                    : InfoBarSeverity.Success;

            string title = !args.Success
                ? Loc.T("Shell.ProfileApplyFailedTitle")
                : args.HasWarning
                    ? Loc.T("Shell.ProfileAppliedWarningTitle")
                    : Loc.T("Shell.ProfileAppliedTitle");

            ShowToast(severity, args.Summary, title);
        };

        ApplyWindowTheme(App.Controller.ThemeService.IsLightTheme);
        ApplyNavigationLabels();
        UpdateHeaderStatus();
        NavigateToTag("monitors");

        if (App.Controller.ConfigLoadWarning is { } warning)
        {
            ShowToast(InfoBarSeverity.Warning, warning.Message, warning.Title, staysOpen: true);
        }
    }

    private void ApplyWindowTheme(bool isLight)
    {
        RootShellGrid.RequestedTheme = isLight ? ElementTheme.Light : ElementTheme.Dark;

        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            var tb = _appWindow.TitleBar;
            tb.ButtonBackgroundColor = Colors.Transparent;
            tb.ButtonInactiveBackgroundColor = Colors.Transparent;
            if (isLight)
            {
                tb.ButtonForegroundColor = Color.FromArgb(255, 31, 41, 55);
                tb.ButtonHoverBackgroundColor = Color.FromArgb(255, 226, 232, 240);
                tb.ButtonHoverForegroundColor = Color.FromArgb(255, 17, 24, 39);
                tb.ButtonPressedBackgroundColor = Color.FromArgb(255, 203, 213, 225);
            }
            else
            {
                tb.ButtonForegroundColor = Color.FromArgb(255, 229, 231, 235);
                tb.ButtonHoverBackgroundColor = Color.FromArgb(255, 38, 42, 51);
                tb.ButtonHoverForegroundColor = Colors.White;
                tb.ButtonPressedBackgroundColor = Color.FromArgb(255, 48, 53, 64);
            }
        }

        UpdateHeaderStatus();
        UpdateSidebarSelectionVisuals();
    }

    private void PopulateShellIcons()
    {
        NavMonitorsIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Monitors, 18);
        NavProfilesIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Profiles, 18);
        NavRulesIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Rules, 18);
        NavActivityIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Activity, 18);
        NavSettingsIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Settings, 18);
        TitleXInputIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 15);
        SidebarAudioIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Audio, 13);
    }

    private void ApplyNavigationLabels()
    {
        NavMonitorsLabel.Text = Loc.T("Nav.Monitors");
        NavProfilesLabel.Text = Loc.T("Nav.Profiles");
        NavRulesLabel.Text = Loc.T("Nav.Rules");
        NavActivityLabel.Text = Loc.T("Nav.Activity");
        NavSettingsLabel.Text = Loc.T("Nav.Settings");
        SidebarProfileHeaderText.Text = Loc.T("Shell.ActiveProfile");
        SidebarAudioHeaderText.Text = Loc.T("Shell.Audio");
    }

    private void ApplyLocalizationAndReloadPage()
    {
        ApplyNavigationLabels();
        UpdateHeaderStatus();
        var currentPage = ContentFrame.CurrentSourcePageType;
        if (currentPage is not null)
        {
            ContentFrame.Navigate(currentPage);
        }
    }

    public void ShowToast(InfoBarSeverity severity, string message, string? title = null, bool staysOpen = false)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => ShowToast(severity, message, title, staysOpen));
            return;
        }

        // Deduplicate rapid identical notifications (prevents double banners!)
        string key = $"{severity}|{message.Trim()}";
        var now = DateTimeOffset.UtcNow;
        if (string.Equals(_lastToastKey, key, StringComparison.OrdinalIgnoreCase) &&
            (now - _lastToastUtc).TotalMilliseconds < 900)
        {
            return;
        }
        _lastToastKey = key;
        _lastToastUtc = now;

        // Keep at most 2 floating toasts stacked cleanly in the corner
        while (ToastHostPanel.Children.Count >= 2)
        {
            ToastHostPanel.Children.RemoveAt(0);
        }

        var palette = App.Controller.DynamicAccent.CurrentPalette;
        (Color accentColor, string glyph) = severity switch
        {
            InfoBarSeverity.Success => (Color.FromArgb(255, 34, 197, 94), "\uE73E"),
            InfoBarSeverity.Warning => (Color.FromArgb(255, 245, 158, 11), "\uE7BA"),
            InfoBarSeverity.Error => (Color.FromArgb(255, 239, 68, 68), "\uEA39"),
            _ => (palette.Accent, "\uE946")
        };

        var card = new Border
        {
            MinWidth = 280,
            MaxWidth = 390,
            Background = (Brush)Application.Current.Resources["GraphiteToastBgBrush"],
            BorderBrush = (Brush)Application.Current.Resources["GraphiteToastBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10)
        };

        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rail = new Border
        {
            CornerRadius = new CornerRadius(9, 0, 0, 9),
            Background = new SolidColorBrush(accentColor)
        };
        Grid.SetColumn(rail, 0);
        shell.Children.Add(rail);

        var contentGrid = new Grid
        {
            Padding = new Thickness(12, 10, 10, 10),
            ColumnSpacing = 10
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconCircle = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(36, accentColor.R, accentColor.G, accentColor.B)),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 0, 0),
            Child = new FontIcon
            {
                Glyph = glyph,
                FontSize = 11.5,
                Foreground = new SolidColorBrush(accentColor),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(iconCircle, 0);
        contentGrid.Children.Add(iconCircle);

        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(title))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
            });
        }
        textStack.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources[string.IsNullOrWhiteSpace(title)
                ? "GraphitePrimaryTextBrush"
                : "GraphiteMutedTextBrush"],
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetColumn(textStack, 1);
        contentGrid.Children.Add(textStack);

        var timer = new DispatcherTimer
        {
            Interval = severity is InfoBarSeverity.Warning or InfoBarSeverity.Error
                ? TimeSpan.FromSeconds(5.5)
                : TimeSpan.FromSeconds(3.5)
        };

        void Dismiss()
        {
            timer.Stop();
            ToastHostPanel.Children.Remove(card);
        }

        timer.Tick += (_, _) => Dismiss();

        var closeBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 10, Foreground = new SolidColorBrush(Color.FromArgb(255, 139, 148, 166)) },
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(5),
            MinWidth = 0,
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Top
        };
        closeBtn.Click += (_, _) => Dismiss();
        Grid.SetColumn(closeBtn, 2);
        contentGrid.Children.Add(closeBtn);

        Grid.SetColumn(contentGrid, 1);
        shell.Children.Add(contentGrid);
        card.Child = shell;

        ToastHostPanel.Children.Add(card);
        if (!staysOpen) timer.Start();
    }

    public void HideToTray()
    {
        _appWindow.Hide();
    }

    public void RestoreFromTray()
    {
        _appWindow.Show();
        Activate();
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        var cancelArgs = new WindowClosingEventArgs();
        ClosingRequested?.Invoke(this, cancelArgs);
        if (cancelArgs.Cancel)
        {
            args.Cancel = true;
        }
    }

    private void UpdateHeaderStatus()
    {
        var palette = App.Controller.DynamicAccent.CurrentPalette;
        bool isLight = App.Controller.ThemeService.IsLightTheme;
        bool enabled = App.Controller.Config.Settings.AutomationEnabled;
        AutomationBadgeText.Text = enabled ? Loc.T("Shell.AutomationActive") : Loc.T("Shell.AutomationPaused");
        AutomationStatusDot.Fill = new SolidColorBrush(enabled
            ? palette.Accent
            : Color.FromArgb(255, 245, 158, 11));
        AutomationBadgeText.Foreground = new SolidColorBrush(enabled
            ? (isLight ? Color.FromArgb(255, 51, 65, 85) : Color.FromArgb(255, 180, 190, 206))
            : Color.FromArgb(255, 217, 119, 6));

        var consoleView = App.Controller.GamingModeCoordinator.CurrentView;
        bool xinputEnabled = App.Controller.Config.XInputTrigger.IsEnabled;
        int connectedPads = App.Controller.XInputCoordinator.ConnectedControllerCount;
        if (consoleView == MonitorFlow.Core.Services.ActiveConsoleView.SteamBigPicture)
        {
            TitleXInputText.Text = "Steam Big Picture";
        }
        else if (consoleView == MonitorFlow.Core.Services.ActiveConsoleView.XboxGameMode)
        {
            TitleXInputText.Text = "Xbox Game Mode";
        }
        else
        {
            TitleXInputText.Text = !xinputEnabled
                ? Loc.T("Shell.ControllerOff")
                : connectedPads > 0
                    ? Loc.F("Shell.ControllerConnected", connectedPads)
                    : Loc.T("Shell.ControllerReady");
        }

        // Update anchored sidebar live telemetry
        var activeProfile = App.Controller.Config.Profiles.FirstOrDefault(p =>
            string.Equals(p.Id, App.Controller.ProfileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase));
        SidebarActiveProfileText.Text = activeProfile?.Name ?? Loc.T("Shell.FreeState");
        SidebarProfileDot.Fill = new SolidColorBrush(activeProfile is not null
            ? palette.Accent
            : Color.FromArgb(255, 100, 112, 132));

        var defaultAudio = App.Controller.CurrentAudioDevices.FirstOrDefault(a => a.IsDefault);
        SidebarAudioText.Text = defaultAudio?.Name ?? Loc.T("Shell.NoAudio");
    }

    private void SidebarNavButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag)
        {
            NavigateToTag(tag);
        }
    }

    private void NavigateToTag(string tag)
    {
        _activeNavTag = tag;
        UpdateSidebarSelectionVisuals();

        Type pageType = tag switch
        {
            "monitors" => typeof(MonitorsPage),
            "profiles" => typeof(ProfilesPage),
            "rules" => typeof(RulesPage),
            "activity" => typeof(ActivityPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(MonitorsPage)
        };

        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
        }
    }

    private void UpdateSidebarSelectionVisuals()
    {
        var selectedBg = (Brush)Application.Current.Resources["NavigationViewItemBackgroundSelected"];
        var transparent = new SolidColorBrush(Colors.Transparent);

        (Button Btn, Border Pill, TextBlock Label, string Tag)[] items =
        [
            (NavMonitorsBtn, NavMonitorsPill, NavMonitorsLabel, "monitors"),
            (NavProfilesBtn, NavProfilesPill, NavProfilesLabel, "profiles"),
            (NavRulesBtn, NavRulesPill, NavRulesLabel, "rules"),
            (NavActivityBtn, NavActivityPill, NavActivityLabel, "activity"),
            (NavSettingsBtn, NavSettingsPill, NavSettingsLabel, "settings")
        ];

        foreach (var (btn, pill, label, tag) in items)
        {
            bool active = string.Equals(tag, _activeNavTag, StringComparison.OrdinalIgnoreCase);
            btn.Background = active ? selectedBg : transparent;
            pill.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }
}
