using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Xunit;

namespace MonitorFlow.Core.Tests;

public sealed class RuleEngineTests
{
    private sealed class FakeDisplayService : IDisplayService
    {
        public List<MonitorInfo> Monitors { get; set; } = [];
        public List<IReadOnlyList<MonitorProfileEntry>> AppliedConfigurations { get; } = [];
        public List<(string MonitorId, int Scale)> AppliedDpiScales { get; } = [];
        public bool FailNextApply { get; set; }
        public bool FailQueries { get; set; }

        public IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true) => FailQueries ? [] : Monitors.ToList();

        public bool TryGetMonitors(bool includeModes, out IReadOnlyList<MonitorInfo> monitors)
        {
            monitors = GetMonitors(includeModes);
            return !FailQueries;
        }

        public OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries)
        {
            if (FailNextApply)
            {
                FailNextApply = false;
                return new OperationResult(false, "Operación cancelada por seguridad: 0 pantallas activas.");
            }

            AppliedConfigurations.Add(entries.ToList());

            foreach (var mon in Monitors)
            {
                var match = entries.FirstOrDefault(e => mon.Matches(e.MonitorId, e.EdidManufactureId, e.EdidProductCodeId));
                if (match is null || match.Action == MonitorAction.Ignore) continue;

                if (match.Action == MonitorAction.Disconnect)
                {
                    mon.IsActive = false;
                    mon.IsPrimary = false;
                }
                else if (match.Action == MonitorAction.Enable && mon.IsAvailable)
                {
                    mon.IsActive = true;
                    mon.IsPrimary = match.IsPrimary;
                    if (match.Width is > 0) mon.Width = match.Width.Value;
                    if (match.Height is > 0) mon.Height = match.Height.Value;
                    if (match.RefreshRateHz is > 0) mon.RefreshRateHz = match.RefreshRateHz.Value;
                }
            }

            return new OperationResult(true, "OK");
        }

        public OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent)
        {
            monitor.DpiScalePercent = scalePercent;
            AppliedDpiScales.Add((monitor.MonitorId, scalePercent));
            return new OperationResult(true, "DPI OK");
        }

        public DisplayProfile CaptureCurrentProfile(
            string name,
            string? currentAudioId = null,
            string? currentAudioName = null,
            bool includeModeAndHdrOverrides = false)
        {
            return new DisplayProfile
            {
                Name = name,
                DefaultAudioDeviceId = currentAudioId,
                DefaultAudioDeviceName = currentAudioName,
                Monitors = Monitors.Select(m => new MonitorProfileEntry
                {
                    MonitorId = m.MonitorId,
                    MonitorFriendlyName = m.FriendlyName,
                    EdidManufactureId = m.EdidManufactureId,
                    EdidProductCodeId = m.EdidProductCodeId,
                    Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                    IsPrimary = m.IsPrimary,
                    OverrideDisplaySettings = includeModeAndHdrOverrides && m.IsActive,
                    Width = includeModeAndHdrOverrides ? m.Width : null,
                    Height = includeModeAndHdrOverrides ? m.Height : null,
                    DpiScalePercent = includeModeAndHdrOverrides ? m.DpiScalePercent : null,
                    HdrState = includeModeAndHdrOverrides && m.HdrSupported
                        ? (m.HdrEnabled ? HdrAction.Enable : HdrAction.Disable)
                        : HdrAction.Ignore
                }).ToList()
            };
        }
    }

    private sealed class FakeHdrService : IHdrService
    {
        public List<(string MonitorId, bool Enabled)> HdrCalls { get; } = [];

        public (bool Supported, bool Enabled) GetHdrStatus(uint adapterLuidLow, int adapterLuidHigh, uint targetId) => (true, false);

        public OperationResult SetHdrState(MonitorInfo monitor, bool enable)
        {
            monitor.HdrEnabled = enable;
            HdrCalls.Add((monitor.MonitorId, enable));
            return new OperationResult(true, "HDR OK");
        }
    }

    private sealed class FakeAudioService : IAudioService
    {
        public string CurrentDefaultId { get; set; } = "AUDIO-WORK";
        public List<string> SwitchedTo { get; } = [];

        public IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices() =>
        [
            new AudioDeviceInfo { Id = "AUDIO-WORK", Name = "Bocinas Escritorio", IsDefault = CurrentDefaultId == "AUDIO-WORK" },
            new AudioDeviceInfo { Id = "AUDIO-TV", Name = "LG TV HDMI", IsDefault = CurrentDefaultId == "AUDIO-TV" }
        ];

        public AudioDeviceInfo? GetDefaultPlaybackDevice() => GetPlaybackDevices().FirstOrDefault(d => d.IsDefault);

        public Task<OperationResult> SetDefaultPlaybackDeviceAsync(string deviceIdOrName, int retryTimeoutMs = 4500, CancellationToken ct = default)
        {
            CurrentDefaultId = deviceIdOrName;
            SwitchedTo.Add(deviceIdOrName);
            return Task.FromResult(new OperationResult(true, $"Audio -> {deviceIdOrName}"));
        }
    }

    private sealed class FakeAppActionService : IAppActionService
    {
        public List<string> Launched { get; } = [];
        public List<string> Closed { get; } = [];

        public Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct = default)
        {
            Launched.AddRange(actions.Select(a => a.ExecutablePath));
            return Task.FromResult(new OperationResult(true, "Launched"));
        }

        public Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct = default)
        {
            Closed.AddRange(actions.Select(a => a.ProcessName));
            return Task.FromResult(new OperationResult(true, "Closed"));
        }
    }

    private static (FakeDisplayService Display, FakeHdrService Hdr, FakeAudioService Audio, FakeAppActionService Apps, ProfileApplier Applier, RuleEngine Engine, AppConfig Config)
        CreateLivingRoomScenario()
    {
        var display = new FakeDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "WORK-1", FriendlyName = "Dell 27", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA001, IsAvailable = true, IsActive = true, IsPrimary = true, Width = 2560, Height = 1440, DpiScalePercent = 100 },
                new MonitorInfo { MonitorId = "WORK-2", FriendlyName = "Dell 24", EdidManufactureId = 0x10AC, EdidProductCodeId = 0xA002, IsAvailable = true, IsActive = true, IsPrimary = false, Width = 1920, Height = 1080, DpiScalePercent = 100 }
            ]
        };

        var hdr = new FakeHdrService();
        var audio = new FakeAudioService();
        var apps = new FakeAppActionService();
        var logger = new ActivityLogger();
        var applier = new ProfileApplier(display, hdr, audio, apps, logger) { PostDisplaySettleDelayMs = 0 };
        var engine = new RuleEngine(display, audio, applier, logger);

        var workProfile = new DisplayProfile
        {
            Id = "prof-work",
            Name = "Modo Trabajo",
            DefaultAudioDeviceId = "AUDIO-WORK",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true, Width = 2560, Height = 1440 },
                new MonitorProfileEntry { MonitorId = "WORK-2", Action = MonitorAction.Enable, IsPrimary = false, Width = 1920, Height = 1080 },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Disconnect, IsPrimary = false }
            ]
        };

        var tvProfile = new DisplayProfile
        {
            Id = "prof-tv",
            Name = "Modo Sala TV",
            DefaultAudioDeviceId = "AUDIO-TV",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "WORK-2", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "TV-SALA", EdidManufactureId = 0x1E6D, EdidProductCodeId = 0x7700, Action = MonitorAction.Enable, IsPrimary = true, OverrideDisplaySettings = true, Width = 3840, Height = 2160, DpiScalePercent = 150, HdrState = HdrAction.Enable }
            ],
            AppsToLaunch = [new AppLaunchAction { ExecutablePath = "steam://open/bigpicture" }],
            AppsToClose = [new AppCloseAction { ProcessName = "ms-teams" }]
        };

        var rule = new AutomationRule
        {
            Id = "rule-tv",
            Name = "Encender TV de Sala",
            IsEnabled = true,
            Priority = 1,
            TriggerMonitorId = "TV-SALA",
            TriggerMonitorName = "LG OLED Sala",
            TriggerEdidManufactureId = 0x1E6D,
            TriggerEdidProductCodeId = 0x7700,
            TriggerEvent = RuleTriggerEvent.MonitorConnected,
            TargetProfileId = tvProfile.Id,
            RevertMode = RuleRevertMode.ApplySpecificProfile,
            RevertProfileId = workProfile.Id
        };

        var config = new AppConfig
        {
            Settings = new AppSettings { AutomationEnabled = true, CooldownMs = 3000 },
            Profiles = [workProfile, tvProfile],
            Rules = [rule]
        };

        engine.Initialize(config);
        return (display, hdr, audio, apps, applier, engine, config);
    }

    [Fact]
    public async Task TurningOnLivingRoomTv_DisablesWorkMonitors_MakesTvPrimary_EnablesHdr_SwitchesAudio_AndRevertsWhenOff()
    {
        var (display, hdr, audio, apps, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;

        // 1. User turns on the living room TV (HDMI hotplug detected)
        display.Monitors.Add(new MonitorInfo
        {
            MonitorId = "TV-SALA",
            FriendlyName = "LG OLED Sala",
            EdidManufactureId = 0x1E6D,
            EdidProductCodeId = 0x7700,
            IsAvailable = true,
            IsActive = false,
            HdrSupported = true
        });

        bool triggeredOn = await engine.EvaluateHardwareChangeAsync(config);
        Assert.True(triggeredOn);
        Assert.Equal("prof-tv", applier.ActiveProfileId);
        Assert.True(engine.IsRuleCurrentlyActive("rule-tv"));

        // Work monitors disabled (still physically available), TV active & primary & HDR ON
        Assert.False(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);
        Assert.False(display.Monitors.First(m => m.MonitorId == "WORK-2").IsActive);
        var tv = display.Monitors.First(m => m.MonitorId == "TV-SALA");
        Assert.True(tv.IsActive);
        Assert.True(tv.IsPrimary);
        Assert.True(tv.HdrEnabled);
        Assert.Equal(150, tv.DpiScalePercent);
        Assert.Contains("AUDIO-TV", audio.SwitchedTo);
        Assert.Contains("steam://open/bigpicture", apps.Launched);
        Assert.Contains("ms-teams", apps.Closed);

        // 2. Simulate WM_DISPLAYCHANGE firing after cooldown with no physical change -> MUST NOT re-trigger
        now = now.AddSeconds(10);
        bool spurious = await engine.EvaluateHardwareChangeAsync(config);
        Assert.False(spurious);
        Assert.Single(display.AppliedConfigurations);

        // 3. User turns OFF the living room TV (HDMI HPD drops -> IsAvailable becomes false)
        tv.IsAvailable = false;
        tv.IsActive = false;
        now = now.AddSeconds(5);

        bool triggeredOff = await engine.EvaluateHardwareChangeAsync(config);
        Assert.True(triggeredOff);
        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.False(engine.IsRuleCurrentlyActive("rule-tv"));

        // Work monitors restored, WORK-1 primary again, audio back to desk speakers
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsPrimary);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-2").IsActive);
        Assert.Equal("AUDIO-WORK", audio.CurrentDefaultId);
    }

    private static MonitorInfo LivingRoomTv() => new()
    {
        MonitorId = "TV-SALA",
        FriendlyName = "LG OLED Sala",
        EdidManufactureId = 0x1E6D,
        EdidProductCodeId = 0x7700,
        IsAvailable = true
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // The query was already failing when the engine started
    public async Task FailedDisplayQuery_IsNotTreatedAsUnpluggedMonitors(bool failsAtStartup)
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;
        display.Monitors.Add(LivingRoomTv());
        display.FailQueries = failsAtStartup;
        engine.Initialize(config);
        applier.SetActiveProfileId("prof-work");

        display.FailQueries = true;
        now = now.AddMinutes(1);
        Assert.False(await engine.EvaluateHardwareChangeAsync(config, isDeviceHotplugEvent: true));

        display.FailQueries = false;
        for (int i = 0; i < 2; i++)
        {
            now = now.AddMinutes(1);
            await engine.EvaluateHardwareChangeAsync(config);
        }

        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.False(engine.IsRuleCurrentlyActive("rule-tv"));
    }

    [Theory]
    [InlineData(2, "prof-work")]  // Blink: driver reset or link renegotiation
    [InlineData(60, "prof-tv")]   // The user really turned the TV off and on again
    public async Task MonitorThatVanishesAndReturns_FiresRuleOnlyWhenItWasReallyOff(int secondsAway, string expectedProfile)
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;
        display.Monitors.Add(LivingRoomTv());
        engine.Initialize(config);
        applier.SetActiveProfileId("prof-work");
        var all = display.Monitors;

        // Every display drops at once and comes back, twice in a row
        for (int i = 0; i < 2; i++)
        {
            now = now.AddMinutes(1);
            display.Monitors = [];
            await engine.EvaluateHardwareChangeAsync(config);
            now = now.AddSeconds(secondsAway);
            display.Monitors = all;
            await engine.EvaluateHardwareChangeAsync(config);
            Assert.Equal(expectedProfile, applier.ActiveProfileId);
        }
    }

    [Fact]
    public async Task TvDroppingBrieflyWhileItsRuleIsActive_FiresTheRuleAgainWhenItReturns()
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;
        var tv = LivingRoomTv();
        display.Monitors.Add(tv);
        await engine.EvaluateHardwareChangeAsync(config);
        Assert.Equal("prof-tv", applier.ActiveProfileId);

        now = now.AddMinutes(1);
        tv.IsAvailable = false;
        await engine.EvaluateHardwareChangeAsync(config);
        Assert.Equal("prof-work", applier.ActiveProfileId);

        // The drop reverted the profile, so ignoring the return would leave the user on the desk monitors
        now = now.AddSeconds(5);
        tv.IsAvailable = true;
        await engine.EvaluateHardwareChangeAsync(config);
        Assert.Equal("prof-tv", applier.ActiveProfileId);
    }

    [Fact]
    public async Task RestorePreviousProfile_RestoresAutoCapturedSnapshot_WhenNoWorkProfileWasConfigured()
    {
        var (display, _, audio, _, _, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;

        // Change rule to auto-restore previous snapshot
        config.Rules[0].RevertMode = RuleRevertMode.RestorePreviousProfile;
        config.Rules[0].RevertProfileId = null;

        // Turn on TV
        var tv = new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "LG OLED Sala", IsAvailable = true, IsActive = false, HdrSupported = true };
        display.Monitors.Add(tv);
        Assert.True(await engine.EvaluateHardwareChangeAsync(config));
        Assert.False(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);

        // Turn off TV after cooldown -> should restore both work monitors & original audio
        now = now.AddSeconds(10);
        tv.IsAvailable = false;
        tv.IsActive = false;

        Assert.True(await engine.EvaluateHardwareChangeAsync(config));
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsPrimary);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-2").IsActive);
        Assert.Equal("AUDIO-WORK", audio.CurrentDefaultId);
    }

    [Fact]
    public async Task EdidFallback_MatchesTvEvenWhenMovedToDifferentHdmiPort()
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;

        // Plugged into different port -> different MonitorId string, same EDID Manufacture + Product ID
        display.Monitors.Add(new MonitorInfo
        {
            MonitorId = "DIFFERENT-PORT-PATH",
            FriendlyName = "LG OLED Sala",
            EdidManufactureId = 0x1E6D,
            EdidProductCodeId = 0x7700,
            IsAvailable = true,
            IsActive = false
        });

        bool triggered = await engine.EvaluateHardwareChangeAsync(config);
        Assert.True(triggered);
        Assert.Equal("prof-tv", applier.ActiveProfileId);
    }

    [Fact]
    public async Task SafetyAbort_DoesNotSwitchAudioOrLaunchApps_WhenDisplayApplyFails()
    {
        var (display, hdr, audio, apps, applier, _, config) = CreateLivingRoomScenario();
        display.FailNextApply = true;

        var res = await applier.ApplyProfileAsync(config.Profiles[1], wasAutomatic: false);
        Assert.False(res.Success);
        Assert.Empty(hdr.HdrCalls);
        Assert.Empty(audio.SwitchedTo);
        Assert.Empty(apps.Launched);
    }

    [Fact]
    public async Task TopologyOnlyProfile_NeverTouchesDpiOrHdr_WhenOverridesAreDisabled()
    {
        var (display, hdr, _, _, applier, _, _) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo
        {
            MonitorId = "TV-SALA",
            FriendlyName = "LG OLED Sala",
            IsAvailable = true,
            IsActive = false,
            Width = 3840,
            Height = 2160,
            RefreshRateHz = 120,
            DpiScalePercent = 200,
            HdrSupported = true,
            HdrEnabled = true
        });

        // Default profile: OverrideDisplaySettings = false, HdrState = Ignore
        var safeProfile = new DisplayProfile
        {
            Name = "Solo TV (Respetar Windows)",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "WORK-2", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry
                {
                    MonitorId = "TV-SALA",
                    Action = MonitorAction.Enable,
                    IsPrimary = true,
                    OverrideDisplaySettings = false,
                    DpiScalePercent = 125, // Even if a stale DPI value exists, must be ignored when OverrideDisplaySettings == false!
                    HdrState = HdrAction.Ignore
                }
            ]
        };

        var res = await applier.ApplyProfileAsync(safeProfile, wasAutomatic: false);
        Assert.True(res.Success);
        Assert.Empty(display.AppliedDpiScales);
        Assert.Empty(hdr.HdrCalls);

        var tv = display.Monitors.First(m => m.MonitorId == "TV-SALA");
        Assert.True(tv.IsActive);
        Assert.True(tv.IsPrimary);
        Assert.Equal(3840, tv.Width);
        Assert.Equal(2160, tv.Height);
        Assert.Equal(120, tv.RefreshRateHz);
        Assert.Equal(200, tv.DpiScalePercent);
        Assert.True(tv.HdrEnabled);
    }

    [Fact]
    public async Task HdrAction_SkipsRedundantSetHdrCall_WhenMonitorAlreadyMatchesDesiredHdrState()
    {
        var (display, hdr, _, _, applier, _, _) = CreateLivingRoomScenario();
        display.Monitors[0].HdrSupported = true;
        display.Monitors[0].HdrEnabled = true;

        var profile = new DisplayProfile
        {
            Name = "HDR ya activo",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true, HdrState = HdrAction.Enable }
            ]
        };

        var res = await applier.ApplyProfileAsync(profile);
        Assert.True(res.Success);
        Assert.Empty(hdr.HdrCalls);
    }

    private sealed class FakeColorProfileService : IColorProfileService
    {
        public List<(string MonitorId, string ProfileName)> AppliedProfiles { get; } = [];
        public IReadOnlyList<string> GetInstalledColorProfiles() => ["q80a.icc", "MAG27.icc"];
        public string? GetDefaultHdrProfile(uint adapterLuidLow, int adapterLuidHigh, uint sourceId) => null;
        public OperationResult SetDefaultHdrProfile(MonitorInfo monitor, string profileName)
        {
            monitor.CurrentHdrColorProfile = profileName;
            AppliedProfiles.Add((monitor.MonitorId, profileName));
            return new OperationResult(true, "OK");
        }
    }

    [Fact]
    public async Task HdrColorProfile_AppliesWhenUnprotected_AndIsBlockedWhenProtectionIsEnabled()
    {
        var display = new FakeDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "Q80A", IsAvailable = true, IsActive = true, IsPrimary = true, HdrSupported = true, HdrEnabled = true }
            ]
        };
        var colorSvc = new FakeColorProfileService();
        var applier = new ProfileApplier(display, new FakeHdrService(), new FakeAudioService(), new FakeAppActionService(), new ActivityLogger(), colorSvc)
        {
            PostDisplaySettleDelayMs = 0,
            ProtectWindowsDisplaySettings = true
        };

        var profile = new DisplayProfile
        {
            Name = "Sala Calibrada",
            Monitors =
            [
                new MonitorProfileEntry
                {
                    MonitorId = "TV-SALA",
                    Action = MonitorAction.Enable,
                    IsPrimary = true,
                    HdrColorProfileName = "q80a.icc"
                }
            ]
        };

        // 1. With global Windows protection ON -> must NOT apply ICC profile
        await applier.ApplyProfileAsync(profile);
        Assert.Empty(colorSvc.AppliedProfiles);

        // 2. With protection OFF -> applies q80a.icc cleanly
        applier.ProtectWindowsDisplaySettings = false;
        await applier.ApplyProfileAsync(profile);
        Assert.Single(colorSvc.AppliedProfiles);
        Assert.Equal("q80a.icc", colorSvc.AppliedProfiles[0].ProfileName);
    }

    [Fact]
    public void ConfigStore_RoundTripsProfilesRulesAndHotkeys()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"monitorflow-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(tempFile);
            var cfg = new AppConfig
            {
                Settings = new AppSettings { DebounceMs = 1800, MinimizeToTrayOnClose = true },
                Profiles =
                [
                    new DisplayProfile
                    {
                        Name = "Sala",
                        DefaultAudioDeviceName = "LG TV",
                        Hotkey = new HotkeyBinding { Modifiers = 3, VirtualKey = 0x31, DisplayText = "Ctrl + Alt + 1" },
                        Monitors = [new MonitorProfileEntry { MonitorId = "TV-1", Action = MonitorAction.Enable, IsPrimary = true, HdrState = HdrAction.Enable }]
                    }
                ],
                Rules =
                [
                    new AutomationRule { Name = "Auto TV", TriggerMonitorId = "TV-1", RevertMode = RuleRevertMode.RestorePreviousProfile }
                ]
            };

            store.Save(cfg);
            var loaded = store.Load();

            Assert.Equal(1800, loaded.Settings.DebounceMs);
            Assert.Single(loaded.Profiles);
            Assert.Equal("Ctrl + Alt + 1", loaded.Profiles[0].Hotkey?.DisplayText);
            Assert.Equal(HdrAction.Enable, loaded.Profiles[0].Monitors[0].HdrState);
            Assert.Single(loaded.Rules);
            Assert.Equal(RuleRevertMode.RestorePreviousProfile, loaded.Rules[0].RevertMode);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void ProfileValidator_RejectsAllMonitorsDisconnected_AndAllowsValidProfiles()
    {
        var allOff = new DisplayProfile
        {
            Name = "Todo apagado",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "M1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "M2", Action = MonitorAction.Disconnect }
            ]
        };
        Assert.False(ProfileValidator.ValidateProfile(allOff).Success);

        var disconnectWithoutEnable = new DisplayProfile
        {
            Name = "Sin pantalla activa",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "M1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "M2", Action = MonitorAction.Ignore }
            ]
        };
        Assert.False(ProfileValidator.ValidateProfile(disconnectWithoutEnable).Success);

        var validOneActive = new DisplayProfile
        {
            Name = "Una activa",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "M1", Action = MonitorAction.Enable, IsPrimary = true },
                new MonitorProfileEntry { MonitorId = "M2", Action = MonitorAction.Disconnect }
            ]
        };
        Assert.True(ProfileValidator.ValidateProfile(validOneActive).Success);

        var audioOnly = new DisplayProfile
        {
            Name = "Solo audio",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "M1", Action = MonitorAction.Ignore },
                new MonitorProfileEntry { MonitorId = "M2", Action = MonitorAction.Ignore }
            ]
        };
        Assert.True(ProfileValidator.ValidateProfile(audioOnly).Success);
    }

    [Fact]
    public async Task ProfileApplier_BlocksApplyingProfileWithAllMonitorsDisconnected()
    {
        var (display, hdr, audio, apps, applier, _, _) = CreateLivingRoomScenario();

        var invalidProfile = new DisplayProfile
        {
            Name = "Inválido",
            DefaultAudioDeviceId = "AUDIO-TV",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "WORK-2", Action = MonitorAction.Disconnect }
            ],
            AppsToLaunch = [new AppLaunchAction { ExecutablePath = "notepad.exe" }]
        };

        var res = await applier.ApplyProfileAsync(invalidProfile);
        Assert.False(res.Success);
        Assert.Empty(display.AppliedConfigurations);
        Assert.Empty(hdr.HdrCalls);
        Assert.Empty(audio.SwitchedTo);
        Assert.Empty(apps.Launched);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-2").IsActive);
    }

    [Fact]
    public void ProfileValidator_RejectsLiveDeactivationOfLastActiveMonitor()
    {
        var singleActive = new List<MonitorInfo>
        {
            new() { MonitorId = "M1", IsAvailable = true, IsActive = true, IsPrimary = true },
            new() { MonitorId = "M2", IsAvailable = true, IsActive = false }
        };
        Assert.False(ProfileValidator.ValidateLiveDeactivation(singleActive, singleActive[0]).Success);
        Assert.True(ProfileValidator.ValidateLiveDeactivation(singleActive, singleActive[1]).Success);

        var twoActive = new List<MonitorInfo>
        {
            new() { MonitorId = "M1", IsAvailable = true, IsActive = true, IsPrimary = true },
            new() { MonitorId = "M2", IsAvailable = true, IsActive = true }
        };
        Assert.True(ProfileValidator.ValidateLiveDeactivation(twoActive, twoActive[0]).Success);
    }

    [Fact]
    public async Task ConnectingUnrelatedMonitor_DoesNotDisruptActiveProfile_RestoresDisplaysAndAudioWithoutRelaunchingApps()
    {
        var (display, _, audio, apps, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;

        // Disable TV automation rule so connecting TV has no matching rule
        config.Rules[0].IsEnabled = false;
        config.Profiles[0].AppsToLaunch.Add(new AppLaunchAction { ExecutablePath = "code.exe" });

        // Activate Modo Trabajo (WORK-1 primary, WORK-2 active, TV-SALA disconnect, AUDIO-WORK)
        var applyRes = await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.True(applyRes.Success);
        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.Single(apps.Launched);

        // Advance past cooldown and simulate TV connecting + Windows auto-activating it, stealing primary & audio
        now = now.AddSeconds(10);
        display.Monitors.Add(new MonitorInfo
        {
            MonitorId = "TV-SALA",
            FriendlyName = "LG OLED Sala",
            EdidManufactureId = 0x1E6D,
            EdidProductCodeId = 0x7700,
            IsAvailable = true,
            IsActive = true,
            IsPrimary = true
        });
        display.Monitors.First(m => m.MonitorId == "WORK-1").IsPrimary = false;
        audio.CurrentDefaultId = "AUDIO-TV";

        bool protectedAction = await engine.EvaluateHardwareChangeAsync(config);
        Assert.True(protectedAction);

        // Active profile must remain Modo Trabajo, TV back to disconnected, WORK-1 primary, audio back to AUDIO-WORK
        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.False(display.Monitors.First(m => m.MonitorId == "TV-SALA").IsActive);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsPrimary);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-2").IsActive);
        Assert.Equal("AUDIO-WORK", audio.CurrentDefaultId);

        // Must NOT relaunch apps or mutate saved profile entries
        Assert.Single(apps.Launched);
        Assert.Equal(3, config.Profiles[0].Monitors.Count);
    }

    [Fact]
    public async Task DisconnectingUnrelatedMonitor_DoesNotAlterActiveProfileOrFlicker()
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;
        config.Rules[0].IsEnabled = false;

        // Add TV physically available but disconnected, initialize baseline
        var tv = new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "LG OLED Sala", IsAvailable = true, IsActive = false };
        display.Monitors.Add(tv);
        engine.Initialize(config);

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        int appliesBefore = display.AppliedConfigurations.Count;

        // TV powers off completely -> topology of active monitors is already intact -> zero flicker, profile intact
        now = now.AddSeconds(10);
        tv.IsAvailable = false;

        bool actionTaken = await engine.EvaluateHardwareChangeAsync(config);
        Assert.False(actionTaken);
        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.Equal(appliesBefore, display.AppliedConfigurations.Count);
        Assert.Equal(3, config.Profiles[0].Monitors.Count);
    }

    [Fact]
    public async Task UnpluggingOnlyEnabledMonitorOfActiveProfile_DoesNotForceZeroDisplays()
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;
        config.Rules[0].IsEnabled = false;

        var tv = new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "LG OLED Sala", IsAvailable = true, IsActive = false };
        display.Monitors.Add(tv);
        engine.Initialize(config);

        // Apply Modo Sala (TV-SALA only enabled, WORK-1 & WORK-2 disconnected)
        await applier.ApplyProfileAsync(config.Profiles[1], wasAutomatic: false);
        Assert.Equal("prof-tv", applier.ActiveProfileId);
        int appliesBefore = display.AppliedConfigurations.Count;

        // Physically unplug TV-SALA; Windows falls back to WORK-1 so user isn't left with black screen
        now = now.AddSeconds(10);
        tv.IsAvailable = false;
        tv.IsActive = false;
        tv.IsPrimary = false;
        display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive = true;
        display.Monitors.First(m => m.MonitorId == "WORK-1").IsPrimary = true;

        bool actionTaken = await engine.EvaluateHardwareChangeAsync(config);
        Assert.False(actionTaken);
        Assert.Equal(appliesBefore, display.AppliedConfigurations.Count);
        Assert.True(display.Monitors.First(m => m.MonitorId == "WORK-1").IsActive);
    }

    [Fact]
    public async Task RapidDpWakeHotplugEvent_RestoresActiveProfileEvenWhenAvailableSetUnchanged()
    {
        var (display, _, _, _, applier, engine, config) = CreateLivingRoomScenario();
        var now = DateTimeOffset.UtcNow;
        engine.UtcNowProvider = () => now;
        config.Rules[0].IsEnabled = false;

        var tv = new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "LG OLED Sala", IsAvailable = true, IsActive = false };
        display.Monitors.Add(tv);
        engine.Initialize(config);

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.False(tv.IsActive);

        // Simulate WM_DEVICECHANGE where TV woke up within debounce (still IsAvailable=true) and Windows activated it
        now = now.AddSeconds(10);
        tv.IsActive = true;

        bool restored = await engine.EvaluateHardwareChangeAsync(config, isDeviceHotplugEvent: true);
        Assert.True(restored);
        Assert.False(tv.IsActive);
        Assert.Equal("prof-work", applier.ActiveProfileId);
    }

    [Fact]
    public void DetectMatchingProfileId_DetectsUniqueMatchingProfile()
    {
        var (display, _, _, _, _, _, config) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "TV-SALA", IsAvailable = true, IsActive = false });

        // Currently WORK-1 (Primary) + WORK-2 active, TV-SALA inactive -> matches Modo Trabajo
        string? detectedWork = ProfileValidator.DetectMatchingProfileId(config.Profiles, display.Monitors);
        Assert.Equal("prof-work", detectedWork);

        // Switch live state to TV-SALA only -> matches Modo Sala
        display.Monitors[0].IsActive = false;
        display.Monitors[0].IsPrimary = false;
        display.Monitors[1].IsActive = false;
        display.Monitors[2].IsActive = true;
        display.Monitors[2].IsPrimary = true;

        string? detectedTv = ProfileValidator.DetectMatchingProfileId(config.Profiles, display.Monitors);
        Assert.Equal("prof-tv", detectedTv);

        // If WORK-2 is physically unplugged and only WORK-1 is active, a 1-monitor profile matches cleanly without colliding with a 2-monitor profile
        var singleWorkProfile = new DisplayProfile
        {
            Id = "prof-single",
            Name = "Solo Principal",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true },
                new MonitorProfileEntry { MonitorId = "WORK-2", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Disconnect }
            ]
        };
        var liveOneMonitor = new List<MonitorInfo>
        {
            new() { MonitorId = "WORK-1", IsAvailable = true, IsActive = true, IsPrimary = true },
            new() { MonitorId = "TV-SALA", IsAvailable = true, IsActive = false }
        };
        string? detectedSingle = ProfileValidator.DetectMatchingProfileId([singleWorkProfile, config.Profiles[0], config.Profiles[1]], liveOneMonitor);
        Assert.Equal("prof-single", detectedSingle);
    }

    private sealed class FakeProcessService : IProcessService
    {
        public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlySet<string> GetRunningProcessNames() => Running.ToHashSet(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<string> GetRunningUserAppNames() => Running.OrderBy(x => x).ToList();
    }

    private sealed class FakeWindowLayoutService : IWindowLayoutService
    {
        public List<string> CapturedKeys { get; } = [];
        public List<string> RestoredKeys { get; } = [];
        private readonly HashSet<string> _saved = new(StringComparer.OrdinalIgnoreCase);

        public int CaptureLayout(string profileKey)
        {
            CapturedKeys.Add(profileKey);
            _saved.Add(profileKey);
            return 3;
        }

        public int RestoreLayout(string profileKey)
        {
            if (!_saved.Contains(profileKey)) return 0;
            RestoredKeys.Add(profileKey);
            return 3;
        }

        public bool HasSavedLayout(string profileKey) => _saved.Contains(profileKey);
    }

    [Fact]
    public async Task ProcessRuleEngine_AppliesTargetProfileOnGameLaunch_AndRevertsWhenGameExits()
    {
        var (display, _, audio, _, applier, _, config) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "TV", IsAvailable = true, IsActive = false });
        var procSvc = new FakeProcessService();
        var procEngine = new ProcessRuleEngine(procSvc, display, audio, applier, new ActivityLogger());

        var now = DateTimeOffset.UtcNow;
        procEngine.UtcNowProvider = () => now;

        config.ProcessRules.Add(new ProcessTriggerRule
        {
            Id = "proc-game",
            Name = "Auto Cyberpunk",
            IsEnabled = true,
            ProcessName = "Cyberpunk2077.exe",
            TargetProfileId = "prof-tv",
            RevertMode = RuleRevertMode.RestorePreviousProfile
        });

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.Equal("prof-work", applier.ActiveProfileId);

        procEngine.Initialize();

        // Game launches
        now = now.AddSeconds(10);
        procSvc.Running.Add("cyberpunk2077");
        bool switched = await procEngine.PollAsync(config);
        Assert.True(switched);
        Assert.Equal("prof-tv", applier.ActiveProfileId);
        Assert.True(procEngine.IsRuleCurrentlyActive("proc-game"));

        // Game closes -> restores Modo Trabajo
        now = now.AddSeconds(10);
        procSvc.Running.Clear();
        bool reverted = await procEngine.PollAsync(config);
        Assert.True(reverted);
        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.False(procEngine.IsRuleCurrentlyActive("proc-game"));
    }

    [Fact]
    public async Task ProfileApplier_CapturesDepartingWindowLayout_AndRestoresWhenReturningToProfile()
    {
        var display = new FakeDisplayService
        {
            Monitors =
            [
                new MonitorInfo { MonitorId = "WORK-1", IsAvailable = true, IsActive = true, IsPrimary = true },
                new MonitorInfo { MonitorId = "TV-SALA", IsAvailable = true, IsActive = false }
            ]
        };
        var windowLayout = new FakeWindowLayoutService();
        var applier = new ProfileApplier(display, new FakeHdrService(), new FakeAudioService(), new FakeAppActionService(), new ActivityLogger(), null, windowLayout)
        {
            PostDisplaySettleDelayMs = 0,
            RememberWindowPositions = true
        };

        var work = new DisplayProfile
        {
            Id = "work",
            Name = "Modo Trabajo",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Disconnect }
            ]
        };
        var tv = new DisplayProfile
        {
            Id = "tv",
            Name = "Modo Sala",
            Monitors =
            [
                new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Disconnect },
                new MonitorProfileEntry { MonitorId = "TV-SALA", Action = MonitorAction.Enable, IsPrimary = true }
            ]
        };

        // Start in Modo Trabajo, switch to Modo Sala -> captures "work" window positions
        applier.SetActiveProfileId("work");
        await applier.ApplyProfileAsync(tv);
        Assert.Contains("work", windowLayout.CapturedKeys);
        Assert.Empty(windowLayout.RestoredKeys);

        // Return to Modo Trabajo -> captures "tv" and restores "work" window positions!
        await applier.ApplyProfileAsync(work);
        Assert.Contains("tv", windowLayout.CapturedKeys);
        Assert.Contains("work", windowLayout.RestoredKeys);
    }

    [Fact]
    public void ConfigStore_RoundTripsThemeLanguageProcessRulesAndQuickHotkey()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"monitorflow-v2-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(tempFile);
            var cfg = new AppConfig
            {
                Settings = new AppSettings
                {
                    ThemeMode = AppThemeMode.Light,
                    Language = AppLanguage.English,
                    RememberWindowPositions = true,
                    QuickSwitchHotkey = new HotkeyBinding { Modifiers = 3, VirtualKey = 0x4D, DisplayText = "Ctrl + Alt + M" }
                },
                ProcessRules =
                [
                    new ProcessTriggerRule { Name = "Auto Game", ProcessName = "eldenring", TargetProfileId = "p1", RevertMode = RuleRevertMode.RestorePreviousProfile }
                ]
            };

            store.Save(cfg);
            var loaded = store.Load();

            Assert.Equal(AppThemeMode.Light, loaded.Settings.ThemeMode);
            Assert.Equal(AppLanguage.English, loaded.Settings.Language);
            Assert.True(loaded.Settings.RememberWindowPositions);
            Assert.Equal("Ctrl + Alt + M", loaded.Settings.QuickSwitchHotkey?.DisplayText);
            Assert.Single(loaded.ProcessRules);
            Assert.Equal("eldenring", loaded.ProcessRules[0].ProcessName);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task ConfigStore_ConcurrentSaves_AreThreadSafeWithoutIOException()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"monitorflow-concurrent-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(tempFile);
            var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            {
                var cfg = new AppConfig { Settings = new AppSettings { DebounceMs = 1000 + i } };
                store.Save(cfg);
                var read = store.Load();
                Assert.True(read.Settings.DebounceMs >= 1000);
            }));

            await Task.WhenAll(tasks);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task ProcessRuleEngine_RespectsManualProfileChangeWhileGameIsRunning()
    {
        var (display, _, audio, _, applier, _, config) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "TV", IsAvailable = true, IsActive = false });
        var procSvc = new FakeProcessService();
        var procEngine = new ProcessRuleEngine(procSvc, display, audio, applier, new ActivityLogger());

        var now = DateTimeOffset.UtcNow;
        procEngine.UtcNowProvider = () => now;

        config.ProcessRules.Add(new ProcessTriggerRule
        {
            Id = "proc-game",
            Name = "Auto Game",
            IsEnabled = true,
            ProcessName = "eldenring",
            TargetProfileId = "prof-tv",
            RevertMode = RuleRevertMode.RestorePreviousProfile
        });

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        procEngine.Initialize();

        // Game opens -> switches to prof-tv
        now = now.AddSeconds(10);
        procSvc.Running.Add("eldenring");
        Assert.True(await procEngine.PollAsync(config));
        Assert.Equal("prof-tv", applier.ActiveProfileId);

        // User manually switches to a 3rd profile while game is still open
        var customProfile = new DisplayProfile
        {
            Id = "prof-custom",
            Name = "Custom",
            Monitors = [new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true }]
        };
        config.Profiles.Add(customProfile);
        await applier.ApplyProfileAsync(customProfile, wasAutomatic: false);
        Assert.Equal("prof-custom", applier.ActiveProfileId);

        // Game closes -> must NOT yank user away from prof-custom!
        now = now.AddSeconds(10);
        procSvc.Running.Clear();
        Assert.False(await procEngine.PollAsync(config));
        Assert.Equal("prof-custom", applier.ActiveProfileId);
    }

    [Fact]
    public async Task ProfileApplier_ReportsUnavailableMonitorName_WhenAllOrSomeMonitorsAreOffline()
    {
        var (display, _, audio, _, applier, _, config) = CreateLivingRoomScenario();

        // 1. All Enable monitors of Modo Sala (TV-SALA) are powered off -> fails cleanly naming TV-SALA
        config.Profiles[1].Monitors.First(m => m.MonitorId == "TV-SALA").MonitorFriendlyName = "Q80A";
        ProfileAppliedEventArgs? lastArgs = null;
        applier.ProfileApplied += (_, e) => lastArgs = e;

        var failRes = await applier.ApplyProfileAsync(config.Profiles[1], wasAutomatic: false);
        Assert.False(failRes.Success);
        Assert.Contains("Q80A", failRes.Message);
        Assert.NotNull(lastArgs);
        Assert.True(lastArgs!.HasWarning);
        Assert.Contains("Q80A", lastArgs.MissingMonitors);
        Assert.Empty(audio.SwitchedTo);

        // 2. Partial unavailable: Modo Trabajo wants WORK-1 + WORK-2, unplug WORK-2 -> applies WORK-1 with explicit warning naming Dell 24
        display.Monitors.RemoveAll(m => m.MonitorId == "WORK-2");
        config.Profiles[0].Monitors.First(m => m.MonitorId == "WORK-2").MonitorFriendlyName = "Odyssey G85SB";

        var partialRes = await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.True(partialRes.Success);
        Assert.Contains("Odyssey G85SB", partialRes.Message);
        Assert.True(lastArgs!.Success);
        Assert.True(lastArgs.HasWarning);
        Assert.Contains("Odyssey G85SB", lastArgs.MissingMonitors);
    }

    private sealed class FakeGamingModeService : IGamingModeService
    {
        public ActiveConsoleView SimulatedView { get; set; } = ActiveConsoleView.None;
        public ActiveConsoleView DetectActiveConsoleView(bool detectSteamBigPicture, bool detectXboxGameMode)
        {
            if (SimulatedView == ActiveConsoleView.SteamBigPicture && !detectSteamBigPicture) return ActiveConsoleView.None;
            if (SimulatedView == ActiveConsoleView.XboxGameMode && !detectXboxGameMode) return ActiveConsoleView.None;
            return SimulatedView;
        }
    }

    [Fact]
    public async Task GamingModeCoordinator_DetectsSteamBigPicture_SwitchesAndRevertsOnExit()
    {
        var (display, _, audio, _, applier, _, config) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "TV", IsAvailable = true, IsActive = false });
        var gmSvc = new FakeGamingModeService();
        var coordinator = new GamingModeCoordinator(gmSvc, display, audio, applier, new ActivityLogger());

        var now = DateTimeOffset.UtcNow;
        coordinator.UtcNowProvider = () => now;

        config.GamingMode.DetectSteamBigPicture = true;
        config.GamingMode.AutoSwitchProfile = true;
        config.GamingMode.TargetProfileId = "prof-tv";
        config.GamingMode.RevertOnExit = true;

        var events = new List<(ActiveConsoleView Prev, ActiveConsoleView Curr)>();
        coordinator.ConsoleViewChanged += (_, e) => events.Add((e.PreviousView, e.CurrentView));

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);
        Assert.Equal("prof-work", applier.ActiveProfileId);

        // Steam Big Picture activates
        now = now.AddSeconds(10);
        gmSvc.SimulatedView = ActiveConsoleView.SteamBigPicture;
        bool switched = await coordinator.PollAsync(config);
        Assert.True(switched);
        Assert.True(coordinator.IsConsoleViewActive);
        Assert.Equal(ActiveConsoleView.SteamBigPicture, coordinator.CurrentView);
        Assert.Equal("prof-tv", applier.ActiveProfileId);
        Assert.Single(events);
        Assert.Equal((ActiveConsoleView.None, ActiveConsoleView.SteamBigPicture), events[0]);

        // Steam Big Picture closes -> reverts to Modo Trabajo
        now = now.AddSeconds(10);
        gmSvc.SimulatedView = ActiveConsoleView.None;
        bool reverted = await coordinator.PollAsync(config);
        Assert.True(reverted);
        Assert.False(coordinator.IsConsoleViewActive);
        Assert.Equal("prof-work", applier.ActiveProfileId);
        Assert.Equal(2, events.Count);
        Assert.Equal((ActiveConsoleView.SteamBigPicture, ActiveConsoleView.None), events[1]);
    }

    [Fact]
    public async Task GamingModeCoordinator_EmitsConsoleViewChangedWithoutAutoSwitching_WhenAutoSwitchDisabled()
    {
        var (display, _, audio, _, applier, _, config) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "TV", IsAvailable = true, IsActive = false });
        var gmSvc = new FakeGamingModeService();
        var coordinator = new GamingModeCoordinator(gmSvc, display, audio, applier, new ActivityLogger());

        config.GamingMode.DetectXboxGameMode = true;
        config.GamingMode.AutoSwitchProfile = false;
        config.GamingMode.TargetProfileId = "prof-tv";

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);

        ActiveConsoleView? notifiedView = null;
        coordinator.ConsoleViewChanged += (_, e) => notifiedView = e.CurrentView;

        gmSvc.SimulatedView = ActiveConsoleView.XboxGameMode;
        bool switched = await coordinator.PollAsync(config);

        Assert.False(switched);
        Assert.True(coordinator.IsConsoleViewActive);
        Assert.Equal(ActiveConsoleView.XboxGameMode, notifiedView);
        Assert.Equal("prof-work", applier.ActiveProfileId);
    }

    [Fact]
    public async Task GamingModeCoordinator_RespectsManualSwitchDuringXboxGameMode()
    {
        var (display, _, audio, _, applier, _, config) = CreateLivingRoomScenario();
        display.Monitors.Add(new MonitorInfo { MonitorId = "TV-SALA", FriendlyName = "TV", IsAvailable = true, IsActive = false });
        var gmSvc = new FakeGamingModeService();
        var coordinator = new GamingModeCoordinator(gmSvc, display, audio, applier, new ActivityLogger());

        var now = DateTimeOffset.UtcNow;
        coordinator.UtcNowProvider = () => now;

        config.GamingMode.DetectXboxGameMode = true;
        config.GamingMode.AutoSwitchProfile = true;
        config.GamingMode.TargetProfileId = "prof-tv";
        config.GamingMode.RevertOnExit = true;

        await applier.ApplyProfileAsync(config.Profiles[0], wasAutomatic: false);

        // Enter Xbox Game Mode -> switches to prof-tv
        now = now.AddSeconds(10);
        gmSvc.SimulatedView = ActiveConsoleView.XboxGameMode;
        Assert.True(await coordinator.PollAsync(config));
        Assert.Equal("prof-tv", applier.ActiveProfileId);

        // User manually switches to another profile mid-session
        var customProfile = new DisplayProfile
        {
            Id = "prof-custom",
            Name = "Custom",
            Monitors = [new MonitorProfileEntry { MonitorId = "WORK-1", Action = MonitorAction.Enable, IsPrimary = true }]
        };
        config.Profiles.Add(customProfile);
        await applier.ApplyProfileAsync(customProfile, wasAutomatic: false);

        // Exit Xbox Game Mode -> must stay on prof-custom
        now = now.AddSeconds(10);
        gmSvc.SimulatedView = ActiveConsoleView.None;
        Assert.False(await coordinator.PollAsync(config));
        Assert.Equal("prof-custom", applier.ActiveProfileId);
    }

    [Fact]
    public void ConfigStore_RoundTripsGamingModeSettings()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"monitorflow-gm-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(tempFile);
            var cfg = new AppConfig
            {
                GamingMode = new GamingModeSettings
                {
                    DetectSteamBigPicture = true,
                    DetectXboxGameMode = false,
                    UseConsoleStyleNotifications = true,
                    AutoSwitchProfile = true,
                    TargetProfileId = "prof-game",
                    RevertOnExit = true,
                    RevertProfileId = "prof-work"
                }
            };

            store.Save(cfg);
            var loaded = store.Load();

            Assert.True(loaded.GamingMode.DetectSteamBigPicture);
            Assert.False(loaded.GamingMode.DetectXboxGameMode);
            Assert.True(loaded.GamingMode.UseConsoleStyleNotifications);
            Assert.True(loaded.GamingMode.AutoSwitchProfile);
            Assert.Equal("prof-game", loaded.GamingMode.TargetProfileId);
            Assert.True(loaded.GamingMode.RevertOnExit);
            Assert.Equal("prof-work", loaded.GamingMode.RevertProfileId);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
