using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;

namespace MonitorFlow.App.Pages;

public sealed partial class ProfilesPage
{
    private void RenderAppsLists(DisplayProfile profile)
    {
        LaunchAppsPanel.Children.Clear();
        foreach (var app in profile.AppsToLaunch.ToList())
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string baseText = string.IsNullOrWhiteSpace(app.Arguments)
                ? app.ExecutablePath
                : $"{app.ExecutablePath}  {app.Arguments}";

            var label = new TextBlock
            {
                Text = app.Enabled ? baseText : $"{baseText}  [{Loc.T("Profiles.AppActionPaused")}]",
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Opacity = app.Enabled ? 1.0 : 0.65
            };
            Grid.SetColumn(label, 1);

            var enabledCheck = new CheckBox
            {
                IsChecked = app.Enabled,
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center
            };
            enabledCheck.Checked += (_, _) =>
            {
                app.Enabled = true;
                label.Text = baseText;
                label.Opacity = 1.0;
            };
            enabledCheck.Unchecked += (_, _) =>
            {
                app.Enabled = false;
                label.Text = $"{baseText}  [{Loc.T("Profiles.AppActionPaused")}]";
                label.Opacity = 0.65;
            };

            row.Children.Add(enabledCheck);
            row.Children.Add(label);

            var removeBtn = new Button { Content = Loc.T("Profiles.Remove") };
            removeBtn.Click += (_, _) =>
            {
                profile.AppsToLaunch.Remove(app);
                RenderAppsLists(profile);
            };
            Grid.SetColumn(removeBtn, 2);
            row.Children.Add(removeBtn);
            LaunchAppsPanel.Children.Add(row);
        }

        CloseAppsPanel.Children.Clear();
        foreach (var close in profile.AppsToClose.ToList())
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string baseText = close.ForceKill ? Loc.F("Profiles.ForceKillSuffix", close.ProcessName) : close.ProcessName;

            var label = new TextBlock
            {
                Text = close.Enabled ? baseText : $"{baseText}  [{Loc.T("Profiles.AppActionPaused")}]",
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Opacity = close.Enabled ? 1.0 : 0.65
            };
            Grid.SetColumn(label, 1);

            var enabledCheck = new CheckBox
            {
                IsChecked = close.Enabled,
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Center
            };
            enabledCheck.Checked += (_, _) =>
            {
                close.Enabled = true;
                label.Text = baseText;
                label.Opacity = 1.0;
            };
            enabledCheck.Unchecked += (_, _) =>
            {
                close.Enabled = false;
                label.Text = $"{baseText}  [{Loc.T("Profiles.AppActionPaused")}]";
                label.Opacity = 0.65;
            };

            row.Children.Add(enabledCheck);
            row.Children.Add(label);

            var removeBtn = new Button { Content = Loc.T("Profiles.Remove") };
            removeBtn.Click += (_, _) =>
            {
                profile.AppsToClose.Remove(close);
                RenderAppsLists(profile);
            };
            Grid.SetColumn(removeBtn, 2);
            row.Children.Add(removeBtn);
            CloseAppsPanel.Children.Add(row);
        }
    }

    private void AddLaunchAppButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null || string.IsNullOrWhiteSpace(NewLaunchPathBox.Text)) return;
        _selectedProfile.AppsToLaunch.Add(new AppLaunchAction
        {
            ExecutablePath = NewLaunchPathBox.Text.Trim(),
            Arguments = NewLaunchArgsBox.Text?.Trim() ?? string.Empty,
            SkipIfAlreadyRunning = true
        });
        NewLaunchPathBox.Text = string.Empty;
        NewLaunchArgsBox.Text = string.Empty;
        RenderAppsLists(_selectedProfile);
    }

    private void AddCloseAppButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null || string.IsNullOrWhiteSpace(NewCloseProcessBox.Text)) return;
        _selectedProfile.AppsToClose.Add(new AppCloseAction
        {
            ProcessName = NewCloseProcessBox.Text.Trim(),
            ForceKill = NewCloseForceCheck.IsChecked == true
        });
        NewCloseProcessBox.Text = string.Empty;
        NewCloseForceCheck.IsChecked = false;
        RenderAppsLists(_selectedProfile);
    }
}
