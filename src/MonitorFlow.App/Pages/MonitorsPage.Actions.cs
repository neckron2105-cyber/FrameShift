using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class MonitorsPage
{
    private async Task ToggleMonitorActiveAsync(MonitorInfo target)
    {
        var liveCheck = ProfileValidator.ValidateLiveDeactivation(_monitors, target);
        if (!liveCheck.Success)
        {
            ShowInfo(InfoBarSeverity.Warning, liveCheck.Message);
            return;
        }

        var entries = MonitorEntries.WithToggled(_monitors, target);

        var res = await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(entries));
        ShowInfo(res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning, res.Message);
        App.Controller.RefreshDevices(includeModes: true);
        if (res.Success)
        {
            App.Controller.SyncActiveProfileWithLiveState();
        }
    }

    private async Task MakePrimaryAsync(MonitorInfo target)
    {
        var entries = MonitorEntries.WithPrimary(_monitors, target);

        var res = await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(entries));
        ShowInfo(res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning, res.Message);
        App.Controller.RefreshDevices(includeModes: true);
        if (res.Success)
        {
            App.Controller.SyncActiveProfileWithLiveState();
        }
    }

    /// <summary>
    /// Aplica resolución/Hz y escala DPI con guarda de seguridad de 10 segundos estilo Windows:
    /// si el usuario no confirma antes de que llegue a 0, revierte automáticamente al modo previo.
    /// </summary>
    private async Task ApplyModeAndDpiWithRevertGuardAsync(MonitorInfo target, DisplayModeOption? mode, int dpi)
    {
        bool modeChanged = mode is not null &&
            (mode.Width != target.Width || mode.Height != target.Height || Math.Abs(mode.RefreshRateHz - target.RefreshRateHz) >= 1.5);
        bool dpiChanged = dpi != target.DpiScalePercent;

        if (!modeChanged && !dpiChanged)
        {
            ShowInfo(InfoBarSeverity.Informational, Loc.F("Monitors.AppliedOk", target.FriendlyName));
            return;
        }

        // Snapshot exact previous state for automatic rollback
        var previousEntries = MonitorEntries.WithMode(
            _monitors, target, target.Width, target.Height, target.RefreshRateNumerator, target.RefreshRateDenominator);
        int previousDpi = target.DpiScalePercent;

        if (modeChanged && mode is not null)
        {
            var entries = MonitorEntries.WithMode(_monitors, target, mode.Width, mode.Height, mode.Numerator, mode.Denominator);

            var res = await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(entries));
            if (!res.Success)
            {
                ShowInfo(InfoBarSeverity.Error, res.Message);
                return;
            }

            await Task.Delay(350);
        }

        if (dpiChanged)
        {
            App.Controller.RefreshDevices(includeModes: false);
            var refreshed = App.Controller.CurrentMonitors.FirstOrDefault(m => m.MonitorId == target.MonitorId);
            if (refreshed is not null)
            {
                var dpiRes = App.Controller.DisplayService.SetDpiScale(refreshed, dpi);
                if (!dpiRes.Success)
                {
                    ShowInfo(InfoBarSeverity.Warning, dpiRes.Message);
                }
            }
        }

        App.Controller.RefreshDevices(includeModes: true);

        // 10-second confirmation dialog with auto-revert (Graphite Pro / Studio chrome)
        int secondsLeft = 10;
        var countdownBadge = new TextBlock
        {
            Text = $"{secondsLeft}s",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var bodyText = new TextBlock
        {
            Text = Loc.F("Monitors.RevertBody", secondsLeft),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        };

        var revertGrid = new Grid { ColumnSpacing = 14 };
        revertGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        revertGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(countdownBadge, 0);
        Grid.SetColumn(bodyText, 1);
        revertGrid.Children.Add(countdownBadge);
        revertGrid.Children.Add(bodyText);

        var revertContent = new StackPanel
        {
            Width = 440,
            Children = { DialogChrome.CreateSection(target.FriendlyName, revertGrid) }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7BA",
            title: Loc.T("Monitors.RevertTitle"),
            subtitle: Loc.T("Dialog.RevertSub"),
            content: revertContent,
            primaryButtonText: Loc.T("Monitors.KeepChanges"),
            closeButtonText: Loc.T("Monitors.RevertNow"),
            defaultButton: ContentDialogButton.Close,
            customIconColor: Color.FromArgb(255, 245, 158, 11));

        bool timedOut = false;
        var countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        countdownTimer.Tick += (_, _) =>
        {
            secondsLeft--;
            if (secondsLeft <= 0)
            {
                timedOut = true;
                countdownTimer.Stop();
                dialog.Hide();
            }
            else
            {
                countdownBadge.Text = $"{secondsLeft}s";
                bodyText.Text = Loc.F("Monitors.RevertBody", secondsLeft);
            }
        };
        countdownTimer.Start();

        var dialogResult = await dialog.ShowAsync();
        countdownTimer.Stop();

        if (!timedOut && dialogResult == ContentDialogResult.Primary)
        {
            ShowInfo(InfoBarSeverity.Success, Loc.F("Monitors.AppliedOk", target.FriendlyName));
            return;
        }

        // Revert back to exact previous mode + DPI
        if (modeChanged)
        {
            await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(previousEntries));
            await Task.Delay(350);
        }

        if (dpiChanged)
        {
            App.Controller.RefreshDevices(includeModes: false);
            var refreshed = App.Controller.CurrentMonitors.FirstOrDefault(m => m.MonitorId == target.MonitorId);
            if (refreshed is not null)
            {
                App.Controller.DisplayService.SetDpiScale(refreshed, previousDpi);
            }
        }

        App.Controller.RefreshDevices(includeModes: true);
        ShowInfo(InfoBarSeverity.Warning, Loc.F("Monitors.RevertedToast", target.FriendlyName));
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        App.Controller.RefreshDevices(includeModes: true);
        ShowInfo(InfoBarSeverity.Informational, Loc.T("Monitors.RefreshedToast"));
    }

    private async void CaptureProfileButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = Loc.T("Monitors.CaptureNameHeader"),
            PlaceholderText = Loc.T("Monitors.CaptureNamePlaceholder"),
            Text = Loc.F("Profiles.DefaultName", App.Controller.Config.Profiles.Count + 1)
        };

        var includeModesCheck = new CheckBox
        {
            Content = Loc.T("Monitors.CaptureIncludeOverrides"),
            IsChecked = false
        };

        var captureContent = new StackPanel
        {
            Spacing = 12,
            Width = 460,
            Children =
            {
                DialogChrome.CreateSection(Loc.T("Dialog.SectionIdentity"), nameBox),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionCaptureOptions"),
                    new TextBlock
                    {
                        Text = Loc.T("Monitors.CaptureDialogDesc"),
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12,
                        Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
                    },
                    includeModesCheck)
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE74E",
            title: Loc.T("Monitors.CaptureDialogTitle"),
            subtitle: Loc.T("Dialog.CaptureSub"),
            content: captureContent,
            primaryButtonText: Loc.T("Monitors.SaveProfile"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var saved = App.Controller.CaptureCurrentAsProfile(nameBox.Text.Trim(), includeModesCheck.IsChecked == true);
            ShowInfo(InfoBarSeverity.Success, Loc.F("Monitors.SavedToast", saved.Name));
        }
    }
}
