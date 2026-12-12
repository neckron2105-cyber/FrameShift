using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public sealed record OperationResult(bool Success, string Message);

public interface IDisplayService
{
    IReadOnlyList<MonitorInfo> GetMonitors(bool includeModes = true);
    OperationResult ApplyDisplayConfiguration(IReadOnlyList<MonitorProfileEntry> entries);
    OperationResult SetDpiScale(MonitorInfo monitor, int scalePercent);
    DisplayProfile CaptureCurrentProfile(
        string name,
        string? currentAudioId = null,
        string? currentAudioName = null,
        bool includeModeAndHdrOverrides = false);
}

public interface IHdrService
{
    (bool Supported, bool Enabled) GetHdrStatus(uint adapterLuidLow, int adapterLuidHigh, uint targetId);
    OperationResult SetHdrState(MonitorInfo monitor, bool enable);
}

public interface IAudioService
{
    IReadOnlyList<AudioDeviceInfo> GetPlaybackDevices();
    AudioDeviceInfo? GetDefaultPlaybackDevice();
    Task<OperationResult> SetDefaultPlaybackDeviceAsync(string deviceIdOrName, int retryTimeoutMs = 4500, CancellationToken ct = default);
}

public interface IAppActionService
{
    Task<OperationResult> ExecuteLaunchActionsAsync(IReadOnlyList<AppLaunchAction> actions, CancellationToken ct = default);
    Task<OperationResult> ExecuteCloseActionsAsync(IReadOnlyList<AppCloseAction> actions, CancellationToken ct = default);
}

public interface IConfigStore
{
    string ConfigFilePath { get; }
    bool LastLoadFailed { get; }
    string? LastLoadError { get; }
    int LastImportedDisabledAppActionCount { get; }
    AppConfig Load();
    void Save(AppConfig config);
    void Save(AppConfig config, bool updateBackup);
    void ExportTo(AppConfig config, string destinationPath);
    AppConfig ParseAndValidateImport(string sourcePath);
    AppConfig ImportFrom(string sourcePath);
}

public interface IStartupService
{
    bool IsEnabled();
    void SetEnabled(bool enabled, string executablePath);
    void UpgradeAndSyncIfEnabled(string executablePath);
}

public interface IActivityLogger
{
    event EventHandler<ActivityLogEntry>? EntryAdded;
    IReadOnlyList<ActivityLogEntry> GetEntries();
    void Log(ActivityLevel level, string category, string message);
    void Clear();
}

public interface IProcessService
{
    IReadOnlySet<string> GetRunningProcessNames();
    IReadOnlyList<string> GetRunningUserAppNames();
}

public interface IWindowLayoutService
{
    int CaptureLayout(string profileKey);
    int RestoreLayout(string profileKey);
    bool HasSavedLayout(string profileKey);
}
