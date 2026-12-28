using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.System;
using Xunit;

namespace MonitorFlow.Core.Tests;

/// <summary>Logic the pages use, tested without opening the app.</summary>
public sealed class PageLogicTests
{
    private static MonitorInfo Monitor(string id, bool active = true, bool primary = false, int x = 0, int y = 0,
        int width = 1920, int height = 1080, bool available = true) => new()
    {
        MonitorId = id,
        FriendlyName = id.ToUpperInvariant(),
        EdidManufactureId = 7,
        EdidProductCodeId = (ushort)id.Length,
        IsActive = active,
        IsAvailable = available,
        IsPrimary = primary,
        PositionX = x,
        PositionY = y,
        Width = width,
        Height = height,
        RefreshRateNumerator = 60000,
        RefreshRateDenominator = 1001
    };

    // Monitors page

    [Fact]
    public void Toggling_the_primary_monitor_off_disconnects_it_and_leaves_the_rest()
    {
        var desk = Monitor("desk", primary: true);
        var side = Monitor("side");
        var tv = Monitor("tv", active: false);

        var entries = MonitorEntries.WithToggled([desk, side, tv], desk);

        Assert.Equal([MonitorAction.Disconnect, MonitorAction.Enable, MonitorAction.Disconnect], entries.Select(e => e.Action));
        Assert.DoesNotContain(entries, e => e.IsPrimary);
        Assert.DoesNotContain(entries, e => e.OverrideDisplaySettings);
        Assert.Equal(MonitorAction.Enable, MonitorEntries.WithToggled([desk, side, tv], tv)[2].Action);
    }

    [Fact]
    public void Making_a_monitor_primary_leaves_exactly_one_primary()
    {
        var desk = Monitor("desk", primary: true);
        var side = Monitor("side");

        var entries = MonitorEntries.WithPrimary([desk, side], side);

        Assert.Equal([false, true], entries.Select(e => e.IsPrimary));
        Assert.All(entries, e => Assert.Equal(MonitorAction.Enable, e.Action));
    }

    [Fact]
    public void Changing_the_mode_only_forces_the_chosen_monitor_and_keeps_positions()
    {
        var desk = Monitor("desk", primary: true, x: 100);
        var side = Monitor("side", x: 2020, y: -40);

        var entries = MonitorEntries.WithMode([desk, side], side, 2560, 1440, 144000, 1000);

        Assert.False(entries[0].OverrideDisplaySettings);
        Assert.Null(entries[0].Width);
        Assert.Equal(100, entries[0].PositionX);
        Assert.True(entries[1].OverrideDisplaySettings);
        Assert.Equal((2560, 1440, 144000u, 1000u), (entries[1].Width, entries[1].Height, entries[1].RefreshRateNumerator, entries[1].RefreshRateDenominator));
        Assert.Equal((2020, -40), (entries[1].PositionX, entries[1].PositionY));
    }

    [Fact]
    public void The_map_keeps_real_positions_and_puts_standby_monitors_on_the_right()
    {
        var left = Monitor("left", x: -1920);
        var main = Monitor("main", primary: true);
        var standby = Monitor("standby", active: false, width: 0, height: 0);
        var off = Monitor("off", active: false, available: false);

        var tiles = MonitorCanvasLayout.Arrange([standby, main, left, off], 1600, 500);

        Assert.Equal(["main", "left", "standby"], tiles.Select(t => t.Monitor.MonitorId));
        Assert.Equal([1, 2, 3], tiles.Select(t => t.Index));
        Assert.True(tiles[1].X < tiles[0].X && tiles[0].X < tiles[2].X);
        Assert.All(tiles, t => Assert.True(t.X >= 0 && t.Y >= 0 && t.X + t.Width <= 1600 && t.Y + t.Height <= 500));
    }

    [Fact]
    public void The_map_accepts_no_monitors() => Assert.Empty(MonitorCanvasLayout.Arrange([], 800, 400));

    // Profiles page

    private static MonitorProfileEntry Edit(MonitorProfileEntry source, MonitorAction action = MonitorAction.Enable, bool overrideMode = true,
        HdrAction hdr = HdrAction.Enable, double width = 3840, double height = 2160, double hz = 119.88, double dpi = 150, double x = 10, double y = double.NaN) =>
        MonitorEntries.FromEditor(source, action, isPrimary: true, hdr, "Calibrado.icc", overrideMode, width, height, hz, dpi, x, y);

    [Fact]
    public void Editor_values_become_a_profile_entry()
    {
        var entry = Edit(new() { MonitorId = "tv", MonitorFriendlyName = "TV", EdidManufactureId = 3, EdidProductCodeId = 4, Rotation = 2 });

        Assert.Equal(("tv", "TV", (ushort)3, (ushort)4), (entry.MonitorId, entry.MonitorFriendlyName, entry.EdidManufactureId, entry.EdidProductCodeId));
        Assert.Equal((3840, 2160, 150), (entry.Width, entry.Height, entry.DpiScalePercent));
        Assert.Equal((119.88, 119880u, 1000u), (entry.RefreshRateHz, entry.RefreshRateNumerator, entry.RefreshRateDenominator));
        Assert.Equal((10, 0), (entry.PositionX, entry.PositionY));
        Assert.True(entry.IsPrimary);
        Assert.Equal("Calibrado.icc", entry.HdrColorProfileName);
    }

