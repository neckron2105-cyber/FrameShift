using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorFlow.App.Services;
using Windows.UI.Core;

namespace MonitorFlow.App.Pages;

public sealed partial class ProfilesPage
{
    private async void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;
        var profileToDelete = _selectedProfile;
        string name = profileToDelete.Name;
        string? reassignTargetId = null;

        var refs = App.Controller.GetProfileReferences(profileToDelete);
        if (refs.HasReferences)
        {
            var otherProfiles = App.Controller.Config.Profiles
                .Where(p => !string.Equals(p.Id, profileToDelete.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var body = new StackPanel { Spacing = 10 };
            body.Children.Add(new TextBlock
            {
                Text = Loc.F("Profiles.DeleteRefsIntro", name),
                TextWrapping = TextWrapping.Wrap
            });
            body.Children.Add(new TextBlock
            {
                Text = string.Join(Environment.NewLine, refs.Describe()),
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85
            });

            var actionCombo = new ComboBox
            {
                Header = Loc.T("Profiles.DeleteRefsActionHeader"),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            actionCombo.Items.Add(Loc.T("Profiles.DeleteRefsRemoveOption"));
            foreach (var other in otherProfiles)
            {
                actionCombo.Items.Add(Loc.F("Profiles.DeleteRefsReassignOption", other.Name));
            }
            actionCombo.SelectedIndex = 0;
            body.Children.Add(actionCombo);

            var dialog = new ContentDialog
            {
                Title = Loc.T("Profiles.DeleteRefsTitle"),
                Content = body,
                PrimaryButtonText = Loc.T("Profiles.DeleteConfirm"),
                CloseButtonText = Loc.T("Profiles.DeleteCancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };

            var choice = await dialog.ShowAsync();
            if (choice != ContentDialogResult.Primary)
            {
                return;
            }

            if (actionCombo.SelectedIndex > 0 && actionCombo.SelectedIndex - 1 < otherProfiles.Count)
            {
                reassignTargetId = otherProfiles[actionCombo.SelectedIndex - 1].Id;
            }
        }

        App.Controller.DeleteProfile(profileToDelete, reassignTargetId);
        _selectedProfile = null;
        ReloadProfilesList();
        ShowInfo(InfoBarSeverity.Informational, Loc.F("Profiles.DeletedOk", name));
    }
}
