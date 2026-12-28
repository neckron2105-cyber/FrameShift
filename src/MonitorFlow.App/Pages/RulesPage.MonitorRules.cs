using Microsoft.UI.Text;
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
    private Border BuildRuleCard(AutomationRule rule)
    {
        var targetProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
        var revertProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.RevertProfileId);
        bool isActiveNow = App.Controller.RuleEngine.IsRuleCurrentlyActive(rule.Id);

        string revertText = rule.TriggerEvent == RuleTriggerEvent.MonitorConnected
            ? rule.RevertMode switch
            {
                RuleRevertMode.RestorePreviousProfile => Loc.T("Rules.PerControllerOffRestore"),
                RuleRevertMode.ApplySpecificProfile => Loc.F("Rules.PerControllerOffApply", revertProfile?.Name ?? Loc.T("Rules.MissingProfile")),
                _ => Loc.T("Rules.PerControllerOffNothing")
            }
            : Loc.T("Rules.DirectDisconnect");

        var card = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 14, 18, 14)
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 6 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(ConsoleIcons.Create(ConsoleIconKind.Rules, 16));
        titleRow.Children.Add(new TextBlock
        {
            Text = rule.Name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        titleRow.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 2, 7, 2),
            Child = new TextBlock { Text = Loc.F("Rules.Priority", rule.Priority), FontSize = 11 }
        });

        if (isActiveNow)
        {
            titleRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(45, 16, 185, 129)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = Loc.T("Rules.ActiveNow"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
                }
            });
        }

        left.Children.Add(titleRow);
        left.Children.Add(new TextBlock
        {
            Text = Loc.F(
                rule.TriggerEvent == RuleTriggerEvent.MonitorConnected ? "Rules.WhenMonitorOn" : "Rules.WhenMonitorOff",
                rule.TriggerMonitorName, targetProfile?.Name ?? Loc.T("Rules.MissingProfile")),
            FontSize = 13
        });
        left.Children.Add(new TextBlock
        {
            Text = rule.DelayMs > 0 ? Loc.F("Rules.WithDelay", revertText, rule.DelayMs) : revertText,
            FontSize = 12,
            Opacity = 0.72
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        // Right controls
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

        var enableSwitch = new ToggleSwitch { IsOn = rule.IsEnabled, OnContent = "", OffContent = "", MinWidth = 44 };
        enableSwitch.Toggled += (_, _) =>
        {
            rule.IsEnabled = enableSwitch.IsOn;
            App.Controller.SaveConfig();
        };
        right.Children.Add(enableSwitch);

        var testBtn = new Button { Content = Loc.T("Rules.Test") };
        testBtn.Click += async (_, _) =>
        {
            if (targetProfile is null)
            {
                ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.TargetMissing"));
                return;
            }
            await App.Controller.ApplyProfileAsync(targetProfile, wasAutomatic: false);
        };
        right.Children.Add(testBtn);

        var editBtn = new Button { Content = Loc.T("Rules.Edit") };
        editBtn.Click += async (_, _) => await ShowRuleEditorDialogAsync(rule);
        right.Children.Add(editBtn);

        var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 } };
        delBtn.Click += (_, _) =>
        {
            App.Controller.Config.Rules.Remove(rule);
            App.Controller.SaveConfig();
            RenderRules();
        };
        right.Children.Add(delBtn);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        card.Child = grid;
        return card;
    }

    private async void NewRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.NeedProfile"));
            return;
        }

        await ShowRuleEditorDialogAsync(null);
    }

    private async Task ShowRuleEditorDialogAsync(AutomationRule? existing)
    {
        var monitors = App.Controller.GetAllKnownAndLiveMonitors();
        var profiles = App.Controller.Config.Profiles;

        if (monitors.Count == 0 || profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.NeedMonitorAndProfile"));
            return;
        }

        var nameBox = new TextBox
        {
            Header = Loc.T("Rules.RuleName"),
            Text = existing?.Name ?? Loc.T("Rules.DefaultMonitorRuleName")
        };

        var monitorCombo = new ComboBox { Header = Loc.T("Dialog.TriggerMonitor"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selMon = 0;
        for (int i = 0; i < monitors.Count; i++)
        {
            monitorCombo.Items.Add($"{monitors[i].FriendlyName} ({monitors[i].OutputTechnology})");
            if (existing is not null && string.Equals(monitors[i].MonitorId, existing.TriggerMonitorId, StringComparison.OrdinalIgnoreCase))
            {
                selMon = i;
            }
        }
        monitorCombo.SelectedIndex = selMon;

        var eventCombo = new ComboBox { Header = Loc.T("Dialog.WhenEvent"), HorizontalAlignment = HorizontalAlignment.Stretch };
        eventCombo.Items.Add(Loc.T("Dialog.EventConnect"));
        eventCombo.Items.Add(Loc.T("Dialog.EventDisconnect"));
        eventCombo.SelectedIndex = existing?.TriggerEvent == RuleTriggerEvent.MonitorDisconnected ? 1 : 0;

        var targetCombo = new ComboBox { Header = Loc.T("Rules.TargetProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selTarget = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            targetCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.TargetProfileId) selTarget = i;
        }
        targetCombo.SelectedIndex = selTarget;

        var revertCombo = new ComboBox { Header = Loc.T("Dialog.OnMonitorOff"), HorizontalAlignment = HorizontalAlignment.Stretch };
        revertCombo.Items.Add(Loc.T("Rules.RevertRestore"));
        revertCombo.Items.Add(Loc.T("Rules.RevertSpecific"));
        revertCombo.Items.Add(Loc.T("Rules.RevertNothing"));
        revertCombo.SelectedIndex = RevertModeOptions.ToIndex(existing?.RevertMode);

        var revertProfileCombo = new ComboBox { Header = Loc.T("Rules.RevertProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selRev = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            revertProfileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.RevertProfileId) selRev = i;
        }
        revertProfileCombo.SelectedIndex = selRev;
        revertProfileCombo.Visibility = revertCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        revertCombo.SelectionChanged += (_, _) =>
            revertProfileCombo.Visibility = revertCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

        var priorityBox = new NumberBox
        {
            Header = Loc.T("Dialog.PriorityLabel"),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Minimum = 1,
            Maximum = 100,
            Value = existing?.Priority ?? 10
        };
        var delayBox = new NumberBox
        {
            Header = Loc.T("Dialog.DelayLabel"),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Minimum = 0,
            Maximum = 15000,
            SmallChange = 500,
            Value = existing?.DelayMs ?? 0
        };

        var content = new StackPanel
        {
            Spacing = 12,
            Width = 480,
            Children =
            {
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionTrigger"),
                    nameBox,
                    DialogChrome.CreateTwoColumnRow(monitorCombo, eventCombo)),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionAction"),
                    targetCombo,
                    revertCombo,
                    revertProfileCombo),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionAdvanced"),
                    DialogChrome.CreateTwoColumnRow(priorityBox, delayBox))
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE945",
            title: existing is null ? Loc.T("Dialog.MonitorRuleNew") : Loc.T("Dialog.MonitorRuleEdit"),
            subtitle: Loc.T("Dialog.MonitorRuleSub"),
            content: content,
            primaryButtonText: Loc.T("Rules.Save"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var chosenMon = monitors[Math.Max(0, monitorCombo.SelectedIndex)];
        var chosenTarget = profiles[Math.Max(0, targetCombo.SelectedIndex)];
        var chosenRevert = profiles[Math.Max(0, revertProfileCombo.SelectedIndex)];

        var rule = existing ?? new AutomationRule();
        rule.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? Loc.F("Rules.RuleNameFor", chosenMon.FriendlyName) : nameBox.Text.Trim();
        rule.TriggerMonitorId = chosenMon.MonitorId;
        rule.TriggerMonitorName = chosenMon.FriendlyName;
        rule.TriggerEdidManufactureId = chosenMon.EdidManufactureId;
        rule.TriggerEdidProductCodeId = chosenMon.EdidProductCodeId;
        rule.TriggerEvent = eventCombo.SelectedIndex == 1 ? RuleTriggerEvent.MonitorDisconnected : RuleTriggerEvent.MonitorConnected;
        rule.TargetProfileId = chosenTarget.Id;
        rule.RevertMode = RevertModeOptions.FromIndex(revertCombo.SelectedIndex);
        rule.RevertProfileId = rule.RevertMode == RuleRevertMode.ApplySpecificProfile ? chosenRevert.Id : null;
        rule.Priority = !double.IsNaN(priorityBox.Value) ? (int)priorityBox.Value : 10;
        rule.DelayMs = !double.IsNaN(delayBox.Value) ? (int)delayBox.Value : 0;

        if (existing is null)
        {
            App.Controller.Config.Rules.Add(rule);
        }

        App.Controller.SaveConfig();
        RenderRules();
        ShowInfo(InfoBarSeverity.Success, Loc.F("Rules.RuleSaved", rule.Name));
    }
}
