using System.Text.Json.Serialization;

namespace MonitorFlow.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GamepadShortcutMode
{
    Disabled,
    LbRbBackCombo,
    DoubleTapHome
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppThemeMode
{
    Dark,
    Light,
    System
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppLanguage
{
    System,
    Spanish,
    English
}

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;
    public AppSettings Settings { get; set; } = new();
    public XInputTriggerSettings XInputTrigger { get; set; } = new();
    public GamingModeSettings GamingMode { get; set; } = new();
    public List<DisplayProfile> Profiles { get; set; } = [];
    public List<AutomationRule> Rules { get; set; } = [];
    public List<ProcessTriggerRule> ProcessRules { get; set; } = [];

    /// <summary>
    /// Caché de monitores vistos anteriormente para poder crear reglas/perfiles incluso cuando la TV está apagada.
    /// </summary>
    public List<KnownMonitorRecord> KnownMonitors { get; set; } = [];
}

public sealed class XInputTriggerSettings
{
    public bool IsEnabled { get; set; }
    public string? TargetProfileId { get; set; }
    public bool AskConfirmation { get; set; } = true;
    public bool AllowGamepadConfirm { get; set; } = true;
    public int PromptTimeoutSeconds { get; set; } = 15;
    public bool RevertOnAllDisconnected { get; set; }
    public bool ProtectRevertInGames { get; set; } = true;
    public string? RevertProfileId { get; set; }
    public GamepadShortcutMode QuickSwitchShortcut { get; set; } = GamepadShortcutMode.LbRbBackCombo;
    public bool IgnoreShortcutInGames { get; set; } = true;
    public List<ControllerProfileAssignment> ControllerAssignments { get; set; } = [];
}

public sealed class ControllerProfileAssignment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ControllerId { get; set; } = string.Empty;
    public string ControllerName { get; set; } = string.Empty;
    public ushort VendorId { get; set; }
    public ushort ProductId { get; set; }
    public bool IsPlayStation { get; set; }
    public string TargetProfileId { get; set; } = string.Empty;
    public bool AutoSwitchWithoutPrompt { get; set; }
    public RuleRevertMode RevertMode { get; set; } = RuleRevertMode.RestorePreviousProfile;
    public string? RevertProfileId { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public sealed class GamingModeSettings
{
    public bool DetectSteamBigPicture { get; set; } = true;
    public bool DetectXboxGameMode { get; set; } = true;
    public bool UseConsoleStyleNotifications { get; set; } = true;
    public bool AutoSwitchProfile { get; set; }
    public string? TargetProfileId { get; set; }
    public bool RevertOnExit { get; set; } = true;
    public string? RevertProfileId { get; set; }
}

public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool AutomationEnabled { get; set; } = true;
    public bool PlaySounds { get; set; } = true;
    public bool UseWallpaperAccentColor { get; set; } = true;

    /// <summary>
    /// Cuando es true (predeterminado), bloquea globalmente cualquier sobrescritura de resolución, Hz, escala DPI o HDR.
    /// </summary>
    public bool ProtectWindowsDisplaySettings { get; set; } = true;

    /// <summary>
    /// Cuando es true (predeterminado), conectar o desconectar una pantalla sin regla automática
    /// no altera el perfil activo actual (mantiene activas/apagadas, pantalla principal y audio del perfil).
    /// </summary>
    public bool KeepActiveProfileOnHardwareChange { get; set; } = true;

    /// <summary>
    /// Guarda y restaura automáticamente las posiciones y tamaños de las ventanas abiertas por perfil.
    /// </summary>
    public bool RememberWindowPositions { get; set; } = true;

    /// <summary>
    /// Tema visual de la interfaz (Dark, Light o System).
    /// </summary>
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.Dark;

    /// <summary>
    /// Idioma de la interfaz (System, Spanish o English).
    /// </summary>
    public AppLanguage Language { get; set; } = AppLanguage.System;

    /// <summary>
    /// Atajo global de teclado para abrir el mismo selector flotante de perfiles que el control (ej. Ctrl + Alt + P).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public HotkeyBinding? QuickSwitchHotkey { get; set; } = new()
    {
        Modifiers = 3, // Ctrl + Alt
        VirtualKey = 0x50, // P
        DisplayText = "Ctrl + Alt + P"
    };

    public int DebounceMs { get; set; } = 1500;
    public int CooldownMs { get; set; } = 3000;
    public int PollFallbackSeconds { get; set; } = 3;
    public bool ShowNotifications { get; set; } = true;
}

public sealed class KnownMonitorRecord
{
    public string MonitorId { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public ushort EdidManufactureId { get; set; }
    public ushort EdidProductCodeId { get; set; }
    public string OutputTechnology { get; set; } = string.Empty;
    public DateTimeOffset LastSeenUtc { get; set; } = DateTimeOffset.UtcNow;
}

public enum ActivityLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed class ActivityLogEntry
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public ActivityLevel Level { get; init; } = ActivityLevel.Info;
    public string Category { get; init; } = Lang.T("Sistema", "System");
    public string Message { get; init; } = string.Empty;

    public string TimeText => Timestamp.ToString("HH:mm:ss");
}
