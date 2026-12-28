using System.Reflection;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

public sealed class AuditRegressionTests
{
    private sealed class StubDisplayService : IDisplayService
    {
        public List<MonitorInfo> Monitors { get; set; } = [];
        public bool ShouldFailApply { get; set; }
        public bool? LastCaptureIncludeOverrides { get; private set; }
        public IReadOnlyList<MonitorProfileEntry>? LastAppliedEntries { get; private set; }
        public int? LastAppliedDpiScale { get; private set; }

        public IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true) => Monitors;

        public OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries)
        {
            LastAppliedEntries = entries.ToList();
            if (ShouldFailApply)
            {
                return new OperationResult(false, "Simulated display failure");
            }

            var available = Monitors.Where(m => m.IsAvailable).ToList();
            foreach (var m in available)
            {
                var match = MonitorMatchResolver.FindEntryForMonitor(m, entries, available);
                if (match is null || match.Action == MonitorAction.Ignore) continue;
                m.IsActive = match.Action == MonitorAction.Enable;
                m.IsPrimary = m.IsActive && match.IsPrimary;
                if (m.IsActive && match.OverrideDisplaySettings)
                {
                    if (match.Width is > 0) m.Width = match.Width.Value;
                    if (match.Height is > 0) m.Height = match.Height.Value;
                    if (match.RefreshRateHz is > 0) m.RefreshRateHz = match.RefreshRateHz.Value;
                }
            }
            return new OperationResult(true, "OK");
        }

        public OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent)
        {
            LastAppliedDpiScale = scalePercent;
            monitor.DpiScalePercent = scalePercent;
            return new OperationResult(true, "OK");
        }

        public DisplayProfile CaptureCurrentProfile(string name, string? audioId = null, string? audioName = null, bool includeOverrides = false)
        {
            LastCaptureIncludeOverrides = includeOverrides;
            return new DisplayProfile
            {
                Name = name,
                DefaultAudioDeviceId = audioId,
                DefaultAudioDeviceName = audioName,
                Monitors = Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    MonitorFriendlyName = m.FriendlyName,
                    EdidManufactureId = m.EdidManufactureId,
                    EdidProductCodeId = m.EdidProductCodeId,
                    Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                    IsPrimary = m.IsPrimary,
                    OverrideDisplaySettings = includeOverrides && m.IsActive,
                    Width = includeOverrides && m.Width > 0 ? m.Width : null,
                    Height = includeOverrides && m.Height > 0 ? m.Height : null,
                    RefreshRateHz = includeOverrides && m.RefreshRateHz > 0 ? m.RefreshRateHz : null,
                    DpiScalePercent = includeOverrides && m.IsActive ? m.DpiScalePercent : null,
                    HdrState = includeOverrides && m.HdrSupported
                        ? (m.HdrEnabled ? HdrAction.Enable : HdrAction.Disable)
                        : HdrAction.Ignore
                }).ToList()
            };
        }
    }

    private sealed class StubHdr : IHdrService
    {
        public bool? LastSetHdrEnable { get; private set; }
        public (bool Supported, bool Enabled) GetHdrStatus(uint low, int high, uint targetId) => (true, false);
        public OperationResult SetHdrState(MonitorInfo monitor, bool enable)
        {
            LastSetHdrEnable = enable;
            monitor.HdrEnabled = enable;
            return new OperationResult(true, "OK");
        }
    }

    private sealed class FailingAudio : IAudioService
    {
        public bool ShouldFail { get; set; }
        public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices() => [];
        public AudioDeviceInfo? GetDefaultPlaybackDevice() => null;
        public Task<OperationResult> SetDefaultPlaybackDeviceAsync(string id, int timeout, CancellationToken ct) =>
            Task.FromResult(ShouldFail
                ? new OperationResult(false, $"No se encontró '{id}'.")
                : new OperationResult(true, "OK"));
    }

    private sealed class StubApps : IAppActionService
    {
        public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct) =>
            Task.FromResult(new OperationResult(true, "OK"));
        public Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct) =>
            Task.FromResult(new OperationResult(true, "OK"));
    }

    private sealed class StubGamingMode : IGamingModeService
    {
        public ActiveConsoleView View { get; set; } = ActiveConsoleView.None;
        public ActiveConsoleView DetectActiveConsoleView(bool s, bool x) => View;
    }

    private sealed class StubProcessService : IProcessService
    {
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlySet<string> GetRunningProcessNames() => Running;
        public IReadOnlyList<string> GetRunningUserAppNames() => Running.ToList();
    }

    private sealed class StubXInput : IXInputService
    {
        public List<int> Slots { get; } = [];
        public List<ControllerDeviceInfo> Controllers { get; } = [];
        public IReadOnlyList<int> GetConnectedSlots() => Slots.ToList();
        public IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers() => Controllers.ToList();
        public XInputButtons GetPressedButtons(int slot) => XInputButtons.None;
        public XInputButtons GetAnyPressedButtons() => XInputButtons.None;
        public ControllerGlyphStyle GetControllerStyle(int slot) => ControllerGlyphStyle.Xbox;
    }

    // Finding #1: Win32 SetDisplayConfig constant contract test
    [Fact]
    public void DisplayConfigNative_SdcFlags_MatchWindowsSdkWingdiHeader()
    {
        var type = typeof(DisplayService).Assembly.GetType("MonitorFlow.Core.Interop.DisplayConfigNative");
        Assert.NotNull(type);

        uint allowOrder = (uint)type!.GetField("SDC_ALLOW_PATH_ORDER_CHANGES", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
        uint forceEnum = (uint)type.GetField("SDC_FORCE_MODE_ENUMERATION", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
        uint topologySupplied = (uint)type.GetField("SDC_TOPOLOGY_SUPPLIED", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
        uint apply = (uint)type.GetField("SDC_APPLY", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;

        Assert.Equal(0x00002000u, allowOrder);
        Assert.Equal(0x00001000u, forceEnum);
        Assert.Equal(0x00000010u, topologySupplied);
        Assert.Equal(0x00000080u, apply);
    }

    // Finding #2: Dual identical monitors (same EDID manufacturer + product) must NEVER cross-match
    [Fact]
    public void MonitorMatchResolver_TwoIdenticalModelMonitors_NeverSwapsActions()
    {
        var monA = new MonitorInfo { MonitorId = "DISPLAY-A", FriendlyName = "Dell U2723QE #1", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA123, IsAvailable = true, IsActive = true };
        var monB = new MonitorInfo { MonitorId = "DISPLAY-B", FriendlyName = "Dell U2723QE #2", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA123, IsAvailable = true, IsActive = true };
        var live = new List<MonitorInfo> { monA, monB };

        var entryA = new MonitorProfileEntry { MonitorId = "DISPLAY-A", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA123, Action = MonitorAction.Enable, IsPrimary = true };
        var entryB = new MonitorProfileEntry { MonitorId = "DISPLAY-B", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA123, Action = MonitorAction.Disconnect };
        var entries = new List<MonitorProfileEntry> { entryA, entryB };

        var resolvedForA = MonitorMatchResolver.FindEntryForMonitor(monA, entries, live);
        var resolvedForB = MonitorMatchResolver.FindEntryForMonitor(monB, entries, live);

        Assert.Same(entryA, resolvedForA);
        Assert.Same(entryB, resolvedForB);

        // If BOTH monitors changed ports simultaneously (ambiguous), EDID fallback must refuse to guess
        var movedA = new MonitorInfo { MonitorId = "DISPLAY-A-NEW", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA123, IsAvailable = true };
        var movedB = new MonitorInfo { MonitorId = "DISPLAY-B-NEW", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA123, IsAvailable = true };
        Assert.Null(MonitorMatchResolver.FindEntryForMonitor(movedA, entries, [movedA, movedB]));
        Assert.Null(MonitorMatchResolver.FindEntryForMonitor(movedB, entries, [movedA, movedB]));
    }

    // Finding #3: Importing invalid JSON structure must fail without overwriting valid config
    [Fact]
    public void ConfigStore_ImportFrom_RejectsMalformedOrNullSections_AndPreservesExistingConfig()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fs-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string cfgPath = Path.Combine(dir, "config.json");
            string badPath = Path.Combine(dir, "bad.json");
            string danglingPath = Path.Combine(dir, "dangling.json");

            var store = new ConfigStore(cfgPath);
            var valid = new AppConfig
            {
                Profiles = [new DisplayProfile { Id = "p-work", Name = "Modo Trabajo" }]
            };
            store.Save(valid);

            File.WriteAllText(badPath, """{"settings":null,"profiles":[null]}""");
            Assert.Throws<InvalidDataException>(() => store.ImportFrom(badPath));

            // Dangling rule reference must also be rejected
            File.WriteAllText(danglingPath, """
                {
                  "schemaVersion": 1,
                  "settings": {},
                  "xInputTrigger": { "controllerAssignments": [] },
                  "gamingMode": {},
                  "profiles": [{ "id": "p1", "name": "Work", "monitors": [], "appsToLaunch": [], "appsToClose": [] }],
                  "rules": [{ "id": "r1", "name": "BadRule", "targetProfileId": "missing-id" }],
                  "processRules": [],
                  "knownMonitors": []
                }
                """);
            Assert.Throws<InvalidDataException>(() => store.ImportFrom(danglingPath));

            // Original config must remain completely intact!
            var reloaded = store.Load();
            Assert.False(store.LastLoadFailed);
            Assert.Single(reloaded.Profiles);
            Assert.Equal("Modo Trabajo", reloaded.Profiles[0].Name);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // Finding #4: Corrupt config.json sets LastLoadFailed=true, creates backup, and preserves original file
    [Fact]
    public void ConfigStore_Load_FlagsFailureAndPreservesCorruptFileWithBackup()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fs-corrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string cfgPath = Path.Combine(dir, "config.json");
            string corruptContent = "{ broken json :::";
            File.WriteAllText(cfgPath, corruptContent);

            var store = new ConfigStore(cfgPath);
            var loaded = store.Load();

            Assert.True(store.LastLoadFailed);
            Assert.NotNull(store.LastLoadError);
            Assert.NotNull(loaded.Settings);
            Assert.Equal(corruptContent, File.ReadAllText(cfgPath));
            Assert.NotEmpty(Directory.GetFiles(dir, "config.json.corrupt-*.bak"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // Finding #6: GamingModeCoordinator must retry deferred transition after cooldown expires
    [Fact]
    public async Task GamingModeCoordinator_RetriesPendingTransition_AfterCooldownExpires()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "M1", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var gmSvc = new StubGamingMode();
        var coord = new GamingModeCoordinator(gmSvc, display, new FailingAudio(), applier, new ActivityLogger());

        var work = new DisplayProfile { Id = "work", Name = "Trabajo", Monitors = [new() { MonitorId = "M1", Action = MonitorAction.Enable, IsPrimary = true }] };
        var game = new DisplayProfile { Id = "game", Name = "Juego", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true, CooldownMs = 3000 },
            Profiles = [work, game],
            GamingMode = new GamingModeSettings { DetectSteamBigPicture = true, AutoSwitchProfile = true, TargetProfileId = "game", RevertOnExit = true }
        };

        await applier.ApplyProfileAsync(work, wasAutomatic: false);
        Assert.Equal("work", applier.ActiveProfileId);

        // Steam Big Picture detected 10ms after applying work (inside 3s cooldown!)
        var now = applier.LastAppliedUtc.AddMilliseconds(10);
        coord.UtcNowProvider = () => now;
        gmSvc.View = ActiveConsoleView.SteamBigPicture;

        Assert.False(await coord.PollAsync(config));
        Assert.Equal(ActiveConsoleView.SteamBigPicture, coord.CurrentView);
        Assert.Equal("work", applier.ActiveProfileId);

        // 10 seconds later: cooldown expired -> pending transition MUST now execute!
        now = now.AddSeconds(10);
        Assert.True(await coord.PollAsync(config));
        Assert.Equal("game", applier.ActiveProfileId);

        // Exit Steam Big Picture inside cooldown -> deferred -> executes after cooldown!
        now = applier.LastAppliedUtc.AddMilliseconds(10);
        gmSvc.View = ActiveConsoleView.None;
        Assert.False(await coord.PollAsync(config));
        Assert.Equal("game", applier.ActiveProfileId);

        now = now.AddSeconds(15);
        Assert.True(await coord.PollAsync(config));
        Assert.Equal("work", applier.ActiveProfileId);
    }

    // Finding #7: Disconnecting trigger monitor or last controller must NOT override a manual profile switch
    [Fact]
    public async Task RuleEngineAndXInput_DoNotRevert_AfterUserManuallySwitchesProfile()
    {
        var display = new StubDisplayService
        {
            Monitors = [new MonitorInfo { MonitorId = "M1", IsAvailable = true, IsActive = true, IsPrimary = true }]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var work = new DisplayProfile { Id = "work", Name = "Trabajo", Monitors = [new() { MonitorId = "M1", Action = MonitorAction.Enable, IsPrimary = true }] };
        var game = new DisplayProfile { Id = "game", Name = "Juego", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var manual = new DisplayProfile { Id = "manual", Name = "Manual", Monitors = [new() { MonitorId = "M1", Action = MonitorAction.Enable, IsPrimary = true }] };

        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true, CooldownMs = 0 },
            Profiles = [work, game, manual],
            Rules = [new AutomationRule { Id = "r1", Name = "TV", TriggerMonitorId = "TV", TriggerEvent = RuleTriggerEvent.MonitorConnected, TargetProfileId = "game", RevertMode = RuleRevertMode.ApplySpecificProfile, RevertProfileId = "work" }],
            XInputTrigger = new XInputTriggerSettings { IsEnabled = true, TargetProfileId = "game", AskConfirmation = false, RevertOnAllDisconnected = true, RevertProfileId = "work" }
        };

        // Part A: RuleEngine
        var ruleEngine = new RuleEngine(display, new FailingAudio(), applier, new ActivityLogger());
        ruleEngine.Initialize(config);
        await applier.ApplyProfileAsync(work, wasAutomatic: false);

        var tv = new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false };
        display.Monitors.Add(tv);
        Assert.True(await ruleEngine.EvaluateHardwareChangeAsync(config));
        Assert.Equal("game", applier.ActiveProfileId);

        // User manually selects "manual"
        await applier.ApplyProfileAsync(manual, wasAutomatic: false);
        Assert.Equal("manual", applier.ActiveProfileId);

        // TV disconnects -> MUST keep "manual"!
        tv.IsAvailable = false;
        Assert.False(await ruleEngine.EvaluateHardwareChangeAsync(config));
        Assert.Equal("manual", applier.ActiveProfileId);

        // Part B: XInputCoordinator
        tv.IsAvailable = true;
        var xinput = new StubXInput();
        var xcoord = new XInputCoordinator(xinput, display, new FailingAudio(), applier, new ActivityLogger());
        xcoord.Initialize();

        xinput.Slots.Add(0);
        Assert.True(await xcoord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(req.TargetProfile)));
        Assert.Equal("game", applier.ActiveProfileId);

        // User manually selects "manual"
        await applier.ApplyProfileAsync(manual, wasAutomatic: false);

        // Controller disconnects -> MUST keep "manual"!
        xinput.Slots.Clear();
        Assert.False(await xcoord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null)));
        xcoord.UtcNowProvider = () => DateTimeOffset.UtcNow.AddSeconds(11); // Long enough not to be a dropout
        Assert.False(await xcoord.PollAsync(config, (_, _) => Task.FromResult<DisplayProfile?>(null)));
        Assert.Equal("manual", applier.ActiveProfileId);
    }

    // Finding #8: ProcessRuleEngine must NOT mark rule active if ApplyProfileAsync fails
    [Fact]
    public async Task ProcessRuleEngine_DoesNotMarkRuleActive_WhenTargetProfileFails()
    {
        var display = new StubDisplayService
        {
            Monitors = [new MonitorInfo { MonitorId = "M1", IsAvailable = true, IsActive = true, IsPrimary = true }]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var procSvc = new StubProcessService();
        var procEngine = new ProcessRuleEngine(procSvc, display, new FailingAudio(), applier, new ActivityLogger());

        var invalidProfile = new DisplayProfile
        {
            Id = "bad",
            Name = "Sin pantallas",
            Monitors = [new() { MonitorId = "M1", Action = MonitorAction.Disconnect }]
        };
        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true, CooldownMs = 0 },
            Profiles = [invalidProfile],
            ProcessRules = [new ProcessTriggerRule { Id = "pr1", Name = "Game", ProcessName = "game", TargetProfileId = "bad" }]
        };

        procEngine.Initialize();
        procSvc.Running.Add("game");

        bool applied = await procEngine.PollAsync(config);
        Assert.False(applied);
        Assert.False(procEngine.IsRuleCurrentlyActive("pr1"));
    }

    // Finding #10: Partial failures (e.g. Audio failure) must set HasWarning=true and report in summary
    [Fact]
    public async Task ProfileApplier_ReportsPartialWarning_WhenAudioSwitchFails()
    {
        var display = new StubDisplayService
        {
            Monitors = [new MonitorInfo { MonitorId = "M1", IsAvailable = true, IsActive = true, IsPrimary = true }]
        };
        var audio = new FailingAudio { ShouldFail = true };
        var applier = new ProfileApplier(display, new StubHdr(), audio, new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };

        ProfileAppliedEventArgs? lastArgs = null;
        applier.ProfileApplied += (_, e) => lastArgs = e;

        var profile = new DisplayProfile
        {
            Id = "p1",
            Name = "Modo Sala",
            DefaultAudioDeviceName = "TV HDMI",
            Monitors = [new() { MonitorId = "M1", Action = MonitorAction.Enable, IsPrimary = true }]
        };

        var res = await applier.ApplyProfileAsync(profile);
        Assert.True(res.Success);
        Assert.NotNull(lastArgs);
        Assert.True(lastArgs!.HasWarning);
        Assert.True(lastArgs.DisplaySucceeded);
        Assert.True(lastArgs.AudioRequested);
        Assert.False(lastArgs.AudioSucceeded);
        Assert.Equal("TV HDMI", lastArgs.PendingAudioTargetName);
        Assert.Contains("Audio", lastArgs.Summary);
        Assert.True(applier.HasPendingAudio);

        // Retry audio once HDMI/Denon wakes up -> succeeds WITHOUT touching displays and clears pending state!
        audio.ShouldFail = false;
        var retryRes = await applier.RetryPendingAudioAsync();
        Assert.True(retryRes.Success);
        Assert.False(applier.HasPendingAudio);
    }

    [Fact]
    public async Task ProfileApplier_RevertToPreviousProfile_RestoresPriorProfileInOneClick()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "WORK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var work = new DisplayProfile { Id = "work", Name = "Modo Trabajo", Monitors = [new() { MonitorId = "WORK", Action = MonitorAction.Enable, IsPrimary = true }, new() { MonitorId = "TV", Action = MonitorAction.Disconnect }] };
        var tv = new DisplayProfile { Id = "tv", Name = "Modo Sala", Monitors = [new() { MonitorId = "WORK", Action = MonitorAction.Disconnect }, new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var saved = new List<DisplayProfile> { work, tv };

        await applier.ApplyProfileAsync(work);
        await applier.ApplyProfileAsync(tv);

        Assert.Equal("tv", applier.ActiveProfileId);
        Assert.True(applier.CanRevertToPrevious);
        Assert.Equal("Modo Trabajo", applier.PreviousProfileName);

        var rev = await applier.RevertToPreviousProfileAsync(saved);
        Assert.True(rev.Success);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.Equal("Modo Sala", applier.PreviousProfileName);
    }

    private sealed class TrackingApps : IAppActionService
    {
        public int LaunchCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct)
        {
            LaunchCalls++;
            return Task.FromResult(new OperationResult(true, "OK"));
        }
        public Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct)
        {
            CloseCalls++;
            return Task.FromResult(new OperationResult(true, "OK"));
        }
    }

    [Fact]
    public async Task ProfilePreview_DefersAppsUntilCommit_AndRevertsCleanlyWhenCancelled()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "WORK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var apps = new TrackingApps();
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), apps, new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var work = new DisplayProfile { Id = "work", Name = "Modo Trabajo", Monitors = [new() { MonitorId = "WORK", Action = MonitorAction.Enable, IsPrimary = true }, new() { MonitorId = "TV", Action = MonitorAction.Disconnect }] };
        var tv = new DisplayProfile
        {
            Id = "tv",
            Name = "Modo Sala",
            Monitors = [new() { MonitorId = "WORK", Action = MonitorAction.Disconnect }, new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }],
            AppsToLaunch = [new AppLaunchAction { ExecutablePath = "steam://open/bigpicture" }],
            AppsToClose = [new AppCloseAction { ProcessName = "ms-teams" }]
        };
        var saved = new List<DisplayProfile> { work, tv };

        await applier.ApplyProfileAsync(work);

        // 1. Preview applies display, but MUST NOT launch/close apps yet!
        var session = await applier.ApplyProfilePreviewAsync(tv);
        Assert.True(session.ApplyResult.Success);
        Assert.True(session.HasDeferredAppActions);
        Assert.Equal(0, apps.LaunchCalls);
        Assert.Equal(0, apps.CloseCalls);
        Assert.True(display.Monitors.First(m => m.MonitorId == "TV").IsActive);

        // 2. Cancel / timeout -> reverts back to Modo Trabajo with ZERO apps launched/closed!
        var revertRes = await applier.RevertProfilePreviewAsync(session, saved);
        Assert.True(revertRes.Success);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK").IsActive);
        Assert.Equal(0, apps.LaunchCalls);
        Assert.Equal(0, apps.CloseCalls);

        // 3. Preview again and CONFIRM -> NOW apps launch & close!
        var session2 = await applier.ApplyProfilePreviewAsync(tv);
        Assert.Equal(0, apps.LaunchCalls);
        var commitRes = await applier.CommitProfilePreviewAsync(session2);
        Assert.True(commitRes.Success);
        Assert.Equal(1, apps.LaunchCalls);
        Assert.Equal(1, apps.CloseCalls);
    }

    [Fact]
    public void ConfigStore_ImportFrom_DisablesAllImportedAppActions_UntilReviewed()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"fs-import-apps-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new ConfigStore(Path.Combine(tempDir, "config.json"));
            string exportPath = Path.Combine(tempDir, "shared-profile.json");
            var shared = new AppConfig
            {
                Profiles =
                [
                    new DisplayProfile
                    {
                        Id = "p1",
                        Name = "Shared Living Room",
                        Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }],
                        AppsToLaunch = [new() { ExecutablePath = "powershell.exe", Arguments = "-Command calc", Enabled = true }],
                        AppsToClose = [new() { ProcessName = "explorer", ForceKill = true, Enabled = true }]
                    }
                ]
            };
            store.ExportTo(shared, exportPath);

            var imported = store.ImportFrom(exportPath);
            Assert.Equal(2, store.LastImportedDisabledAppActionCount);
            Assert.Single(imported.Profiles[0].AppsToLaunch);
            Assert.Single(imported.Profiles[0].AppsToClose);
            Assert.False(imported.Profiles[0].AppsToLaunch[0].Enabled);
            Assert.False(imported.Profiles[0].AppsToClose[0].Enabled);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AppActionService_SkipsDisabledLaunchAndCloseActions()
    {
        var svc = new AppActionService();
        var launchRes = await svc.ExecuteLaunchActionsAsync(
        [
            new AppLaunchAction { ExecutablePath = "nonexistent-binary-that-must-not-run.exe", Enabled = false }
        ]);
        var closeRes = await svc.ExecuteCloseActionsAsync(
        [
            new AppCloseAction { ProcessName = "explorer", ForceKill = true, Enabled = false }
        ]);

        Assert.True(launchRes.Success);
        Assert.True(closeRes.Success);
    }

    [Fact]
    public async Task ProfilePreview_CapturesAndRestoresModeScaleAndHdr_AndPropagatesRevertFailure()
    {
        var monitor = new MonitorInfo
        {
            MonitorId = "WORK",
            FriendlyName = "Desk Monitor",
            IsAvailable = true,
            IsActive = true,
            IsPrimary = true,
            Width = 2560,
            Height = 1440,
            RefreshRateHz = 240,
            DpiScalePercent = 100,
            HdrSupported = true,
            HdrEnabled = false
        };
        var display = new StubDisplayService { Monitors = [monitor] };
        var hdr = new StubHdr();
        var applier = new ProfileApplier(display, hdr, new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };

        // Saved active profile has OverrideDisplaySettings=false and HdrState=Ignore (typical default)
        var work = new DisplayProfile
        {
            Id = "work",
            Name = "Desk Mode",
            Monitors = [new() { MonitorId = "WORK", Action = MonitorAction.Enable, IsPrimary = true }]
        };
        var hdrTest = new DisplayProfile
        {
            Id = "hdr-test",
            Name = "HDR 4K Test",
            Monitors =
            [
                new()
                {
                    MonitorId = "WORK",
                    Action = MonitorAction.Enable,
                    IsPrimary = true,
                    OverrideDisplaySettings = true,
                    Width = 3840,
                    Height = 2160,
                    RefreshRateHz = 120,
                    DpiScalePercent = 150,
                    HdrState = HdrAction.Enable
                }
            ]
        };

        await applier.ApplyProfileAsync(work);

        // Preview overrides resolution, DPI, and HDR
        var session = await applier.ApplyProfilePreviewAsync(hdrTest);
        Assert.True(session.ApplyResult.Success);
        Assert.True(display.LastCaptureIncludeOverrides);
        Assert.Equal(3840, monitor.Width);
        Assert.Equal(150, monitor.DpiScalePercent);
        Assert.True(monitor.HdrEnabled);

        // Cancel preview -> MUST restore 2560x1440, 100% DPI, and HDR=false (not ignore them!)
        var revertRes = await applier.RevertProfilePreviewAsync(session, [work, hdrTest]);
        Assert.True(revertRes.Success);
        Assert.Equal(2560, monitor.Width);
        Assert.Equal(1440, monitor.Height);
        Assert.Equal(100, monitor.DpiScalePercent);
        Assert.False(monitor.HdrEnabled);
        Assert.Equal("work", applier.ActiveProfileId);

        // If display revert fails, RevertProfilePreviewAsync MUST return Success=false
        display.ShouldFailApply = true;
        var failedRevert = await applier.RevertProfilePreviewAsync(session, [work, hdrTest]);
        Assert.False(failedRevert.Success);
    }

    [Fact]
    public void GameDetectionService_RejectsQunsBusy_AndRequiresNonSystemForegroundProcess()
    {
        // QUNS_BUSY (2) is reported by Windows during logon/lock screen/desktop transitions and MUST NOT count as a game
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(2, "Cyberpunk2077"));
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(2, "Idle"));
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(2, null));

        // QUNS_RUNNING_D3D_FULL_SCREEN (3) must still reject empty/system/browser foreground processes
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(3, null));
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(3, "LockApp"));
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(3, "explorer"));
        Assert.False(GameDetectionService.IsExclusiveFullscreenNotificationState(3, "chrome"));

        // Real exclusive D3D fullscreen game passes
        Assert.True(GameDetectionService.IsExclusiveFullscreenNotificationState(3, "Cyberpunk2077"));
    }

    [Fact]
    public async Task GamingModeCoordinator_Initialize_SuppressesSpuriousSwitchOnStartup()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "WORK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var gmSvc = new StubGamingMode { View = ActiveConsoleView.XboxGameMode };
        var coord = new GamingModeCoordinator(gmSvc, display, new FailingAudio(), applier, new ActivityLogger());

        var config = new AppConfig
        {
            Profiles =
            [
                new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "WORK", Action = MonitorAction.Enable, IsPrimary = true }] },
                new DisplayProfile { Id = "tv", Name = "Living Room", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] }
            ],
            GamingMode = new GamingModeSettings
            {
                DetectXboxGameMode = true,
                AutoSwitchProfile = true,
                TargetProfileId = "tv"
            }
        };

        await applier.ApplyProfileAsync(config.Profiles[0]);
        coord.Initialize(config);

        // First poll after startup with unchanged baseline MUST NOT switch to Living Room
        bool switched = await coord.PollAsync(config);
        Assert.False(switched);
        Assert.Equal("work", applier.ActiveProfileId);
    }

    [Fact]
    public void ActivityLogger_PersistsTimestampedEntries_ToDiskWhenConfigured()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"fs-actlog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string logPath = Path.Combine(tempDir, "activity.log");
            var logger = new ActivityLogger(logPath);
            logger.Log(ActivityLevel.Info, "Modo Consola", "Test entry persisted");

            Assert.True(File.Exists(logPath));
            string content = File.ReadAllText(logPath);
            Assert.Contains("[Info] [Modo Consola] Test entry persisted", content);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ProfileValidator_DisablesAndSkipsUnavailableProfiles_ForwardAndBackward()
    {
        var liveMonitors = new List<MonitorInfo>
        {
            new() { MonitorId = "MAG", FriendlyName = "Desk Monitor", IsAvailable = true, IsActive = true, IsPrimary = true },
            new() { MonitorId = "TV", FriendlyName = "Living Room TV", IsAvailable = true, IsActive = false }
            // "G85SB" is physically disconnected / powered off
        };

        var pWork = new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "MAG", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pGame = new DisplayProfile
        {
            Id = "game",
            Name = "Dual Gaming",
            Monitors =
            [
                new() { MonitorId = "MAG", Action = MonitorAction.Enable, IsPrimary = true },
                new() { MonitorId = "G85SB", Action = MonitorAction.Enable }
            ]
        };
        var pTv = new DisplayProfile { Id = "tv", Name = "Living Room", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var profiles = new List<DisplayProfile> { pWork, pGame, pTv };

        var unavailable = ProfileValidator.GetUnavailableProfileIds(profiles, liveMonitors);
        Assert.Single(unavailable);
        Assert.Contains("game", unavailable);

        // Cycling forward from work (0) MUST skip game (1) and land on tv (2)
        Assert.Equal(2, ProfileValidator.FindNextSelectableProfileIndex(profiles, 0, +1, unavailable));
        // Cycling backward from tv (2) MUST skip game (1) and land on work (0)
        Assert.Equal(0, ProfileValidator.FindNextSelectableProfileIndex(profiles, 2, -1, unavailable));
        // PickNextAvailableProfile from work MUST pick tv (skipping game)
        Assert.Equal("tv", ProfileValidator.PickNextAvailableProfile(profiles, "work", liveMonitors)?.Id);

        // Edge case: when NO monitors are available, returns -1 and null safely
        var allUnavailable = ProfileValidator.GetUnavailableProfileIds(profiles, []);
        Assert.Equal(3, allUnavailable.Count);
        Assert.Equal(-1, ProfileValidator.FindNextSelectableProfileIndex(profiles, 0, +1, allUnavailable));
        Assert.Null(ProfileValidator.PickNextAvailableProfile(profiles, "work", []));
    }

    [Fact]
    public async Task XInputCoordinator_PromptSkipsUnavailableTargetProfile_AndReportsUnavailableIds()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "MAG", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new FailingAudio(), new StubApps(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var xinput = new StubXInput();
        var coord = new XInputCoordinator(xinput, display, new FailingAudio(), applier, new ActivityLogger());

        var pWork = new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "MAG", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pOffline = new DisplayProfile { Id = "offline", Name = "Offline OLED", Monitors = [new() { MonitorId = "OLED_OFF", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pTv = new DisplayProfile { Id = "tv", Name = "Living Room", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };

        var config = new AppConfig
        {
            Profiles = [pWork, pOffline, pTv],
            XInputTrigger = new XInputTriggerSettings
            {
                IsEnabled = true,
                TargetProfileId = "offline",
                AskConfirmation = true
            }
        };

        await applier.ApplyProfileAsync(pWork);
        coord.Initialize();

        xinput.Slots.Add(0);
        xinput.Controllers.Add(new ControllerDeviceInfo("PAD_1", "Xbox Controller", 0x045E, 0x0B00, 0, ControllerGlyphStyle.Xbox, false));

        XInputPromptRequest? captured = null;
        await coord.PollAsync(config, (req, _) =>
        {
            captured = req;
            return Task.FromResult<DisplayProfile?>(null);
        });

        Assert.NotNull(captured);
        Assert.NotNull(captured!.UnavailableProfileIds);
        Assert.Contains("offline", captured.UnavailableProfileIds!);
        Assert.Equal("tv", captured.TargetProfile.Id);
    }

    [Fact]
    public void UpdateCheckService_ParsesVersionsAndValidatesReleaseUrls()
    {
        Assert.Equal("1.0.3", UpdateCheckService.NormalizeVersionString("v1.0.3+abcdef"));
        Assert.Equal("1.0.3", UpdateCheckService.NormalizeVersionString("1.0.3.0"));
        Assert.True(UpdateCheckService.IsNewerVersion("1.0.2", "v1.0.3"));
        Assert.False(UpdateCheckService.IsNewerVersion("1.0.3", "v1.0.3"));
        Assert.False(UpdateCheckService.IsNewerVersion("1.0.4", "v1.0.3"));

        var newer = UpdateCheckService.ParseLatestReleaseJson(
            """{"tag_name":"v1.1.0","html_url":"https://github.com/neckron2105-cyber/FrameShift/releases/tag/v1.1.0"}""",
            "1.0.3");
        Assert.True(newer.Succeeded);
        Assert.True(newer.UpdateAvailable);
        Assert.Equal("1.1.0", newer.LatestVersion);
        Assert.Equal("https://github.com/neckron2105-cyber/FrameShift/releases/tag/v1.1.0", newer.ReleaseUrl);

        // Untrusted external html_url MUST fall back safely to official ReleasesUrl
        var untrusted = UpdateCheckService.ParseLatestReleaseJson(
            """{"tag_name":"v1.0.3","html_url":"https://evil.example.com/fake"}""",
            "1.0.3");
        Assert.True(untrusted.Succeeded);
        Assert.False(untrusted.UpdateAvailable);
        Assert.Equal(UpdateCheckService.ReleasesUrl, untrusted.ReleaseUrl);
    }
}
