using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class RulesPage
{
    private async void LivingRoomWizardButton_Click(object sender, RoutedEventArgs e)
    {
        var monitors = App.Controller.GetAllKnownAndLiveMonitors();
        if (monitors.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.NoMonitors"));
            return;
        }

        var tvCombo = new ComboBox { Header = Loc.T("Dialog.WizardTvLabel"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var m in monitors)
        {
            tvCombo.Items.Add($"{m.FriendlyName} ({m.OutputTechnology})");
        }
        tvCombo.SelectedIndex = monitors.Count - 1;

        var hdrCheck = new CheckBox { Content = Loc.T("Dialog.WizardHdrCheck"), IsChecked = false };

        var audioDevices = App.Controller.CurrentAudioDevices;
        var tvAudioCombo = new ComboBox { Header = Loc.T("Dialog.WizardTvAudio"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var workAudioCombo = new ComboBox { Header = Loc.T("Dialog.WizardWorkAudio"), HorizontalAlignment = HorizontalAlignment.Stretch };
        tvAudioCombo.Items.Add(Loc.T("Dialog.WizardNoChange"));
        workAudioCombo.Items.Add(Loc.T("Dialog.WizardNoChange"));
        foreach (var a in audioDevices)
        {
            tvAudioCombo.Items.Add(a);
            workAudioCombo.Items.Add(a);
        }
        tvAudioCombo.SelectedIndex = 0;
        workAudioCombo.SelectedIndex = audioDevices.Count > 0 ? 1 : 0;

        var appBox = new TextBox
        {
            Header = Loc.T("Dialog.WizardAppLabel"),
            PlaceholderText = "steam://open/bigpicture"
        };

        var videoTestStatus = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        var testVideoBtn = new Button { Content = Loc.T("Dialog.WizardTestVideo") };
        testVideoBtn.Click += (_, _) =>
        {
            var chosenTv = monitors[Math.Max(0, tvCombo.SelectedIndex)];
            var liveTv = App.Controller.DisplayService.GetMonitors(includeModes: false)
                .FirstOrDefault(m => m.IsAvailable && m.Matches(chosenTv.MonitorId, chosenTv.EdidManufactureId, chosenTv.EdidProductCodeId));

            if (liveTv is null)
            {
                videoTestStatus.Text = Loc.F("Dialog.WizardVideoFail", chosenTv.FriendlyName);
                videoTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                videoTestStatus.Visibility = Visibility.Visible;
                return;
            }

            var testEntries = new List<MonitorProfileEntry>
            {
                new()
                {
                    MonitorId = liveTv.MonitorId,
                    MonitorFriendlyName = liveTv.FriendlyName,
                    EdidManufactureId = liveTv.EdidManufactureId,
                    EdidProductCodeId = liveTv.EdidProductCodeId,
                    Action = MonitorAction.Enable,
                    IsPrimary = true
                }
            };
            var res = App.Controller.DisplayService.ApplyDisplayConfiguration(testEntries);
            videoTestStatus.Text = res.Success
                ? Loc.F("Dialog.WizardVideoOk", chosenTv.FriendlyName)
                : res.Message;
            videoTestStatus.Foreground = new SolidColorBrush(res.Success
                ? Color.FromArgb(255, 34, 197, 94)
                : Color.FromArgb(255, 245, 158, 11));
            videoTestStatus.Visibility = Visibility.Visible;
            App.Controller.RefreshDevices(includeModes: false);
        };

        var audioTestStatus = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        var testAudioBtn = new Button { Content = Loc.T("Dialog.WizardTestAudio") };
        testAudioBtn.Click += async (_, _) =>
        {
            if (tvAudioCombo.SelectedItem is not AudioDeviceInfo chosenAudio)
            {
                audioTestStatus.Text = Loc.T("Dialog.WizardAudioSelectFirst");
                audioTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                audioTestStatus.Visibility = Visibility.Visible;
                return;
            }

            testAudioBtn.IsEnabled = false;
            try
            {
                var res = await App.Controller.AudioService.SetDefaultPlaybackDeviceAsync(chosenAudio.Id, retryTimeoutMs: 2500);
                if (res.Success)
                {
                    App.Controller.SoundService.Play(AppSoundEffect.ProfileSwitched);
                    audioTestStatus.Text = Loc.F("Dialog.WizardAudioOk", chosenAudio.Name);
                    audioTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
                }
                else
                {
                    audioTestStatus.Text = Loc.F("Dialog.WizardAudioFail", chosenAudio.Name);
                    audioTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                }
                audioTestStatus.Visibility = Visibility.Visible;
            }
            finally
            {
                testAudioBtn.IsEnabled = true;
            }
        };

        var wizardContent = new StackPanel
        {
            Spacing = 12,
            Width = 480,
            Children =
            {
                DialogChrome.CreateSection(Loc.T("Dialog.SectionTv"), tvCombo, hdrCheck, testVideoBtn, videoTestStatus),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionAudioLaunch"),
                    DialogChrome.CreateTwoColumnRow(tvAudioCombo, workAudioCombo),
                    testAudioBtn,
                    audioTestStatus,
                    appBox)
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7F4",
            title: Loc.T("Dialog.WizardTitle"),
            subtitle: Loc.T("Dialog.WizardSub"),
            content: wizardContent,
            primaryButtonText: Loc.T("Dialog.WizardCreate"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var tvMonitor = monitors[Math.Max(0, tvCombo.SelectedIndex)];
        var tvAudio = tvAudioCombo.SelectedItem as AudioDeviceInfo;
        var workAudio = workAudioCombo.SelectedItem as AudioDeviceInfo;

        var (work, tv, rule) = App.Controller.CreateLivingRoomTvWizard(
            tvMonitor,
            hdrCheck.IsChecked == true,
            tvAudio,
            workAudio,
            appBox.Text);

        RenderRules();
        ShowInfo(InfoBarSeverity.Success,
            Loc.F("Rules.WizardDone", work.Name, tv.Name, rule.Name));
    }
}
