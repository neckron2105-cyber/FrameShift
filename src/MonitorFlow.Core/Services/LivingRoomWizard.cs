using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Asistente rápido para el escenario clásico: al encender la TV elegida se apagan los demás monitores y queda como
/// principal; al apagarla vuelven los monitores de trabajo.
/// </summary>
public static class LivingRoomWizard
{
    public static (DisplayProfile WorkProfile, DisplayProfile TvProfile, AutomationRule Rule) Build(
        IReadOnlyList<KnownMonitorRecord> monitors,
        string? livePrimaryMonitorId,
        KnownMonitorRecord tv,
        bool enableHdrOnTv,
        AudioDeviceInfo? tvAudio,
        AudioDeviceInfo? workAudio,
        string? appToLaunchOnTv)
    {
        var deskMonitors = monitors.Where(m => !SameId(m.MonitorId, tv.MonitorId)).ToList();
        string? primaryDeskId = (deskMonitors.FirstOrDefault(m => SameId(m.MonitorId, livePrimaryMonitorId))
            ?? deskMonitors.FirstOrDefault())?.MonitorId;

        var work = new DisplayProfile
        {
            Name = Lang.T("Modo Trabajo", "Work Mode"),
            Description = Lang.T("Monitores de escritorio activos y pantalla de sala desconectada",
                "Desktop monitors on and living room display disconnected"),
            IconGlyph = "\uE7F4",
            DefaultAudioDeviceId = workAudio?.Id,
            DefaultAudioDeviceName = workAudio?.Name
        };
        var living = new DisplayProfile
        {
            Name = Lang.T($"Modo {tv.FriendlyName}", $"{tv.FriendlyName} Mode"),
            Description = Lang.T("Solo pantalla de sala como principal, monitores de trabajo apagados (respeta resolución, Hz y escala de Windows)",
                "Living room display only, desktop monitors off (keeps the Windows resolution, Hz and scaling)"),
            IconGlyph = "\uE7F4",
            DefaultAudioDeviceId = tvAudio?.Id,
            DefaultAudioDeviceName = tvAudio?.Name
        };

        foreach (var monitor in monitors)
        {
            bool isTv = SameId(monitor.MonitorId, tv.MonitorId);
            work.Monitors.Add(Entry(monitor, enable: !isTv, primary: !isTv && SameId(monitor.MonitorId, primaryDeskId)));

            var tvEntry = Entry(monitor, enable: isTv, primary: isTv);
            if (isTv && enableHdrOnTv) tvEntry.HdrState = HdrAction.Enable;
            living.Monitors.Add(tvEntry);
        }

        if (!string.IsNullOrWhiteSpace(appToLaunchOnTv))
        {
            living.AppsToLaunch.Add(new AppLaunchAction { ExecutablePath = appToLaunchOnTv.Trim(), SkipIfAlreadyRunning = true });
        }

        var rule = new AutomationRule
        {
            Name = Lang.T($"Encender {tv.FriendlyName} → Modo Sala", $"{tv.FriendlyName} on → Living Room Mode"),
            IsEnabled = true,
            Priority = 1,
            TriggerMonitorId = tv.MonitorId,
            TriggerMonitorName = tv.FriendlyName,
            TriggerEdidManufactureId = tv.EdidManufactureId,
            TriggerEdidProductCodeId = tv.EdidProductCodeId,
            TriggerEvent = RuleTriggerEvent.MonitorConnected,
            TargetProfileId = living.Id,
            RevertMode = RuleRevertMode.ApplySpecificProfile,
            RevertProfileId = work.Id
        };

        return (work, living, rule);
    }

    private static bool SameId(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static MonitorProfileEntry Entry(KnownMonitorRecord monitor, bool enable, bool primary) => new()
    {
        MonitorId = monitor.MonitorId,
        MonitorFriendlyName = monitor.FriendlyName,
        EdidManufactureId = monitor.EdidManufactureId,
        EdidProductCodeId = monitor.EdidProductCodeId,
        Action = enable ? MonitorAction.Enable : MonitorAction.Disconnect,
        IsPrimary = primary
    };
}
