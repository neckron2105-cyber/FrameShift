using System.Text.Json.Serialization;

namespace MonitorFlow.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuleTriggerEvent
{
    MonitorConnected,
    MonitorDisconnected
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuleRevertMode
{
    RestorePreviousProfile,
    ApplySpecificProfile,
    DoNothing
}

public sealed class AutomationRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = Lang.T("Nueva Regla", "New rule");
    public bool IsEnabled { get; set; } = true;
    public int Priority { get; set; } = 10;

    public string TriggerMonitorId { get; set; } = string.Empty;
    public string TriggerMonitorName { get; set; } = Lang.T("Seleccionar pantalla", "Select a display");
    public ushort TriggerEdidManufactureId { get; set; }
    public ushort TriggerEdidProductCodeId { get; set; }

    public RuleTriggerEvent TriggerEvent { get; set; } = RuleTriggerEvent.MonitorConnected;

    /// <summary>
    /// Perfil que se aplicará cuando se dispare la regla.
    /// </summary>
    public string TargetProfileId { get; set; } = string.Empty;

    /// <summary>
    /// Qué hacer cuando el monitor disparador se apague/desconecte (para reglas de tipo MonitorConnected).
    /// </summary>
    public RuleRevertMode RevertMode { get; set; } = RuleRevertMode.RestorePreviousProfile;

    /// <summary>
    /// Perfil específico a aplicar si RevertMode == ApplySpecificProfile.
    /// </summary>
    public string? RevertProfileId { get; set; }

    /// <summary>
    /// Retardo adicional opcional antes de ejecutar la regla (ms).
    /// </summary>
    public int DelayMs { get; set; }
}
