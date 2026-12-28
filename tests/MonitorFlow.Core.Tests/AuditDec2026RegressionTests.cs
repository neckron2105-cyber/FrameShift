using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

public sealed class AuditDec2026RegressionTests
{
    private sealed class StubDisplayService : IDisplayService
    {
        public List<MonitorInfo> Monitors { get; set; } = [];
        public bool ShouldFailApply { get; set; }

        public IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true) => Monitors;

        public OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries)
        {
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
            }
            return new OperationResult(true, "OK");
        }

        public OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent) => new(true, "OK");

        public DisplayProfile CaptureCurrentProfile(
            string name,
            string? audioId = null,
            string? audioName = null,
            bool includeOverrides = false) =>
            new()
            {
                Name = name,
                DefaultAudioDeviceId = audioId,
                DefaultAudioDeviceName = audioName,
                Monitors = Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    MonitorFriendlyName = m.FriendlyName,
                    Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                    IsPrimary = m.IsPrimary,
                    OverrideDisplaySettings = includeOverrides && m.IsActive
                }).ToList()
            };
    }

    private sealed class StubHdr : IHdrService
    {
        public (bool Supported, bool Enabled) GetHdrStatus(uint low, int high, uint targetId) => (false, false);
        public OperationResult SetHdrState(MonitorInfo monitor, bool enable) => new(true, "OK");
    }

    private sealed class TrackingAudioService : IAudioService
    {
        public AudioDeviceInfo? CurrentDefault { get; set; }
        public List<string> AppliedTargets { get; } = [];

        public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices() =>
            CurrentDefault is null ? [] : [CurrentDefault];

        public AudioDeviceInfo? GetDefaultPlaybackDevice() => CurrentDefault;

        public Task<OperationResult> SetDefaultPlaybackDeviceAsync(string deviceIdOrName, int retryTimeoutMs = 4500, CancellationToken ct = default)
        {
            AppliedTargets.Add(deviceIdOrName);
            CurrentDefault = new AudioDeviceInfo { Id = deviceIdOrName, Name = deviceIdOrName, IsDefault = true };
            return Task.FromResult(new OperationResult(true, $"Audio switched to {deviceIdOrName}"));
        }
    }

    private sealed class CountingAppService : IAppActionService
    {
        public int LaunchCalls { get; private set; }
        public int CloseCalls { get; private set; }

        public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct = default)
        {
            LaunchCalls++;
            return Task.FromResult(new OperationResult(true, "OK"));
        }

        public Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct = default)
        {
            CloseCalls++;
            return Task.FromResult(new OperationResult(true, "OK"));
        }
    }

    private sealed class StubXInput : IXInputService
    {
        public List<int> Slots { get; } = [];
        public List<ControllerDeviceInfo> Controllers { get; } = [];
        public Dictionary<int, XInputButtons> SlotButtons { get; } = [];
        public XInputButtons AnyButtons { get; set; } = XInputButtons.None;

        public IReadOnlyList<int> GetConnectedSlots() => Slots.ToList();
        public IReadOnlyList<ControllerDeviceInfo> GetConnectedControllers() => Controllers.ToList();
        public XInputButtons GetPressedButtons(int slot) => SlotButtons.TryGetValue(slot, out var b) ? b : AnyButtons;
        public XInputButtons GetAnyPressedButtons() => AnyButtons != XInputButtons.None
            ? AnyButtons
            : SlotButtons.Values.Aggregate(XInputButtons.None, (acc, b) => acc | b);
        public ControllerGlyphStyle GetControllerStyle(int slot) => ControllerGlyphStyle.Xbox;
    }

    private sealed class StubProcessService : IProcessService
    {
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlySet<string> GetRunningProcessNames() => Running;
        public IReadOnlyList<string> GetRunningUserAppNames() => Running.ToList();
    }

    // Finding #1: Empty JSON {} or unrelated JSON must be rejected without touching config.json or .bak
    [Fact]
    public void ConfigStore_ImportFrom_RejectsEmptyObjectAndUnrelatedJson_WithoutTouchingConfigOrBackup()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fs-audit1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string cfgPath = Path.Combine(dir, "config.json");
            string bakPath = cfgPath + ".bak";
            var store = new ConfigStore(cfgPath);

            var initial = new AppConfig
            {
                Profiles = [new DisplayProfile { Id = "work", Name = "Desktop Work" }]
            };
            store.Save(initial);
            // Save once more so .bak also exists with known baseline content
            store.Save(initial);
            string cfgBefore = File.ReadAllText(cfgPath);
            string bakBefore = File.ReadAllText(bakPath);

            string emptyObjPath = Path.Combine(dir, "empty.json");
            File.WriteAllText(emptyObjPath, "{}");
            Assert.Throws<InvalidDataException>(() => store.ImportFrom(emptyObjPath));

            string unrelatedPath = Path.Combine(dir, "unrelated.json");
            File.WriteAllText(unrelatedPath, """{"hello":"world","count":42}""");
            Assert.Throws<InvalidDataException>(() => store.ImportFrom(unrelatedPath));

            // Neither config.json nor config.json.bak may be touched
            Assert.Equal(cfgBefore, File.ReadAllText(cfgPath));
            Assert.Equal(bakBefore, File.ReadAllText(bakPath));

            // Explicitly empty profiles list WITH valid FrameShift structure MUST be allowed
            string emptyProfilesPath = Path.Combine(dir, "valid-empty-profiles.json");
            File.WriteAllText(emptyProfilesPath, """{"schemaVersion":1,"settings":{},"profiles":[]}""");
            var imported = store.ImportFrom(emptyProfilesPath);
            Assert.Empty(imported.Profiles);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Finding #2: Full import flow must preserve previous config A in .bak even after follow-up Save/ReplaceConfig
    [Fact]
    public void ConfigStore_ImportFlow_PreservesPreviousBackupAcrossFollowUpSave()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fs-audit2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string cfgPath = Path.Combine(dir, "config.json");
            string bakPath = cfgPath + ".bak";
            string importBPath = Path.Combine(dir, "import-b.json");
            var store = new ConfigStore(cfgPath);

            var configA = new AppConfig
            {
                Profiles = [new DisplayProfile { Id = "a", Name = "Profile A" }]
            };
            store.Save(configA);

            var configB = new AppConfig
            {
                Profiles = [new DisplayProfile { Id = "b", Name = "Profile B" }]
            };
            store.ExportTo(configB, importBPath);

            // Simulate the 2-step flow: ImportFrom(B) followed by ReplaceConfig -> Save(imported)
            var imported = store.ImportFrom(importBPath);
            imported.KnownMonitors.Add(new KnownMonitorRecord { MonitorId = "MON-1", FriendlyName = "Desk" });
            store.Save(imported);

            // Active config has B (including updated KnownMonitors), while .bak STILL holds A!
            var activeLoaded = store.Load();
            Assert.Single(activeLoaded.Profiles);
            Assert.Equal("Profile B", activeLoaded.Profiles[0].Name);
            Assert.Single(activeLoaded.KnownMonitors);

            var backupStore = new ConfigStore(bakPath);
            var backupLoaded = backupStore.Load();
            Assert.Single(backupLoaded.Profiles);
            Assert.Equal("Profile A", backupLoaded.Profiles[0].Name);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Finding #3: Deleting a profile cleans up display rules, process rules, and revert references so export->import succeeds
    [Fact]
    public void ConfigStore_DeleteProfile_CleansAllRulesAndRoundTripsExportImport()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fs-audit3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var pWork = new DisplayProfile { Id = "work", Name = "Work" };
            var pGame = new DisplayProfile { Id = "game", Name = "Game" };
            var pTv = new DisplayProfile { Id = "tv", Name = "Living Room TV" };

            var config = new AppConfig
            {
                Profiles = [pWork, pGame, pTv],
                Rules =
                [
                    new AutomationRule { Name = "TV Rule", TargetProfileId = "tv", RevertMode = RuleRevertMode.ApplySpecificProfile, RevertProfileId = "work" },
                    new AutomationRule { Name = "Desk Rule", TargetProfileId = "work", RevertMode = RuleRevertMode.ApplySpecificProfile, RevertProfileId = "tv" }
                ],
                ProcessRules =
                [
                    new ProcessTriggerRule { Name = "Steam Rule", ProcessName = "steam", TargetProfileId = "tv", RevertMode = RuleRevertMode.ApplySpecificProfile, RevertProfileId = "work" },
                    new ProcessTriggerRule { Name = "Game Rule", ProcessName = "game", TargetProfileId = "game", RevertMode = RuleRevertMode.ApplySpecificProfile, RevertProfileId = "tv" }
                ],
                XInputTrigger = new XInputTriggerSettings
                {
                    TargetProfileId = "tv",
                    RevertProfileId = "tv",
                    ControllerAssignments =
                    [
                        new ControllerProfileAssignment { ControllerId = "PAD1", ControllerName = "Xbox", TargetProfileId = "tv" },
                        new ControllerProfileAssignment { ControllerId = "PAD2", ControllerName = "DualSense", TargetProfileId = "game", RevertMode = RuleRevertMode.ApplySpecificProfile, RevertProfileId = "tv" }
                    ]
                },
                GamingMode = new GamingModeSettings
                {
                    TargetProfileId = "tv",
                    RevertProfileId = "tv"
                }
            };

            var refs = ConfigStore.FindProfileReferences(config, "tv");
            Assert.True(refs.HasReferences);
            Assert.Single(refs.DisplayRuleTargets);
            Assert.Single(refs.DisplayRuleReverts);
            Assert.Single(refs.ProcessRuleTargets);
            Assert.Single(refs.ProcessRuleReverts);
            Assert.Single(refs.ControllerAssignmentTargets);
            Assert.Single(refs.ControllerAssignmentReverts);

            // Delete "tv" without reassignment -> target rules removed, revert targets cleared to RestorePreviousProfile
            ConfigStore.RemoveProfileAndCleanupReferences(config, "tv");

            Assert.DoesNotContain(config.Profiles, p => p.Id == "tv");
            Assert.Single(config.Rules);
            Assert.Equal("Desk Rule", config.Rules[0].Name);
            Assert.Null(config.Rules[0].RevertProfileId);
            Assert.Equal(RuleRevertMode.RestorePreviousProfile, config.Rules[0].RevertMode);

            Assert.Single(config.ProcessRules);
            Assert.Equal("Game Rule", config.ProcessRules[0].Name);
            Assert.Null(config.ProcessRules[0].RevertProfileId);
            Assert.Equal(RuleRevertMode.RestorePreviousProfile, config.ProcessRules[0].RevertMode);

            Assert.Single(config.XInputTrigger.ControllerAssignments);
            Assert.Null(config.XInputTrigger.RevertProfileId);
            Assert.Null(config.GamingMode.RevertProfileId);

            // Export + Import round-trip MUST succeed with zero validation errors!
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            string exportPath = Path.Combine(dir, "exported.json");
            store.ExportTo(config, exportPath);
            var reimported = store.ImportFrom(exportPath);
            Assert.Equal(2, reimported.Profiles.Count);
            Assert.Single(reimported.Rules);
            Assert.Single(reimported.ProcessRules);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Finding #4: Disconnecting controller from free state must restore captured snapshot, NOT an unrelated list profile
    [Fact]
    public async Task XInputCoordinator_DisconnectFromFreeState_RestoresSnapshotNotUnrelatedProfile()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "DESK", FriendlyName = "Desk", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", FriendlyName = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var audio = new TrackingAudioService { CurrentDefault = new AudioDeviceInfo { Id = "headphones", Name = "Headphones", IsDefault = true } };
        var apps = new CountingAppService();
        var applier = new ProfileApplier(display, new StubHdr(), audio, apps, new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var xinput = new StubXInput();
        var coord = new XInputCoordinator(xinput, display, audio, applier, new ActivityLogger());

        // Alternate unrelated profile at index 0 with enabled app launch action
        var unrelatedProfile = new DisplayProfile
        {
            Id = "unrelated-work",
            Name = "Unrelated Work",
            DefaultAudioDeviceId = "speakers",
            Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }],
            AppsToLaunch = [new() { ExecutablePath = "notepad.exe", Enabled = true }]
        };
        var tvProfile = new DisplayProfile
        {
            Id = "tv",
            Name = "Living Room TV",
            DefaultAudioDeviceId = "hdmi-tv",
            Monitors =
            [
                new() { MonitorId = "DESK", Action = MonitorAction.Disconnect },
                new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }
            ]
        };

        var config = new AppConfig
        {
            Profiles = [unrelatedProfile, tvProfile],
            XInputTrigger = new XInputTriggerSettings
            {
                IsEnabled = true,
                TargetProfileId = "tv",
                AskConfirmation = true,
                RevertOnAllDisconnected = true,
                RevertProfileId = null // Explicitly unset!
            }
        };

        // Start in FREE STATE (ActiveProfileId == null)
        Assert.Null(applier.ActiveProfileId);
        coord.Initialize();

        // Connect controller and accept TV
        xinput.Slots.Add(0);
        xinput.Controllers.Add(new ControllerDeviceInfo("XBOX-1", "Xbox", 0x045E, 0x0B00, 0, ControllerGlyphStyle.Xbox, true));
        bool switched = await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(tvProfile));
        Assert.True(switched);
        Assert.Equal("tv", applier.ActiveProfileId);

        // Disconnect controller -> MUST restore pre-switch snapshot (DESK + headphones), NEVER unrelatedProfile!
        xinput.Slots.Clear();
        xinput.Controllers.Clear();
        await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));
        coord.UtcNowProvider = () => DateTimeOffset.UtcNow.AddSeconds(11); // Long enough not to be a dropout
        bool reverted = await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));

        Assert.True(reverted);
        Assert.Null(applier.ActiveProfileId); // Returned cleanly to free state!
        Assert.True(display.Monitors.First(m => m.MonitorId == "DESK").IsActive);
        Assert.False(display.Monitors.First(m => m.MonitorId == "TV").IsActive);
        Assert.Equal("headphones", audio.CurrentDefault?.Id);
        Assert.Equal(0, apps.LaunchCalls); // Unrelated profile's apps were NOT launched!
    }

    // Finding #5: 4.5s Xbox Home power-off grace must NOT block a DIFFERENT controller connecting 2s later
    [Fact]
    public async Task XInputCoordinator_HomePowerOffGrace_DoesNotBlockDifferentControllerConnectingSoonAfter()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "DESK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var audio = new TrackingAudioService();
        var applier = new ProfileApplier(display, new StubHdr(), audio, new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var xinput = new StubXInput();
        var coord = new XInputCoordinator(xinput, display, audio, applier, new ActivityLogger());

        var now = new DateTimeOffset(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);
        coord.UtcNowProvider = () => now;

        var pWork = new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pTv = new DisplayProfile { Id = "tv", Name = "TV", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var config = new AppConfig
        {
            Profiles = [pWork, pTv],
            XInputTrigger = new XInputTriggerSettings
            {
                IsEnabled = true,
                TargetProfileId = "tv",
                AskConfirmation = true
            }
        };

        await applier.ApplyProfileAsync(pWork);

        // Start with Xbox Controller A connected on slot 0
        xinput.Slots.Add(0);
        xinput.Controllers.Add(new ControllerDeviceInfo("XBOX-A", "Xbox A", 0x045E, 0x0B00, 0, ControllerGlyphStyle.Xbox, true));
        coord.Initialize();

        // User holds Home on Controller A for 2 seconds to power it off
        xinput.SlotButtons[0] = XInputButtons.Guide;
        await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));
        now = now.AddSeconds(2);
        await coord.PollShortcutAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));

        // Controller A powers off and disconnects
        xinput.SlotButtons.Clear();
        xinput.Slots.Clear();
        xinput.Controllers.Clear();
        await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));

        // 1 second later: spurious bounce of SAME Controller A MUST still be suppressed!
        now = now.AddSeconds(1);
        xinput.Slots.Add(0);
        xinput.Controllers.Add(new ControllerDeviceInfo("XBOX-A", "Xbox A", 0x045E, 0x0B00, 0, ControllerGlyphStyle.Xbox, true));
        int promptCount = 0;
        await coord.PollAsync(config, (req, _) => { promptCount++; return Task.FromResult<DisplayProfile?>(null); });
        Assert.Equal(0, promptCount);

        // Controller A drops again
        xinput.Slots.Clear();
        xinput.Controllers.Clear();
        await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));

        // 1 second later (only 2s after power-off, still inside 4.5s window):
        // DIFFERENT Controller B connects on slot 0 -> prompt MUST fire!
        now = now.AddSeconds(1);
        xinput.Slots.Add(0);
        xinput.Controllers.Add(new ControllerDeviceInfo("DUALSENSE-B", "DualSense B", 0x054C, 0x0CE6, 0, ControllerGlyphStyle.PlayStation, true));
        await coord.PollAsync(config, (req, _) => { promptCount++; return Task.FromResult<DisplayProfile?>(null); });
        Assert.Equal(1, promptCount);
    }

    // Finding #6: Disconnect when revert profile's only monitor is missing must return false and preserve recovery state
    [Fact]
    public async Task XInputCoordinator_DisconnectWithOfflineRevertMonitor_ReturnsFalseAndPreservesRecoveryState()
    {
        var desk = new MonitorInfo { MonitorId = "DESK", FriendlyName = "Desk", IsAvailable = true, IsActive = true, IsPrimary = true };
        var tv = new MonitorInfo { MonitorId = "TV", FriendlyName = "TV", IsAvailable = true, IsActive = false };
        var display = new StubDisplayService { Monitors = [desk, tv] };
        var audio = new TrackingAudioService();
        var applier = new ProfileApplier(display, new StubHdr(), audio, new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var xinput = new StubXInput();
        var coord = new XInputCoordinator(xinput, display, audio, applier, new ActivityLogger());

        var pWork = new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pTv = new DisplayProfile { Id = "tv", Name = "TV", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var config = new AppConfig
        {
            Profiles = [pWork, pTv],
            XInputTrigger = new XInputTriggerSettings
            {
                IsEnabled = true,
                TargetProfileId = "tv",
                AskConfirmation = true,
                RevertOnAllDisconnected = true,
                RevertProfileId = "work"
            }
        };

        await applier.ApplyProfileAsync(pWork);
        coord.Initialize();

        // Connect controller -> switch to TV
        xinput.Slots.Add(0);
        xinput.Controllers.Add(new ControllerDeviceInfo("PAD-1", "Xbox", 0x045E, 0x0B00, 0, ControllerGlyphStyle.Xbox, true));
        Assert.True(await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(pTv)));
        Assert.Equal("tv", applier.ActiveProfileId);

        // Desk monitor goes physically offline before controller disconnects
        desk.IsAvailable = false;
        desk.IsActive = false;

        xinput.Slots.Clear();
        xinput.Controllers.Clear();
        await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));
        coord.UtcNowProvider = () => DateTimeOffset.UtcNow.AddSeconds(11); // Long enough not to be a dropout
        bool reverted = await coord.PollAsync(config, (req, _) => Task.FromResult<DisplayProfile?>(null));

        Assert.False(reverted);
        Assert.Equal("tv", applier.ActiveProfileId);
        Assert.True(coord.IsSwitchedByXInput); // Recovery ownership preserved!
    }

    // Finding #7: Canceling a preview must restore actual pre-preview audio (headphones) instead of profile's saved speakers
    [Fact]
    public async Task ProfileApplier_CancelPreview_RestoresActualPrePreviewHeadphonesNotProfileSpeakers()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "DESK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var audio = new TrackingAudioService();
        var applier = new ProfileApplier(display, new StubHdr(), audio, new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };

        var pWork = new DisplayProfile
        {
            Id = "work",
            Name = "Desk",
            DefaultAudioDeviceId = "speakers",
            DefaultAudioDeviceName = "Speakers",
            Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }]
        };
        var pTv = new DisplayProfile
        {
            Id = "tv",
            Name = "TV HDMI",
            DefaultAudioDeviceId = "hdmi-denon",
            DefaultAudioDeviceName = "Denon HDMI",
            Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }]
        };

        await applier.ApplyProfileAsync(pWork);

        // User manually switched Windows audio to Headphones while staying on Desk profile
        audio.CurrentDefault = new AudioDeviceInfo { Id = "headphones", Name = "Headphones", IsDefault = true };
        audio.AppliedTargets.Clear();

        // Preview TV (does NOT touch resolution/scale/HDR) and cancel
        var session = await applier.ApplyProfilePreviewAsync(pTv);
        Assert.True(session.ApplyResult.Success);
        Assert.Equal("hdmi-denon", audio.CurrentDefault?.Id);

        var revertRes = await applier.RevertProfilePreviewAsync(session, [pWork, pTv]);
        Assert.True(revertRes.Success);
        Assert.Equal("work", applier.ActiveProfileId);
        Assert.Equal("headphones", audio.CurrentDefault?.Id); // Restored actual Headphones, NOT Speakers!
    }

    // Finding #8: Undoing after editing, previewing, confirming, and saving the SAME active profile must restore prior audio
    [Fact]
    public async Task ProfileApplier_UndoAfterEditingAndSavingSameActiveProfile_RestoresPriorCapturedAudio()
    {
        var display = new StubDisplayService
        {
            Monitors = [new MonitorInfo { MonitorId = "DESK", IsAvailable = true, IsActive = true, IsPrimary = true }]
        };
        var audio = new TrackingAudioService
        {
            CurrentDefault = new AudioDeviceInfo { Id = "headphones", Name = "Headphones", IsDefault = true }
        };
        var applier = new ProfileApplier(display, new StubHdr(), audio, new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };

        var pDesk = new DisplayProfile
        {
            Id = "desk",
            Name = "Desk",
            DefaultAudioDeviceId = "headphones",
            DefaultAudioDeviceName = "Headphones",
            Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }]
        };

        await applier.ApplyProfileAsync(pDesk);
        Assert.Equal("headphones", audio.CurrentDefault?.Id);

        // User edits the SAME active profile ("desk") to use HDMI, previews, confirms, and saves it
        var editedPreview = pDesk.Clone();
        editedPreview.Id = pDesk.Id;
        editedPreview.DefaultAudioDeviceId = "hdmi-avr";
        editedPreview.DefaultAudioDeviceName = "AVR HDMI";

        var session = await applier.ApplyProfilePreviewAsync(editedPreview);
        Assert.True(session.ApplyResult.Success);
        Assert.Equal("hdmi-avr", audio.CurrentDefault?.Id);

        var commitRes = await applier.CommitProfilePreviewAsync(session);
        Assert.True(commitRes.Success);

        // Save edits back into pDesk in savedProfiles
        pDesk.DefaultAudioDeviceId = "hdmi-avr";
        pDesk.DefaultAudioDeviceName = "AVR HDMI";

        // Now user clicks "Revert to previous" -> MUST restore Headphones from captured snapshot!
        var undoRes = await applier.RevertToPreviousProfileAsync([pDesk]);
        Assert.True(undoRes.Success);
        Assert.Equal("headphones", audio.CurrentDefault?.Id);
        Assert.Equal("desk", applier.ActiveProfileId);
    }

    // Finding #9: Closing App A (DoNothing) and opening App B in the same poll interval must still trigger App B
    [Fact]
    public async Task ProcessRuleEngine_CloseAppADoNothingAndOpenAppBSamePoll_TriggersAppB()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "DESK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var proc = new StubProcessService();
        var applier = new ProfileApplier(display, new StubHdr(), new TrackingAudioService(), new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var engine = new ProcessRuleEngine(proc, display, new TrackingAudioService(), applier, new ActivityLogger());

        var now = DateTimeOffset.UtcNow.AddMinutes(1);
        engine.UtcNowProvider = () => now;

        var pWork = new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pAppA = new DisplayProfile { Id = "app-a", Name = "App A Mode", Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pAppB = new DisplayProfile { Id = "app-b", Name = "App B Mode", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };

        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true, CooldownMs = 0 },
            Profiles = [pWork, pAppA, pAppB],
            ProcessRules =
            [
                new ProcessTriggerRule { Id = "rA", Name = "Rule A", ProcessName = "appa", TargetProfileId = "app-a", RevertMode = RuleRevertMode.DoNothing, IsEnabled = true },
                new ProcessTriggerRule { Id = "rB", Name = "Rule B", ProcessName = "appb", TargetProfileId = "app-b", RevertMode = RuleRevertMode.RestorePreviousProfile, IsEnabled = true }
            ]
        };

        await applier.ApplyProfileAsync(pWork);
        engine.Initialize();

        // Start App A -> triggers Rule A
        proc.Running.Add("appa");
        Assert.True(await engine.PollAsync(config));
        Assert.Equal("app-a", applier.ActiveProfileId);

        // In the SAME poll interval: App A closes AND App B opens
        proc.Running.Remove("appa");
        proc.Running.Add("appb");
        now = now.AddSeconds(10);

        bool triggeredB = await engine.PollAsync(config);
        Assert.True(triggeredB);
        Assert.Equal("app-b", applier.ActiveProfileId);
        Assert.True(engine.IsRuleCurrentlyActive("rB"));
    }

    // Finding #10: Canceling a preview started from free state must restore ActiveProfileId = null (not temp snapshot GUID)
    [Fact]
    public async Task ProfileApplier_CancelPreviewFromFreeState_RestoresNullActiveProfileId()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "DESK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var applier = new ProfileApplier(display, new StubHdr(), new TrackingAudioService(), new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var pTv = new DisplayProfile
        {
            Id = "tv",
            Name = "TV",
            Monitors =
            [
                new() { MonitorId = "DESK", Action = MonitorAction.Disconnect },
                new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }
            ]
        };

        Assert.Null(applier.ActiveProfileId);

        var session = await applier.ApplyProfilePreviewAsync(pTv);
        Assert.True(session.ApplyResult.Success);
        Assert.Equal("tv", applier.ActiveProfileId);

        var revertRes = await applier.RevertProfilePreviewAsync(session, [pTv]);
        Assert.True(revertRes.Success);
        Assert.Null(applier.ActiveProfileId);
        Assert.Null(applier.ActiveProfileName);
        Assert.True(display.Monitors.First(m => m.MonitorId == "DESK").IsActive);
    }

    // Finding #11: Clearing QuickSwitchHotkey must persist as disabled across save/reload while legacy configs still default to Ctrl+Alt+P
    [Fact]
    public void ConfigStore_ClearedQuickSwitchHotkey_PersistsDisabledAcrossReload_WhileLegacyConfigKeepsDefault()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fs-audit11-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string cfgPath = Path.Combine(dir, "config.json");
            var store = new ConfigStore(cfgPath);

            // 1. User explicitly clears the global hotkey and saves
            var config = new AppConfig();
            Assert.NotNull(config.Settings.QuickSwitchHotkey);
            Assert.True(config.Settings.QuickSwitchHotkey!.IsValid);

            config.Settings.QuickSwitchHotkey = null;
            store.Save(config);

            var reloaded = store.Load();
            Assert.False(store.LastLoadFailed);
            Assert.Null(reloaded.Settings.QuickSwitchHotkey);

            // 2. Legacy config that predates quickSwitchHotkey (property absent) still defaults to Ctrl + Alt + P
            File.WriteAllText(cfgPath, """{"schemaVersion":1,"settings":{"automationEnabled":true},"profiles":[]}""");
            var legacyLoaded = store.Load();
            Assert.False(store.LastLoadFailed);
            Assert.NotNull(legacyLoaded.Settings.QuickSwitchHotkey);
            Assert.True(legacyLoaded.Settings.QuickSwitchHotkey!.IsValid);
            Assert.Equal("Ctrl + Alt + P", legacyLoaded.Settings.QuickSwitchHotkey.DisplayText);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Design Decision: Disabling an active process rule mid-session cancels its pending revert when the app closes
    [Fact]
    public async Task ProcessRuleEngine_DisablingRuleMidSession_CancelsPendingRevertWhenAppCloses()
    {
        var display = new StubDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "DESK", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV", IsAvailable = true, IsActive = false }
            ]
        };
        var proc = new StubProcessService();
        var applier = new ProfileApplier(display, new StubHdr(), new TrackingAudioService(), new CountingAppService(), new ActivityLogger()) { PostDisplaySettleDelayMs = 0 };
        var engine = new ProcessRuleEngine(proc, display, new TrackingAudioService(), applier, new ActivityLogger());

        var now = DateTimeOffset.UtcNow.AddMinutes(1);
        engine.UtcNowProvider = () => now;

        var pWork = new DisplayProfile { Id = "work", Name = "Desk", Monitors = [new() { MonitorId = "DESK", Action = MonitorAction.Enable, IsPrimary = true }] };
        var pGame = new DisplayProfile { Id = "game", Name = "TV Game", Monitors = [new() { MonitorId = "TV", Action = MonitorAction.Enable, IsPrimary = true }] };
        var rule = new ProcessTriggerRule
        {
            Id = "r-game",
            Name = "Game Rule",
            ProcessName = "cyberpunk2077",
            TargetProfileId = "game",
            RevertMode = RuleRevertMode.RestorePreviousProfile,
            IsEnabled = true
        };

        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true, CooldownMs = 0 },
            Profiles = [pWork, pGame],
            ProcessRules = [rule]
        };

        await applier.ApplyProfileAsync(pWork);
        engine.Initialize();

        // Launch game -> switches to TV Game
        proc.Running.Add("cyberpunk2077");
        Assert.True(await engine.PollAsync(config));
        Assert.Equal("game", applier.ActiveProfileId);
        Assert.True(engine.IsRuleCurrentlyActive("r-game"));

        // User disables the rule while game is running
        rule.IsEnabled = false;
        now = now.AddSeconds(10);
        Assert.False(await engine.PollAsync(config));
        Assert.False(engine.IsRuleCurrentlyActive("r-game"));

        // Game closes -> MUST NOT revert displays!
        proc.Running.Remove("cyberpunk2077");
        now = now.AddSeconds(10);
        Assert.False(await engine.PollAsync(config));
        Assert.Equal("game", applier.ActiveProfileId);
    }

    [Fact]
    public void GamingModeService_DetectsLocalizedSteamBigPictureWindows_AndRejectsNonSteamBrowsers()
    {
        // Localized Steam Big Picture windows MUST be recognized
        Assert.True(GamingModeService.IsSteamBigPictureWindow("Steam Big Picture Mode", "steamwebhelper"));
        Assert.True(GamingModeService.IsSteamBigPictureWindow("Modo Big Picture de Steam", "steamwebhelper"));
        Assert.True(GamingModeService.IsSteamBigPictureWindow("Mode Big Picture de Steam", "steamwebhelper"));
        Assert.True(GamingModeService.IsSteamBigPictureWindow("Steam-Big-Picture-Modus", "steam"));

        // Non-Steam browser or chat windows mentioning Big Picture MUST NOT trigger Console Mode
        Assert.False(GamingModeService.IsSteamBigPictureWindow("Modo Big Picture de Steam - Google Chrome", "chrome"));
        Assert.False(GamingModeService.IsSteamBigPictureWindow("Steam Big Picture guide", "msedge"));
        Assert.False(GamingModeService.IsSteamBigPictureWindow("Steam", "steamwebhelper"));
        Assert.False(GamingModeService.IsSteamBigPictureWindow(null, "steamwebhelper"));
    }

    [Fact]
    public void XInputButtons_DPadLeftAndRight_MatchXInputSpecBitmasks()
    {
        Assert.Equal((ushort)0x0004, (ushort)XInputButtons.DPadLeft);
        Assert.Equal((ushort)0x0008, (ushort)XInputButtons.DPadRight);
    }
}
