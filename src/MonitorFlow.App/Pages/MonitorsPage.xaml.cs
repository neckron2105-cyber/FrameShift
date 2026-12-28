using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class MonitorsPage : Page
{
    private static readonly int[] DpiOptions = [100, 125, 150, 175, 200, 225, 250, 300];
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private string? _selectedMonitorId;

    public MonitorsPage()
    {
        InitializeComponent();
        Loaded += MonitorsPage_Loaded;
        Unloaded += MonitorsPage_Unloaded;
    }

    private void MonitorsPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Controller.StateChanged += Controller_StateChanged;
        RefreshIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Refresh, 15);
        CaptureIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Capture, 15, monochromeOnAccent: true);
        PendingAudioIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Audio, 18);
        ApplyStaticLabels();
        RenderAll();
    }

    private void MonitorsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Controller.StateChanged -= Controller_StateChanged;
    }

    private void ApplyStaticLabels()
    {
        PageTitleText.Text = Loc.T("Monitors.Title");
        RefreshBtnText.Text = Loc.T("Monitors.Refresh");
        CaptureBtnText.Text = Loc.T("Monitors.CaptureProfile");
        ProfilesRailLabel.Text = Loc.T("Monitors.ProfilesLabel");
        TopologyHeaderText.Text = Loc.T("Monitors.TopologyHeader");
        DetectedHeaderText.Text = Loc.T("Monitors.DetectedHeader");
    }

    private void Controller_StateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RenderAll);
    }

    private void RenderAll()
    {
        _monitors = App.Controller.CurrentMonitors;

        int activeCount = _monitors.Count(m => m.IsActive);
        int inactiveCount = _monitors.Count(m => !m.IsActive && m.IsAvailable);
        SubtitleText.Text = activeCount == 1
            ? Loc.F("Monitors.SummaryOne", inactiveCount)
            : Loc.F("Monitors.SummaryMany", activeCount, inactiveCount);

        var defaultAudio = App.Controller.CurrentAudioDevices.FirstOrDefault(a => a.IsDefault);
        ActiveAudioText.Text = defaultAudio is not null
            ? defaultAudio.Name
            : Loc.T("Shell.NoAudio");

        RenderQuickProfiles();
        RenderPendingAudioBanner();
        RenderCanvas();
        RenderCards();
    }

    private void RenderPendingAudioBanner()
    {
        var applier = App.Controller.ProfileApplier;
        if (applier.HasPendingAudio)
        {
            PendingAudioBanner.Visibility = Visibility.Visible;
            PendingAudioTitleText.Text = Loc.T("Monitors.PendingAudioTitle");
            PendingAudioDescText.Text = Loc.F("Monitors.PendingAudioDesc", applier.PendingAudioDeviceName ?? "HDMI");
            RetryAudioBtnText.Text = Loc.T("Monitors.RetryAudioBtn");
        }
        else
        {
            PendingAudioBanner.Visibility = Visibility.Collapsed;
        }
    }

    private async void RevertPreviousProfileButton_Click(object sender, RoutedEventArgs e)
    {
        RevertPreviousProfileButton.IsEnabled = false;
        try
        {
            var res = await App.Controller.RevertToPreviousProfileAsync();
            if (!res.Success)
            {
                ShowInfo(InfoBarSeverity.Warning, res.Message);
            }
            RenderAll();
        }
        finally
        {
            RevertPreviousProfileButton.IsEnabled = true;
        }
    }

    private async void RetryPendingAudioButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn) btn.IsEnabled = false;
        try
        {
            await App.Controller.RetryPendingAudioAsync();
            RenderAll();
        }
        finally
        {
            if (sender is Button b) b.IsEnabled = true;
        }
    }

    private void RenderQuickProfiles()
    {
        QuickProfilesPanel.Children.Clear();
        var profiles = App.Controller.Config.Profiles;
        if (profiles.Count == 0)
        {
            QuickProfilesBar.Visibility = Visibility.Collapsed;
            return;
        }

        QuickProfilesBar.Visibility = Visibility.Visible;
        var applier = App.Controller.ProfileApplier;
        if (applier.CanRevertToPrevious)
        {
            RevertPreviousProfileButton.Visibility = Visibility.Visible;
            RevertPreviousProfileBtnText.Text = Loc.F("Monitors.RevertPreviousBtn", applier.PreviousProfileName ?? "—");
        }
        else
        {
            RevertPreviousProfileButton.Visibility = Visibility.Collapsed;
        }

        var palette = App.Controller.DynamicAccent.CurrentPalette;
        bool isLight = App.Controller.ThemeService.IsLightTheme;
        string? activeId = App.Controller.ProfileApplier.ActiveProfileId;

        foreach (var profile in profiles)
        {
            bool isActive = string.Equals(profile.Id, activeId, StringComparison.OrdinalIgnoreCase);
            int enabledCount = profile.Monitors.Count(m => m.Action == MonitorAction.Enable);
            var unavailableEntries = ProfileValidator.GetUnavailableEnabledMonitors(profile, _monitors);
            bool hasUnavailable = unavailableEntries.Count > 0;

            var btn = new Button
            {
                IsEnabled = !hasUnavailable,
                Opacity = hasUnavailable ? 0.50 : 1.0,
                Padding = new Thickness(12, 6, 12, 6),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(isActive
                    ? Color.FromArgb(isLight ? (byte)28 : (byte)40, palette.Accent.R, palette.Accent.G, palette.Accent.B)
                    : (isLight ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 22, 26, 34))),
                BorderBrush = new SolidColorBrush(isActive
                    ? Color.FromArgb(isLight ? (byte)165 : (byte)185, palette.Accent.R, palette.Accent.G, palette.Accent.B)
                    : hasUnavailable
                        ? Color.FromArgb(130, 245, 158, 11)
                        : (isLight ? Color.FromArgb(255, 213, 220, 230) : Color.FromArgb(255, 36, 42, 54)))
            };

            if (hasUnavailable)
            {
                string missingNames = string.Join(", ", unavailableEntries.Select(e =>
                    string.IsNullOrWhiteSpace(e.MonitorFriendlyName) ? e.MonitorId : e.MonitorFriendlyName));
                ToolTipService.SetToolTip(btn, Loc.F("Monitors.ProfileMissingTip", missingNames));
            }

            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(isActive
                    ? palette.Accent
                    : hasUnavailable
                        ? Color.FromArgb(255, 245, 158, 11)
                        : (isLight ? Color.FromArgb(255, 148, 163, 184) : Color.FromArgb(255, 75, 85, 102)))
            });
            content.Children.Add(new TextBlock
            {
                Text = profile.Name,
                FontSize = 12.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isActive
                    ? (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
                    : (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = hasUnavailable ? "⚠" : Loc.F("Monitors.ScreensShort", enabledCount),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Foreground = hasUnavailable
                    ? new SolidColorBrush(Color.FromArgb(255, 245, 158, 11))
                    : isActive
                        ? new SolidColorBrush(palette.AccentText)
                        : (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });

            btn.Content = content;
            btn.Click += async (_, _) =>
            {
                if (isActive && !hasUnavailable) return;
                await App.Controller.ApplyProfileAsync(profile, wasAutomatic: false);
            };

            QuickProfilesPanel.Children.Add(btn);
        }
    }

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }
}
