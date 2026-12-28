using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Orden de las opciones "al terminar" en las listas de la interfaz: restaurar, aplicar otro perfil, no hacer nada.
/// </summary>
public static class RevertModeOptions
{
    public static int ToIndex(RuleRevertMode? mode) => mode switch
    {
        RuleRevertMode.ApplySpecificProfile => 1,
        RuleRevertMode.DoNothing => 2,
        _ => 0
    };

    public static RuleRevertMode FromIndex(int index) => index switch
    {
        1 => RuleRevertMode.ApplySpecificProfile,
        2 => RuleRevertMode.DoNothing,
        _ => RuleRevertMode.RestorePreviousProfile
    };
}
