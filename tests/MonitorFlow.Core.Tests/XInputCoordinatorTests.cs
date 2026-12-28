using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

public sealed class XInputCoordinatorTests
{
    private sealed class FakeXInputService : IXInputService
    {
        public List<int> Connected { get; set; } = [];
        public List<ControllerDeviceInfo> Controllers { get; set; } = [];
        public XInputButtons Pressed { get; set; } = XInputButtons.None;
        public ControllerGlyphStyle Style { get; set; } = ControllerGlyphStyle.Xbox;
        public IReadOnlyList<int> GetConnectedSlots() => Connected.ToList();
        public IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers() => Controllers.ToList();
        public XInputButtons GetPressedButtons(int slot) => Pressed;
        public XInputButtons GetAnyPressedButtons() => Pressed;
        public ControllerGlyphStyle GetControllerStyle(int slot) => Style;
    }

    private sealed class FakeGamingMode : IGamingModeService
    {
        public ActiveConsoleView View { get; set; } = ActiveConsoleView.None;
        public ActiveConsoleView DetectActiveConsoleView(bool detectSteamBigPicture, bool detectXboxGameMode) => View;
    }

    private sealed class MinimalDisplayService : IDisplayService
    {
        public List<string> AppliedPrimaryMonitors { get; } = [];
        public List<MonitorInfo> Monitors { get; } =
        [
            new MonitorInfo { MonitorId = "WORK-1", FriendlyName = "Monitor Trabajo", IsAvailable = true, IsActive = true, IsPrimary = true, Width = 2560, Height = 1440 },
            new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "TV Sala", IsAvailable = true, IsActive = false, IsPrimary = false, Width = 3840, Height = 2160 }
        ];

