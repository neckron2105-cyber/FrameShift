using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

/// <summary>
/// Construye las listas de pantallas que la interfaz envía a <see cref="IDisplayService.ApplyDisplayConfiguration"/>.
/// </summary>
public static class MonitorEntries
{
    /// <summary>Estado actual de una pantalla, sin forzar resolución, Hz ni HDR.</summary>
    public static MonitorProfileEntry FromLive(MonitorInfo monitor) => new()
    {
        MonitorId = monitor.MonitorId,
        MonitorFriendlyName = monitor.FriendlyName,
        EdidManufactureId = monitor.EdidManufactureId,
        EdidProductCodeId = monitor.EdidProductCodeId,
        Action = monitor.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
        IsPrimary = monitor.IsPrimary
    };

    /// <summary>Estado actual, pero encendiendo o apagando <paramref name="target"/>.</summary>
    public static List<MonitorProfileEntry> WithToggled(IReadOnlyList<MonitorInfo> monitors, MonitorInfo target) =>
        monitors.Select(m =>
        {
            var entry = FromLive(m);
            if (ReferenceEquals(m, target))
            {
                entry.Action = target.IsActive ? MonitorAction.Disconnect : MonitorAction.Enable;
                entry.IsPrimary = m.IsPrimary && !target.IsActive;
            }
            return entry;
        }).ToList();

    /// <summary>Estado actual, pero con <paramref name="target"/> como pantalla principal.</summary>
    public static List<MonitorProfileEntry> WithPrimary(IReadOnlyList<MonitorInfo> monitors, MonitorInfo target) =>
        monitors.Select(m =>
        {
            var entry = FromLive(m);
            entry.IsPrimary = ReferenceEquals(m, target);
            return entry;
        }).ToList();

    /// <summary>Estado actual con posiciones, forzando el modo de vídeo solo en <paramref name="target"/>.</summary>
    public static List<MonitorProfileEntry> WithMode(
        IReadOnlyList<MonitorInfo> monitors, MonitorInfo target, int width, int height, uint numerator, uint denominator) =>
        monitors.Select(m =>
        {
            var entry = FromLive(m);
            entry.PositionX = m.PositionX;
            entry.PositionY = m.PositionY;
            if (ReferenceEquals(m, target))
            {
                entry.OverrideDisplaySettings = true;
                entry.Width = width;
                entry.Height = height;
                entry.RefreshRateNumerator = numerator;
                entry.RefreshRateDenominator = denominator;
            }
            return entry;
        }).ToList();

    /// <summary>
    /// Pantallas recién capturadas más las guardadas que ahora no están presentes (ej. la TV apagada).
    /// </summary>
    public static List<MonitorProfileEntry> MergeKeepingOffline(
        IEnumerable<MonitorProfileEntry> live, IEnumerable<MonitorProfileEntry> saved)
    {
        var merged = live.ToList();
        foreach (var existing in saved)
        {
            bool present = merged.Any(m =>
                string.Equals(m.MonitorId, existing.MonitorId, StringComparison.OrdinalIgnoreCase) ||
                (m.EdidManufactureId != 0 && m.EdidManufactureId == existing.EdidManufactureId && m.EdidProductCodeId == existing.EdidProductCodeId));

            if (!present) merged.Add(existing);
        }
        return merged;
    }

    /// <summary>
    /// Convierte los valores del editor de perfiles. Los campos vacíos llegan como NaN; los que quedan fuera de rango no se fuerzan.
    /// </summary>
    public static MonitorProfileEntry FromEditor(
        MonitorProfileEntry source,
        MonitorAction action,
        bool isPrimary,
        HdrAction hdr,
        string? hdrColorProfile,
        bool overrideMode,
        double width,
        double height,
        double refreshRateHz,
        double dpiPercent,
        double positionX,
        double positionY)
    {
        bool disconnect = action == MonitorAction.Disconnect;
        double? hz = overrideMode && refreshRateHz >= 23 ? Math.Round(refreshRateHz, 2) : null;

        return new MonitorProfileEntry
        {
            MonitorId = source.MonitorId,
            MonitorFriendlyName = source.MonitorFriendlyName,
            EdidManufactureId = source.EdidManufactureId,
            EdidProductCodeId = source.EdidProductCodeId,
            Action = action,
            IsPrimary = isPrimary && !disconnect,
            OverrideDisplaySettings = overrideMode,
            Width = IntAtLeast(width, 640),
            Height = IntAtLeast(height, 480),
            RefreshRateHz = hz,
            RefreshRateNumerator = hz is > 0 ? (uint)Math.Round(hz.Value * 1000) : null,
            RefreshRateDenominator = hz is > 0 ? 1000u : null,
            DpiScalePercent = IntAtLeast(dpiPercent, 100),
            PositionX = IntAtLeast(positionX, double.NegativeInfinity) ?? 0,
            PositionY = IntAtLeast(positionY, double.NegativeInfinity) ?? 0,
            Rotation = overrideMode ? source.Rotation : null, // the editor has no field for it
            HdrState = disconnect ? HdrAction.Ignore : hdr,
            HdrColorProfileName = !disconnect && hdr == HdrAction.Enable ? hdrColorProfile : null
        };

        // NaN never passes the comparison
        int? IntAtLeast(double value, double minimum) =>
            overrideMode && value >= minimum ? (int)Math.Round(value) : null;
    }
}
