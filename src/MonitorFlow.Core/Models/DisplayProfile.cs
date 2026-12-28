using System.Text.Json.Serialization;

namespace MonitorFlow.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MonitorAction
{
    Enable,
    Disconnect,
    Ignore
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HdrAction
{
    Ignore,
    Enable,
    Disable
}

public sealed class DisplayProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = Lang.T("Nuevo Perfil", "New profile");
    public string Description { get; set; } = string.Empty;
    public string IconGlyph { get; set; } = "\uE7F4"; // TVMonitor

    public List<MonitorProfileEntry> Monitors { get; set; } = [];

    public string? DefaultAudioDeviceId { get; set; }
    public string? DefaultAudioDeviceName { get; set; }

    public List<AppLaunchAction> AppsToLaunch { get; set; } = [];
    public List<AppCloseAction> AppsToClose { get; set; } = [];

    public HotkeyBinding? Hotkey { get; set; }

    public DisplayProfile Clone(string? newName = null)
    {
        return new DisplayProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = newName ?? $"{Name} (Copia)",
            Description = Description,
            IconGlyph = IconGlyph,
            DefaultAudioDeviceId = DefaultAudioDeviceId,
            DefaultAudioDeviceName = DefaultAudioDeviceName,
            Hotkey = Hotkey is null ? null : new HotkeyBinding
            {
                Modifiers = Hotkey.Modifiers,
                VirtualKey = Hotkey.VirtualKey,
                DisplayText = Hotkey.DisplayText
            },
            Monitors = Monitors.Select(m => new MonitorProfileEntry
            {
                MonitorId = m.MonitorId,
                MonitorFriendlyName = m.MonitorFriendlyName,
                EdidManufactureId = m.EdidManufactureId,
                EdidProductCodeId = m.EdidProductCodeId,
                Action = m.Action,
                IsPrimary = m.IsPrimary,
                OverrideDisplaySettings = m.OverrideDisplaySettings,
                Width = m.Width,
                Height = m.Height,
                RefreshRateHz = m.RefreshRateHz,
                RefreshRateNumerator = m.RefreshRateNumerator,
                RefreshRateDenominator = m.RefreshRateDenominator,
                PositionX = m.PositionX,
                PositionY = m.PositionY,
                DpiScalePercent = m.DpiScalePercent,
                Rotation = m.Rotation,
                HdrState = m.HdrState,
                HdrColorProfileName = m.HdrColorProfileName
            }).ToList(),
            AppsToLaunch = AppsToLaunch.Select(a => new AppLaunchAction
            {
                ExecutablePath = a.ExecutablePath,
                Arguments = a.Arguments,
                SkipIfAlreadyRunning = a.SkipIfAlreadyRunning,
                Enabled = a.Enabled
            }).ToList(),
            AppsToClose = AppsToClose.Select(a => new AppCloseAction
            {
                ProcessName = a.ProcessName,
                ForceKill = a.ForceKill,
                Enabled = a.Enabled
            }).ToList()
        };
    }
}

public sealed class MonitorProfileEntry
{
    public string MonitorId { get; set; } = string.Empty;
    public string MonitorFriendlyName { get; set; } = "Monitor";
    public ushort EdidManufactureId { get; set; }
    public ushort EdidProductCodeId { get; set; }

    public MonitorAction Action { get; set; } = MonitorAction.Enable;
    public bool IsPrimary { get; set; }

    /// <summary>
    /// Cuando es false (predeterminado), MonitorFlow NO modifica resolución, Hz, escala DPI ni posición:
    /// respeta la configuración guardada en Windows.
    /// </summary>
    public bool OverrideDisplaySettings { get; set; }

    public int? Width { get; set; }
    public int? Height { get; set; }
    public double? RefreshRateHz { get; set; }
    public uint? RefreshRateNumerator { get; set; }
    public uint? RefreshRateDenominator { get; set; }

    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public int? DpiScalePercent { get; set; }
    public int? Rotation { get; set; }

    public HdrAction HdrState { get; set; } = HdrAction.Ignore;

    /// <summary>
    /// Nombre del perfil ICC/ICM calibrado de Windows HDR a aplicar (null = no cambiar).
    /// </summary>
    public string? HdrColorProfileName { get; set; }
}

public sealed class AppLaunchAction
{
    public string ExecutablePath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public bool SkipIfAlreadyRunning { get; set; } = true;
    public bool Enabled { get; set; } = true;
}

public sealed class AppCloseAction
{
    public string ProcessName { get; set; } = string.Empty;
    public bool ForceKill { get; set; }
    public bool Enabled { get; set; } = true;
}

public sealed class HotkeyBinding
{
    /// <summary>
    /// Win32 MOD_* bitmask (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8).
    /// </summary>
    public uint Modifiers { get; set; }

    /// <summary>
    /// Win32 Virtual-Key code.
    /// </summary>
    public uint VirtualKey { get; set; }

    public string DisplayText { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsValid => VirtualKey != 0 && Modifiers != 0;
}
