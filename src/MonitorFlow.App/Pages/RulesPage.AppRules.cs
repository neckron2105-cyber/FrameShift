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
    private void RenderAppRules()
    {
        AppRulesListPanel.Children.Clear();
        var rules = App.Controller.Config.ProcessRules.OrderBy(r => r.Priority).ToList();
        if (rules.Count == 0)
        {
            AppRulesListPanel.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
                BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(18, 14, 18, 14),
                Child = new TextBlock
                {
                    Text = Loc.T("Rules.AppRulesEmpty"),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
                }
            });
            return;
        }

        foreach (var rule in rules)
        {
            AppRulesListPanel.Children.Add(BuildAppRuleCard(rule));
        }
    }

    private Border BuildAppRuleCard(ProcessTriggerRule rule)
    {
        var targetProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
        var revertProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.RevertProfileId);
        bool isActiveNow = App.Controller.ProcessRuleEngine.IsRuleCurrentlyActive(rule.Id);

        string revertText = rule.RevertMode switch
        {
            RuleRevertMode.RestorePreviousProfile => Loc.T("Rules.OnCloseRestore"),
            RuleRevertMode.ApplySpecificProfile => Loc.F("Rules.OnCloseApply", revertProfile?.Name ?? "—"),
            _ => Loc.T("Rules.OnCloseNothing")
        };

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

        var left = new StackPanel { Spacing = 5 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(ConsoleIcons.Create(ConsoleIconKind.Controller, 16));
        titleRow.Children.Add(new TextBlock
        {
            Text = rule.Name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });

        if (isActiveNow)
        {
            titleRow.Children.Add(new TextBlock
            {
                Text = "· " + Loc.T("Rules.ActiveNow"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        left.Children.Add(titleRow);
        left.Children.Add(new TextBlock
        {
            Text = Loc.F("Rules.WhenOpens", ProcessService.NormalizeProcessName(rule.ProcessName), targetProfile?.Name ?? "—"),
            FontSize = 13
        });
        left.Children.Add(new TextBlock
        {
            Text = revertText,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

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
            if (targetProfile is null) return;
            await App.Controller.ApplyProfileAsync(targetProfile, wasAutomatic: false);
        };
        right.Children.Add(testBtn);

        var editBtn = new Button { Content = Loc.T("Rules.Edit") };
        editBtn.Click += async (_, _) => await ShowAppRuleEditorDialogAsync(rule);
        right.Children.Add(editBtn);

        var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 } };
        delBtn.Click += (_, _) =>
        {
            App.Controller.Config.ProcessRules.Remove(rule);
            App.Controller.SaveConfig();
            RenderRules();
        };
        right.Children.Add(delBtn);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        card.Child = grid;
        return card;
    }

    private async void NewAppRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Profiles.EmptyTitle"));
            return;
        }
        await ShowAppRuleEditorDialogAsync(null);
    }

    private async Task ShowAppRuleEditorDialogAsync(ProcessTriggerRule? existing)
    {
        var profiles = App.Controller.Config.Profiles;
        if (profiles.Count == 0) return;

        var runningApps = App.Controller.ProcessService.GetRunningUserAppNames();

        var nameBox = new TextBox
        {
            Header = Loc.T("Rules.RuleName"),
            Text = existing?.Name ?? Loc.T("Rules.DefaultAppRuleName")
        };

        var runningPicker = new ComboBox
        {
            Header = Loc.T("Rules.RunningAppsPicker"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        runningPicker.Items.Add("—");
        foreach (var app in runningApps)
        {
            runningPicker.Items.Add(app);
        }
        runningPicker.SelectedIndex = 0;

        var procBox = new TextBox
        {
            Header = Loc.T("Rules.ProcessNameHeader"),
            PlaceholderText = "cyberpunk2077",
            Text = existing?.ProcessName ?? string.Empty
        };

        runningPicker.SelectionChanged += (_, _) =>
        {
            if (runningPicker.SelectedIndex > 0 && runningPicker.SelectedItem is string picked)
            {
                procBox.Text = picked;
                if (existing is null)
                {
                    nameBox.Text = $"Auto: {picked}";
                }
            }
        };

        var targetCombo = new ComboBox { Header = Loc.T("Rules.TargetProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selTarget = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            targetCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.TargetProfileId) selTarget = i;
        }
        targetCombo.SelectedIndex = selTarget;

        var revertCombo = new ComboBox { Header = Loc.T("Rules.OnExitAction"), HorizontalAlignment = HorizontalAlignment.Stretch };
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

        var content = new StackPanel
        {
            Spacing = 12,
            Width = 468,
            Children =
            {
                DialogChrome.CreateSection(Loc.T("Dialog.SectionProcess"), nameBox, runningPicker, procBox),
                DialogChrome.CreateSection(Loc.T("Dialog.SectionAction"), targetCombo, revertCombo, revertProfileCombo)
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7FC",
            title: existing is null ? Loc.T("Rules.AppRuleDialogNew") : Loc.T("Rules.AppRuleDialogEdit"),
            subtitle: Loc.T("Dialog.AppRuleSub"),
            content: content,
            primaryButtonText: Loc.T("Rules.Save"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        string normalizedProc = ProcessService.NormalizeProcessName(procBox.Text);
        if (string.IsNullOrWhiteSpace(normalizedProc))
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.ProcessRequired"));
            return;
        }

        var chosenTarget = profiles[Math.Max(0, targetCombo.SelectedIndex)];
        var chosenRevert = profiles[Math.Max(0, revertProfileCombo.SelectedIndex)];

        var rule = existing ?? new ProcessTriggerRule();
        rule.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? $"Auto: {normalizedProc}" : nameBox.Text.Trim();
        rule.ProcessName = normalizedProc;
        rule.TargetProfileId = chosenTarget.Id;
        rule.RevertMode = RevertModeOptions.FromIndex(revertCombo.SelectedIndex);
        rule.RevertProfileId = rule.RevertMode == RuleRevertMode.ApplySpecificProfile ? chosenRevert.Id : null;

        if (existing is null)
        {
            App.Controller.Config.ProcessRules.Add(rule);
        }

        App.Controller.SaveConfig();
        RenderRules();
        ShowInfo(InfoBarSeverity.Success, Loc.F("Rules.AppRuleSaved", rule.Name));
    }
}
