using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;

namespace MonitorFlow.App.Pages;

public sealed partial class ProfilesPage : Page
{
    private DisplayProfile? _selectedProfile;
    private HotkeyBinding? _editingHotkey;
    private readonly List<MonitorRowControls> _monitorRows = [];
    private bool _suppressListSelection;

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
        SetIconButtonLabel(DuplicateProfileBtn, Loc.T("Profiles.DuplicateTip"));
        SetIconButtonLabel(DeleteProfileBtn, Loc.T("Profiles.DeleteTip"));
        EmptyStateTitleText.Text = Loc.T("Profiles.EmptyTitle");
        EmptyStateDescText.Text = Loc.T("Profiles.EmptyDesc");
    }

    // Icon-only buttons need the name for screen readers too
    private static void SetIconButtonLabel(Button button, string label)
    {
        ToolTipService.SetToolTip(button, label);
        AutomationProperties.SetName(button, label);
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

        _selectedProfile.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? Loc.T("Profiles.Unnamed") : ProfileNameBox.Text.Trim();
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

        if (HotkeyText.IsModifier(key)) return;

        uint modifiers = HotkeyCapture.PressedModifiers();
        if (modifiers == 0)
        {
            ShowInfo(InfoBarSeverity.Informational, Loc.T("Profiles.NeedModifier"));
            return;
        }

        _editingHotkey = HotkeyText.Create(modifiers, key);
        HotkeyBox.Text = _editingHotkey.DisplayText;
    }

    private void ClearHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _editingHotkey = null;
        HotkeyBox.Text = string.Empty;
    }

    private void CaptureCurrentButton_Click(object sender, RoutedEventArgs e)
    {
        var saved = App.Controller.CaptureCurrentAsProfile(Loc.F("Profiles.DefaultName", App.Controller.Config.Profiles.Count + 1));
        ReloadProfilesList(saved.Id);
        ShowInfo(InfoBarSeverity.Success, Loc.F("Profiles.CapturedOk", saved.Name));
    }

    private void NewEmptyProfileButton_Click(object sender, RoutedEventArgs e)
    {
        var profile = new DisplayProfile { Name = Loc.F("Profiles.NewName", App.Controller.Config.Profiles.Count + 1) };
        App.Controller.Config.Profiles.Add(profile);
        App.Controller.SaveConfig();
        ReloadProfilesList(profile.Id);
    }

    private void SaveProfileButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCommitEditorToSelectedProfile() || _selectedProfile is null) return;
        App.Controller.SaveConfig();
        ReloadProfilesList(_selectedProfile.Id);
        ShowInfo(InfoBarSeverity.Success, Loc.F("Profiles.SavedOk", _selectedProfile.Name));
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

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }
}
