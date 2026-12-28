using Microsoft.UI.Text;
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
    private sealed class MonitorRowControls
    {
        public required MonitorProfileEntry Entry { get; init; }
        public required ComboBox ActionCombo { get; init; }
        public required CheckBox PrimaryCheck { get; init; }
        public required ComboBox HdrCombo { get; init; }
        public required ComboBox HdrColorProfileCombo { get; init; }
        public required CheckBox OverrideModeCheck { get; init; }
        public required StackPanel MetricsPanel { get; init; }
        public required NumberBox WidthBox { get; init; }
        public required NumberBox HeightBox { get; init; }
        public required NumberBox HzBox { get; init; }
        public required NumberBox DpiBox { get; init; }
        public required NumberBox PosXBox { get; init; }
        public required NumberBox PosYBox { get; init; }
    }

    private void BuildMonitorEditorRows(DisplayProfile profile)
    {
        ProfileMonitorsPanel.Children.Clear();
        _monitorRows.Clear();

        // Merge monitors already in profile + any other known/live monitors so user can easily configure all of them
        var entries = profile.Monitors.ToList();
        foreach (var known in App.Controller.GetAllKnownAndLiveMonitors())
        {
            bool exists = entries.Any(e =>
                string.Equals(e.MonitorId, known.MonitorId, StringComparison.OrdinalIgnoreCase) ||
                (e.EdidManufactureId != 0 && e.EdidManufactureId == known.EdidManufactureId && e.EdidProductCodeId == known.EdidProductCodeId));

            if (!exists)
            {
                entries.Add(new MonitorProfileEntry
                {
                    MonitorId = known.MonitorId,
                    MonitorFriendlyName = known.FriendlyName,
                    EdidManufactureId = known.EdidManufactureId,
                    EdidProductCodeId = known.EdidProductCodeId,
                    Action = MonitorAction.Ignore,
                    HdrState = HdrAction.Ignore
                });
            }
        }

        if (entries.Count == 0)
        {
            ProfileMonitorsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Profiles.NoKnownMonitors"),
                Opacity = 0.7
            });
            return;
        }

        var installedIccProfiles = App.Controller.ColorProfileService.GetInstalledColorProfiles();
        var palette = App.Controller.DynamicAccent.CurrentPalette;

        foreach (var entry in entries)
        {
            var box = new Border
            {
                Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
                BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9)
            };

            var rowShell = new Grid();
            rowShell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            rowShell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var statusRail = new Border
            {
                CornerRadius = new CornerRadius(8, 0, 0, 8)
            };
            Grid.SetColumn(statusRail, 0);
            rowShell.Children.Add(statusRail);

            var stack = new StackPanel { Spacing = 10, Padding = new Thickness(14, 12, 14, 12) };

            // Header row: Name + Action + Primary
            var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            headerRow.Children.Add(new TextBlock
            {
                Text = entry.MonitorFriendlyName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 14.5,
                Width = 200,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var actionCombo = new ComboBox { Header = Loc.T("Profiles.State"), Width = 155 };
            actionCombo.Items.Add(Loc.T("Profiles.ActionEnable"));
            actionCombo.Items.Add(Loc.T("Profiles.ActionDisconnect"));
            actionCombo.Items.Add(Loc.T("Profiles.ActionIgnore"));
            actionCombo.SelectedIndex = entry.Action switch
            {
                MonitorAction.Enable => 0,
                MonitorAction.Disconnect => 1,
                _ => 2
            };
            headerRow.Children.Add(actionCombo);

            var primaryCheck = new CheckBox
            {
                Content = Loc.T("Monitors.Primary"),
                IsChecked = entry.IsPrimary,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            headerRow.Children.Add(primaryCheck);

            stack.Children.Add(headerRow);

            // Detail section (hidden cleanly when monitor is set to Disconnect)
            var activeOptionsStack = new StackPanel { Spacing = 10 };

            // HDR & Windows HDR Color Profile row
            var hdrRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            var hdrCombo = new ComboBox { Header = "HDR", Width = 195 };
            hdrCombo.Items.Add(Loc.T("Profiles.HdrIgnore"));
            hdrCombo.Items.Add(Loc.T("Profiles.HdrEnable"));
            hdrCombo.Items.Add(Loc.T("Profiles.HdrDisable"));
            hdrCombo.SelectedIndex = entry.HdrState switch
            {
                HdrAction.Enable => 1,
                HdrAction.Disable => 2,
                _ => 0
            };
            hdrRow.Children.Add(hdrCombo);

            var hdrColorCombo = new ComboBox { Header = Loc.T("Monitors.HdrColorProfile"), Width = 280 };
            hdrColorCombo.Items.Add(Loc.T("Profiles.HdrIgnore"));
            int selIcc = 0;
            for (int i = 0; i < installedIccProfiles.Count; i++)
            {
                hdrColorCombo.Items.Add(installedIccProfiles[i]);
                if (!string.IsNullOrWhiteSpace(entry.HdrColorProfileName) &&
                    string.Equals(installedIccProfiles[i], entry.HdrColorProfileName, StringComparison.OrdinalIgnoreCase))
                {
                    selIcc = i + 1;
                }
            }
            if (selIcc == 0 && !string.IsNullOrWhiteSpace(entry.HdrColorProfileName))
            {
                hdrColorCombo.Items.Add(entry.HdrColorProfileName);
                selIcc = hdrColorCombo.Items.Count - 1;
            }
            hdrColorCombo.SelectedIndex = selIcc;
            hdrRow.Children.Add(hdrColorCombo);

            activeOptionsStack.Children.Add(hdrRow);

            // Opt-in override checkbox (default OFF so Windows resolution/Hz/DPI stay untouched!)
            var overrideCheck = new CheckBox
            {
                Content = Loc.T("Profiles.OverrideCheck"),
                IsChecked = entry.OverrideDisplaySettings
            };
            activeOptionsStack.Children.Add(overrideCheck);

            // Second row: Resolution, Hz, DPI, Position (visible only when opted in)
            var metricsRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Visibility = entry.OverrideDisplaySettings ? Visibility.Visible : Visibility.Collapsed
            };
            var wBox = new NumberBox { Header = Loc.T("Profiles.Width"), Width = 95, Minimum = 0, Value = entry.Width ?? double.NaN, PlaceholderText = "Auto" };
            var hBox = new NumberBox { Header = Loc.T("Profiles.Height"), Width = 95, Minimum = 0, Value = entry.Height ?? double.NaN, PlaceholderText = "Auto" };
            var hzBox = new NumberBox { Header = "Hz", Width = 85, Minimum = 0, Value = entry.RefreshRateHz ?? double.NaN, PlaceholderText = "Auto" };
            var dpiBox = new NumberBox { Header = Loc.T("Profiles.ScalePct"), Width = 95, Minimum = 100, Maximum = 500, SmallChange = 25, Value = entry.DpiScalePercent ?? double.NaN, PlaceholderText = Loc.T("Profiles.Keep") };
            var xBox = new NumberBox { Header = "Pos X", Width = 95, Value = entry.PositionX };
            var yBox = new NumberBox { Header = "Pos Y", Width = 95, Value = entry.PositionY };

            metricsRow.Children.Add(wBox);
            metricsRow.Children.Add(hBox);
            metricsRow.Children.Add(hzBox);
            metricsRow.Children.Add(dpiBox);
            metricsRow.Children.Add(xBox);
            metricsRow.Children.Add(yBox);

            overrideCheck.Checked += (_, _) => metricsRow.Visibility = Visibility.Visible;
            overrideCheck.Unchecked += (_, _) => metricsRow.Visibility = Visibility.Collapsed;

            activeOptionsStack.Children.Add(metricsRow);
            stack.Children.Add(activeOptionsStack);

            void RefreshRowVisibility()
            {
                bool isDisconnected = actionCombo.SelectedIndex == 1;
                bool isEnabled = actionCombo.SelectedIndex == 0;
                bool isHdrEnabled = hdrCombo.SelectedIndex == 1;

                statusRail.Background = new SolidColorBrush(isEnabled
                    ? palette.Accent
                    : isDisconnected
                        ? Color.FromArgb(255, 38, 44, 56)
                        : Color.FromArgb(255, 92, 102, 120));

                primaryCheck.Visibility = isDisconnected ? Visibility.Collapsed : Visibility.Visible;
                activeOptionsStack.Visibility = isDisconnected ? Visibility.Collapsed : Visibility.Visible;

                // Only show Windows HDR Color Profile selector when HDR is set to Activar HDR!
                hdrColorCombo.Visibility = !isDisconnected && isHdrEnabled
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            RefreshRowVisibility();

            Grid.SetColumn(stack, 1);
            rowShell.Children.Add(stack);
            box.Child = rowShell;
            ProfileMonitorsPanel.Children.Add(box);

            var rowCtrl = new MonitorRowControls
            {
                Entry = entry,
                ActionCombo = actionCombo,
                PrimaryCheck = primaryCheck,
                HdrCombo = hdrCombo,
                HdrColorProfileCombo = hdrColorCombo,
                OverrideModeCheck = overrideCheck,
                MetricsPanel = metricsRow,
                WidthBox = wBox,
                HeightBox = hBox,
                HzBox = hzBox,
                DpiBox = dpiBox,
                PosXBox = xBox,
                PosYBox = yBox
            };

            primaryCheck.Checked += (_, _) =>
            {
                // Enforce single primary monitor
                foreach (var other in _monitorRows)
                {
                    if (!ReferenceEquals(other, rowCtrl))
                    {
                        other.PrimaryCheck.IsChecked = false;
                    }
                }
                if (actionCombo.SelectedIndex == 1) actionCombo.SelectedIndex = 0;
            };

            hdrCombo.SelectionChanged += (_, _) => RefreshRowVisibility();

            actionCombo.SelectionChanged += (_, _) =>
            {
                if (actionCombo.SelectedIndex == 1)
                {
                    primaryCheck.IsChecked = false;
                }

                RefreshRowVisibility();

                var candidate = BuildMonitorEntriesFromRows();
                var check = ProfileValidator.ValidateMonitorEntries(candidate);
                if (!check.Success)
                {
                    ShowInfo(InfoBarSeverity.Warning, check.Message);
                }
            };

            _monitorRows.Add(rowCtrl);
        }
    }

    private List<MonitorProfileEntry> BuildMonitorEntriesFromRows()
    {
        var entries = new List<MonitorProfileEntry>(_monitorRows.Count);
        foreach (var row in _monitorRows)
        {
            var action = row.ActionCombo.SelectedIndex switch
            {
                0 => MonitorAction.Enable,
                1 => MonitorAction.Disconnect,
                _ => MonitorAction.Ignore
            };

            var hdr = row.HdrCombo.SelectedIndex switch
            {
                1 => HdrAction.Enable,
                2 => HdrAction.Disable,
                _ => HdrAction.Ignore
            };

            entries.Add(MonitorEntries.FromEditor(
                row.Entry,
                action,
                isPrimary: row.PrimaryCheck.IsChecked == true,
                hdr,
                hdrColorProfile: row.HdrColorProfileCombo.SelectedIndex > 0 ? row.HdrColorProfileCombo.SelectedItem?.ToString() : null,
                overrideMode: row.OverrideModeCheck.IsChecked == true,
                row.WidthBox.Value,
                row.HeightBox.Value,
                row.HzBox.Value,
                row.DpiBox.Value,
                row.PosXBox.Value,
                row.PosYBox.Value));
        }

        return entries;
    }

    private void SyncMonitorsFromLiveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;
        var audio = App.Controller.AudioService.GetDefaultPlaybackDevice();
        var snapshot = App.Controller.DisplayService.CaptureCurrentProfile(_selectedProfile.Name, audio?.Id, audio?.Name);

        // Preserve previously configured offline monitors (e.g. TV currently turned off)
        _selectedProfile.Monitors = MonitorEntries.MergeKeepingOffline(snapshot.Monitors, _selectedProfile.Monitors);
        BuildMonitorEditorRows(_selectedProfile);
        ShowInfo(InfoBarSeverity.Informational, Loc.T("Profiles.SyncedLive"));
    }
}