    [Fact]
    public void Editing_a_profile_keeps_a_rotated_monitor_rotated()
    {
        var portrait = new MonitorProfileEntry { MonitorId = "side", Rotation = 2 };

        Assert.Equal(2, Edit(portrait).Rotation);
        Assert.Null(Edit(portrait, overrideMode: false).Rotation);
    }

    [Fact]
    public void Empty_or_out_of_range_editor_values_are_not_forced()
    {
        var empty = Edit(new(), width: double.NaN, height: double.NaN, hz: double.NaN, dpi: double.NaN, x: double.NaN);
        var tooSmall = Edit(new(), width: 639, height: 479, hz: 22, dpi: 99);

        foreach (var entry in new[] { empty, tooSmall })
        {
            Assert.Null(entry.Width);
            Assert.Null(entry.Height);
            Assert.Null(entry.RefreshRateHz);
            Assert.Null(entry.RefreshRateNumerator);
            Assert.Null(entry.DpiScalePercent);
        }
        Assert.Equal(0, empty.PositionX);
        Assert.Null(Edit(new(), overrideMode: false).Width);
    }

    [Fact]
    public void A_disconnected_monitor_is_never_primary_and_has_no_hdr()
    {
        var entry = Edit(new(), MonitorAction.Disconnect);

        Assert.False(entry.IsPrimary);
        Assert.Equal(HdrAction.Ignore, entry.HdrState);
        Assert.Null(entry.HdrColorProfileName);
        Assert.Null(Edit(new(), hdr: HdrAction.Disable).HdrColorProfileName);
    }

    [Fact]
    public void Syncing_with_the_live_state_keeps_saved_monitors_that_are_off()
    {
        MonitorProfileEntry[] live = [new() { MonitorId = "desk", EdidManufactureId = 1, EdidProductCodeId = 1, Width = 1 }];
        MonitorProfileEntry[] saved =
        [
            new() { MonitorId = "DESK", Width = 2 },
            new() { MonitorId = "desk-other-port", EdidManufactureId = 1, EdidProductCodeId = 1 },
            new() { MonitorId = "tv", EdidManufactureId = 9, EdidProductCodeId = 9 },
            new() { MonitorId = "no-edid" }
        ];

        var merged = MonitorEntries.MergeKeepingOffline(live, saved);

        Assert.Equal(["desk", "tv", "no-edid"], merged.Select(m => m.MonitorId));
        Assert.Equal(1, merged[0].Width);
    }

    [Theory]
    [InlineData(HotkeyText.Control | HotkeyText.Alt, VirtualKey.Number1, "Ctrl + Alt + 1")]
    [InlineData(HotkeyText.Shift | HotkeyText.Win, VirtualKey.F12, "Shift + Win + F12")]
    [InlineData(HotkeyText.Control, VirtualKey.NumberPad1, "Ctrl + NumberPad1")]
    public void Hotkeys_have_a_readable_name(uint modifiers, VirtualKey key, string expected)
    {
        var binding = HotkeyText.Create(modifiers, key);

        Assert.Equal(expected, binding.DisplayText);
        Assert.Equal((modifiers, (uint)key), (binding.Modifiers, binding.VirtualKey));
        Assert.True(binding.IsValid);
    }

    [Fact]
    public void Modifier_keys_alone_are_not_a_hotkey()
    {
        Assert.True(HotkeyText.IsModifier(VirtualKey.LeftControl));
        Assert.True(HotkeyText.IsModifier(VirtualKey.RightWindows));
        Assert.False(HotkeyText.IsModifier(VirtualKey.M));
    }

    // Rules page

    [Fact]
    public void Revert_options_survive_a_round_trip()
    {
        Assert.All(Enum.GetValues<RuleRevertMode>(), mode => Assert.Equal(mode, RevertModeOptions.FromIndex(RevertModeOptions.ToIndex(mode))));
        Assert.Equal(0, RevertModeOptions.ToIndex(null));
        Assert.Equal(RuleRevertMode.RestorePreviousProfile, RevertModeOptions.FromIndex(-1));
    }

    [Fact]
    public void Assigning_the_same_controller_twice_updates_the_first_assignment()
    {
        var list = new List<ControllerProfileAssignment>();
        var pad = new ControllerDeviceInfo("PAD-1", "DualSense", 0x54C, 0xCE6, 0, ControllerGlyphStyle.PlayStation, true);

        var first = ControllerAssignments.Assign(list, pad, "  ", "tv", autoSwitch: false, RuleRevertMode.DoNothing, null);
        Assert.Equal("DualSense", first.ControllerName);
        first.IsEnabled = false;

        var second = ControllerAssignments.Assign(list, pad with { DeviceId = "pad-1" }, " Sala ", "game", autoSwitch: true, RuleRevertMode.ApplySpecificProfile, "work");

        Assert.Same(first, Assert.Single(list));
        Assert.Same(first, second);
        Assert.Equal(("Sala", "game", "work"), (second.ControllerName, second.TargetProfileId, second.RevertProfileId));
        Assert.True(second.IsEnabled && second.IsPlayStation && second.AutoSwitchWithoutPrompt);

        ControllerAssignments.Update(second, "", "tv", false, RuleRevertMode.RestorePreviousProfile, null);
        Assert.Equal(("Sala", "tv"), (second.ControllerName, second.TargetProfileId));
        Assert.Null(second.RevertProfileId);
    }

