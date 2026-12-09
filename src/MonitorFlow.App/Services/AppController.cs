using Microsoft.UI.Dispatching;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;

namespace MonitorFlow.App.Services;

public sealed class AppController : IDisposable
{
    public IDisplayService DisplayService { get; }
    public IHdrService HdrService { get; }
    public IColorProfileService ColorProfileService { get; }
    public IAudioService AudioService { get; }
    public IAppActionService AppActionService { get; }
    public IConfigStore ConfigStore { get; }
    public IStartupService StartupService { get; }
    public IActivityLogger Logger { get; }
    public IXInputService XInputService { get; }
    public ISoundService SoundService { get; }
    public IProcessService ProcessService { get; }
    public IWindowLayoutService WindowLayoutService { get; }
    public IGamingModeService GamingModeService { get; }
    public ThemeService ThemeService { get; }
    public DynamicAccentService DynamicAccent { get; }
    public ProfileApplier ProfileApplier { get; }
    public RuleEngine RuleEngine { get; }
    public ProcessRuleEngine ProcessRuleEngine { get; }
    public XInputCoordinator XInputCoordinator { get; }
    public GamingModeCoordinator GamingModeCoordinator { get; }
    public Win32HostWindow HostWindow { get; }

    public AppConfig Config { get; private set; }
    public IReadOnlyList<MonitorInfo> CurrentMonitors { get; private set; } = [];
    public IReadOnlyList<AudioDeviceInfo> CurrentAudioDevices { get; private set; } = [];

    private readonly DispatcherQueue _dispatcher;
    private readonly object _debounceLock = new();
    private CancellationTokenSource? _debounceCts;
    private volatile bool _pendingDeviceHotplug;
    private readonly PeriodicTimer _pollTimer;
    private readonly PeriodicTimer _xInputTimer;
    private readonly CancellationTokenSource _lifecycleCts = new();
    private readonly SemaphoreSlim _promptWindowLock = new(1, 1);
    private ConfirmProfilePromptWindow? _activePromptWindow;
    private ConsoleNotificationWindow? _activeConsoleHud;
    private bool _disposed;

    public event EventHandler? StateChanged;
    public event EventHandler? OpenMainWindowRequested;
    public event EventHandler? ExitAppRequested;