        public IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true) => Monitors;

        public OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries)
        {
            var primary = entries.FirstOrDefault(e => e.IsPrimary && e.Action == MonitorAction.Enable);
            if (primary is not null) AppliedPrimaryMonitors.Add(primary.MonitorId);
            foreach (var m in Monitors)
            {
                var e = entries.FirstOrDefault(x => x.MonitorId == m.MonitorId);
                if (e is null) continue;
                m.IsActive = e.Action == MonitorAction.Enable;
                m.IsPrimary = e.IsPrimary && m.IsActive;
            }
            return new OperationResult(true, "OK");
        }

        public OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent) => new(true, "OK");

        public DisplayProfile CaptureCurrentProfile(
            string name,
            string? currentAudioId = null,
            string? currentAudioName = null,
            bool includeModeAndHdrOverrides = false) =>
            new()
            {
                Name = name,
                Monitors = Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                    IsPrimary = m.IsPrimary,
                    OverrideDisplaySettings = includeModeAndHdrOverrides
                }).ToList()
            };
    }

    private sealed class NoOpHdr : IHdrService
    {
        public (bool Supported, bool Enabled) GetHdrStatus(uint low, int high, uint targetId) => (false, false);
        public OperationResult SetHdrState(MonitorInfo monitor, bool enable) => new(true, "OK");
    }

    private sealed class NoOpAudio : IAudioService
    {
        public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices() => [];
        public AudioDeviceInfo? GetDefaultPlaybackDevice() => null;
        public Task<OperationResult> SetDefaultPlaybackDeviceAsync(string id, int timeout, CancellationToken ct) =>
            Task.FromResult(new OperationResult(true, "OK"));
    }

    private sealed class NoOpApps : IAppActionService
    {
        public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct) =>
            Task.FromResult(new OperationResult(true, "OK"));
        public Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct) =>
            Task.FromResult(new OperationResult(true, "OK"));
    }

    private sealed class FakeGameDetection : IGameDetectionService
    {
        public bool InGame { get; set; }
        public bool IsGameInForeground() => InGame;
    }

    private static (FakeXInputService XInput, MinimalDisplayService Display, ProfileApplier Applier, XInputCoordinator Coord, AppConfig Config)
        CreateScenario(IGameDetectionService? gameDetection = null, IGamingModeService? gamingMode = null)
    {
        var xinput = new FakeXInputService();
        var display = new MinimalDisplayService();
        var logger = new ActivityLogger();
        var applier = new ProfileApplier(display, new NoOpHdr(), new NoOpAudio(), new NoOpApps(), logger) { PostDisplaySettleDelayMs = 0 };
        var coord = new XInputCoordinator(xinput, display, new NoOpAudio(), applier, logger, gameDetection, gamingMode);

        var workProfile = new DisplayProfile
        {
            Id = "work",
            Name = "Modo Trabajo",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Disconnect }
            ]
        };

        var tvProfile = new DisplayProfile
        {
            Id = "tv",
            Name = "Modo Sala TV",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Enable, IsPrimary = true }
            ]
        };

        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true },
            Profiles = [workProfile, tvProfile],
            XInputTrigger = new XInputTriggerSettings
            {
                IsEnabled = true,
                TargetProfileId = "tv",
                AskConfirmation = true,
                AllowGamepadConfirm = true,
                PromptTimeoutSeconds = 15,
                RevertOnAllDisconnected = true,
                RevertProfileId = "work",
                QuickSwitchShortcut = GamepadShortcutMode.LbRbBackCombo,
                IgnoreShortcutInGames = true
            }
        };

        coord.Initialize();
        return (xinput, display, applier, coord, config);
    }

    /// <summary>The displays go back once the controller has been off long enough not to be a dropout.</summary>
    private static async Task<bool> PollUntilDisconnectIsFinalAsync(XInputCoordinator coord, AppConfig config)
    {
        var now = coord.UtcNowProvider();
        coord.UtcNowProvider = () => now;
        Assert.False(await coord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null)));
        now = now.AddSeconds(11);
        return await coord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));
    }

    [Fact]
    public async Task ConnectingController_PromptsUser_AndSwitchesToTvWhenConfirmed_ThenRevertsOnDisconnect()
    {
        var (xinput, display, applier, coord, config) = CreateScenario();

        xinput.Connected.Add(0);
        XInputPromptRequest? seenRequest = null;

        bool switched = await coord.PollAsync(config, (req, _) =>
        {
            seenRequest = req;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.True(switched);
        Assert.NotNull(seenRequest);
        Assert.Equal("Modo Sala TV", seenRequest!.TargetProfile.Name);
        Assert.Equal(2, seenRequest.AvailableProfiles?.Count);
        Assert.Equal("tv", applier.ActiveProfileId);
        Assert.True(coord.IsSwitchedByXInput);
        Assert.Equal("TV-SALA", display.AppliedPrimaryMonitors.Last());

        // Disconnect controller #1 -> should automatically revert to Modo Trabajo
        xinput.Connected.Clear();
        bool reverted = await PollUntilDisconnectIsFinalAsync(coord, config);

        Assert.True(reverted);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.False(coord.IsSwitchedByXInput);
        Assert.Equal("WORK-1", display.AppliedPrimaryMonitors.Last());
    }

    [Fact]
    public async Task ConnectingController_DoesNotSwitch_WhenUserCancelsPrompt()
    {
        var (xinput, display, applier, coord, config) = CreateScenario();

        xinput.Connected.Add(0);
        bool promptCalled = false;

        bool switched = await coord.PollAsync(config, (_, _) =>
        {
            promptCalled = true;
            return Task.FromResult<DisplayProfile?>(null);
        });

        Assert.True(promptCalled);
        Assert.False(switched);
        Assert.Null(applier.ActiveProfileId);
        Assert.Empty(display.AppliedPrimaryMonitors);
        Assert.False(coord.IsSwitchedByXInput);
    }

    [Fact]
    public async Task DoubleTapHome_OffersReturningToWorkProfile_WhenCurrentlyOnTv()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        var now = DateTimeOffset.UtcNow;
        coord.UtcNowProvider = () => now;
        config.XInputTrigger.QuickSwitchShortcut = GamepadShortcutMode.DoubleTapHome;

        xinput.Connected.Add(0);
        await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile));
        Assert.Equal("tv", applier.ActiveProfileId);

        now = now.AddSeconds(3);
        xinput.Pressed = XInputButtons.Guide;
        Assert.False(await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));

        now = now.AddMilliseconds(100);
        xinput.Pressed = XInputButtons.None;
        Assert.False(await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));

        now = now.AddMilliseconds(150);
        xinput.Pressed = XInputButtons.Guide;
        XInputPromptRequest? offered = null;
        bool switchedBack = await coord.PollShortcutAsync(config, (req, _) =>
        {
            offered = req;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.True(switchedBack);
        Assert.NotNull(offered);
        Assert.Equal("Modo Trabajo", offered!.TargetProfile.Name);
        Assert.Equal("work", applier.ActiveProfileId);
    }

    [Fact]
    public async Task LbRbBackCombo_AllowsCyclingToAnotherProfileInPrompt_AndAppliesChosenProfile()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        xinput.Connected.Add(0);
        coord.Initialize();

        xinput.Pressed = XInputButtons.LeftShoulder | XInputButtons.RightShoulder | XInputButtons.Back;

        // Simulate user cycling inside the single prompt from Modo Sala TV to Modo Trabajo and confirming
        bool switched = await coord.PollShortcutAsync(config, (req, _) =>
        {
            var cycled = req.AvailableProfiles!.First(p => p.Id == "work");
            return Task.FromResult<DisplayProfile?>(cycled);
        });

        Assert.True(switched);
        Assert.Equal("work", applier.ActiveProfileId);
    }

    [Fact]
    public async Task LbRbBackCombo_IsIgnoredInsideGames_AndWorksOutsideGames()
    {
        var gameDet = new FakeGameDetection { InGame = true };
        var (xinput, _, applier, coord, config) = CreateScenario(gameDet);

        xinput.Connected.Add(0);
        coord.Initialize();

        xinput.Pressed = XInputButtons.LeftShoulder | XInputButtons.RightShoulder | XInputButtons.Back;
        Assert.False(await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));
        Assert.Null(applier.ActiveProfileId);

        xinput.Pressed = XInputButtons.None;
        await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile));

        gameDet.InGame = false;
        xinput.Pressed = XInputButtons.LeftShoulder | XInputButtons.RightShoulder | XInputButtons.Back;
        Assert.True(await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));
        Assert.Equal("tv", applier.ActiveProfileId);
    }

    [Fact]
    public async Task PlayStationController_PassesPlayStationGlyphStyleToPrompt()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        xinput.Style = ControllerGlyphStyle.PlayStation;
        xinput.Connected.Add(10);

        XInputPromptRequest? seen = null;
        bool switched = await coord.PollAsync(config, (req, _) =>
        {
            seen = req;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.True(switched);
        Assert.NotNull(seen);
        Assert.Equal(ControllerGlyphStyle.PlayStation, seen!.GlyphStyle);
        Assert.Equal("tv", applier.ActiveProfileId);
    }

    [Fact]
    public async Task PerControllerAssignment_RoutesEachPhysicalControllerToItsOwnProfile()
    {
        var (xinput, display, applier, coord, config) = CreateScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "OLED-1", FriendlyName = "Odyssey G85SB", IsAvailable = true, IsActive = false });
        var gameProfile = new DisplayProfile
        {
            Id = "game",
            Name = "Modo Juego",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "OLED-1", Action = MonitorAction.Enable, IsPrimary = true },
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Disconnect }
            ]
        };
        config.Profiles.Add(gameProfile);

        // Assign Xbox Living Room -> "tv", DualSense Desk -> "game"
        config.XInputTrigger.ControllerAssignments.Add(new ControllerProfileAssignment
        {
            ControllerId = "BT-XBOX-LIVING-ROOM",
            ControllerName = "Control Sala",
            VendorId = 0x045E,
            ProductId = 0x0B13,
            IsPlayStation = false,
            TargetProfileId = "tv"
        });
        config.XInputTrigger.ControllerAssignments.Add(new ControllerProfileAssignment
        {
            ControllerId = "BT-DUALSENSE-DESK",
            ControllerName = "DualSense Escritorio",
            VendorId = 0x054C,
            ProductId = 0x0CE6,
            IsPlayStation = true,
            TargetProfileId = "game"
        });

        // 1. Connect DualSense Desk -> offers "Modo Juego" with PlayStation glyphs!
        var dualSense = new ControllerDeviceInfo("BT-DUALSENSE-DESK", "DualSense Wireless Controller", 0x054C, 0x0CE6, 10, ControllerGlyphStyle.PlayStation, true);
        xinput.Controllers.Add(dualSense);
        xinput.Connected.Add(10);

        XInputPromptRequest? req1 = null;
        Assert.True(await coord.PollAsync(config, (req, _) => { req1 = req; return Task.FromResult<DisplayProfile?>(req.TargetProfile); }));
        Assert.NotNull(req1);
        Assert.Equal("game", req1!.TargetProfile.Id);
        Assert.Equal(ControllerGlyphStyle.PlayStation, req1.GlyphStyle);
        Assert.Contains("DualSense Escritorio", req1.CustomHeader);
        Assert.Equal("game", applier.ActiveProfileId);

        // 2. While DualSense Escritorio is STILL connected and "game" is active, connect Xbox Sala ("tv") ->
        // MUST keep "game", NOT show prompt or override displays, and raise SecondaryControllerProfileIgnored!
        var xboxPad = new ControllerDeviceInfo("BT-XBOX-LIVING-ROOM", "Xbox Wireless Controller", 0x045E, 0x0B13, 0, ControllerGlyphStyle.Xbox, true);
        xinput.Controllers.Add(xboxPad);
        xinput.Connected.Add(0);

        SecondaryControllerConflictEventArgs? conflict = null;
        coord.SecondaryControllerProfileIgnored += (_, e) => conflict = e;
        bool promptCalledForSecond = false;

        bool switchedSecond = await coord.PollAsync(config, (req, _) =>
        {
            promptCalledForSecond = true;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.False(switchedSecond);
        Assert.False(promptCalledForSecond);
        Assert.Equal("game", applier.ActiveProfileId);
        Assert.NotNull(conflict);
        Assert.Equal("Control Sala", conflict!.SecondaryControllerName);
        Assert.Equal("Modo Sala TV", conflict.SecondaryTargetProfileName);
        Assert.Equal("Modo Juego", conflict.ActiveProfileName);

        // 3. Disconnect all controllers (reverts to "work"), then connect Xbox Sala FIRST -> now routes to "Modo Sala TV"!
        xinput.Controllers.Clear();
        xinput.Connected.Clear();
        Assert.True(await PollUntilDisconnectIsFinalAsync(coord, config));
        Assert.Equal("work", applier.ActiveProfileId);

        xinput.Controllers.Add(xboxPad);
        xinput.Connected.Add(0);

        XInputPromptRequest? req2 = null;
        Assert.True(await coord.PollAsync(config, (req, _) => { req2 = req; return Task.FromResult<DisplayProfile?>(req.TargetProfile); }));
        Assert.NotNull(req2);
        Assert.Equal("tv", req2!.TargetProfile.Id);
        Assert.Equal(ControllerGlyphStyle.Xbox, req2.GlyphStyle);
        Assert.Contains("Control Sala", req2.CustomHeader);
        Assert.Equal("tv", applier.ActiveProfileId);
    }

    [Fact]
    public async Task ControllerDisconnectMidGame_DoesNotRevertDisplays_UntilCleanDisconnectOutsideGame()
    {
        var gameDet = new FakeGameDetection { InGame = false };
        var (xinput, _, applier, coord, config) = CreateScenario(gameDet);
        config.XInputTrigger.RevertOnAllDisconnected = true;
        config.XInputTrigger.ProtectRevertInGames = true;

        bool blockedRaised = false;
        coord.RevertBlockedDuringGame += (_, _) => blockedRaised = true;

        // Connect controller -> switches to Modo Sala TV
        xinput.Connected.Add(0);
        Assert.True(await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));
        Assert.Equal("tv", applier.ActiveProfileId);

        // User starts fullscreen game, then controller battery dies mid-game!
        gameDet.InGame = true;
        xinput.Connected.Clear();
        bool revertedMidGame = await coord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));

        Assert.False(revertedMidGame);
        Assert.True(blockedRaised);
        Assert.Equal("tv", applier.ActiveProfileId); // Displays untouched!
        Assert.True(coord.IsSwitchedByXInput);

        // User plugs in USB cable -> reconnects (already on "tv", so no redundant prompt)
        xinput.Connected.Add(0);
        Assert.False(await coord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null)));
        Assert.Equal("tv", applier.ActiveProfileId);

        // User exits game and turns off controller on desktop -> NOW it reverts cleanly to Modo Trabajo!
        gameDet.InGame = false;
        xinput.Connected.Clear();
        bool revertedAfterGame = await PollUntilDisconnectIsFinalAsync(coord, config);

        Assert.True(revertedAfterGame);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.False(coord.IsSwitchedByXInput);
    }

    [Fact]
    public async Task ControllerDisconnectInSteamBigPicture_DoesNotRevertDisplays()
    {
        var gameDet = new FakeGameDetection { InGame = false };
        var gamingMode = new FakeGamingMode { View = ActiveConsoleView.SteamBigPicture };
        var (xinput, _, applier, coord, config) = CreateScenario(gameDet, gamingMode);
        config.XInputTrigger.RevertOnAllDisconnected = true;
        config.XInputTrigger.ProtectRevertInGames = true;

        xinput.Connected.Add(0);
        Assert.True(await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));
        Assert.Equal("tv", applier.ActiveProfileId);

        // Battery dies while navigating Steam Big Picture -> displays must stay on TV!
        xinput.Connected.Clear();
        bool reverted = await coord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));
        Assert.False(reverted);
        Assert.Equal("tv", applier.ActiveProfileId);
    }

    [Fact]
    public void ConfigStore_RoundTripsPerControllerAssignmentsAndBatteryGuard()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"monitorflow-ctrl-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(tempFile);
            var cfg = new AppConfig
            {
                XInputTrigger = new XInputTriggerSettings
                {
                    ProtectRevertInGames = true,
                    ControllerAssignments =
                    [
                        new ControllerProfileAssignment
                        {
                            ControllerId = "BT-PAD-1",
                            ControllerName = "Control Sala",
                            VendorId = 0x045E,
                            ProductId = 0x0B13,
                            IsPlayStation = false,
                            TargetProfileId = "tv",
                            AutoSwitchWithoutPrompt = true,
                            RevertMode = RuleRevertMode.ApplySpecificProfile,
                            RevertProfileId = "work"
                        }
                    ]
                }
            };

            store.Save(cfg);
            var loaded = store.Load();

            Assert.True(loaded.XInputTrigger.ProtectRevertInGames);
            Assert.Single(loaded.XInputTrigger.ControllerAssignments);
            Assert.Equal("BT-PAD-1", loaded.XInputTrigger.ControllerAssignments[0].ControllerId);
            Assert.Equal("Control Sala", loaded.XInputTrigger.ControllerAssignments[0].ControllerName);
            Assert.Equal("tv", loaded.XInputTrigger.ControllerAssignments[0].TargetProfileId);
            Assert.True(loaded.XInputTrigger.ControllerAssignments[0].AutoSwitchWithoutPrompt);
            Assert.Equal(RuleRevertMode.ApplySpecificProfile, loaded.XInputTrigger.ControllerAssignments[0].RevertMode);
            Assert.Equal("work", loaded.XInputTrigger.ControllerAssignments[0].RevertProfileId);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task PoweringOffXboxViaHomeButton_RawDropsBeforeXInput_DoesNotTriggerFalseConnectPrompt()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        var now = DateTimeOffset.UtcNow;
        coord.UtcNowProvider = () => now;

        // Controller starts already connected (user is on "work")
        var xboxRaw = new ControllerDeviceInfo("HID\\VID_045E&PID_0B13\\MAC1", "Xbox Wireless Controller", 0x045E, 0x0B13, 0, ControllerGlyphStyle.Xbox, true);
        xinput.Connected.Add(0);
        xinput.Controllers.Add(xboxRaw);
        coord.Initialize();
        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.Equal("work", applier.ActiveProfileId);

        // User holds Home (Guide) for 2s to turn off controller
        xinput.Pressed = XInputButtons.Guide;
        await coord.PollShortcutAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));
        now = now.AddSeconds(2.5);
        await coord.PollShortcutAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));

        // Teardown desync: RawGameController drops BEFORE xinput1_4.dll -> GetConnectedControllers synthesizes XINPUT_SLOT_0!
        xinput.Controllers.Clear();
        xinput.Controllers.Add(new ControllerDeviceInfo("XINPUT_SLOT_0", "Xbox / XInput Controller #1", 0, 0, 0, ControllerGlyphStyle.Xbox, false));
        xinput.Pressed = XInputButtons.None;

        bool promptShownDuringPowerOff = false;
        bool action1 = await coord.PollAsync(config, (req, _) =>
        {
            promptShownDuringPowerOff = true;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.False(action1);
        Assert.False(promptShownDuringPowerOff);
        Assert.Equal("work", applier.ActiveProfileId);

        // Next poll: legacy XInput slot 0 also drops cleanly
        xinput.Connected.Clear();
        xinput.Controllers.Clear();
        bool action2 = await coord.PollAsync(config, (req, _) =>
        {
            promptShownDuringPowerOff = true;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.False(action2);
        Assert.False(promptShownDuringPowerOff);
    }

    [Fact]
    public async Task PerControllerAutoSwitchWithoutPrompt_SwitchesImmediatelyAndRespectsPerControllerRevertMode()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        config.XInputTrigger.AskConfirmation = true;
        config.XInputTrigger.RevertOnAllDisconnected = false; // Global revert off, per-controller overrides it!

        var pad = new ControllerDeviceInfo("BT-XBOX-AUTO", "Xbox Wireless Controller", 0x045E, 0x0B13, 0, ControllerGlyphStyle.Xbox, true);
        var assignment = new ControllerProfileAssignment
        {
            ControllerId = "BT-XBOX-AUTO",
            ControllerName = "Control Sala Auto",
            VendorId = 0x045E,
            ProductId = 0x0B13,
            TargetProfileId = "tv",
            AutoSwitchWithoutPrompt = true,
            RevertMode = RuleRevertMode.ApplySpecificProfile,
            RevertProfileId = "work"
        };
        config.XInputTrigger.ControllerAssignments.Add(assignment);

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.Equal("work", applier.ActiveProfileId);

        // 1. Power on controller -> shows 5s auto-confirm cancel notification (AutoConfirmOnTimeout = true)!
        xinput.Controllers.Add(pad);
        xinput.Connected.Add(0);
        XInputPromptRequest? autoPrompt = null;
        bool switched = await coord.PollAsync(config, (req, _) =>
        {
            autoPrompt = req;
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.True(switched);
        Assert.NotNull(autoPrompt);
        Assert.True(autoPrompt!.AutoConfirmOnTimeout);
        Assert.Equal(5, autoPrompt.TimeoutSeconds);
        Assert.Equal("tv", applier.ActiveProfileId);

        // 2. Power off controller -> applies specific revert profile "work"!
        xinput.Controllers.Clear();
        xinput.Connected.Clear();
        bool reverted = await PollUntilDisconnectIsFinalAsync(coord, config);

        Assert.True(reverted);
        Assert.Equal("work", applier.ActiveProfileId);

        // 3. Change per-controller RevertMode to DoNothing -> auto-confirm switches to "tv", power off keeps "tv"!
        assignment.RevertMode = RuleRevertMode.DoNothing;
        xinput.Controllers.Add(pad);
        xinput.Connected.Add(0);
        Assert.True(await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));
        Assert.Equal("tv", applier.ActiveProfileId);

        xinput.Controllers.Clear();
        xinput.Connected.Clear();
        Assert.False(await PollUntilDisconnectIsFinalAsync(coord, config));
        Assert.Equal("tv", applier.ActiveProfileId);
    }

    [Fact]
    public async Task PerControllerAutoSwitch_WhenUserCancelsCountdown_DoesNotSwitchProfile()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        var pad = new ControllerDeviceInfo("BT-XBOX-CANCEL", "Xbox Wireless Controller", 0x045E, 0x0B13, 0, ControllerGlyphStyle.Xbox, true);
        config.XInputTrigger.ControllerAssignments.Add(new ControllerProfileAssignment
        {
            ControllerId = "BT-XBOX-CANCEL",
            ControllerName = "Control Sala Auto",
            VendorId = 0x045E,
            ProductId = 0x0B13,
            TargetProfileId = "tv",
            AutoSwitchWithoutPrompt = true,
            RevertMode = RuleRevertMode.RestorePreviousProfile
        });

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.Equal("work", applier.ActiveProfileId);

        xinput.Controllers.Add(pad);
        xinput.Connected.Add(0);

        XInputPromptRequest? seenReq = null;
        bool switched = await coord.PollAsync(config, (req, _) =>
        {
            seenReq = req;
            // User presses B / Cancel during the 5s countdown
            return Task.FromResult<DisplayProfile?>(null);
        });

        Assert.NotNull(seenReq);
        Assert.True(seenReq!.AutoConfirmOnTimeout);
        Assert.False(switched);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.False(coord.IsSwitchedByXInput);
    }

    [Fact]
    public async Task PerControllerAutoSwitch_WhenTriggerControllerDisconnectsDuringCountdown_AbortsEvenIfAnotherControllerStaysConnected()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        var otherPad = new ControllerDeviceInfo("BT-OTHER-PAD", "8BitDo Pro 3", 0x2DC8, 0x310B, 0, ControllerGlyphStyle.Xbox, true);
        var tvPad = new ControllerDeviceInfo("BT-XBOX-TV", "Xbox Wireless Controller", 0x045E, 0x0B13, 1, ControllerGlyphStyle.Xbox, true);

        config.XInputTrigger.ControllerAssignments.Add(new ControllerProfileAssignment
        {
            ControllerId = "BT-XBOX-TV",
            ControllerName = "Control Sala Auto",
            VendorId = 0x045E,
            ProductId = 0x0B13,
            TargetProfileId = "tv",
            AutoSwitchWithoutPrompt = true,
            RevertMode = RuleRevertMode.RestorePreviousProfile
        });

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);

        // Another controller is ALREADY connected at startup (did not switch profiles)
        xinput.Controllers.Add(otherPad);
        xinput.Connected.Add(0);
        coord.Initialize();

        // Triggering TV controller connects on slot 1 -> starts 5s auto-confirm countdown
        xinput.Controllers.Add(tvPad);
        xinput.Connected.Add(1);

        XInputPromptRequest? seenReq = null;
        bool switched = await coord.PollAsync(config, (req, _) =>
        {
            seenReq = req;
            // Simulate triggering TV controller disconnecting during the 5s countdown,
            // while otherPad stays connected on slot 0 (and even if another controller took slot 1)!
            xinput.Controllers.RemoveAll(c => c.DeviceId == "BT-XBOX-TV");
            xinput.Connected.Remove(1);

            // Even if prompt resolved to TargetProfile at t=0, coordinator MUST verify trigger controller is still connected
            return Task.FromResult<DisplayProfile?>(req.TargetProfile);
        });

        Assert.NotNull(seenReq);
        Assert.True(seenReq!.AutoConfirmOnTimeout);
        Assert.Equal("BT-XBOX-TV", seenReq.TriggerControllerDeviceId);
        Assert.False(switched);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.False(coord.IsSwitchedByXInput);
        Assert.False(XInputCoordinator.IsTriggerControllerConnected(xinput, "BT-XBOX-TV", 1));
        Assert.True(XInputCoordinator.IsTriggerControllerConnected(xinput, "BT-OTHER-PAD", 0));
    }

    [Fact]
    public async Task PoweringOffXboxViaHomeButton_ThenReconnectingAfterGracePeriod_ShowsPromptNormally()
    {
        var (xinput, _, applier, coord, config) = CreateScenario();
        var now = new DateTimeOffset(2026, 12, 8, 21, 37, 0, TimeSpan.FromHours(-6));
        coord.UtcNowProvider = () => now;

        var xboxPad = new ControllerDeviceInfo("BT-XBOX-HOME", "Xbox One Game Controller", 0x045E, 0x0B00, 0, ControllerGlyphStyle.Xbox, true);
        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        coord.Initialize();

        // 1. First power-on works
        xinput.Controllers.Add(xboxPad);
        xinput.Connected.Add(0);
        XInputPromptRequest? firstPrompt = null;
        await coord.PollAsync(config, (req, _) => { firstPrompt = req; return Task.FromResult<DisplayProfile?>(null); });
        Assert.NotNull(firstPrompt);

        // 2. User holds Xbox Home button for 2.5s until the controller powers off (PollShortcutAsync stops running when count hits 0!)
        now = now.AddSeconds(30);
        xinput.Pressed = XInputButtons.Guide;
        await coord.PollShortcutAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));
        now = now.AddSeconds(2.5);
        await coord.PollShortcutAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));

        // Controller powers off while Guide is still reported held (exact real hardware behavior!)
        xinput.Controllers.Clear();
        xinput.Connected.Clear();
        xinput.Pressed = XInputButtons.None;
        await coord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null));

        // 3. 15 seconds later, user turns the controller back on -> MUST show prompt normally (not stuck!)
        now = now.AddSeconds(15);
        xinput.Controllers.Add(xboxPad);
        xinput.Connected.Add(0);
        XInputPromptRequest? secondPrompt = null;
        await coord.PollAsync(config, (req, _) => { secondPrompt = req; return Task.FromResult<DisplayProfile?>(null); });

        Assert.NotNull(secondPrompt);
        Assert.Equal("tv", secondPrompt!.TargetProfile.Id);
    }
}
