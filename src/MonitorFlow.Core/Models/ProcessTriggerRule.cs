namespace MonitorFlow.Core.Models;

/// <summary>
/// Regla que cambia automáticamente a un perfil al detectar que una aplicación o juego se abre,
/// y opcionalmente revierte al cerrarse.
/// </summary>
public sealed class ProcessTriggerRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = Lang.T("Regla por aplicación", "App rule");
    public bool IsEnabled { get; set; } = true;
    public int Priority { get; set; } = 10;

    /// <summary>
    /// Nombre del proceso sin extensión .exe (ej. "cyberpunk2077", "playnite.fullscreenapp").
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;

    public string TargetProfileId { get; set; } = string.Empty;
    public RuleRevertMode RevertMode { get; set; } = RuleRevertMode.RestorePreviousProfile;
    public string? RevertProfileId { get; set; }
}
