using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

/// <summary>
/// The controller works like a console's: turn it on to play, turn it off to go back to the desk,
/// and never lose the picture in between.
/// </summary>
public sealed class ControllerSessionTests
{
    private sealed class FakePads : IXInputService
    {
        public List<ControllerDeviceInfo> Controllers { get; } = [];
        public bool ButtonsReadable { get; set; } = true;
        public XInputButtons Pressed { get; set; }

        public IReadOnlyList<int> GetConnectedSlots() => ButtonsReadable ? Controllers.Select(c => c.Slot).Distinct().ToList() : [];
        public IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers() => Controllers.ToList();
        public XInputButtons GetPressedButtons(int slot) => Pressed;
        public XInputButtons GetAnyPressedButtons() => Pressed;
        public ControllerGlyphStyle GetControllerStyle(int slot) => ControllerGlyphStyle.Xbox;
    }

    private sealed class FakeDisplays : IDisplayService
    {
        public int RejectNext { get; set; }
        public int ApplyCalls { get; private set; }
        public List<MonitorInfo> Monitors { get; } =
        [
            new() { MonitorId = "DESK", FriendlyName = "Desk", IsAvailable = true, IsActive = true, IsPrimary = true },
            new() { MonitorId = "OLED", FriendlyName = "OLED", IsAvailable = true },
            new() { MonitorId = "TV", FriendlyName = "TV", IsAvailable = true }
        ];