    public AppController(DispatcherQueue dispatcher, bool startMinimized = false)
    {
        _dispatcher = dispatcher;

        ConfigStore = new ConfigStore();
        string? configDir = Path.GetDirectoryName(ConfigStore.ConfigFilePath);
        string? activityLogPath = string.IsNullOrWhiteSpace(configDir) ? null : Path.Combine(configDir, "activity.log");
        Logger = new ActivityLogger(activityLogPath);
        HdrService = new HdrService();
        ColorProfileService = new ColorProfileService();
        DisplayService = new DisplayService(HdrService, ColorProfileService);
        AudioService = new AudioService();
        AppActionService = new AppActionService();
        StartupService = new StartupService();
        XInputService = new XInputService();
        SoundService = new SoundService();
        ProcessService = new ProcessService();
        WindowLayoutService = new WindowLayoutService();
        ThemeService = new ThemeService(dispatcher);
        DynamicAccent = new DynamicAccentService(dispatcher);
        var gameDetection = new GameDetectionService();
        GamingModeService = new GamingModeService(gameDetection);

        ProfileApplier = new ProfileApplier(DisplayService, HdrService, AudioService, AppActionService, Logger, ColorProfileService, WindowLayoutService);
        RuleEngine = new RuleEngine(DisplayService, AudioService, ProfileApplier, Logger);
        ProcessRuleEngine = new ProcessRuleEngine(ProcessService, DisplayService, AudioService, ProfileApplier, Logger);
        XInputCoordinator = new XInputCoordinator(XInputService, DisplayService, AudioService, ProfileApplier, Logger, gameDetection, GamingModeService);
        GamingModeCoordinator = new GamingModeCoordinator(GamingModeService, DisplayService, AudioService, ProfileApplier, Logger);
        HostWindow = new Win32HostWindow();

        Config = ConfigStore.Load();
        if (ConfigStore.LastLoadFailed)
        {
            Logger.Log(ActivityLevel.Error, "Configuración",
                $"No se pudo leer config.json ({ConfigStore.LastLoadError}). Se creó un respaldo .corrupt y se evitará sobrescribir el archivo automáticamente.");
        }
        ProfileApplier.ProtectWindowsDisplaySettings = Config.Settings.ProtectWindowsDisplaySettings;
        ProfileApplier.RememberWindowPositions = Config.Settings.RememberWindowPositions;

        Loc.SetLanguage(Config.Settings.Language);
        ThemeService.ApplyTheme(Config.Settings.ThemeMode);

        WireEvents();

        // Register tray icon & global hotkeys IMMEDIATELY so the service is responsive in milliseconds!
        SyncHostBindings();

        ThemeService.ThemeChanged += (_, isLight) =>
        {
            _ = DynamicAccent.RefreshAsync(Config.Settings.UseWallpaperAccentColor, isLight);
            NotifyStateChanged();
        };
        Loc.LanguageChanged += (_, _) =>
        {
            SyncHostBindings();
            _ = DynamicAccent.RefreshAsync(Config.Settings.UseWallpaperAccentColor, ThemeService.IsLightTheme);
            NotifyStateChanged();
        };
        DynamicAccent.PaletteChanged += (_, _) => NotifyStateChanged();
        _ = DynamicAccent.RefreshAsync(Config.Settings.UseWallpaperAccentColor, ThemeService.IsLightTheme);

        _pollTimer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(Config.Settings.PollFallbackSeconds, 2, 30)));
        _xInputTimer = new PeriodicTimer(TimeSpan.FromMilliseconds(85));

        if (startMinimized)
        {
            // Fast non-blocking background initialization when launched at Windows logon;
            // start polling loops only AFTER baseline state is captured so boot transitions never fire rules falsely.
            _ = Task.Run(() =>
            {
                try
                {
                    Config.Settings.StartWithWindows = StartupService.IsEnabled();
                    RefreshDevices(includeModes: false);
                    SyncActiveProfileWithLiveState();
                    RuleEngine.Initialize(Config);
                    ProcessRuleEngine.Initialize();
                    XInputCoordinator.Initialize();
                    GamingModeCoordinator.Initialize(Config);
                    _dispatcher.TryEnqueue(SyncHostBindings);
                }
                catch (Exception ex)
                {
                    Logger.Log(ActivityLevel.Warning, "Sistema", $"Error durante inicialización en segundo plano: {ex.Message}");
                }
                finally
                {
                    if (!_disposed && !_lifecycleCts.IsCancellationRequested)
                    {
                        _ = RunPollFallbackLoopAsync(_lifecycleCts.Token);
                        _ = RunXInputPollLoopAsync(_lifecycleCts.Token);
                    }
                }
            });
        }
        else
        {
            Config.Settings.StartWithWindows = StartupService.IsEnabled();
            RefreshDevices(includeModes: true);
            SyncActiveProfileWithLiveState();
            RuleEngine.Initialize(Config);
            ProcessRuleEngine.Initialize();
            XInputCoordinator.Initialize();
            GamingModeCoordinator.Initialize(Config);
            if (!ConfigStore.LastLoadFailed)
            {
                SaveConfigInternal(persistOnly: true);
            }
            SyncHostBindings();

            // Silently upgrade legacy HKCU\Run startup to zero-delay LogonTrigger & keep local SSD mirror updated
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FrameShift.exe");
            _ = Task.Run(() => StartupService.UpgradeAndSyncIfEnabled(exePath));

            _ = RunPollFallbackLoopAsync(_lifecycleCts.Token);
            _ = RunXInputPollLoopAsync(_lifecycleCts.Token);
        }

        Logger.Log(ActivityLevel.Success, "Sistema", "FrameShift listo y vigilando pantallas y controles.");
    }

    private void WireEvents()
    {
        HostWindow.HardwareDisplayChanged += (_, isDeviceHotplug) =>
        {
            ScheduleDebouncedHardwareEvaluation(isDeviceHotplug);
            _ = Task.Run(() => XInputCoordinator.PollAsync(Config, ShowXInputConfirmationPromptAsync, _lifecycleCts.Token));
        };

        HostWindow.ProfileHotkeyPressed += (_, profileId) =>
        {
            var profile = Config.Profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile is not null)
            {
                Logger.Log(ActivityLevel.Info, "Atajos", $"Atajo ejecutado para '{profile.Name}'.");
                _ = ApplyProfileAsync(profile, wasAutomatic: false);
            }
        };

        HostWindow.QuickSwitchHotkeyPressed += (_, _) =>
        {
            _ = TriggerQuickSwitchHudAsync();
        };

        HostWindow.TrayProfileSelected += (_, profileId) =>
        {
            var profile = Config.Profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile is not null)
            {
                _ = ApplyProfileAsync(profile, wasAutomatic: false);
            }
        };

        HostWindow.TrayToggleAutomationRequested += (_, _) =>
        {
            Config.Settings.AutomationEnabled = !Config.Settings.AutomationEnabled;
            SaveConfig();
            Logger.Log(ActivityLevel.Info, "Automatización",
                Config.Settings.AutomationEnabled ? "Reglas automáticas reanudadas." : "Reglas automáticas pausadas.");
        };

        HostWindow.TrayOpenRequested += (_, _) => OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);
        HostWindow.TrayRevertPreviousRequested += (_, _) => _ = RevertToPreviousProfileAsync();
        HostWindow.TrayRetryAudioRequested += (_, _) => _ = RetryPendingAudioAsync();
        HostWindow.TrayExitRequested += (_, _) => ExitAppRequested?.Invoke(this, EventArgs.Empty);

        ProfileApplier.ProfileApplied += (_, args) =>
        {
            if (args.Success && Config.Settings.PlaySounds)
            {
                SoundService.Play(AppSoundEffect.ProfileSwitched);
            }

            _dispatcher.TryEnqueue(() =>
            {
                RefreshDevices(includeModes: true);
                SyncHostBindings();

                bool showConsoleHud = GamingModeCoordinator.IsConsoleViewActive &&
                                      Config.GamingMode.UseConsoleStyleNotifications;

                if (showConsoleHud)
                {
                    ShowProfileConsoleHud(args, GamingModeCoordinator.CurrentView);
                }
                else if (Config.Settings.ShowNotifications && (args.WasAutomatic || !args.Success || args.HasWarning))
                {
                    HostWindow.ShowBalloonNotification(
                        !args.Success
                            ? Loc.T("Shell.ProfileApplyFailedTitle")
                            : args.HasWarning
                                ? Loc.T("Shell.ProfileAppliedWarningTitle")
                                : Loc.T("Shell.ProfileAppliedTitle"),
                        args.Summary);
                }

                NotifyStateChanged();
            });
        };

        GamingModeCoordinator.ConsoleViewChanged += (_, args) =>
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (args.CurrentView != ActiveConsoleView.None && Config.GamingMode.UseConsoleStyleNotifications)
                {
                    if (Config.Settings.PlaySounds)
                    {
                        SoundService.Play(AppSoundEffect.ControllerConnected);
                    }

                    var activeProfile = Config.Profiles.FirstOrDefault(p =>
                        string.Equals(p.Id, ProfileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase));
                    string headline = activeProfile?.Name
                        ?? (args.CurrentView == ActiveConsoleView.SteamBigPicture
                            ? Loc.T("Console.SteamDetected")
                            : Loc.T("Console.XboxDetected"));

                    string platformLabel = args.CurrentView == ActiveConsoleView.SteamBigPicture
                        ? Loc.T("Console.SteamKicker")
                        : Loc.T("Console.XboxKicker");

                    string syncStatus = args.CurrentView == ActiveConsoleView.XboxGameMode
                        ? Loc.T("Console.SyncGameMode")
                        : Loc.T("Console.SyncLocked");

                    ShowConsoleNotification(new ConsoleNotificationRequest(
                        ConsoleView: args.CurrentView,
                        PlatformLabel: platformLabel,
                        SyncStatusText: syncStatus,
                        Headline: headline,
                        VideoSpec: BuildConsoleVideoSpec(),
                        AudioSpec: BuildConsoleAudioSpec(),
                        ShortcutText: GetActiveShortcutBadge(),
                        Monitors: BuildConsoleMonitorSlots(),
                        DurationMs: 4200));
                }

                NotifyStateChanged();
            });
        };

        ProfileApplier.ActiveProfilePreserved += (_, _) =>
        {
            _dispatcher.TryEnqueue(() =>
            {
                RefreshDevices(includeModes: true);
                SyncHostBindings();
                NotifyStateChanged();
            });
        };

        RuleEngine.KnownMonitorsUpdated += (_, _) =>
        {
            if (!ConfigStore.LastLoadFailed)
            {
                SaveConfigInternal(persistOnly: true);
            }
        };

        XInputCoordinator.RevertBlockedDuringGame += (_, _) =>
        {
            _dispatcher.TryEnqueue(() =>
            {
                if (!Config.GamingMode.UseConsoleStyleNotifications) return;

                var activeProfile = Config.Profiles.FirstOrDefault(p =>
                    string.Equals(p.Id, ProfileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase));

                ShowConsoleNotification(new ConsoleNotificationRequest(
                    ConsoleView: GamingModeCoordinator.CurrentView,
                    PlatformLabel: Loc.T("Console.BatteryGuardKicker"),
                    SyncStatusText: Loc.T("Console.BatteryGuardStatus"),
                    Headline: activeProfile?.Name ?? Loc.T("Console.BatteryGuardHeadline"),
                    VideoSpec: Loc.T("Console.BatteryGuardSub"),
                    AudioSpec: BuildConsoleAudioSpec(),
                    ShortcutText: GetActiveShortcutBadge(),
                    Monitors: BuildConsoleMonitorSlots(),
                    IsWarning: true,
                    DurationMs: 4600));
            });
        };

        XInputCoordinator.SecondaryControllerProfileIgnored += (_, args) =>
        {
            _dispatcher.TryEnqueue(() =>
            {
                string message = Loc.F("Shell.SecondaryControllerNotice",
                    args.SecondaryControllerName,
                    args.SecondaryTargetProfileName,
                    args.ActiveProfileName);

                App.ShowNotification(Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational, message, args.ActiveProfileName);

                if (Config.GamingMode.UseConsoleStyleNotifications)
                {
                    if (Config.Settings.PlaySounds)
                    {
                        SoundService.Play(AppSoundEffect.ControllerConnected);
                    }

                    ShowConsoleNotification(new ConsoleNotificationRequest(
                        ConsoleView: GamingModeCoordinator.CurrentView,
                        PlatformLabel: Loc.T("Console.SecondaryCtrlKicker"),
                        SyncStatusText: Loc.T("Console.SecondaryCtrlStatus"),
                        Headline: args.ActiveProfileName,
                        VideoSpec: Loc.F("Console.SecondaryCtrlSub", args.SecondaryControllerName, args.SecondaryTargetProfileName),
                        AudioSpec: BuildConsoleAudioSpec(),
                        ShortcutText: GetActiveShortcutBadge(),
                        Monitors: BuildConsoleMonitorSlots(),
                        IsWarning: true,
                        DurationMs: 4800));
                }
                else if (Config.Settings.ShowNotifications)
                {
                    HostWindow.ShowBalloonNotification(args.ActiveProfileName, message);
                }
            });
        };
    }

    public void RefreshDevices(bool includeModes = true)
    {
        CurrentMonitors = DisplayService.GetMonitors(includeModes);
        CurrentAudioDevices = AudioService.GetPlaybackDevices();
        if (RuleEngine.MergeKnownMonitors(Config, CurrentMonitors) && !ConfigStore.LastLoadFailed)
        {
            ConfigStore.Save(Config);
        }
        NotifyStateChanged();
    }

    public void SyncActiveProfileWithLiveState()
    {
        string? detectedId = ProfileValidator.DetectMatchingProfileId(Config.Profiles, CurrentMonitors);
        string? detectedName = Config.Profiles.FirstOrDefault(p => string.Equals(p.Id, detectedId, StringComparison.OrdinalIgnoreCase))?.Name;
        ProfileApplier.SetActiveProfileId(detectedId, detectedName);
        if (_dispatcher.HasThreadAccess)
        {
            SyncHostBindings();
        }
        else
        {
            _dispatcher.TryEnqueue(SyncHostBindings);
        }
        NotifyStateChanged();
    }

    public async Task<OperationResult> ApplyProfileAsync(DisplayProfile profile, bool wasAutomatic = false)
    {
        var result = await ProfileApplier.ApplyProfileAsync(profile, wasAutomatic, _lifecycleCts.Token);
        return result;
    }

    public async Task<OperationResult> RevertToPreviousProfileAsync()
    {
        var result = await ProfileApplier.RevertToPreviousProfileAsync(Config.Profiles, _lifecycleCts.Token);
        return result;
    }

    public async Task<OperationResult> RetryPendingAudioAsync()
    {
        var result = await ProfileApplier.RetryPendingAudioAsync(_lifecycleCts.Token);
        _dispatcher.TryEnqueue(() =>
        {
            RefreshDevices(includeModes: false);
            SyncHostBindings();
            App.ShowNotification(
                result.Success ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning,
                result.Message);
            NotifyStateChanged();
        });
        return result;
    }

    public DisplayProfile CaptureCurrentAsProfile(string name, bool includeModeAndHdrOverrides = false)
    {
        var audio = AudioService.GetDefaultPlaybackDevice();
        var profile = DisplayService.CaptureCurrentProfile(name, audio?.Id, audio?.Name, includeModeAndHdrOverrides);
        Config.Profiles.Add(profile);
        SaveConfig();
        Logger.Log(ActivityLevel.Success, "Perfiles", $"Perfil '{profile.Name}' capturado y guardado.");
        return profile;
    }

    public void SaveConfig()
    {
        SaveConfigInternal(persistOnly: false);
    }

    private void SaveConfigInternal(bool persistOnly)
    {
        ProfileApplier.ProtectWindowsDisplaySettings = Config.Settings.ProtectWindowsDisplaySettings;
        ProfileApplier.RememberWindowPositions = Config.Settings.RememberWindowPositions;
        if (_pollTimer is not null)
        {
            _pollTimer.Period = TimeSpan.FromSeconds(Math.Clamp(Config.Settings.PollFallbackSeconds, 2, 30));
        }
        ConfigStore.Save(Config);
        if (!persistOnly)
        {
            SyncHostBindings();
            NotifyStateChanged();
        }
    }

    public void DeleteProfile(DisplayProfile profile)
    {
        Config.Profiles.Remove(profile);

        if (string.Equals(ProfileApplier.ActiveProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
        {
            ProfileApplier.SetActiveProfileId(null);
        }

        if (string.Equals(Config.XInputTrigger.TargetProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
        {
            Config.XInputTrigger.TargetProfileId = Config.Profiles.FirstOrDefault()?.Id;
        }

        if (string.Equals(Config.XInputTrigger.RevertProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
        {
            Config.XInputTrigger.RevertProfileId = null;
        }

        Config.XInputTrigger.ControllerAssignments.RemoveAll(a =>
            string.Equals(a.TargetProfileId, profile.Id, StringComparison.OrdinalIgnoreCase));
        foreach (var assignment in Config.XInputTrigger.ControllerAssignments)
        {
            if (string.Equals(assignment.RevertProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
            {
                assignment.RevertProfileId = null;
                if (assignment.RevertMode == RuleRevertMode.ApplySpecificProfile)
                {
                    assignment.RevertMode = RuleRevertMode.RestorePreviousProfile;
                }
            }
        }

        if (string.Equals(Config.GamingMode.TargetProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
        {
            Config.GamingMode.TargetProfileId = Config.Profiles.FirstOrDefault()?.Id;
        }

        if (string.Equals(Config.GamingMode.RevertProfileId, profile.Id, StringComparison.OrdinalIgnoreCase))
        {
            Config.GamingMode.RevertProfileId = null;
        }

        SaveConfig();
        SyncActiveProfileWithLiveState();
    }

    public void ReplaceConfig(AppConfig newConfig)
    {
        Config = newConfig;
        SaveConfig();
        RuleEngine.Initialize(Config);
        Logger.Log(ActivityLevel.Success, "Configuración", "Configuración importada y aplicada.");
    }

    public void SetStartWithWindows(bool enabled)
    {
        string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FrameShift.exe");
        StartupService.SetEnabled(enabled, exePath);
        Config.Settings.StartWithWindows = enabled;
        SaveConfig();
        Logger.Log(ActivityLevel.Info, "Sistema",
            enabled ? "Inicio automático con Windows activado." : "Inicio automático con Windows desactivado.");
    }

    /// <summary>
    /// Asistente rápido para el escenario clásico:
    /// Al encender la TV/pantalla elegida, apaga los demás monitores y la vuelve principal;
    /// al apagarla, restaura los monitores de trabajo.
    /// </summary>
    public (DisplayProfile WorkProfile, DisplayProfile TvProfile, AutomationRule Rule) CreateLivingRoomTvWizard(
        KnownMonitorRecord tvMonitor,
        bool enableHdrOnTv,
        AudioDeviceInfo? tvAudio,
        AudioDeviceInfo? workAudio,
        string? appToLaunchOnTv)
    {
        var allMonitors = GetAllKnownAndLiveMonitors();

        // 1. Perfil "Modo Trabajo" (todos los demás activos, TV desconectada)
        var workProfile = new DisplayProfile
        {
            Name = "Modo Trabajo",
            Description = "Monitores de escritorio activos y pantalla de sala desconectada",
            IconGlyph = "\uE7F4",
            DefaultAudioDeviceId = workAudio?.Id,
            DefaultAudioDeviceName = workAudio?.Name
        };

        var nonTvMonitors = allMonitors
            .Where(m => !string.Equals(m.MonitorId, tvMonitor.MonitorId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        string? primaryWorkMonitorId = nonTvMonitors
            .FirstOrDefault(m => CurrentMonitors.Any(live =>
                string.Equals(live.MonitorId, m.MonitorId, StringComparison.OrdinalIgnoreCase) && live.IsPrimary))
            ?.MonitorId
            ?? nonTvMonitors.FirstOrDefault()?.MonitorId;

        foreach (var mon in allMonitors)
        {
            bool isTv = string.Equals(mon.MonitorId, tvMonitor.MonitorId, StringComparison.OrdinalIgnoreCase);

            if (isTv)
            {
                workProfile.Monitors.Add(new MonitorProfileEntry
                {
                    MonitorId = mon.MonitorId,
                    MonitorFriendlyName = mon.FriendlyName,
                    EdidManufactureId = mon.EdidManufactureId,
                    EdidProductCodeId = mon.EdidProductCodeId,
                    Action = MonitorAction.Disconnect,
                    IsPrimary = false,
                    OverrideDisplaySettings = false,
                    HdrState = HdrAction.Ignore
                });
            }
            else
            {
                bool isPrimary = string.Equals(mon.MonitorId, primaryWorkMonitorId, StringComparison.OrdinalIgnoreCase);

                workProfile.Monitors.Add(new MonitorProfileEntry
                {
                    MonitorId = mon.MonitorId,
                    MonitorFriendlyName = mon.FriendlyName,
                    EdidManufactureId = mon.EdidManufactureId,
                    EdidProductCodeId = mon.EdidProductCodeId,
                    Action = MonitorAction.Enable,
                    IsPrimary = isPrimary,
                    OverrideDisplaySettings = false,
                    HdrState = HdrAction.Ignore
                });
            }
        }

        // 2. Perfil "Modo Sala / TV" (solo TV activa y principal, monitores de trabajo desconectados)
        var tvProfile = new DisplayProfile
        {
            Name = $"Modo {tvMonitor.FriendlyName}",
            Description = "Solo pantalla de sala como principal, monitores de trabajo apagados (respeta resolución, Hz y escala de Windows)",
            IconGlyph = "\uE7F4",
            DefaultAudioDeviceId = tvAudio?.Id,
            DefaultAudioDeviceName = tvAudio?.Name
        };

        if (!string.IsNullOrWhiteSpace(appToLaunchOnTv))
        {
            tvProfile.AppsToLaunch.Add(new AppLaunchAction
            {
                ExecutablePath = appToLaunchOnTv.Trim(),
                SkipIfAlreadyRunning = true
            });
        }

        foreach (var mon in allMonitors)
        {
            bool isTv = string.Equals(mon.MonitorId, tvMonitor.MonitorId, StringComparison.OrdinalIgnoreCase);

            tvProfile.Monitors.Add(new MonitorProfileEntry
            {
                MonitorId = mon.MonitorId,
                MonitorFriendlyName = mon.FriendlyName,
                EdidManufactureId = mon.EdidManufactureId,
                EdidProductCodeId = mon.EdidProductCodeId,
                Action = isTv ? MonitorAction.Enable : MonitorAction.Disconnect,
                IsPrimary = isTv,
                OverrideDisplaySettings = false,
                HdrState = isTv ? (enableHdrOnTv ? HdrAction.Enable : HdrAction.Ignore) : HdrAction.Ignore
            });
        }

        // 3. Regla automática con reversión al Modo Trabajo
        var rule = new AutomationRule
        {
            Name = $"Encender {tvMonitor.FriendlyName} → Modo Sala",
            IsEnabled = true,
            Priority = 1,
            TriggerMonitorId = tvMonitor.MonitorId,
            TriggerMonitorName = tvMonitor.FriendlyName,
            TriggerEdidManufactureId = tvMonitor.EdidManufactureId,
            TriggerEdidProductCodeId = tvMonitor.EdidProductCodeId,
            TriggerEvent = RuleTriggerEvent.MonitorConnected,
            TargetProfileId = tvProfile.Id,
            RevertMode = RuleRevertMode.ApplySpecificProfile,
            RevertProfileId = workProfile.Id
        };

        Config.Profiles.Add(workProfile);
        Config.Profiles.Add(tvProfile);
        Config.Rules.Add(rule);
        SaveConfig();

        Logger.Log(ActivityLevel.Success, "Asistente",
            $"Creados perfiles '{workProfile.Name}', '{tvProfile.Name}' y regla automática para '{tvMonitor.FriendlyName}'.");

        return (workProfile, tvProfile, rule);
    }

    public List<KnownMonitorRecord> GetAllKnownAndLiveMonitors()
    {
        var map = new Dictionary<string, KnownMonitorRecord>(StringComparer.OrdinalIgnoreCase);

        foreach (var k in Config.KnownMonitors)
        {
            map[k.MonitorId] = k;
        }

        foreach (var live in CurrentMonitors)
        {
            map[live.MonitorId] = new KnownMonitorRecord
            {
                MonitorId = live.MonitorId,
                FriendlyName = live.FriendlyName,
                EdidManufactureId = live.EdidManufactureId,
                EdidProductCodeId = live.EdidProductCodeId,
                OutputTechnology = live.OutputTechnology,
                LastSeenUtc = DateTimeOffset.UtcNow
            };
        }

        return map.Values.OrderBy(m => m.FriendlyName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task ForceEvaluateRulesNowAsync()
    {
        Logger.Log(ActivityLevel.Info, "Motor de Reglas", "Comprobación manual de pantallas solicitada.");
        await RuleEngine.EvaluateHardwareChangeAsync(Config, _lifecycleCts.Token);
        await XInputCoordinator.PollAsync(Config, ShowXInputConfirmationPromptAsync, _lifecycleCts.Token);
        _dispatcher.TryEnqueue(() => RefreshDevices(includeModes: true));
    }

    public async Task<bool> TriggerQuickSwitchHudAsync()
    {
        if (Config.Profiles.Count == 0)
        {
            return false;
        }

        // If the floating HUD is already visible, pressing the keyboard shortcut again cycles to the next profile!
        if (_activePromptWindow is not null)
        {
            _dispatcher.TryEnqueue(() =>
            {
                _activePromptWindow?.CycleToNextProfile();
                _activePromptWindow?.ShowTopmost();
            });
            return false;
        }

        // Refresh live hardware state so profiles with disconnected/powered-off monitors are disabled & skipped
        var liveMonitors = DisplayService.GetMonitors(includeModes: false);
        CurrentMonitors = liveMonitors;
        var unavailableIds = ProfileValidator.GetUnavailableProfileIds(Config.Profiles, liveMonitors);

        // Start highlighting the next AVAILABLE alternate profile (skipping any with missing monitors)
        var target = ProfileValidator.PickNextAvailableProfile(Config.Profiles, ProfileApplier.ActiveProfileId, liveMonitors)
            ?? Config.Profiles[0];

        var slots = XInputService.GetConnectedSlots();
        int activeSlot = slots.FirstOrDefault();
        bool hasGamepad = slots.Count > 0;

        var req = new XInputPromptRequest(
            ControllerSlot: activeSlot,
            TargetProfile: target,
            TimeoutSeconds: Math.Clamp(Config.XInputTrigger.PromptTimeoutSeconds, 5, 60),
            AllowGamepadConfirm: false,
            AvailableProfiles: Config.Profiles.ToList(),
            GlyphStyle: hasGamepad ? XInputService.GetControllerStyle(activeSlot) : ControllerGlyphStyle.Xbox,
            UnavailableProfileIds: unavailableIds);

        var chosen = await ShowXInputConfirmationPromptAsync(req, _lifecycleCts.Token);
        if (chosen is not null)
        {
            await ApplyProfileAsync(chosen, wasAutomatic: false);
            return true;
        }
        return false;
    }

    public void ShowConsoleNotification(ConsoleNotificationRequest request)
    {
        if (_disposed) return;

        void ShowOnUi()
        {
            try
            {
                if (_activeConsoleHud is not null)
                {
                    _activeConsoleHud.UpdatePayload(request);
                    _activeConsoleHud.ShowWithoutStealingFocus();
                    return;
                }

                var hud = new ConsoleNotificationWindow(request);
                hud.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_activeConsoleHud, hud))
                    {
                        _activeConsoleHud = null;
                    }
                };
                _activeConsoleHud = hud;
                hud.ShowWithoutStealingFocus();
            }
            catch (Exception ex)
            {
                Logger.Log(ActivityLevel.Error, "Modo Consola", $"No se pudo mostrar el aviso estilo consola: {ex.Message}");
            }
        }

        if (_dispatcher.HasThreadAccess)
        {
            ShowOnUi();
        }
        else
        {
            _dispatcher.TryEnqueue(ShowOnUi);
        }
    }

    public void TestConsoleNotification(ActiveConsoleView? previewView = null, bool simulateOfflineWarning = false)
    {
        if (CurrentMonitors.Count == 0)
        {
            RefreshDevices(includeModes: false);
        }

        var view = previewView
            ?? (GamingModeCoordinator.IsConsoleViewActive
                ? GamingModeCoordinator.CurrentView
                : Config.GamingMode.DetectSteamBigPicture
                    ? ActiveConsoleView.SteamBigPicture
                    : ActiveConsoleView.XboxGameMode);

        if (Config.Settings.PlaySounds)
        {
            SoundService.Play(AppSoundEffect.ProfileSwitched);
        }

        var profile = Config.Profiles.FirstOrDefault(p =>
                string.Equals(p.Id, ProfileApplier.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
            ?? Config.Profiles.FirstOrDefault();

        string profileName = profile?.Name ?? Loc.T("Shell.FreeState");

        if (simulateOfflineWarning)
        {
            var offlineKnown = ProfileValidator.GetOfflineKnownMonitors(Config.KnownMonitors, CurrentMonitors);
            string missingName = offlineKnown.FirstOrDefault()?.FriendlyName ?? "Secondary Display";
            var slots = BuildConsoleMonitorSlots(missingMonitors: [missingName]);

            ShowConsoleNotification(new ConsoleNotificationRequest(
                ConsoleView: view,
                PlatformLabel: Loc.T("Console.WarningKicker"),
                SyncStatusText: Loc.F("Console.SyncOffline", 1),
                Headline: $"{missingName} — NO SIG",
                VideoSpec: BuildConsoleVideoSpec(),
                AudioSpec: BuildConsoleAudioSpec(),
                ShortcutText: GetActiveShortcutBadge(),
                Monitors: slots,
                IsWarning: true,
                DurationMs: 4800));
            return;
        }

        string platformLabel = view == ActiveConsoleView.SteamBigPicture
            ? Loc.T("Console.SteamKicker")
            : view == ActiveConsoleView.XboxGameMode
                ? Loc.T("Console.XboxKicker")
                : Loc.T("Console.MonitorFlowKicker");

        string syncStatus = view == ActiveConsoleView.XboxGameMode
            ? Loc.T("Console.SyncGameMode")
            : Loc.T("Console.SyncLocked");

        ShowConsoleNotification(new ConsoleNotificationRequest(
            ConsoleView: view,
            PlatformLabel: platformLabel,
            SyncStatusText: syncStatus,
            Headline: Loc.F("Console.ProfileApplied", profileName),
            VideoSpec: BuildConsoleVideoSpec(),
            AudioSpec: BuildConsoleAudioSpec(),
            ShortcutText: GetActiveShortcutBadge(),
            Monitors: BuildConsoleMonitorSlots(),
            DurationMs: 4400));
    }

    private void ShowProfileConsoleHud(ProfileAppliedEventArgs args, ActiveConsoleView view)
    {
        string platformLabel = !args.Success
            ? Loc.T("Console.ErrorKicker")
            : args.HasWarning
                ? Loc.T("Console.WarningKicker")
                : view == ActiveConsoleView.SteamBigPicture
                    ? Loc.T("Console.SteamKicker")
                    : view == ActiveConsoleView.XboxGameMode
                        ? Loc.T("Console.XboxKicker")
                        : Loc.T("Console.MonitorFlowKicker");

        string syncStatus = !args.Success
            ? Loc.T("Console.SyncFailed")
            : args.MissingMonitors.Count > 0
                ? Loc.F("Console.SyncOffline", args.MissingMonitors.Count)
                : view == ActiveConsoleView.XboxGameMode
                    ? Loc.T("Console.SyncGameMode")
                    : Loc.T("Console.SyncLocked");

        string headline = !args.Success
            ? Loc.F("Console.ProfileFailed", args.Profile.Name)
            : args.HasWarning
                ? Loc.F("Console.ProfileWarning", args.Profile.Name)
                : Loc.F("Console.ProfileApplied", args.Profile.Name);

        string videoSpec = (!args.Success && args.MissingMonitors.Count > 0)
            ? string.Join(", ", args.MissingMonitors)
            : BuildConsoleVideoSpec();

        ShowConsoleNotification(new ConsoleNotificationRequest(
            ConsoleView: view,
            PlatformLabel: platformLabel,
            SyncStatusText: syncStatus,
            Headline: headline,
            VideoSpec: videoSpec,
            AudioSpec: BuildConsoleAudioSpec(),
            ShortcutText: GetActiveShortcutBadge(),
            Monitors: BuildConsoleMonitorSlots(args.MissingMonitors),
            IsWarning: args.HasWarning,
            IsError: !args.Success,
            DurationMs: (!args.Success || args.HasWarning) ? 5400 : 4200));
    }

    private string BuildConsoleVideoSpec()
    {
        var primary = CurrentMonitors.FirstOrDefault(m => m.IsActive && m.IsPrimary)
            ?? CurrentMonitors.FirstOrDefault(m => m.IsActive);

        if (primary is null)
        {
            return "—";
        }

        string resTag = primary.Width switch
        {
            >= 3840 => "4K",
            >= 3440 => "UWQHD",
            >= 2560 => "1440P",
            >= 1920 => "1080P",
            > 0 => $"{primary.Width}×{primary.Height}",
            _ => string.Empty
        };

        var parts = new List<string> { primary.FriendlyName };
        string mode = string.Empty;
        if (!string.IsNullOrEmpty(resTag)) mode = resTag;
        if (primary.RefreshRateHz > 0)
        {
            int hz = (int)Math.Round(primary.RefreshRateHz);
            mode = string.IsNullOrEmpty(mode) ? $"{hz}HZ" : $"{mode} {hz}HZ";
        }
        if (!string.IsNullOrEmpty(mode)) parts.Add(mode);
        if (primary.HdrEnabled) parts.Add("HDR");

        return string.Join(" · ", parts);
    }

    private string BuildConsoleAudioSpec()
    {
        var defaultAudio = CurrentAudioDevices.FirstOrDefault(a => a.IsDefault);
        if (defaultAudio is null || string.IsNullOrWhiteSpace(defaultAudio.Name))
        {
            return Loc.T("Shell.NoAudio");
        }

        string name = defaultAudio.Name;
        // Trim verbose parenthetical suffixes like "Altavoces (EDIFIER QR30)" -> "EDIFIER QR30"
        int openParen = name.IndexOf('(');
        int closeParen = name.LastIndexOf(')');
        if (openParen > 0 && closeParen > openParen + 2)
        {
            string inside = name.Substring(openParen + 1, closeParen - openParen - 1).Trim();
            if (!inside.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
                !inside.Contains("High Definition", StringComparison.OrdinalIgnoreCase) &&
                !inside.Contains("Realtek", StringComparison.OrdinalIgnoreCase))
            {
                return inside;
            }
            return name[..openParen].Trim();
        }

        return name;
    }

    private List<ConsoleNotificationMonitorSlot> BuildConsoleMonitorSlots(IReadOnlyList<string>? missingMonitors = null)
    {
        var slots = new List<ConsoleNotificationMonitorSlot>();
        var portCounters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        string NextPortLabel(string? tech)
        {
            string prefix = tech?.ToUpperInvariant() switch
            {
                string t when t.Contains("DISPLAYPORT") => "DP",
                string t when t.Contains("HDMI") => "HDMI",
                string t when t.Contains("INTERNAL") => "INT",
                string t when t.Contains("DVI") => "DVI",
                string t when t.Contains("VGA") => "VGA",
                _ => "OUT"
            };
            portCounters.TryGetValue(prefix, out int count);
            count++;
            portCounters[prefix] = count;
            return $"{prefix}-{count}";
        }

        var missingSet = new HashSet<string>(missingMonitors ?? [], StringComparer.OrdinalIgnoreCase);

        foreach (var mon in CurrentMonitors.OrderByDescending(m => m.IsPrimary).ThenByDescending(m => m.IsActive).ThenBy(m => m.FriendlyName))
        {
            bool isUltrawide = (mon.Width > 0 && mon.Height > 0 && (double)mon.Width / mon.Height >= 2.0)
                || mon.FriendlyName.Contains("G85", StringComparison.OrdinalIgnoreCase)
                || mon.FriendlyName.Contains("UltraWide", StringComparison.OrdinalIgnoreCase);

            string tag = mon.IsActive
                ? (mon.IsPrimary
                    ? (mon.Width >= 3840 ? "4K" : "PRI")
                    : (mon.RefreshRateHz > 0 ? $"{(int)Math.Round(mon.RefreshRateHz)}HZ" : "ON"))
                : "OFF";

            slots.Add(new ConsoleNotificationMonitorSlot(
                ShortName: FormatShortMonitorLabel(mon.FriendlyName),
                PortLabel: NextPortLabel(mon.OutputTechnology),
                StatusTag: tag,
                State: mon.IsActive ? ConsoleMonitorSlotState.Active : ConsoleMonitorSlotState.Standby,
                IsPrimary: mon.IsPrimary,
                IsUltrawide: isUltrawide));
        }

        // Also include known offline monitors (powered off / unplugged) so user immediately sees NO SIG in the CAD map!
        var offlineKnown = ProfileValidator.GetOfflineKnownMonitors(Config.KnownMonitors, CurrentMonitors);
        foreach (var off in offlineKnown)
        {
            bool isHighlightedMissing = missingSet.Contains(off.FriendlyName);
            bool isUltrawide = off.FriendlyName.Contains("G85", StringComparison.OrdinalIgnoreCase)
                || off.FriendlyName.Contains("UltraWide", StringComparison.OrdinalIgnoreCase);

            slots.Add(new ConsoleNotificationMonitorSlot(
                ShortName: FormatShortMonitorLabel(off.FriendlyName),
                PortLabel: NextPortLabel(off.OutputTechnology),
                StatusTag: "NO SIG",
                State: isHighlightedMissing || missingSet.Count == 0
                    ? ConsoleMonitorSlotState.Offline
                    : ConsoleMonitorSlotState.Standby,
                IsPrimary: false,
                IsUltrawide: isUltrawide));
        }

        return slots;
    }

    private static string FormatShortMonitorLabel(string friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName)) return "DISP";

        var tokens = friendlyName.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0) return "DISP";

        if (tokens[0].Equals("Odyssey", StringComparison.OrdinalIgnoreCase) && tokens.Length > 1)
        {
            string model = tokens[1];
            return model.Length <= 5 ? model : model[..Math.Min(4, model.Length)];
        }

        if (tokens[0].Length <= 5)
        {
            return tokens[0];
        }

        return tokens[0][..5];
    }

    private string? GetActiveShortcutBadge()
    {
        var slots = XInputService.GetConnectedSlots();
        if (slots.Count > 0 && Config.XInputTrigger.QuickSwitchShortcut != GamepadShortcutMode.Disabled)
        {
            if (Config.XInputTrigger.QuickSwitchShortcut == GamepadShortcutMode.DoubleTapHome)
            {
                return "2× Home";
            }

            var style = XInputService.GetControllerStyle(slots[0]);
            return style == ControllerGlyphStyle.PlayStation ? "L1+R1+Share" : "LB+RB+View";
        }

        return Config.Settings.QuickSwitchHotkey is { IsValid: true } hk ? hk.DisplayText : null;
    }

    public async Task<bool> TestXInputPromptAsync()
    {
        var profile = Config.Profiles.FirstOrDefault(p => p.Id == Config.XInputTrigger.TargetProfileId)
            ?? Config.Profiles.FirstOrDefault();

        if (profile is null)
        {
            return false;
        }

        // If a prompt is already open, cycle its profile instead of opening a second overlapping prompt!
        if (_activePromptWindow is not null)
        {
            _dispatcher.TryEnqueue(() =>
            {
                _activePromptWindow?.CycleToNextProfile();
                _activePromptWindow?.ShowTopmost();
            });
            return false;
        }

        int activeSlot = XInputService.GetConnectedSlots().FirstOrDefault();
        var req = new XInputPromptRequest(
            ControllerSlot: activeSlot,
            TargetProfile: profile,
            TimeoutSeconds: Math.Clamp(Config.XInputTrigger.PromptTimeoutSeconds, 5, 60),
            AllowGamepadConfirm: Config.XInputTrigger.AllowGamepadConfirm,
            AvailableProfiles: Config.Profiles.ToList(),
            GlyphStyle: XInputService.GetControllerStyle(activeSlot));

        var chosen = await ShowXInputConfirmationPromptAsync(req, _lifecycleCts.Token);
        if (chosen is not null)
        {
            await ApplyProfileAsync(chosen, wasAutomatic: false);
            return true;
        }
        return false;
    }

    private async Task<DisplayProfile?> ShowXInputConfirmationPromptAsync(XInputPromptRequest request, CancellationToken ct)
    {
        // Strictly enforce a SINGLE floating prompt window at a time
        if (!await _promptWindowLock.WaitAsync(0, ct))
        {
            _dispatcher.TryEnqueue(() => _activePromptWindow?.ShowTopmost());
            return null;
        }

        try
        {
            var tcs = new TaskCompletionSource<DisplayProfile?>(TaskCreationOptions.RunContinuationsAsynchronously);

            bool enqueued = _dispatcher.TryEnqueue(async () =>
            {
                try
                {
                    if (Config.Settings.PlaySounds)
                    {
                        SoundService.Play(AppSoundEffect.ControllerConnected);
                    }

                    var prompt = new ConfirmProfilePromptWindow(
                        XInputService,
                        SoundService,
                        () => Config.Settings.PlaySounds,
                        request);

                    _activePromptWindow = prompt;
                    prompt.ShowTopmost();
                    var chosen = await prompt.ResultTask;
                    _activePromptWindow = null;
                    tcs.TrySetResult(chosen);
                }
                catch (Exception ex)
                {
                    _activePromptWindow = null;
                    Logger.Log(ActivityLevel.Error, "XInput", $"No se pudo mostrar el aviso flotante: {ex.Message}");
                    tcs.TrySetResult(null);
                }
            });

            if (!enqueued)
            {
                return null;
            }

            return await tcs.Task;
        }
        finally
        {
            _activePromptWindow = null;
            _promptWindowLock.Release();
        }
    }

    private async Task RunXInputPollLoopAsync(CancellationToken ct)
    {
        int tick = 0;
        try
        {
            while (await _xInputTimer.WaitForNextTickAsync(ct))
            {
                tick++;
                try
                {
                    // Check connection/disconnection roughly every ~1s (every 12 ticks of 85ms)
                    if (tick % 12 == 0)
                    {
                        await XInputCoordinator.PollAsync(Config, ShowXInputConfirmationPromptAsync, ct);
                    }

                    // Check Steam Big Picture / Xbox Game Mode roughly every ~1.25s (every 15 ticks of 85ms)
                    if (tick % 15 == 0)
                    {
                        bool gmSwitched = await GamingModeCoordinator.PollAsync(Config, ct);
                        if (gmSwitched)
                        {
                            _dispatcher.TryEnqueue(() => RefreshDevices(includeModes: true));
                        }
                    }

                    // Check fast gamepad shortcuts (double-tap Home / LB+RB+View) every 85ms when a controller is connected
                    if (XInputCoordinator.ConnectedControllerCount > 0)
                    {
                        await XInputCoordinator.PollShortcutAsync(Config, ShowXInputConfirmationPromptAsync, ct);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logger.Log(ActivityLevel.Warning, "Control", $"Error transitorio en bucle de controles/consola: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // App shutting down
        }
    }

    public bool IsQuickSwitchHotkeyActive => HostWindow.IsQuickSwitchHotkeyRegistered;

    public void PauseGlobalHotkeysForRecording() => HostWindow.UnregisterAllHotkeys();

    public void ResumeGlobalHotkeysAfterRecording() => SyncHostBindings();

    private void SyncHostBindings()
    {
        var unavailableProfileIds = CurrentMonitors.Count > 0
            ? ProfileValidator.GetUnavailableProfileIds(Config.Profiles, CurrentMonitors)
            : null;
        HostWindow.UpdateTrayState(
            Config.Profiles,
            ProfileApplier.ActiveProfileId,
            Config.Settings.AutomationEnabled,
            ProfileApplier.CanRevertToPrevious ? ProfileApplier.PreviousProfileName : null,
            ProfileApplier.HasPendingAudio ? ProfileApplier.PendingAudioDeviceName : null,
            unavailableProfileIds);
        var failedHotkeys = HostWindow.RegisterProfileHotkeys(Config.Profiles, Config.Settings.QuickSwitchHotkey);

        // If the old default Ctrl+Alt+M is already taken by another app (e.g. NVIDIA/PowerToys),
        // automatically fall back to a conflict-free shortcut and persist it.
        if (!HostWindow.IsQuickSwitchHotkeyRegistered &&
            Config.Settings.QuickSwitchHotkey is { Modifiers: 3, VirtualKey: 0x4D })
        {
            HotkeyBinding[] fallbacks =
            [
                new() { Modifiers = 3, VirtualKey = 0x50, DisplayText = "Ctrl + Alt + P" },
                new() { Modifiers = 6, VirtualKey = 0x4D, DisplayText = "Ctrl + Shift + M" },
                new() { Modifiers = 3, VirtualKey = 0x7B, DisplayText = "Ctrl + Alt + F12" }
            ];

            foreach (var fb in fallbacks)
            {
                Config.Settings.QuickSwitchHotkey = fb;
                failedHotkeys = HostWindow.RegisterProfileHotkeys(Config.Profiles, fb);
                if (HostWindow.IsQuickSwitchHotkeyRegistered)
                {
                    ConfigStore.Save(Config);
                    Logger.Log(ActivityLevel.Info, "Atajos",
                        $"Ctrl + Alt + M estaba en uso por otra app; selector rápido reasignado automáticamente a '{fb.DisplayText}'.");
                    break;
                }
            }
        }

        if (failedHotkeys.Count > 0)
        {
            Logger.Log(ActivityLevel.Warning, "Atajos",
                $"Algunos atajos no se pudieron registrar (en uso por otra app): {string.Join(", ", failedHotkeys)}.");
        }
    }

    private void ScheduleDebouncedHardwareEvaluation(bool isDeviceHotplug)
    {
        if (_disposed) return;

        if (isDeviceHotplug)
        {
            _pendingDeviceHotplug = true;
        }

        CancellationToken token;
        lock (_debounceLock)
        {
            if (_disposed) return;
            var prev = _debounceCts;
            _debounceCts = new CancellationTokenSource();
            token = _debounceCts.Token;
            if (prev is not null)
            {
                try { prev.Cancel(); } catch { }
                prev.Dispose();
            }
        }

        int debounceMs = Math.Clamp(Config.Settings.DebounceMs, 300, 10000);
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounceMs, token);
                bool hotplug = _pendingDeviceHotplug;
                _pendingDeviceHotplug = false;
                await RuleEngine.EvaluateHardwareChangeAsync(Config, _lifecycleCts.Token, isDeviceHotplugEvent: hotplug);
                _dispatcher.TryEnqueue(() => RefreshDevices(includeModes: true));
            }
            catch (OperationCanceledException)
            {
                // Newer hardware event superseded this debounce window
            }
            catch (Exception ex)
            {
                Logger.Log(ActivityLevel.Error, "Hardware", $"Error evaluando cambio de pantallas: {ex.Message}");
            }
        }, token);
    }

    private async Task RunPollFallbackLoopAsync(CancellationToken ct)
    {
        try
        {
            while (await _pollTimer.WaitForNextTickAsync(ct))
            {
                if (!Config.Settings.AutomationEnabled || ProfileApplier.IsApplying) continue;

                try
                {
                    bool triggered = await RuleEngine.EvaluateHardwareChangeAsync(Config, ct);
                    bool procTriggered = await ProcessRuleEngine.PollAsync(Config, ct);
                    if (triggered || procTriggered)
                    {
                        _dispatcher.TryEnqueue(() => RefreshDevices(includeModes: true));
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logger.Log(ActivityLevel.Warning, "Motor de Reglas", $"Error transitorio en vigilancia periódica: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // App shutting down
        }
    }

    private void NotifyStateChanged()
    {
        if (_dispatcher.HasThreadAccess)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _dispatcher.TryEnqueue(() => StateChanged?.Invoke(this, EventArgs.Empty));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _lifecycleCts.Cancel();
        lock (_debounceLock)
        {
            if (_debounceCts is not null)
            {
                try { _debounceCts.Cancel(); } catch { }
                _debounceCts.Dispose();
                _debounceCts = null;
            }
        }
        _pollTimer.Dispose();
        _xInputTimer.Dispose();
        _lifecycleCts.Dispose();
        DynamicAccent.Dispose();
        HostWindow.Dispose();
    }
}
