using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class ProfilesPage
{
    private async void TestSelectedProfile15sButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;

        var candidateEntries = BuildMonitorEntriesFromRows();
        var validation = ProfileValidator.ValidateMonitorEntries(candidateEntries);
        if (!validation.Success)
        {
            ShowInfo(InfoBarSeverity.Error, validation.Message);
            return;
        }

        string? chosenAudioId = null;
        string? chosenAudioName = null;
        if (AudioDeviceCombo.SelectedItem is AudioDeviceInfo chosenAudio)
        {
            chosenAudioId = chosenAudio.Id;
            chosenAudioName = chosenAudio.Name;
        }
        else if (!string.IsNullOrWhiteSpace(CustomAudioNameBox.Text))
        {
            chosenAudioName = CustomAudioNameBox.Text.Trim();
        }

        // Build non-destructive preview profile from live editor fields (tests BEFORE saving!)
        var previewProfile = new DisplayProfile
        {
            Id = _selectedProfile.Id,
            Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? _selectedProfile.Name : ProfileNameBox.Text.Trim(),
            Description = ProfileDescBox.Text?.Trim() ?? string.Empty,
            Monitors = candidateEntries,
            DefaultAudioDeviceId = chosenAudioId,
            DefaultAudioDeviceName = chosenAudioName,
            AppsToLaunch = _selectedProfile.AppsToLaunch.ToList(),
            AppsToClose = _selectedProfile.AppsToClose.ToList()
        };

        var session = await App.Controller.ProfileApplier.ApplyProfilePreviewAsync(previewProfile);
        if (!session.ApplyResult.Success)
        {
            ShowInfo(InfoBarSeverity.Warning, session.ApplyResult.Message);
            return;
        }

        int remaining = 15;
        var countdownText = new TextBlock
        {
            Text = Loc.F("Profiles.TestDialogSub", remaining),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
        };

        var enabledSummary = string.Join(", ", candidateEntries
            .Where(m => m.Action == MonitorAction.Enable)
            .Select(m => m.IsPrimary ? $"{m.MonitorFriendlyName} ★" : m.MonitorFriendlyName));

        var body = new StackPanel { Spacing = 10, Width = 440 };
        body.Children.Add(countdownText);

        var detailLines = new List<UIElement>
        {
            new TextBlock
            {
                Text = Loc.F("Profiles.TestDisplaysLine", string.IsNullOrWhiteSpace(enabledSummary) ? "—" : enabledSummary),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap
            }
        };

        if (session.AudioRequested)
        {
            detailLines.Add(new TextBlock
            {
                Text = session.AudioSucceeded
                    ? Loc.F("Profiles.TestAudioOk", chosenAudioName ?? "—")
                    : Loc.F("Profiles.TestAudioPending", session.PendingAudioTargetName ?? chosenAudioName ?? "HDMI"),
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Foreground = session.AudioSucceeded
                    ? new SolidColorBrush(Color.FromArgb(255, 34, 197, 94))
                    : new SolidColorBrush(Color.FromArgb(255, 245, 158, 11))
            });
        }

        if (session.HasDeferredAppActions)
        {
            detailLines.Add(new TextBlock
            {
                Text = Loc.T("Profiles.TestAppsDeferred"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            });
        }

        body.Children.Add(DialogChrome.CreateSection(Loc.T("Monitors.TopologyHeader"), detailLines.ToArray()));

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7F4",
            title: Loc.F("Profiles.TestDialogTitle", previewProfile.Name),
            subtitle: Loc.T("Dialog.RevertSub"),
            content: body,
            primaryButtonText: Loc.T("Profiles.TestKeepBtn"),
            closeButtonText: Loc.T("Profiles.TestRevertBtn"),
            defaultButton: ContentDialogButton.Close);

        bool timedOut = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            remaining--;
            if (remaining <= 0)
            {
                timedOut = true;
                timer.Stop();
                dialog.Hide();
            }
            else
            {
                countdownText.Text = Loc.F("Profiles.TestDialogSub", remaining);
            }
        };
        timer.Start();

        var result = await dialog.ShowAsync();
        timer.Stop();

        if (result == ContentDialogResult.Primary && !timedOut)
        {
            var commitRes = await App.Controller.ProfileApplier.CommitProfilePreviewAsync(session);
            App.Controller.RefreshDevices(includeModes: true);
            ReloadProfilesList(_selectedProfile.Id);
            ShowInfo(InfoBarSeverity.Success, commitRes.Message);
        }
        else
        {
            var revertRes = await App.Controller.ProfileApplier.RevertProfilePreviewAsync(session, App.Controller.Config.Profiles);
            App.Controller.RefreshDevices(includeModes: true);
            ReloadProfilesList(_selectedProfile.Id);
            if (revertRes.Success)
            {
                ShowInfo(InfoBarSeverity.Informational, Loc.T("Profiles.TestRevertedToast"));
            }
            else
            {
                ShowInfo(InfoBarSeverity.Error, Loc.F("Profiles.TestRevertFailed", revertRes.Message));
            }
        }
    }
}