        public MonitorInfo this[string id] => Monitors.First(m => m.MonitorId == id);
        public IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true) => Monitors;
        public OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent) => new(true, "OK");

        public OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries)
        {
            ApplyCalls++;
            if (RejectNext > 0)
            {
                RejectNext--;
                return new OperationResult(false, "SetDisplayConfig error 31");
            }
            foreach (var monitor in Monitors)
            {
                var entry = entries.FirstOrDefault(e => e.MonitorId == monitor.MonitorId);
                if (entry is null) continue;
                monitor.IsActive = entry.Action == MonitorAction.Enable && monitor.IsAvailable;
                monitor.IsPrimary = entry.IsPrimary && monitor.IsActive;
            }
            return new OperationResult(true, "OK");
        }

        public DisplayProfile CaptureCurrentProfile(string name, string? currentAudioId = null, string? currentAudioName = null, bool includeModeAndHdrOverrides = false) =>
            new()
            {
                Name = name,
                Monitors = Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                    IsPrimary = m.IsPrimary
                }).ToList()
            };
    }

    private sealed class FakeAudio : IAudioService
    {
        public List<AudioDeviceInfo> Devices { get; } = [new() { Id = "speakers", Name = "Speakers", IsDefault = true }];
        public string Default { get; private set; } = "speakers";
        public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices() => Devices;
        public AudioDeviceInfo? GetDefaultPlaybackDevice() => Devices.FirstOrDefault(d => d.Id == Default);

        public Task<OperationResult> SetDefaultPlaybackDeviceAsync(string deviceIdOrName, int retryTimeoutMs, CancellationToken ct)
        {
            var device = Devices.FirstOrDefault(d => d.Id == deviceIdOrName || d.Name == deviceIdOrName);
            if (device is not null) Default = device.Id;
            return Task.FromResult(new OperationResult(device is not null, "audio"));
        }
    }

    private sealed class NoHdr : IHdrService
    {
        public (bool Supported, bool Enabled) GetHdrStatus(uint low, int high, uint targetId) => (false, false);
        public OperationResult SetHdrState(MonitorInfo monitor, bool enable) => new(true, "OK");
    }

    private sealed class NoApps : IAppActionService
    {
        public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct) => Task.FromResult(new OperationResult(true, "OK"));
        public Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct) => Task.FromResult(new OperationResult(true, "OK"));
    }

    private sealed class FakeGame : IGameDetectionService
    {
        public bool InGame { get; set; }
        public bool InBackground { get; set; }
        public bool IsGameInForeground() => InGame && !InBackground;
        public bool IsGameOpen() => InGame;
    }

    private sealed class FakeConsole : IGamingModeService
    {
        public ActiveConsoleView View { get; set; }
        public ActiveConsoleView DetectActiveConsoleView(bool detectSteamBigPicture, bool detectXboxGameMode) => View;
    }

    /// <summary>Desk, game and TV profiles, driven one second at a time like the real polling loop.</summary>
    private sealed class Room
    {
        public static readonly ControllerDeviceInfo Pad = Xbox("PAD-1");
        public static readonly ControllerDeviceInfo PortOnly =
            new("XINPUT_SLOT_0", "Xbox / XInput Controller #1", 0, 0, 0, ControllerGlyphStyle.Xbox, false);
        public FakePads Pads { get; } = new();
        public FakeDisplays Displays { get; } = new();
        public FakeAudio Audio { get; } = new();
        public FakeGame Game { get; } = new();
        public FakeConsole Console { get; } = new();
        public ProfileApplier Applier { get; }
        public XInputCoordinator Coordinator { get; }
        public GamingModeCoordinator GamingMode { get; }
        public AppConfig Config { get; }
        public DateTimeOffset Now { get; private set; } = DateTimeOffset.UtcNow.AddMinutes(1);
        public List<XInputPromptRequest> Prompts { get; } = [];

        /// <summary>What the player answers. By default the prompt is accepted.</summary>
        public Func<XInputPromptRequest, DisplayProfile?> Answer { get; set; } = request => request.TargetProfile;
        public string? Active => Applier.ActiveProfileId;

        public Room()
        {
            var logger = new ActivityLogger();
            Applier = new ProfileApplier(Displays, new NoHdr(), Audio, new NoApps(), logger) { PostDisplaySettleDelayMs = 0 };
            Coordinator = new XInputCoordinator(Pads, Displays, Audio, Applier, logger, Game, Console) { UtcNowProvider = () => Now };
            GamingMode = new GamingModeCoordinator(Console, Displays, Audio, Applier, logger, Game) { UtcNowProvider = () => Now };
            Coordinator.ConsoleModeOwnsProfile = () => GamingMode.IsSwitchedByGamingMode;
            Config = new AppConfig
            {
                Profiles = [Profile("desk", "DESK"), Profile("game", "OLED"), Profile("tv", "TV")],
                XInputTrigger = new XInputTriggerSettings { IsEnabled = true, TargetProfileId = "tv", RevertOnAllDisconnected = true }
            };
            Applier.ApplyProfileAsync(Config.Profiles[0]).GetAwaiter().GetResult();
            Coordinator.Initialize();
        }

        public static ControllerDeviceInfo Xbox(string id, ushort product = 0x0B00, int slot = 0) =>
            new(id, "Xbox One Game Controller", 0x045E, product, slot, ControllerGlyphStyle.Xbox, true);

        private static DisplayProfile Profile(string id, string monitor) => new()
        {
            Id = id,
            Name = id,
            Monitors = new[] { "DESK", "OLED", "TV" }.Select(m => new MonitorProfileEntry
            {
                MonitorId = m,
                MonitorFriendlyName = m,
                Action = m == monitor ? MonitorAction.Enable : MonitorAction.Disconnect,
                IsPrimary = m == monitor
            }).ToList()
        };

        public DisplayProfile ProfileById(string id) => Config.Profiles.First(p => p.Id == id);

        public ControllerProfileAssignment Assign(string controllerId, string target, bool auto = true)
        {
            var assignment = new ControllerProfileAssignment
            {
                ControllerId = controllerId,
                ControllerName = "My controller",
                VendorId = 0x045E,
                ProductId = 0x0B00,
                TargetProfileId = target,
                AutoSwitchWithoutPrompt = auto
            };
            Config.XInputTrigger.ControllerAssignments.Add(assignment);
            return assignment;
        }

        public async Task Seconds(int seconds)
        {
            for (int i = 0; i < seconds; i++)
            {
                Now = Now.AddSeconds(1);
                await Coordinator.PollAsync(Config, Prompt);
                await GamingMode.PollAsync(Config);
            }
        }

        public Task TurnOn(ControllerDeviceInfo? pad = null)
        {
            Pads.Controllers.Add(pad ?? Pad);
            return Seconds(1);
        }

        public Task TurnOff(int seconds)
        {
            Pads.Controllers.Clear();
            return Seconds(seconds);
        }

        public async Task Shortcut()
        {
            Now = Now.AddSeconds(2);
            Pads.Pressed = XInputButtons.LeftShoulder | XInputButtons.RightShoulder | XInputButtons.Back;
            await Coordinator.PollShortcutAsync(Config, Prompt);
            Pads.Pressed = XInputButtons.None;
            await Coordinator.PollShortcutAsync(Config, Prompt);
        }

        private Task<DisplayProfile?> Prompt(XInputPromptRequest request, CancellationToken ct)
        {
            Prompts.Add(request);
            return Task.FromResult(Answer(request));
        }
    }

    // --- Turning the controller off ---

    [Fact]
    public async Task ReturningToTheDeskWithTheShortcut_ThenTurningTheControllerOff_StaysAtTheDesk()
    {
        var room = new Room();
        await room.TurnOn();
        Assert.Equal("tv", room.Active);
        await room.Shortcut();
        Assert.Equal("desk", room.Active);

        await room.TurnOff(30);

        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task LeavingTheTvWithTheShortcut_NeverBringsTheTvBack()
    {
        var room = new Room();
        await room.Applier.ApplyProfileAsync(room.ProfileById("tv"));
        room.Pads.Controllers.Add(Room.Pad);
        room.Coordinator.Initialize();
        await room.Shortcut();
        Assert.Equal("desk", room.Active);

        await room.TurnOff(30);

        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task ChoosingAnotherProfileInThePrompt_StillGoesBackWhenTheControllerTurnsOff()
    {
        var room = new Room();
        room.Answer = _ => room.ProfileById("game");
        await room.TurnOn();
        Assert.Equal("game", room.Active);

        await room.TurnOff(30);

        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task BriefControllerDropout_NeitherMovesTheDisplaysNorAsksAgain()
    {
        var room = new Room();
        await room.TurnOn();
        await room.TurnOff(4);
        Assert.Equal("tv", room.Active);

        await room.TurnOn();
        await room.Seconds(30);

        Assert.Equal("tv", room.Active);
        Assert.Single(room.Prompts);
    }

    [Fact]
    public async Task BriefControllerDropout_AfterDecliningThePrompt_DoesNotAskAgain()
    {
        var room = new Room { Answer = _ => null };
        await room.TurnOn();
        await room.TurnOff(4);
        await room.TurnOn();

        Assert.Single(room.Prompts);
    }

    [Fact]
    public async Task HoldingHomeToTurnTheControllerOff_GoesBackAtOnce()
    {
        var room = new Room();
        await room.TurnOn();
        room.Pads.Pressed = XInputButtons.Guide;
        await room.Coordinator.PollShortcutAsync(room.Config, (_, _) => Task.FromResult<DisplayProfile?>(null));
        await room.Seconds(2);
        await room.Coordinator.PollShortcutAsync(room.Config, (_, _) => Task.FromResult<DisplayProfile?>(null));
        room.Pads.Pressed = XInputButtons.None;

        await room.TurnOff(1);

        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task ControllerTurnedOffDuringAGame_GoesBackOnceTheGameIsClosed()
    {
        var room = new Room();
        int notices = 0;
        room.Coordinator.RevertBlockedDuringGame += (_, _) => notices++;
        await room.TurnOn();
        room.Game.InGame = true;

        await room.TurnOff(60);
        Assert.Equal("tv", room.Active);
        Assert.Equal(1, notices);

        room.Game.InGame = false;
        await room.Seconds(15);
        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task LookingAtAnotherWindowWithTheControllerOff_DoesNotMoveARunningGame()
    {
        var room = new Room();
        await room.TurnOn();
        room.Game.InGame = room.Game.InBackground = true;
        await room.TurnOff(60);
        Assert.Equal("tv", room.Active);
    }

    [Fact]
    public async Task SwappingControllers_StillGoesBackToWhereTheSessionStarted()
    {
        var room = new Room();
        room.Assign("PAD-2", "game").ProductId = 0x0B13;
        await room.TurnOn();
        await room.TurnOff(4);
        await room.TurnOn(Room.Xbox("PAD-2", product: 0x0B13));
        Assert.Equal("game", room.Active);

        await room.TurnOff(30);
        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task ResumingAutomationWithTheControllerAlreadyOff_DoesNotMoveTheDisplays()
    {
        var room = new Room();
        await room.TurnOn();
        room.Config.Settings.AutomationEnabled = false;
        await room.TurnOff(30);
        room.Config.Settings.AutomationEnabled = true;
        await room.Seconds(30);
        Assert.Equal("tv", room.Active);
    }

    [Fact]
    public async Task ControllerTurnedOffInBigPicture_ReturnsToTheDeskAfterClosingIt()
    {
        // Controller -> "game", Big Picture -> "tv": closing Big Picture must not leave the displays on "game".
        var room = new Room();
        room.Assign("PAD-1", "game");
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        await room.TurnOn();
        await room.Seconds(5);
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(5);
        Assert.Equal("tv", room.Active);

        await room.TurnOff(30);
        Assert.Equal("tv", room.Active);

        room.Console.View = ActiveConsoleView.None;
        await room.Seconds(40);
        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task DeskMonitorAsleepWhenTheControllerTurnsOff_GoesBackWhenItWakesUp()
    {
        var room = new Room();
        await room.TurnOn();
        room.Displays["DESK"].IsAvailable = false;
        await room.TurnOff(30);
        Assert.Equal("tv", room.Active);

        room.Displays["DESK"].IsAvailable = true;
        await room.Seconds(5);
        Assert.Equal("desk", room.Active);
    }

    // --- Turning the controller on ---

    [Fact]
    public async Task ControllerSeenFirstByItsPortNumber_AsksOnlyOnceAndUsesItsOwnProfile()
    {
        var room = new Room();
        room.Assign("PAD-1", "game");
        room.Pads.Controllers.Add(Room.PortOnly);
        await room.Seconds(1);
        room.Pads.Controllers.Clear();
        await room.TurnOn();
        await room.Seconds(5);

        Assert.Single(room.Prompts);
        Assert.Equal("game", room.Active);
    }

    [Fact]
    public async Task ControllerIdentifiedAfterThePrompt_IsNotTreatedAsASecondController()
    {
        var room = new Room { Answer = _ => null };
        room.Pads.Controllers.Add(Room.PortOnly);
        await room.Seconds(5);
        Assert.Single(room.Prompts);

        room.Pads.Controllers.Clear();
        await room.TurnOn();
        Assert.Single(room.Prompts);
    }

    [Fact]
    public async Task ControllerAlreadyOnWhenTheAppStarts_DoesNotAskWhenWindowsIdentifiesIt()
    {
        var room = new Room();
        room.Pads.Controllers.Add(Room.PortOnly);
        room.Coordinator.Initialize();
        room.Pads.Controllers.Clear();
        await room.TurnOn();
        await room.Seconds(5);
        Assert.Empty(room.Prompts);
    }

    [Fact]
    public async Task ControllerBackFromADropoutByItsPortNumber_DoesNotAskAgain()
    {
        var room = new Room { Answer = _ => null };
        await room.TurnOn();
        await room.TurnOff(3);
        await room.TurnOn(Room.PortOnly);
        room.Pads.Controllers.Clear();
        await room.TurnOn();
        await room.Seconds(10);
        Assert.Single(room.Prompts);
    }

    [Fact]
    public async Task ControllerIdentifiedDuringTheCountdown_DoesNotCancelIt()
    {
        var room = new Room();
        room.Config.XInputTrigger.AskConfirmation = false;
        room.Answer = request =>
        {
            room.Pads.Controllers.Clear();
            room.Pads.Controllers.Add(Room.Pad);
            return request.TargetProfile;
        };
        await room.TurnOn(Room.PortOnly);
        await room.Seconds(5);
        Assert.Equal("tv", room.Active);
        Assert.Single(room.Prompts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ControllerLostBeforeAnswering_IsOfferedTheSwitchAgain(bool auto)
    {
        var room = new Room();
        room.Assign("PAD-1", "tv", auto);
        room.Answer = _ => { room.Pads.Controllers.Clear(); return null; };
        await room.TurnOn();
        await room.Seconds(2);
        Assert.Equal("desk", room.Active);

        room.Answer = request => request.TargetProfile;
        await room.TurnOn();
        Assert.Equal("tv", room.Active);
    }

    [Fact]
    public async Task AssignedControllerWithANewWindowsId_KeepsItsProfile()
    {
        // Windows changes the ID with the USB port, the receiver or the app's folder.
        var room = new Room();
        room.Assign("ID-FROM-ANOTHER-PORT", "game");

        await room.TurnOn();

        Assert.Equal("game", room.Active);
        Assert.True(room.Prompts.Single().AutoConfirmOnTimeout);
    }

    [Fact]
    public async Task TwoControllersOfTheSameModel_AreNotConfused()
    {
        var room = new Room();
        room.Assign("PAD-1", "game", auto: false);
        room.Answer = _ => null;

        await room.TurnOn();
        await room.TurnOn(Room.Xbox("PAD-2", slot: 1)); // The assigned one is connected, so this is another controller
        Assert.Equal(["game", "tv"], room.Prompts.Select(p => p.TargetProfile.Id));

        // Two different profiles for the same model: without a known ID there is no way to choose, so ask with the general one
        room = new Room { Answer = _ => null };
        room.Assign("OLD-1", "game");
        room.Assign("OLD-2", "tv");
        await room.TurnOn();
        Assert.False(room.Prompts.Single().AutoConfirmOnTimeout);
    }

    [Fact]
    public async Task DisplayStillOffWhenTheControllerTurnsOn_SwitchesWhenTheDisplayAppears()
    {
        var room = new Room();
        room.Assign("PAD-1", "tv");
        room.Displays["TV"].IsAvailable = false;
        await room.TurnOn();
        await room.Seconds(20);
        Assert.Empty(room.Prompts);
        Assert.Equal("desk", room.Active);

        room.Displays["TV"].IsAvailable = true;
        await room.Seconds(2);
        Assert.Single(room.Prompts);
        Assert.Equal("tv", room.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WaitingForADisplay_IsForgottenIfItTakesTooLongOrThePlayerPicksAnotherProfile(bool picksAnother)
    {
        var room = new Room();
        room.Assign("PAD-1", "tv");
        room.Displays["TV"].IsAvailable = false;
        await room.TurnOn();
        if (picksAnother) await room.Applier.ApplyProfileAsync(room.ProfileById("game"));
        else await room.Seconds(180);

        room.Displays["TV"].IsAvailable = true;
        await room.Seconds(5);

        Assert.Empty(room.Prompts);
    }

    [Fact]
    public async Task ControllerTurnedOnDuringAGame_DoesNotInterrupt()
    {
        var room = new Room();
        room.Assign("PAD-1", "tv");
        room.Game.InGame = true;

        await room.TurnOn();

        Assert.Empty(room.Prompts);
        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task ControllerReconnectedInBigPicture_DoesNotLeaveTheTv()
    {
        var room = new Room();
        room.Assign("PAD-1", "game");
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(5);
        Assert.Equal("tv", room.Active);

        await room.TurnOn();

        Assert.Empty(room.Prompts);
        Assert.Equal("tv", room.Active);
    }

    [Fact]
    public async Task ControllerTurnedOnWhileBigPictureCloses_StillGoesBackToTheDesk()
    {
        var room = new Room();
        room.Assign("PAD-1", "game");
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(5);
        room.Console.View = ActiveConsoleView.None;
        await room.TurnOn();
        await room.Seconds(10);
        Assert.Equal("game", room.Active);

        await room.TurnOff(30);
        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task ProfileChangedDuringTheCountdown_IsNotOverridden()
    {
        // The TV rule moves to "tv" while the controller's countdown to "game" is running.
        var room = new Room();
        room.Assign("PAD-1", "game");
        room.Answer = request =>
        {
            room.Applier.ApplyProfileAsync(room.ProfileById("tv")).GetAwaiter().GetResult();
            return request.TargetProfile;
        };

        await room.TurnOn();

        Assert.Equal("tv", room.Active);
    }

    [Fact]
    public async Task DeviceWhoseButtonsCannotBeRead_GetsAPromptForKeyboardAndMouse()
    {
        var room = new Room();
        room.Pads.ButtonsReadable = false; // Racing wheels, flight sticks and similar
        await room.TurnOn(new("WHEEL", "Racing wheel", 0x046D, 0xC24F, 0, ControllerGlyphStyle.Xbox, true));
        await room.Seconds(5);

        Assert.False(room.Prompts.Single().AllowGamepadConfirm);
    }

    // --- Console mode ---

    [Fact]
    public async Task LaunchingAGameFromTheXboxApp_KeepsTheTvUntilTheGameEnds()
    {
        var room = new Room();
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Console.View = ActiveConsoleView.XboxGameMode;
        await room.Seconds(5);
        Assert.Equal("tv", room.Active);

        room.Console.View = ActiveConsoleView.None; // The game covers the Xbox app
        room.Game.InGame = true;
        await room.Seconds(60);
        Assert.Equal("tv", room.Active);

        room.Game.InGame = false;
        await room.Seconds(15);
        Assert.Equal("desk", room.Active);
    }

    [Fact]
    public async Task ConsoleViewGoneForAMoment_DoesNotMoveTheDisplays()
    {
        var room = new Room();
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(5);
        int applied = room.Displays.ApplyCalls;

        room.Console.View = ActiveConsoleView.None;
        await room.Seconds(2);
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(10);

        Assert.Equal(applied, room.Displays.ApplyCalls);
    }

    [Fact]
    public async Task DeskMonitorAsleepWhenBigPictureCloses_GoesBackWhenItWakesUp()
    {
        var room = new Room();
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(5);
        room.Displays["DESK"].IsAvailable = false;
        room.Console.View = ActiveConsoleView.None;
        await room.Seconds(20);
        Assert.Equal("tv", room.Active);

        room.Displays["DESK"].IsAvailable = true;
        await room.Seconds(10);
        Assert.Equal("desk", room.Active);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TvTurnedOnAfterBigPicture_GetsThePictureUnlessAGameIsAlreadyRunning(bool gameRunning)
    {
        var room = new Room();
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Displays["TV"].IsAvailable = false;
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(20);
        Assert.Equal("desk", room.Active);

        room.Game.InGame = gameRunning;
        room.Displays["TV"].IsAvailable = true;
        await room.Seconds(5);
        Assert.Equal(gameRunning ? "desk" : "tv", room.Active);
    }

    [Fact]
    public async Task LeavingBigPictureWithoutAPreviousProfile_LeavesNoProfileActive()
    {
        var room = new Room();
        room.Applier.SetActiveProfileId(null);
        room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
        room.Console.View = ActiveConsoleView.SteamBigPicture;
        await room.Seconds(5);
        room.Console.View = ActiveConsoleView.None;
        await room.Seconds(10);
        Assert.Null(room.Active);
        Assert.True(room.Displays["DESK"].IsActive);
    }

    // --- Everything mixed ---

    /// <summary>
    /// An evening at random: dropouts, a second controller, games, Big Picture, the TV switched off, Windows rejecting
    /// changes. When everything is off again the desk must be back, and nothing may have interrupted a game.
    /// </summary>
    [Fact]
    public async Task AnyMixOfEvents_EndsBackAtTheDesk_WithoutInterruptingGames()
    {
        for (int seed = 0; seed < 3000; seed++)
        {
            var random = new Random(seed);
            var room = new Room();
            var story = new List<string>();
            if (random.Next(2) == 0) room.Assign("PAD-1", "game", auto: random.Next(2) == 0);
            if (random.Next(2) == 0) room.Config.GamingMode = new GamingModeSettings { AutoSwitchProfile = true, TargetProfileId = "tv", RevertOnExit = true };
            room.Answer = request =>
            {
                Assert.False(room.Game.InGame, $"Seed {seed}: prompt during a game. {string.Join(" > ", story)}");
                return random.Next(4) == 0 ? null : request.TargetProfile;
            };
            var second = Room.Xbox("PAD-2", product: 0x0B13, slot: 1);

            for (int step = 0; step < 14; step++)
            {
                int action = random.Next(9);
                story.Add($"{action} ({room.Active})");
                switch (action)
                {
                    case 0: if (!room.Pads.Controllers.Contains(Room.Pad)) room.Pads.Controllers.Add(Room.Pad); break;
                    case 1: room.Pads.Controllers.RemoveAll(c => c.Slot == 0); break;
                    case 2: if (!room.Pads.Controllers.Remove(second)) room.Pads.Controllers.Add(second); break;
                    case 3: if (room.Pads.Controllers.Count == 0) room.Pads.Controllers.Add(Room.PortOnly); break;
                    case 4: room.Game.InGame = !room.Game.InGame; break;
                    case 5: room.Console.View = room.Console.View == ActiveConsoleView.None ? ActiveConsoleView.SteamBigPicture : ActiveConsoleView.None; break;
                    case 6: room.Displays["TV"].IsAvailable = !room.Displays["TV"].IsAvailable; break;
                    case 7: room.Displays.RejectNext = random.Next(1, 3); break;
                    case 8: if (room.Pads.Controllers.Count > 0) await room.Shortcut(); break;
                }
                await room.Seconds(random.Next(1, 25));
            }

            room.Game.InGame = false;
            room.Console.View = ActiveConsoleView.None;
            room.Displays.RejectNext = 0;
            room.Pads.Controllers.Clear();
            await room.Seconds(60);

            Assert.True(room.Active == "desk", $"Seed {seed}: ended at {room.Active}. {string.Join(" > ", story)}");
            Assert.False(room.Coordinator.IsSwitchedByXInput);
        }
    }

    // --- Applying a profile ---

    [Fact]
    public async Task DisplayChangeRejectedForAMoment_IsRetried()
    {
        var room = new Room();
        room.Displays.RejectNext = 1;

        var result = await room.Applier.ApplyProfileAsync(room.ProfileById("tv"));

        Assert.True(result.Success);
        Assert.Equal("tv", room.Active);
    }

    [Fact]
    public async Task TvAudioThatWakesUpLate_IsSelectedByItself()
    {
        var room = new Room();
        room.ProfileById("tv").DefaultAudioDeviceId = "tv-audio";
        await room.Applier.ApplyProfileAsync(room.ProfileById("tv"));
        Assert.True(room.Applier.HasPendingAudio);
        Assert.False(room.Applier.IsPendingAudioReady());

        room.Audio.Devices.Add(new AudioDeviceInfo { Id = "tv-audio", Name = "TV" });
        Assert.True(room.Applier.IsPendingAudioReady());
        await room.Applier.RetryPendingAudioAsync();

        Assert.Equal("tv-audio", room.Audio.Default);
        Assert.False(room.Applier.IsPendingAudioReady());
    }
}
