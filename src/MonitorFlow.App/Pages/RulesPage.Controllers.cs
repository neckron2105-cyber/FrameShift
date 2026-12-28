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
    private void UpdateXInputStatusBadge()
    {
        var controllers = App.Controller.XInputService.GetConnectedControllers();
        int connectedCount = Math.Max(controllers.Count, App.Controller.XInputService.GetConnectedSlots().Count);
        XInputStatusText.Text = connectedCount > 0
            ? Loc.F("Rules.ControllersConnected", connectedCount)
            : Loc.T("Rules.NoControllerNow");

        string snapshot = string.Join("|", controllers.Select(c => c.DeviceId));
        if (!string.Equals(snapshot, _lastControllerSnapshot, StringComparison.Ordinal))
        {
            _lastControllerSnapshot = snapshot;
            RenderControllerAssignments();
        }
    }

    private void RenderXInputCard()
    {
        _suppressXInputEvents = true;
        try
        {
            var cfg = App.Controller.Config.XInputTrigger;
            var profiles = App.Controller.Config.Profiles;

            int connectedCount = App.Controller.XInputService.GetConnectedSlots().Count;
            XInputStatusText.Text = connectedCount > 0
                ? Loc.F("Rules.ControllersConnected", connectedCount)
                : Loc.T("Rules.NoControllerNow");

            XInputEnableSwitch.IsOn = cfg.IsEnabled;
            XInputAskConfirmCheck.IsChecked = cfg.AskConfirmation;
            XInputGamepadConfirmCheck.IsChecked = cfg.AllowGamepadConfirm;
            XInputRevertCheck.IsChecked = cfg.RevertOnAllDisconnected;
            XInputProtectGameRevertCheck.IsChecked = cfg.ProtectRevertInGames;
            XInputProtectGameRevertCheck.IsEnabled = cfg.RevertOnAllDisconnected;
            XInputTimeoutBox.Value = Math.Clamp(cfg.PromptTimeoutSeconds, 5, 60);

            XInputTargetProfileCombo.Items.Clear();
            int targetIdx = -1;
            for (int i = 0; i < profiles.Count; i++)
            {
                XInputTargetProfileCombo.Items.Add(profiles[i].Name);
                if (profiles[i].Id == cfg.TargetProfileId) targetIdx = i;
            }
            if (targetIdx < 0 && profiles.Count > 0)
            {
                targetIdx = ProfileSuggestions.ControllerProfileIndex(profiles);
            }
            XInputTargetProfileCombo.SelectedIndex = targetIdx;

            XInputRevertProfileCombo.Items.Clear();
            XInputRevertProfileCombo.Items.Add(Loc.T("Rules.RestorePrevious"));
            int revertIdx = 0;
            for (int i = 0; i < profiles.Count; i++)
            {
                XInputRevertProfileCombo.Items.Add(profiles[i].Name);
                if (profiles[i].Id == cfg.RevertProfileId) revertIdx = i + 1;
            }
            XInputRevertProfileCombo.SelectedIndex = revertIdx;
            XInputRevertProfileCombo.IsEnabled = cfg.RevertOnAllDisconnected;

            RenderControllerAssignments();
        }
        finally
        {
            _suppressXInputEvents = false;
        }
    }

    private void RenderControllerAssignments()
    {
        ControllerAssignmentsPanel.Children.Clear();
        var assignments = App.Controller.Config.XInputTrigger.ControllerAssignments;
        var liveControllers = App.Controller.XInputService.GetConnectedControllers();

        if (assignments.Count == 0)
        {
            ControllerAssignmentsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Rules.PerControllerEmpty"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            });
            return;
        }

        foreach (var item in assignments)
        {
            bool isConnectedNow = liveControllers.Any(c =>
                string.Equals(c.DeviceId, item.ControllerId, StringComparison.OrdinalIgnoreCase) ||
                (!c.IsUniqueHardwareId && item.VendorId != 0 && c.VendorId == item.VendorId && c.ProductId == item.ProductId));

            var profile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == item.TargetProfileId);

            var rowCard = new Border
            {
                Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
                BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10)
            };

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            var topLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

            topLine.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(isConnectedNow
                    ? Color.FromArgb(255, 34, 197, 94)
                    : Color.FromArgb(255, 100, 112, 132)),
                VerticalAlignment = VerticalAlignment.Center
            });

            topLine.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.ControllerName) ? Loc.T("Rules.GenericController") : item.ControllerName,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });

            string platformLabel = item.IsPlayStation ? "PlayStation" : "Xbox / XInput";
            string connLabel = isConnectedNow ? Loc.T("Rules.PerControllerConnectedNow") : Loc.T("Rules.PerControllerOffline");
            topLine.Children.Add(new TextBlock
            {
                Text = $"· {platformLabel} · {connLabel}",
                FontSize = 11.5,
                Foreground = isConnectedNow
                    ? new SolidColorBrush(Color.FromArgb(255, 34, 197, 94))
                    : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });

            left.Children.Add(topLine);

            string modeLabel = item.AutoSwitchWithoutPrompt
                ? Loc.T("Rules.PerControllerAutoBadge")
                : Loc.T("Rules.PerControllerAskBadge");
            left.Children.Add(new TextBlock
            {
                Text = $"→  {profile?.Name ?? "—"}   ·   {modeLabel}",
                FontSize = 12.5,
                Foreground = (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"]
            });

            var revProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == item.RevertProfileId);
            string offText = item.RevertMode switch
            {
                RuleRevertMode.ApplySpecificProfile => Loc.F("Rules.PerControllerOffApply", revProfile?.Name ?? "—"),
                RuleRevertMode.DoNothing => Loc.T("Rules.PerControllerOffNothing"),
                _ => Loc.T("Rules.PerControllerOffRestore")
            };
            left.Children.Add(new TextBlock
            {
                Text = offText,
                FontSize = 11.5,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            });

            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

            var sw = new ToggleSwitch { IsOn = item.IsEnabled, OnContent = "", OffContent = "", MinWidth = 44 };
            sw.Toggled += (_, _) =>
            {
                item.IsEnabled = sw.IsOn;
                App.Controller.SaveConfig();
            };
            right.Children.Add(sw);

            var editBtn = new Button { Content = Loc.T("Rules.Edit") };
            editBtn.Click += async (_, _) => await ShowControllerAssignmentDialogAsync(item);
            right.Children.Add(editBtn);

            var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 13 } };
            delBtn.Click += (_, _) =>
            {
                App.Controller.Config.XInputTrigger.ControllerAssignments.Remove(item);
                App.Controller.SaveConfig();
                RenderControllerAssignments();
            };
            right.Children.Add(delBtn);

            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            rowCard.Child = grid;
            ControllerAssignmentsPanel.Children.Add(rowCard);
        }
    }

    private async void AssignControllerButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Profiles.EmptyTitle"));
            return;
        }

        await ShowControllerAssignmentDialogAsync(null);
    }

    private async Task ShowControllerAssignmentDialogAsync(ControllerProfileAssignment? existing)
    {
        var profiles = App.Controller.Config.Profiles;
        if (profiles.Count == 0) return;

        var detectedControllers = App.Controller.XInputService.GetConnectedControllers().ToList();

        var controllerCombo = new ComboBox
        {
            Header = Loc.T("Rules.PerControllerPicker"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var noCtrlWarning = new TextBlock
        {
            Text = Loc.T("Rules.PerControllerNoneDetected"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            Visibility = Visibility.Collapsed
        };

        var nicknameBox = new TextBox
        {
            Header = Loc.T("Rules.PerControllerNickname"),
            PlaceholderText = Loc.T("Rules.NicknameExample"),
            Text = existing?.ControllerName ?? string.Empty
        };

        void PopulateDetectedControllers()
        {
            detectedControllers = App.Controller.XInputService.GetConnectedControllers().ToList();
            controllerCombo.Items.Clear();

            if (existing is not null)
            {
                string existingTag = existing.VendorId != 0
                    ? $"{existing.ControllerName} ({existing.VendorId:X4}:{existing.ProductId:X4})"
                    : existing.ControllerName;
                controllerCombo.Items.Add(existingTag);
                controllerCombo.SelectedIndex = 0;
                controllerCombo.IsEnabled = false;
                noCtrlWarning.Visibility = Visibility.Collapsed;
                return;
            }

            foreach (var c in detectedControllers)
            {
                string idHint = c.VendorId != 0 ? $" ({c.VendorId:X4}:{c.ProductId:X4})" : string.Empty;
                controllerCombo.Items.Add($"{c.DisplayName}{idHint}");
            }

            if (detectedControllers.Count > 0)
            {
                controllerCombo.SelectedIndex = 0;
                controllerCombo.IsEnabled = true;
                noCtrlWarning.Visibility = Visibility.Collapsed;
                if (string.IsNullOrWhiteSpace(nicknameBox.Text))
                {
                    nicknameBox.Text = detectedControllers[0].DisplayName;
                }
            }
            else
            {
                controllerCombo.IsEnabled = false;
                noCtrlWarning.Visibility = Visibility.Visible;
            }
        }

        controllerCombo.SelectionChanged += (_, _) =>
        {
            if (existing is null &&
                controllerCombo.SelectedIndex >= 0 &&
                controllerCombo.SelectedIndex < detectedControllers.Count)
            {
                nicknameBox.Text = detectedControllers[controllerCombo.SelectedIndex].DisplayName;
            }
        };

        var detectBtn = new Button
        {
            Content = Loc.T("Rules.PerControllerDetectBtn"),
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = existing is null ? Visibility.Visible : Visibility.Collapsed
        };

        var profileCombo = new ComboBox
        {
            Header = Loc.T("Rules.TargetProfile"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        int profIdx = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            profileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.TargetProfileId)
            {
                profIdx = i;
            }
        }
        profileCombo.SelectedIndex = profIdx;

        var autoSwitchCheck = new CheckBox
        {
            Content = Loc.T("Rules.PerControllerAutoSwitch"),
            IsChecked = existing?.AutoSwitchWithoutPrompt ?? false
        };

        var revertModeCombo = new ComboBox
        {
            Header = Loc.T("Rules.PerControllerOnOffHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        revertModeCombo.Items.Add(Loc.T("Rules.RevertRestore"));
        revertModeCombo.Items.Add(Loc.T("Rules.RevertSpecific"));
        revertModeCombo.Items.Add(Loc.T("Rules.RevertNothing"));
        revertModeCombo.SelectedIndex = RevertModeOptions.ToIndex(existing?.RevertMode);

        var revertProfileCombo = new ComboBox
        {
            Header = Loc.T("Rules.PerControllerRevertProfile"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        int revProfIdx = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            revertProfileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.RevertProfileId)
            {
                revProfIdx = i;
            }
        }
        revertProfileCombo.SelectedIndex = revProfIdx;
        revertProfileCombo.Visibility = revertModeCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        revertModeCombo.SelectionChanged += (_, _) =>
        {
            revertProfileCombo.Visibility = revertModeCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        };

        var pickerRow = new Grid { ColumnSpacing = 8 };
        pickerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pickerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(controllerCombo, 0);
        Grid.SetColumn(detectBtn, 1);
        pickerRow.Children.Add(controllerCombo);
        pickerRow.Children.Add(detectBtn);

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(DialogChrome.CreateSection(
            Loc.T("Rules.PerControllerSectionDevice"),
            pickerRow,
            noCtrlWarning,
            nicknameBox));
        body.Children.Add(DialogChrome.CreateSection(
            Loc.T("Rules.PerControllerSectionProfile"),
            profileCombo,
            autoSwitchCheck));
        body.Children.Add(DialogChrome.CreateSection(
            Loc.T("Rules.PerControllerSectionRevert"),
            revertModeCombo,
            revertProfileCombo));

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7FC",
            title: existing is null ? Loc.T("Rules.PerControllerDialogTitle") : Loc.T("Rules.PerControllerDialogEditTitle"),
            subtitle: Loc.T("Rules.PerControllerDialogSub"),
            content: body,
            primaryButtonText: Loc.T("Rules.Save"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        void RefreshDialogCanSave()
        {
            dialog.IsPrimaryButtonEnabled = existing is not null || detectedControllers.Count > 0;
        }

        detectBtn.Click += (_, _) =>
        {
            PopulateDetectedControllers();
            RefreshDialogCanSave();
        };

        PopulateDetectedControllers();
        RefreshDialogCanSave();

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var targetProfile = profiles[Math.Max(0, profileCombo.SelectedIndex)];
        bool autoSwitch = autoSwitchCheck.IsChecked == true;
        var revertMode = RevertModeOptions.FromIndex(revertModeCombo.SelectedIndex);
        string? revertProfileId = revertMode == RuleRevertMode.ApplySpecificProfile &&
            revertProfileCombo.SelectedIndex >= 0 && revertProfileCombo.SelectedIndex < profiles.Count
            ? profiles[revertProfileCombo.SelectedIndex].Id
            : null;

        var saved = existing;
        if (saved is not null)
        {
            ControllerAssignments.Update(saved, nicknameBox.Text, targetProfile.Id, autoSwitch, revertMode, revertProfileId);
        }
        else if (controllerCombo.SelectedIndex >= 0 && controllerCombo.SelectedIndex < detectedControllers.Count)
        {
            saved = ControllerAssignments.Assign(
                App.Controller.Config.XInputTrigger.ControllerAssignments,
                detectedControllers[controllerCombo.SelectedIndex],
                nicknameBox.Text, targetProfile.Id, autoSwitch, revertMode, revertProfileId);
        }
        else
        {
            return;
        }

        App.Controller.SaveConfig();
        RenderControllerAssignments();
        ShowInfo(InfoBarSeverity.Success, Loc.F("Rules.PerControllerSaved", saved.ControllerName, targetProfile.Name));
    }

    private void XInputConfigChanged(object sender, RoutedEventArgs e)
    {
        SaveXInputSettings();
    }

    private void XInputConfigChanged(object sender, SelectionChangedEventArgs e)
    {
        SaveXInputSettings();
    }

    private void XInputTimeoutBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        SaveXInputSettings();
    }

    private void SaveXInputSettings()
    {
        if (_suppressXInputEvents) return;

        var cfg = App.Controller.Config.XInputTrigger;
        var profiles = App.Controller.Config.Profiles;

        cfg.IsEnabled = XInputEnableSwitch.IsOn;
        cfg.AskConfirmation = XInputAskConfirmCheck.IsChecked == true;
        cfg.AllowGamepadConfirm = XInputGamepadConfirmCheck.IsChecked == true;
        cfg.RevertOnAllDisconnected = XInputRevertCheck.IsChecked == true;
        cfg.ProtectRevertInGames = XInputProtectGameRevertCheck.IsChecked == true;
        XInputRevertProfileCombo.IsEnabled = cfg.RevertOnAllDisconnected;
        XInputProtectGameRevertCheck.IsEnabled = cfg.RevertOnAllDisconnected;

        if (!double.IsNaN(XInputTimeoutBox.Value))
        {
            cfg.PromptTimeoutSeconds = Math.Clamp((int)Math.Round(XInputTimeoutBox.Value), 5, 60);
        }

        cfg.TargetProfileId = XInputTargetProfileCombo.SelectedIndex >= 0 && XInputTargetProfileCombo.SelectedIndex < profiles.Count
            ? profiles[XInputTargetProfileCombo.SelectedIndex].Id
            : null;

        cfg.RevertProfileId = XInputRevertProfileCombo.SelectedIndex > 0 && (XInputRevertProfileCombo.SelectedIndex - 1) < profiles.Count
            ? profiles[XInputRevertProfileCombo.SelectedIndex - 1].Id
            : null;

        App.Controller.SaveConfig();
    }

    private async void TestXInputPromptButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.NeedProfileForPrompt"));
            return;
        }

        bool accepted = await App.Controller.TestXInputPromptAsync();
        ShowInfo(
            accepted ? InfoBarSeverity.Success : InfoBarSeverity.Informational,
            accepted ? Loc.T("Rules.PromptAccepted") : Loc.T("Rules.PromptCancelled"));
    }
}
