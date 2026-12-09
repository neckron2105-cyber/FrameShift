using System.Diagnostics;
using System.Reflection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using WinRT.Interop;

namespace MonitorFlow.App.Pages;

public sealed partial class SettingsPage : Page
{
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;

    private bool _loading;
    private int _previewCycleIndex;
    private string _latestReleaseUrl = UpdateCheckService.ReleasesUrl;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += SettingsPage_Loaded;
    }

    private void PopulateSettingsIcons()
    {
        ThemeIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Palette, 20);
        ProtectIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Shield, 20);
        KeepActiveIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Monitors, 20);
        RememberWindowsIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.WindowLayout, 20);
        KeyboardIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Keyboard, 20);
        GamepadPromptIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 20);
        TestPromptBtnIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 15);
        TestConsoleHudIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.ConsoleMode, 15);
        DetectSteamIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.ConsoleMode, 20);
        DetectXboxIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 20);
        ConsoleToastsIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Bell, 20);
        ConsoleAutoSwitchIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Rules, 20);
        StartWindowsIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Power, 20);
        NotifyIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Bell, 20);
        SoundsIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Audio, 20);
        OpenFolderIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Folder, 15);
    }

    private void ApplyLocalizedLabels()
    {
        string onTxt = Loc.T("Monitors.On");
        string offTxt = Loc.T("Monitors.Off");

        SettingsTitleText.Text = Loc.T("Settings.Title");
        SettingsSubtitleText.Text = Loc.T("Settings.Subtitle");

        AppearanceSectionText.Text = Loc.T("Settings.AppearanceSection");
        ThemeTitleText.Text = Loc.T("Settings.ThemeTitle");
        ThemeDescText.Text = Loc.T("Settings.ThemeDesc");
        LanguageTitleText.Text = Loc.T("Settings.LanguageTitle");
        LanguageDescText.Text = Loc.T("Settings.LanguageDesc");
        WallpaperAccentTitleText.Text = Loc.T("Settings.WallpaperAccentTitle");
        WallpaperAccentDescText.Text = Loc.T("Settings.WallpaperAccentDesc");
        DynamicWallpaperAccentSwitch.OnContent = onTxt;
        DynamicWallpaperAccentSwitch.OffContent = Loc.T("Settings.Monochrome");

        DisplaysSectionText.Text = Loc.T("Settings.DisplaysSection");
        ProtectTitleText.Text = Loc.T("Settings.ProtectTitle");
        ProtectDescText.Text = Loc.T("Settings.ProtectDesc");
        ProtectDisplaySettingsSwitch.OnContent = onTxt;
        ProtectDisplaySettingsSwitch.OffContent = offTxt;

        KeepActiveTitleText.Text = Loc.T("Settings.KeepActiveTitle");
        KeepActiveDescText.Text = Loc.T("Settings.KeepActiveDesc");
        KeepActiveProfileSwitch.OnContent = onTxt;
        KeepActiveProfileSwitch.OffContent = offTxt;

        RememberWindowsTitleText.Text = Loc.T("Settings.RememberWindowsTitle");
        RememberWindowsDescText.Text = Loc.T("Settings.RememberWindowsDesc");
        RememberWindowsSwitch.OnContent = onTxt;
        RememberWindowsSwitch.OffContent = offTxt;

        KeyboardHudTitleText.Text = Loc.T("Settings.KeyboardHudTitle");
        KeyboardHudDescText.Text = Loc.T("Settings.KeyboardHudDesc");
        QuickSwitchHotkeyBox.PlaceholderText = Loc.T("Settings.KeyboardHudPlaceholder");
        ClearQuickHotkeyBtn.Content = Loc.T("Profiles.Clear");

        GamepadPromptTitleText.Text = Loc.T("Settings.GamepadPromptTitle");
        GamepadPromptDescText.Text = Loc.T("Settings.GamepadPromptDesc");
        SettingsXInputSwitch.OnContent = onTxt;
        SettingsXInputSwitch.OffContent = offTxt;
        SettingsXInputProfileCombo.Header = Loc.T("Settings.GamepadProfileHeader");
        SettingsGamepadShortcutCombo.Header = Loc.T("Settings.GamepadShortcutHeader");
        TestPromptBtnText.Text = Loc.T("Rules.TestPrompt");
        IgnoreShortcutInGamesCheck.Content = Loc.T("Settings.IgnoreInGames");

        ConsoleSectionText.Text = Loc.T("Settings.ConsoleSection");
        TestConsoleHudBtnText.Text = Loc.T("Settings.TestConsoleHud");
        DetectSteamTitleText.Text = Loc.T("Settings.DetectSteamTitle");
        DetectSteamDescText.Text = Loc.T("Settings.DetectSteamDesc");
        DetectSteamSwitch.OnContent = onTxt;
        DetectSteamSwitch.OffContent = offTxt;
        DetectXboxTitleText.Text = Loc.T("Settings.DetectXboxTitle");
        DetectXboxDescText.Text = Loc.T("Settings.DetectXboxDesc");
        DetectXboxSwitch.OnContent = onTxt;
        DetectXboxSwitch.OffContent = offTxt;
        ConsoleToastsTitleText.Text = Loc.T("Settings.ConsoleToastsTitle");
        ConsoleToastsDescText.Text = Loc.T("Settings.ConsoleToastsDesc");
        ConsoleToastsSwitch.OnContent = onTxt;
        ConsoleToastsSwitch.OffContent = offTxt;
        ConsoleAutoSwitchTitleText.Text = Loc.T("Settings.ConsoleAutoSwitchTitle");
        ConsoleAutoSwitchDescText.Text = Loc.T("Settings.ConsoleAutoSwitchDesc");
        ConsoleAutoSwitchToggle.OnContent = onTxt;
        ConsoleAutoSwitchToggle.OffContent = offTxt;
        ConsoleTargetProfileCombo.Header = Loc.T("Settings.ConsoleTargetHeader");
        ConsoleRevertCombo.Header = Loc.T("Settings.ConsoleRevertHeader");

        SystemSectionText.Text = Loc.T("Settings.SystemSection");
        StartWindowsTitleText.Text = Loc.T("Settings.StartWindowsTitle");
        StartWindowsDescText.Text = Loc.T("Settings.StartWindowsDesc");
        StartWithWindowsSwitch.OnContent = onTxt;
        StartWithWindowsSwitch.OffContent = offTxt;

        MinTrayTitleText.Text = Loc.T("Settings.MinTrayTitle");
        MinTrayDescText.Text = Loc.T("Settings.MinTrayDesc");
        MinimizeToTraySwitch.OnContent = onTxt;
        MinimizeToTraySwitch.OffContent = offTxt;

        NotifyTitleText.Text = Loc.T("Settings.NotifyTitle");
        NotifyDescText.Text = Loc.T("Settings.NotifyDesc");
        ShowNotificationsSwitch.OnContent = onTxt;
        ShowNotificationsSwitch.OffContent = offTxt;

        SoundsTitleText.Text = Loc.T("Settings.SoundsTitle");
        SoundsDescText.Text = Loc.T("Settings.SoundsDesc");
        PlaySoundsSwitch.OnContent = onTxt;
        PlaySoundsSwitch.OffContent = offTxt;

        TimingsSectionText.Text = Loc.T("Settings.TimingsSection");
        TimingsDescText.Text = Loc.T("Settings.TimingsDesc");
        DebounceBox.Header = Loc.T("Settings.Debounce");
        CooldownBox.Header = Loc.T("Settings.Cooldown");
        PollBox.Header = Loc.T("Settings.PollFallback");
        SaveTimingsBtn.Content = Loc.T("Settings.SaveTimings");

        ConfigSectionText.Text = Loc.T("Settings.ConfigSection");
        OpenFolderBtnText.Text = Loc.T("Settings.OpenFolder");
        ExportBtnText.Text = Loc.T("Settings.ExportJson");
        ImportBtnText.Text = Loc.T("Settings.ImportJson");

        AboutSectionText.Text = Loc.T("Settings.AboutSection");
        AboutVersionBadgeText.Text = $"v{GetAppVersionString()}";
        AboutDescText.Text = Loc.T("Settings.AboutDesc");
        AboutLicenseText.Text = Loc.T("Settings.AboutLicense");
        CheckUpdatesBtnText.Text = Loc.T("Settings.CheckUpdates");
        AboutReleasesLinkText.Text = Loc.T("Settings.AboutReleases");
        AboutSupportLinkText.Text = Loc.T("Settings.AboutSupport");
        AboutGuideLinkText.Text = Loc.T("Settings.AboutGuide");
        AboutRepoLinkText.Text = "GitHub";
        OpenLatestReleaseBtn.Content = Loc.T("Settings.OpenDownload");

        try
        {
            string logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "FrameShiftLogo.png");
            if (File.Exists(logoPath) && AboutLogoImage.Source is null)
            {
                AboutLogoImage.Source = new BitmapImage(new Uri(logoPath));
            }
        }
        catch { }
    }

    private static string GetAppVersionString()
    {
        var asm = typeof(SettingsPage).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            return UpdateCheckService.NormalizeVersionString(infoVer);
        }

        var v = asm.GetName().Version;
        return v is not null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "1.0.3";
    }

    private void SettingsPage_Loaded(object sender, RoutedEventArgs e)
    {
        _loading = true;
        try
        {
            PopulateSettingsIcons();
            ApplyLocalizedLabels();

            var s = App.Controller.Config.Settings;
            var xinput = App.Controller.Config.XInputTrigger;
            var profiles = App.Controller.Config.Profiles;

            ThemeModeCombo.Items.Clear();
            ThemeModeCombo.Items.Add(Loc.T("Settings.ThemeDark"));
            ThemeModeCombo.Items.Add(Loc.T("Settings.ThemeLight"));
            ThemeModeCombo.Items.Add(Loc.T("Settings.ThemeSystem"));
            ThemeModeCombo.SelectedIndex = s.ThemeMode switch
            {
                AppThemeMode.Light => 1,
                AppThemeMode.System => 2,
                _ => 0
            };

            LanguageCombo.Items.Clear();
            LanguageCombo.Items.Add(Loc.T("Settings.LangSystem"));
            LanguageCombo.Items.Add(Loc.T("Settings.LangEs"));
            LanguageCombo.Items.Add(Loc.T("Settings.LangEn"));
            LanguageCombo.SelectedIndex = s.Language switch
            {
                AppLanguage.Spanish => 1,
                AppLanguage.English => 2,
                _ => 0
            };

            StartWithWindowsSwitch.IsOn = App.Controller.StartupService.IsEnabled();
            MinimizeToTraySwitch.IsOn = s.MinimizeToTrayOnClose;
            ShowNotificationsSwitch.IsOn = s.ShowNotifications;
            PlaySoundsSwitch.IsOn = s.PlaySounds;
            DynamicWallpaperAccentSwitch.IsOn = s.UseWallpaperAccentColor;
            ProtectDisplaySettingsSwitch.IsOn = s.ProtectWindowsDisplaySettings;
            KeepActiveProfileSwitch.IsOn = s.KeepActiveProfileOnHardwareChange;
            RememberWindowsSwitch.IsOn = s.RememberWindowPositions;
            QuickSwitchHotkeyBox.Text = s.QuickSwitchHotkey?.DisplayText ?? string.Empty;
            UpdateQuickSwitchHotkeyStatus();
            UpdateAccentSwatchLabel();

            SettingsXInputSwitch.IsOn = xinput.IsEnabled;
            IgnoreShortcutInGamesCheck.IsChecked = xinput.IgnoreShortcutInGames;

            SettingsGamepadShortcutCombo.Items.Clear();
            SettingsGamepadShortcutCombo.Items.Add(Loc.T("Settings.ShortcutCombo"));
            SettingsGamepadShortcutCombo.Items.Add(Loc.T("Settings.ShortcutDoubleHome"));
            SettingsGamepadShortcutCombo.Items.Add(Loc.T("Settings.ShortcutDisabled"));
            SettingsGamepadShortcutCombo.SelectedIndex = xinput.QuickSwitchShortcut switch
            {
                GamepadShortcutMode.LbRbBackCombo => 0,
                GamepadShortcutMode.DoubleTapHome => 1,
                _ => 2
            };

            SettingsXInputProfileCombo.Items.Clear();
            int targetIdx = -1;
            for (int i = 0; i < profiles.Count; i++)
            {
                SettingsXInputProfileCombo.Items.Add(profiles[i].Name);
                if (profiles[i].Id == xinput.TargetProfileId) targetIdx = i;
            }
            if (targetIdx < 0 && profiles.Count > 0)
            {
                targetIdx = profiles.FindIndex(p =>
                    p.Name.Contains("TV", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Contains("Sala", StringComparison.OrdinalIgnoreCase) ||
                    p.Monitors.Count(m => m.Action == MonitorAction.Enable) == 1);
                if (targetIdx < 0) targetIdx = 0;
            }
            SettingsXInputProfileCombo.SelectedIndex = targetIdx;
            SettingsXInputProfileCombo.IsEnabled = profiles.Count > 0;

            var gm = App.Controller.Config.GamingMode;
            DetectSteamSwitch.IsOn = gm.DetectSteamBigPicture;
            DetectXboxSwitch.IsOn = gm.DetectXboxGameMode;
            ConsoleToastsSwitch.IsOn = gm.UseConsoleStyleNotifications;
            ConsoleAutoSwitchToggle.IsOn = gm.AutoSwitchProfile;

            ConsoleTargetProfileCombo.Items.Clear();
            int gmTargetIdx = -1;
            for (int i = 0; i < profiles.Count; i++)
            {
                ConsoleTargetProfileCombo.Items.Add(profiles[i].Name);
                if (profiles[i].Id == gm.TargetProfileId) gmTargetIdx = i;
            }
            if (gmTargetIdx < 0 && profiles.Count > 0)
            {
                gmTargetIdx = profiles.FindIndex(p =>
                    p.Name.Contains("Juego", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Contains("Game", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Contains("Sala", StringComparison.OrdinalIgnoreCase));
                if (gmTargetIdx < 0) gmTargetIdx = 0;
            }
            ConsoleTargetProfileCombo.SelectedIndex = gmTargetIdx;

            ConsoleRevertCombo.Items.Clear();
            ConsoleRevertCombo.Items.Add(Loc.T("Settings.ConsoleRevertPrevious"));
            ConsoleRevertCombo.Items.Add(Loc.T("Settings.ConsoleRevertNone"));
            int gmRevertIdx = gm.RevertOnExit ? 0 : 1;
            for (int i = 0; i < profiles.Count; i++)
            {
                ConsoleRevertCombo.Items.Add(profiles[i].Name);
                if (gm.RevertOnExit && profiles[i].Id == gm.RevertProfileId)
                {
                    gmRevertIdx = i + 2;
                }
            }
            ConsoleRevertCombo.SelectedIndex = gmRevertIdx;
            UpdateConsoleProfileCombosEnabled();

            DebounceBox.Value = s.DebounceMs;
            CooldownBox.Value = s.CooldownMs;
            PollBox.Value = s.PollFallbackSeconds;
            ConfigPathText.Text = App.Controller.ConfigStore.ConfigFilePath;
        }
        finally
        {
            _loading = false;
        }
    }

    private void ThemeModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var mode = ThemeModeCombo.SelectedIndex switch
        {
            1 => AppThemeMode.Light,
            2 => AppThemeMode.System,
            _ => AppThemeMode.Dark
        };
        App.Controller.Config.Settings.ThemeMode = mode;
        App.Controller.ThemeService.ApplyTheme(mode);
        App.Controller.SaveConfig();
        UpdateAccentSwatchLabel();
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var lang = LanguageCombo.SelectedIndex switch
        {
            1 => AppLanguage.Spanish,
            2 => AppLanguage.English,
            _ => AppLanguage.System
        };
        App.Controller.Config.Settings.Language = lang;
        App.Controller.SaveConfig();
        Loc.SetLanguage(lang);
    }

    private void QuickSwitchHotkeyBox_GotFocus(object sender, RoutedEventArgs e)
    {
        App.Controller.PauseGlobalHotkeysForRecording();
    }

    private void QuickSwitchHotkeyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        App.Controller.ResumeGlobalHotkeysAfterRecording();
        UpdateQuickSwitchHotkeyStatus();
    }

    private void UpdateQuickSwitchHotkeyStatus()
    {
        var hk = App.Controller.Config.Settings.QuickSwitchHotkey;
        if (hk is null || !hk.IsValid)
        {
            QuickSwitchHotkeyStatusText.Text = Loc.T("Settings.HotkeyDisabled");
            QuickSwitchHotkeyStatusText.Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"];
        }
        else if (App.Controller.IsQuickSwitchHotkeyActive)
        {
            QuickSwitchHotkeyStatusText.Text = "✓ " + Loc.T("Settings.HotkeyActive");
            QuickSwitchHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
        }
        else
        {
            QuickSwitchHotkeyStatusText.Text = "⚠ " + Loc.T("Settings.HotkeyConflict");
            QuickSwitchHotkeyStatusText.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
        }
    }

    private void QuickSwitchHotkeyBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        e.Handled = true;
        var key = e.Key;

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
            ShowInfo(InfoBarSeverity.Informational, Loc.T("Profiles.NeedModifier"));
            return;
        }

        string raw = key.ToString();
        string keyName = raw.StartsWith("Number", StringComparison.Ordinal) && raw.Length == 7 ? raw[6..] : raw;
        parts.Add(keyName);

        var binding = new HotkeyBinding
        {
            Modifiers = mods,
            VirtualKey = (uint)key,
            DisplayText = string.Join(" + ", parts)
        };

        App.Controller.Config.Settings.QuickSwitchHotkey = binding;
        QuickSwitchHotkeyBox.Text = binding.DisplayText;
        App.Controller.SaveConfig();
        UpdateQuickSwitchHotkeyStatus();

        if (App.Controller.IsQuickSwitchHotkeyActive)
        {
            ShowInfo(InfoBarSeverity.Success, $"{binding.DisplayText} — {Loc.T("Settings.HotkeyActive")}");
        }
        else
        {
            ShowInfo(InfoBarSeverity.Warning, $"{binding.DisplayText}: {Loc.T("Settings.HotkeyConflict")}");
        }
    }

    private void ClearQuickHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        App.Controller.Config.Settings.QuickSwitchHotkey = null;
        QuickSwitchHotkeyBox.Text = string.Empty;
        App.Controller.SaveConfig();
        UpdateQuickSwitchHotkeyStatus();
    }

    private static bool IsKeyDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void StartWithWindowsSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        try
        {
            App.Controller.SetStartWithWindows(StartWithWindowsSwitch.IsOn);
            ShowInfo(InfoBarSeverity.Success, StartWithWindowsSwitch.IsOn
                ? Loc.T("Settings.StartWindowsTitle") + ": " + Loc.T("Monitors.On")
                : Loc.T("Settings.StartWindowsTitle") + ": " + Loc.T("Monitors.Off"));
        }
        catch (Exception ex)
        {
            ShowInfo(InfoBarSeverity.Error, ex.Message);
        }
    }

    private void SettingChanged_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = App.Controller.Config.Settings;
        s.MinimizeToTrayOnClose = MinimizeToTraySwitch.IsOn;
        s.ShowNotifications = ShowNotificationsSwitch.IsOn;
        s.PlaySounds = PlaySoundsSwitch.IsOn;
        s.ProtectWindowsDisplaySettings = ProtectDisplaySettingsSwitch.IsOn;
        s.KeepActiveProfileOnHardwareChange = KeepActiveProfileSwitch.IsOn;
        s.RememberWindowPositions = RememberWindowsSwitch.IsOn;
        App.Controller.SaveConfig();
    }

    private async void DynamicWallpaperAccentSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Controller.Config.Settings.UseWallpaperAccentColor = DynamicWallpaperAccentSwitch.IsOn;
        App.Controller.SaveConfig();
        await App.Controller.DynamicAccent.RefreshAsync(DynamicWallpaperAccentSwitch.IsOn, App.Controller.ThemeService.IsLightTheme);
        UpdateAccentSwatchLabel();
    }

    private void UpdateAccentSwatchLabel()
    {
        var p = App.Controller.DynamicAccent.CurrentPalette;
        WallpaperAccentHexText.Text = $"#{p.Accent.R:X2}{p.Accent.G:X2}{p.Accent.B:X2} · {p.SourceLabel}";
    }

    private void SettingsXInputSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveXInputFromSettings();
    }

    private void SettingsXInputProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        SaveXInputFromSettings();
    }

    private void IgnoreShortcutInGamesCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveXInputFromSettings();
    }

    private void SaveXInputFromSettings()
    {
        var xinput = App.Controller.Config.XInputTrigger;
        var profiles = App.Controller.Config.Profiles;

        xinput.IsEnabled = SettingsXInputSwitch.IsOn;
        xinput.IgnoreShortcutInGames = IgnoreShortcutInGamesCheck.IsChecked == true;
        xinput.QuickSwitchShortcut = SettingsGamepadShortcutCombo.SelectedIndex switch
        {
            0 => GamepadShortcutMode.LbRbBackCombo,
            1 => GamepadShortcutMode.DoubleTapHome,
            _ => GamepadShortcutMode.Disabled
        };
        if (SettingsXInputProfileCombo.SelectedIndex >= 0 && SettingsXInputProfileCombo.SelectedIndex < profiles.Count)
        {
            xinput.TargetProfileId = profiles[SettingsXInputProfileCombo.SelectedIndex].Id;
        }

        App.Controller.SaveConfig();
    }

    private async void TestXInputFromSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Profiles.EmptyTitle"));
            return;
        }

        SaveXInputFromSettings();
        await App.Controller.TestXInputPromptAsync();
    }

    private void ConsoleSettingChanged_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SaveConsoleSettings();
        UpdateConsoleProfileCombosEnabled();
    }

    private void ConsoleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        SaveConsoleSettings();
    }

    private void UpdateConsoleProfileCombosEnabled()
    {
        bool canPick = ConsoleAutoSwitchToggle.IsOn && App.Controller.Config.Profiles.Count > 0;
        ConsoleTargetProfileCombo.IsEnabled = canPick;
        ConsoleRevertCombo.IsEnabled = ConsoleAutoSwitchToggle.IsOn;
    }

    private void SaveConsoleSettings()
    {
        var gm = App.Controller.Config.GamingMode;
        var profiles = App.Controller.Config.Profiles;

        gm.DetectSteamBigPicture = DetectSteamSwitch.IsOn;
        gm.DetectXboxGameMode = DetectXboxSwitch.IsOn;
        gm.UseConsoleStyleNotifications = ConsoleToastsSwitch.IsOn;
        gm.AutoSwitchProfile = ConsoleAutoSwitchToggle.IsOn;

        if (ConsoleTargetProfileCombo.SelectedIndex >= 0 && ConsoleTargetProfileCombo.SelectedIndex < profiles.Count)
        {
            gm.TargetProfileId = profiles[ConsoleTargetProfileCombo.SelectedIndex].Id;
        }

        int revIdx = ConsoleRevertCombo.SelectedIndex;
        if (revIdx == 1)
        {
            gm.RevertOnExit = false;
            gm.RevertProfileId = null;
        }
        else if (revIdx >= 2 && (revIdx - 2) < profiles.Count)
        {
            gm.RevertOnExit = true;
            gm.RevertProfileId = profiles[revIdx - 2].Id;
        }
        else
        {
            gm.RevertOnExit = true;
            gm.RevertProfileId = null;
        }

        App.Controller.SaveConfig();
    }

    private void TestConsoleHudButton_Click(object sender, RoutedEventArgs e)
    {
        SaveConsoleSettings();
        int step = _previewCycleIndex % 3;
        _previewCycleIndex++;
        if (step == 0)
        {
            App.Controller.TestConsoleNotification(ActiveConsoleView.SteamBigPicture);
        }
        else if (step == 1)
        {
            App.Controller.TestConsoleNotification(ActiveConsoleView.XboxGameMode);
        }
        else
        {
            App.Controller.TestConsoleNotification(ActiveConsoleView.XboxGameMode, simulateOfflineWarning: true);
        }
    }

    private void SaveTimingsButton_Click(object sender, RoutedEventArgs e)
    {
        var s = App.Controller.Config.Settings;
        if (!double.IsNaN(DebounceBox.Value)) s.DebounceMs = (int)DebounceBox.Value;
        if (!double.IsNaN(CooldownBox.Value)) s.CooldownMs = (int)CooldownBox.Value;
        if (!double.IsNaN(PollBox.Value)) s.PollFallbackSeconds = (int)PollBox.Value;
        App.Controller.SaveConfig();
        ShowInfo(InfoBarSeverity.Success, Loc.T("Settings.SaveTimings"));
    }

    private void OpenConfigFolderButton_Click(object sender, RoutedEventArgs e)
    {
        string? dir = Path.GetDirectoryName(App.Controller.ConfigStore.ConfigFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "FrameShift-Backup" };
            picker.FileTypeChoices.Add("JSON", [".json"]);
            InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            App.Controller.ConfigStore.ExportTo(App.Controller.Config, file.Path);
            ShowInfo(InfoBarSeverity.Success, file.Path);
        }
        catch (Exception ex)
        {
            ShowInfo(InfoBarSeverity.Error, ex.Message);
        }
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var imported = App.Controller.ConfigStore.ImportFrom(file.Path);
            int disabledApps = App.Controller.ConfigStore.LastImportedDisabledAppActionCount;
            App.Controller.ReplaceConfig(imported);
            App.Controller.ThemeService.ApplyTheme(imported.Settings.ThemeMode);
            Loc.SetLanguage(imported.Settings.Language);
            SettingsPage_Loaded(this, new RoutedEventArgs());
            if (disabledApps > 0)
            {
                ShowInfo(InfoBarSeverity.Warning, Loc.F("Settings.ImportAppsPaused", disabledApps));
            }
            else
            {
                ShowInfo(InfoBarSeverity.Success, Loc.T("Settings.ImportSuccess"));
            }
        }
        catch (Exception ex)
        {
            ShowInfo(InfoBarSeverity.Error, ex.Message);
        }
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesBtn.IsEnabled = false;
        UpdateStatusBanner.Visibility = Visibility.Visible;
        OpenLatestReleaseBtn.Visibility = Visibility.Collapsed;
        AboutUpdateStatusText.Text = Loc.T("Settings.CheckingUpdates");

        try
        {
            string currentVer = GetAppVersionString();
            var result = await UpdateCheckService.CheckLatestReleaseAsync(currentVer);
            _latestReleaseUrl = result.ReleaseUrl;

            if (!result.Succeeded)
            {
                AboutUpdateStatusText.Text = Loc.F("Settings.UpdateCheckFailed", result.ErrorMessage ?? "Network");
                OpenLatestReleaseBtn.Content = Loc.T("Settings.AboutReleases");
                OpenLatestReleaseBtn.Visibility = Visibility.Visible;
                return;
            }

            if (result.UpdateAvailable && !string.IsNullOrWhiteSpace(result.LatestVersion))
            {
                AboutUpdateStatusText.Text = Loc.F("Settings.UpdateAvailable", result.LatestVersion, result.CurrentVersion);
                OpenLatestReleaseBtn.Content = Loc.T("Settings.OpenDownload");
                OpenLatestReleaseBtn.Visibility = Visibility.Visible;
            }
            else
            {
                AboutUpdateStatusText.Text = Loc.F("Settings.UpToDate", result.CurrentVersion);
                OpenLatestReleaseBtn.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private void OpenLatestReleaseButton_Click(object sender, RoutedEventArgs e) => OpenExternalUrl(_latestReleaseUrl);

    private void OpenReleasesLinkButton_Click(object sender, RoutedEventArgs e) => OpenExternalUrl(UpdateCheckService.ReleasesUrl);

    private void OpenSupportLinkButton_Click(object sender, RoutedEventArgs e) => OpenExternalUrl(UpdateCheckService.IssuesUrl);

    private void OpenGuideLinkButton_Click(object sender, RoutedEventArgs e) =>
        OpenExternalUrl(Loc.IsEnglish ? UpdateCheckService.GuideEnUrl : UpdateCheckService.GuideEsUrl);

    private void OpenRepoLinkButton_Click(object sender, RoutedEventArgs e) => OpenExternalUrl(UpdateCheckService.RepositoryUrl);

    private static async void OpenExternalUrl(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                await Launcher.LaunchUriAsync(uri);
            }
        }
        catch (Exception ex)
        {
            ShowInfo(InfoBarSeverity.Error, ex.Message);
        }
    }

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }
}