    [Fact]
    public void The_wizard_creates_both_profiles_and_a_rule_that_goes_back_to_work()
    {
        KnownMonitorRecord side = new() { MonitorId = "side", FriendlyName = "Side" };
        KnownMonitorRecord desk = new() { MonitorId = "desk", FriendlyName = "Desk" };
        KnownMonitorRecord tv = new() { MonitorId = "tv", FriendlyName = "LG TV", EdidManufactureId = 5, EdidProductCodeId = 6 };

        var (work, living, rule) = LivingRoomWizard.Build([side, desk, tv], "DESK", tv, enableHdrOnTv: true,
            new AudioDeviceInfo { Id = "hdmi", Name = "HDMI" }, null, " steam://open/bigpicture ");

        Assert.Equal([MonitorAction.Enable, MonitorAction.Enable, MonitorAction.Disconnect], work.Monitors.Select(m => m.Action));
        Assert.Equal([false, true, false], work.Monitors.Select(m => m.IsPrimary));
        Assert.Equal([MonitorAction.Disconnect, MonitorAction.Disconnect, MonitorAction.Enable], living.Monitors.Select(m => m.Action));
        Assert.Equal([HdrAction.Ignore, HdrAction.Ignore, HdrAction.Enable], living.Monitors.Select(m => m.HdrState));
        Assert.Equal(["tv"], living.Monitors.Where(m => m.IsPrimary).Select(m => m.MonitorId));
        Assert.Equal("hdmi", living.DefaultAudioDeviceId);
        Assert.Null(work.DefaultAudioDeviceId);
        Assert.Equal("steam://open/bigpicture", Assert.Single(living.AppsToLaunch).ExecutablePath);
        Assert.Equal(("tv", living.Id, work.Id), (rule.TriggerMonitorId, rule.TargetProfileId, rule.RevertProfileId));
        Assert.Equal((RuleTriggerEvent.MonitorConnected, RuleRevertMode.ApplySpecificProfile), (rule.TriggerEvent, rule.RevertMode));
    }

    [Fact]
    public void The_wizard_uses_the_first_desk_monitor_when_the_tv_is_the_primary()
    {
        KnownMonitorRecord tv = new() { MonitorId = "tv" };
        var (work, _, _) = LivingRoomWizard.Build([tv, new() { MonitorId = "a" }, new() { MonitorId = "b" }], "tv", tv, false, null, null, null);

        Assert.Equal(["a"], work.Monitors.Where(m => m.IsPrimary).Select(m => m.MonitorId));
    }

    [Fact]
    public void Suggested_profiles_are_found_by_spanish_or_english_names()
    {
        static DisplayProfile Named(string name) => new() { Name = name };
        var single = new DisplayProfile { Name = "X", Monitors = [new() { Action = MonitorAction.Enable }, new() { Action = MonitorAction.Disconnect }] };

        Assert.Equal(1, ProfileSuggestions.ControllerProfileIndex([Named("Work"), Named("Living Room")]));
        Assert.Equal(1, ProfileSuggestions.ControllerProfileIndex([Named("Trabajo"), Named("Modo Sala")]));
        Assert.Equal(1, ProfileSuggestions.ControllerProfileIndex([Named("Work"), single]));
        Assert.Equal(1, ProfileSuggestions.ConsoleProfileIndex([Named("Work"), Named("Game Mode")]));
        Assert.Equal(0, ProfileSuggestions.ConsoleProfileIndex([Named("Work"), Named("Desk")]));
        Assert.Equal(-1, ProfileSuggestions.ConsoleProfileIndex([]));
        Assert.Null(ProfileSuggestions.FindConsoleProfile([Named("Work")]));
    }

    // Console mode

    [Theory]
    [InlineData("XboxPcApp", "", true, false, true)]
    [InlineData("XboxPcApp", "", false, true, false)]
    [InlineData("ApplicationFrameHost", "Xbox", true, false, true)]
    [InlineData("ApplicationFrameHost", "Calculadora", true, true, false)]
    [InlineData("chrome", "Xbox", true, true, false)]
    [InlineData("GameBar", "", false, false, false)] // Win+G on the desktop does not enter console mode
    [InlineData("gamebar", "", false, true, true)] // Win+G over the full-screen Xbox app does not leave it
    public void Xbox_console_view(string process, string title, bool fullScreen, bool wasActive, bool expected) =>
        Assert.Equal(expected, GamingModeService.IsXboxConsoleView(process, title, () => fullScreen, wasActive));
}
