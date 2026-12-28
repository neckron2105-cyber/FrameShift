using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

public static class ControllerAssignments
{
    /// <summary>
    /// Asigna un perfil a un control físico. Si ese control ya tenía asignación se reutiliza, para no crear duplicados.
    /// </summary>
    public static ControllerProfileAssignment Assign(
        List<ControllerProfileAssignment> assignments,
        ControllerDeviceInfo controller,
        string? nickname,
        string targetProfileId,
        bool autoSwitch,
        RuleRevertMode revertMode,
        string? revertProfileId)
    {
        var assignment = assignments.FirstOrDefault(a =>
            string.Equals(a.ControllerId, controller.DeviceId, StringComparison.OrdinalIgnoreCase));
        if (assignment is null)
        {
            assignment = new ControllerProfileAssignment { ControllerId = controller.DeviceId };
            assignments.Add(assignment);
        }

        assignment.VendorId = controller.VendorId;
        assignment.ProductId = controller.ProductId;
        assignment.IsPlayStation = controller.GlyphStyle == ControllerGlyphStyle.PlayStation;
        assignment.IsEnabled = true;
        Update(assignment, string.IsNullOrWhiteSpace(nickname) ? controller.DisplayName : nickname,
            targetProfileId, autoSwitch, revertMode, revertProfileId);
        return assignment;
    }

    /// <summary>Cambia una asignación existente; sin nombre nuevo conserva el que tenía.</summary>
    public static void Update(
        ControllerProfileAssignment assignment,
        string? nickname,
        string targetProfileId,
        bool autoSwitch,
        RuleRevertMode revertMode,
        string? revertProfileId)
    {
        if (!string.IsNullOrWhiteSpace(nickname)) assignment.ControllerName = nickname.Trim();
        assignment.TargetProfileId = targetProfileId;
        assignment.AutoSwitchWithoutPrompt = autoSwitch;
        assignment.RevertMode = revertMode;
        assignment.RevertProfileId = revertProfileId;
    }
}
