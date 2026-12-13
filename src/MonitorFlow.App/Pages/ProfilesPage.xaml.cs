using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace MonitorFlow.App.Pages;

public sealed partial class ProfilesPage : Page
{
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;

    private DisplayProfile? _selectedProfile;
    private HotkeyBinding? _editingHotkey;
    private readonly List<MonitorRowControls> _monitorRows = [];
    private bool _suppressListSelection;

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

    public ProfilesPage()
    {
        InitializeComponent();
        Loaded += ProfilesPage_Loaded;
    }

    private void ProfilesPage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedLabels();
        ReloadProfilesList();
    }

    private void ApplyLocalizedLabels()
    {
        ProfilesTitleText.Text = Loc.T("Profiles.Title");
        ProfilesSubtitleText.Text = Loc.T("Profiles.Subtitle");
        CaptureCurrentBtnText.Text = Loc.T("Profiles.CaptureCurrent");
        NewProfileBtnText.Text = Loc.T("Profiles.New");
        ApplyNowBtnText.Text = Loc.T("Profiles.ApplyNow");
        Test15sBtnText.Text = Loc.T("Profiles.Test15s");
        SaveProfileBtnText.Text = Loc.T("Profiles.Save");
        GeneralCardTitleText.Text = Loc.T("Profiles.GeneralCard");
        ProfileNameBox.Header = Loc.T("Profiles.NameHeader");
        ProfileDescBox.Header = Loc.T("Profiles.DescHeader");
        ProfileDescBox.PlaceholderText = Loc.T("Profiles.Optional");
        HotkeyBox.Header = Loc.T("Profiles.HotkeyHeader");
        HotkeyBox.PlaceholderText = Loc.T("Profiles.NoHotkey");
        ClearHotkeyBtn.Content = Loc.T("Profiles.Clear");
        MonitorsCardTitleText.Text = Loc.T("Profiles.MonitorsCard");
        SyncLiveBtn.Content = Loc.T("Profiles.SyncLive");
        AudioCardTitleText.Text = Loc.T("Profiles.AudioCard");
        AudioDeviceCombo.Header = Loc.T("Profiles.PlaybackDevice");
        CustomAudioNameBox.Header = Loc.T("Profiles.CustomAudioHeader");
        AppsCardTitleText.Text = Loc.T("Profiles.AppsCard");
        LaunchAppsTitleText.Text = Loc.T("Profiles.LaunchAppsHeader");
        NewLaunchPathBox.PlaceholderText = Loc.T("Profiles.LaunchPlaceholder");
        NewLaunchArgsBox.PlaceholderText = Loc.T("Profiles.ArgsPlaceholder");
        AddLaunchBtn.Content = Loc.T("Profiles.Add");
        CloseAppsTitleText.Text = Loc.T("Profiles.CloseAppsHeader");
        NewCloseProcessBox.PlaceholderText = Loc.T("Profiles.ClosePlaceholder");
        NewCloseForceCheck.Content = Loc.T("Profiles.ForceKill");
        AddCloseBtn.Content = Loc.T("Profiles.Add");
    }

    private void ReloadProfilesList(string? selectId = null)
    {
        _suppressListSelection = true;
        ProfilesListView.Items.Clear();

        var profiles = App.Controller.Config.Profiles;
        int indexToSelect = -1;

        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            var itemStack = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
            var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            titleLine.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold });

            if (string.Equals(p.Id, App.Controller.ProfileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
            {
                titleLine.Children.Add(new TextBlock
                {
                    Text = Loc.T("Profiles.ActiveBadge"),
                    FontSize = 11,
                    Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            itemStack.Children.Add(titleLine);

            int enabledCount = p.Monitors.Count(m => m.Action == MonitorAction.Enable);
            int offCount = p.Monitors.Count(m => m.Action == MonitorAction.Disconnect);
            string sub = Loc.F("Profiles.SummaryCounts", enabledCount, offCount);
            if (p.Hotkey is { IsValid: true }) sub += $" · {p.Hotkey.DisplayText}";
            itemStack.Children.Add(new TextBlock { Text = sub, FontSize = 11, Opacity = 0.7 });

            var lvi = new ListViewItem { Content = itemStack, Tag = p.Id };
            ProfilesListView.Items.Add(lvi);

            if (selectId is not null && p.Id == selectId) indexToSelect = i;
        }

        if (indexToSelect < 0 && profiles.Count > 0)
        {
            indexToSelect = _selectedProfile is not null
                ? profiles.FindIndex(p => p.Id == _selectedProfile.Id)
                : 0;
            if (indexToSelect < 0) indexToSelect = 0;
        }

        _suppressListSelection = false;

        if (indexToSelect >= 0 && indexToSelect < ProfilesListView.Items.Count)
        {
            ProfilesListView.SelectedIndex = indexToSelect;
            LoadProfileIntoEditor(profiles[indexToSelect]);
        }
        else
        {
            _selectedProfile = null;
            EditorRoot.Visibility = Visibility.Collapsed;
            EmptyStatePanel.Visibility = Visibility.Visible;
        }
    }

    private void ProfilesListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressListSelection) return;
        if (ProfilesListView.SelectedItem is ListViewItem { Tag: string id })
        {
            var profile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == id);
            if (profile is not null)
            {
                LoadProfileIntoEditor(profile);
            }
        }
    }

    private void LoadProfileIntoEditor(DisplayProfile profile)
    {
        _selectedProfile = profile;
        EditorRoot.Visibility = Visibility.Visible;
        EmptyStatePanel.Visibility = Visibility.Collapsed;

        EditorTitleText.Text = Loc.F("Profiles.Editing", profile.Name);
        ProfileNameBox.Text = profile.Name;
        ProfileDescBox.Text = profile.Description;

        _editingHotkey = profile.Hotkey is null
            ? null
            : new HotkeyBinding
            {
                Modifiers = profile.Hotkey.Modifiers,
                VirtualKey = profile.Hotkey.VirtualKey,
                DisplayText = profile.Hotkey.DisplayText
            };
        HotkeyBox.Text = _editingHotkey?.DisplayText ?? string.Empty;

        BuildMonitorEditorRows(profile);
        PopulateAudioSelector(profile);
        RenderAppsLists(profile);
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
                Text = "No hay monitores conocidos todavía. Haz clic en 'Sincronizar con estado actual'.",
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
            var wBox = new NumberBox { Header = "Ancho", Width = 95, Minimum = 0, Value = entry.Width ?? double.NaN, PlaceholderText = "Auto" };
            var hBox = new NumberBox { Header = "Alto", Width = 95, Minimum = 0, Value = entry.Height ?? double.NaN, PlaceholderText = "Auto" };
            var hzBox = new NumberBox { Header = "Hz", Width = 85, Minimum = 0, Value = entry.RefreshRateHz ?? double.NaN, PlaceholderText = "Auto" };
            var dpiBox = new NumberBox { Header = "Escala %", Width = 95, Minimum = 100, Maximum = 500, SmallChange = 25, Value = entry.DpiScalePercent ?? double.NaN, PlaceholderText = "Mantener" };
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

    private void PopulateAudioSelector(DisplayProfile profile)
    {
        AudioDeviceCombo.Items.Clear();
        AudioDeviceCombo.Items.Add(Loc.T("Profiles.NoAudioChange"));

        var devices = App.Controller.CurrentAudioDevices;
        int selectedIdx = 0;

        for (int i = 0; i < devices.Count; i++)
        {
            AudioDeviceCombo.Items.Add(devices[i]);
            if ((!string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceId) &&
                 string.Equals(devices[i].Id, profile.DefaultAudioDeviceId, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName) &&
                 string.Equals(devices[i].Name, profile.DefaultAudioDeviceName, StringComparison.OrdinalIgnoreCase)))
            {
                selectedIdx = i + 1;
            }
        }

        AudioDeviceCombo.SelectedIndex = selectedIdx;
        CustomAudioNameBox.Text = selectedIdx == 0 && !string.IsNullOrWhiteSpace(profile.DefaultAudioDeviceName)
            ? profile.DefaultAudioDeviceName
            : string.Empty;
    }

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

            var removeBtn = new Button { Content = "Quitar" };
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

            string baseText = close.ForceKill ? $"{close.ProcessName} (forzar cierre)" : close.ProcessName;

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

            var removeBtn = new Button { Content = "Quitar" };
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

            bool overrideMode = row.OverrideModeCheck.IsChecked == true;
            int? w = overrideMode && !double.IsNaN(row.WidthBox.Value) && row.WidthBox.Value >= 640 ? (int)Math.Round(row.WidthBox.Value) : null;
            int? h = overrideMode && !double.IsNaN(row.HeightBox.Value) && row.HeightBox.Value >= 480 ? (int)Math.Round(row.HeightBox.Value) : null;
            double? hz = overrideMode && !double.IsNaN(row.HzBox.Value) && row.HzBox.Value >= 23 ? Math.Round(row.HzBox.Value, 2) : null;
            int? dpi = overrideMode && !double.IsNaN(row.DpiBox.Value) && row.DpiBox.Value >= 100 ? (int)Math.Round(row.DpiBox.Value) : null;
            int px = overrideMode && !double.IsNaN(row.PosXBox.Value) ? (int)Math.Round(row.PosXBox.Value) : 0;
            int py = overrideMode && !double.IsNaN(row.PosYBox.Value) ? (int)Math.Round(row.PosYBox.Value) : 0;

            entries.Add(new MonitorProfileEntry
            {
                MonitorId = row.Entry.MonitorId,
                MonitorFriendlyName = row.Entry.MonitorFriendlyName,
                EdidManufactureId = row.Entry.EdidManufactureId,
                EdidProductCodeId = row.Entry.EdidProductCodeId,
                Action = action,
                IsPrimary = row.PrimaryCheck.IsChecked == true && action != MonitorAction.Disconnect,
                OverrideDisplaySettings = overrideMode,
                Width = w,
                Height = h,
                RefreshRateHz = hz,
                RefreshRateNumerator = hz is > 0 ? (uint)Math.Round(hz.Value * 1000) : null,
                RefreshRateDenominator = hz is > 0 ? 1000u : null,
                DpiScalePercent = dpi,
                PositionX = px,
                PositionY = py,
                HdrState = action == MonitorAction.Disconnect ? HdrAction.Ignore : hdr,
                HdrColorProfileName = action != MonitorAction.Disconnect &&
                                      hdr == HdrAction.Enable &&
                                      row.HdrColorProfileCombo.SelectedIndex > 0
                    ? row.HdrColorProfileCombo.SelectedItem?.ToString()
                    : null
            });
        }

        return entries;
    }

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

    private bool TryCommitEditorToSelectedProfile()
    {
        if (_selectedProfile is null) return false;

        var candidateEntries = BuildMonitorEntriesFromRows();
        var validation = ProfileValidator.ValidateMonitorEntries(candidateEntries);
        if (!validation.Success)
        {
            ShowInfo(InfoBarSeverity.Error, validation.Message);
            return false;
        }

        _selectedProfile.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? "Perfil sin nombre" : ProfileNameBox.Text.Trim();
        _selectedProfile.Description = ProfileDescBox.Text?.Trim() ?? string.Empty;
        _selectedProfile.Hotkey = _editingHotkey;

        _selectedProfile.Monitors.Clear();
        _selectedProfile.Monitors.AddRange(candidateEntries);

        if (AudioDeviceCombo.SelectedItem is AudioDeviceInfo chosenAudio)
        {
            _selectedProfile.DefaultAudioDeviceId = chosenAudio.Id;
            _selectedProfile.DefaultAudioDeviceName = chosenAudio.Name;
        }
        else if (!string.IsNullOrWhiteSpace(CustomAudioNameBox.Text))
        {
            _selectedProfile.DefaultAudioDeviceId = null;
            _selectedProfile.DefaultAudioDeviceName = CustomAudioNameBox.Text.Trim();
        }
        else
        {
            _selectedProfile.DefaultAudioDeviceId = null;
            _selectedProfile.DefaultAudioDeviceName = null;
        }

        return true;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        e.Handled = true;
        var key = e.Key;

        // Ignore pure modifier presses
        if (key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        uint mods = 0;
        var parts = new List<string>();

        if (IsKeyDown(VirtualKey.Control)) { mods |= MOD_CONTROL; parts.Add("Ctrl"); }
        if (IsKeyDown(VirtualKey.Menu)) { mods |= MOD_ALT; parts.Add("Alt"); }
        if (IsKeyDown(VirtualKey.Shift)) { mods |= MOD_SHIFT; parts.Add("Shift"); }
        if (IsKeyDown(VirtualKey.LeftWindows) || IsKeyDown(VirtualKey.RightWindows)) { mods |= MOD_WIN; parts.Add("Win"); }

        if (mods == 0)
        {
            ShowInfo(InfoBarSeverity.Informational, "Incluye al menos una tecla modificadora (Ctrl, Alt, Shift o Win) para el atajo global.");
            return;
        }

        string keyName = FormatKeyName(key);
        parts.Add(keyName);

        _editingHotkey = new HotkeyBinding
        {
            Modifiers = mods,
            VirtualKey = (uint)key,
            DisplayText = string.Join(" + ", parts)
        };
        HotkeyBox.Text = _editingHotkey.DisplayText;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static string FormatKeyName(VirtualKey key)
    {
        string raw = key.ToString();
        if (raw.StartsWith("Number", StringComparison.Ordinal) && raw.Length == 7)
        {
            return raw[6..];
        }
        return raw;
    }

    private void ClearHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _editingHotkey = null;
        HotkeyBox.Text = string.Empty;
    }

    private void CaptureCurrentButton_Click(object sender, RoutedEventArgs e)
    {
        var saved = App.Controller.CaptureCurrentAsProfile($"Perfil {App.Controller.Config.Profiles.Count + 1}");
        ReloadProfilesList(saved.Id);
        ShowInfo(InfoBarSeverity.Success, $"Perfil '{saved.Name}' capturado desde el estado actual.");
    }

    private void NewEmptyProfileButton_Click(object sender, RoutedEventArgs e)
    {
        var profile = new DisplayProfile { Name = $"Nuevo Perfil {App.Controller.Config.Profiles.Count + 1}" };
        App.Controller.Config.Profiles.Add(profile);
        App.Controller.SaveConfig();
        ReloadProfilesList(profile.Id);
    }

    private void SaveProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCommitEditorToSelectedProfile() || _selectedProfile is null) return;
        App.Controller.SaveConfig();
        ReloadProfilesList(_selectedProfile.Id);
        ShowInfo(InfoBarSeverity.Success, $"Perfil '{_selectedProfile.Name}' guardado correctamente.");
    }

    private async void ApplySelectedProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCommitEditorToSelectedProfile() || _selectedProfile is null) return;
        App.Controller.SaveConfig();
        await App.Controller.ApplyProfileAsync(_selectedProfile, wasAutomatic: false);
        ReloadProfilesList(_selectedProfile.Id);
    }

    private void DuplicateProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCommitEditorToSelectedProfile() || _selectedProfile is null) return;
        var clone = _selectedProfile.Clone();
        App.Controller.Config.Profiles.Add(clone);
        App.Controller.SaveConfig();
        ReloadProfilesList(clone.Id);
    }

    private async void DeleteProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;
        var profileToDelete = _selectedProfile;
        string name = profileToDelete.Name;
        string? reassignTargetId = null;

        var refs = App.Controller.GetProfileReferences(profileToDelete);
        if (refs.HasReferences)
        {
            var summaryLines = new List<string>();
            if (refs.DisplayRuleTargets.Count > 0)
                summaryLines.Add($"• Display rules (target): {string.Join(", ", refs.DisplayRuleTargets)}");
            if (refs.DisplayRuleReverts.Count > 0)
                summaryLines.Add($"• Display rules (revert): {string.Join(", ", refs.DisplayRuleReverts)}");
            if (refs.ProcessRuleTargets.Count > 0)
                summaryLines.Add($"• App/game rules (target): {string.Join(", ", refs.ProcessRuleTargets)}");
            if (refs.ProcessRuleReverts.Count > 0)
                summaryLines.Add($"• App/game rules (revert): {string.Join(", ", refs.ProcessRuleReverts)}");
            if (refs.ControllerAssignmentTargets.Count > 0)
                summaryLines.Add($"• Controller profiles (target): {string.Join(", ", refs.ControllerAssignmentTargets)}");
            if (refs.ControllerAssignmentReverts.Count > 0)
                summaryLines.Add($"• Controller profiles (revert): {string.Join(", ", refs.ControllerAssignmentReverts)}");
            if (refs.IsDefaultControllerTarget || refs.IsDefaultControllerRevert)
                summaryLines.Add("• Default controller trigger");
            if (refs.IsGamingModeTarget || refs.IsGamingModeRevert)
                summaryLines.Add("• Console / Gaming Mode");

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
                Text = string.Join(Environment.NewLine, summaryLines),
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

    private void SyncMonitorsFromLiveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProfile is null) return;
        var audio = App.Controller.AudioService.GetDefaultPlaybackDevice();
        var snapshot = App.Controller.DisplayService.CaptureCurrentProfile(_selectedProfile.Name, audio?.Id, audio?.Name);

        // Preserve previously configured offline monitors (e.g. TV currently turned off)
        var merged = snapshot.Monitors.ToList();
        foreach (var existing in _selectedProfile.Monitors)
        {
            bool present = merged.Any(m =>
                string.Equals(m.MonitorId, existing.MonitorId, StringComparison.OrdinalIgnoreCase) ||
                (m.EdidManufactureId != 0 && m.EdidManufactureId == existing.EdidManufactureId && m.EdidProductCodeId == existing.EdidProductCodeId));

            if (!present)
            {
                merged.Add(existing);
            }
        }

        _selectedProfile.Monitors = merged;
        BuildMonitorEditorRows(_selectedProfile);
        ShowInfo(InfoBarSeverity.Informational, "Valores de pantallas sincronizados con el estado actual (conservando pantallas desconectadas). Haz clic en Guardar.");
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

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }
}
