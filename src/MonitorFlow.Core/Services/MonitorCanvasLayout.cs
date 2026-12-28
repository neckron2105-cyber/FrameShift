using MonitorFlow.Core.Models;

namespace MonitorFlow.Core.Services;

/// <summary>Rectángulo de una pantalla en el mapa de topología, en píxeles del lienzo.</summary>
public readonly record struct MonitorTile(MonitorInfo Monitor, int Index, double X, double Y, double Width, double Height);

/// <summary>
/// Coloca las pantallas en el mapa: las activas en su posición real y las que están en reposo, en fila a la derecha.
/// </summary>
public static class MonitorCanvasLayout
{
    private const double PadX = 28;
    private const double PadTop = 16;
    private const double PadBottom = 26;

    public static IReadOnlyList<MonitorTile> Arrange(IReadOnlyList<MonitorInfo> monitors, double canvasWidth, double canvasHeight)
    {
        // Windows coordinates first
        var items = new List<MonitorTile>();
        foreach (var m in monitors.Where(m => m.IsActive && m.Width > 0 && m.Height > 0))
        {
            items.Add(new(m, items.Count + 1, m.PositionX, m.PositionY, m.Width, m.Height));
        }

        double standbyX = items.Count > 0 ? items.Max(i => i.X + i.Width) + 360 : 0;
        foreach (var m in monitors.Where(m => !m.IsActive && m.IsAvailable))
        {
            double w = m.Width > 0 ? m.Width : 2560;
            double h = m.Height > 0 ? m.Height : 1440;
            items.Add(new(m, items.Count + 1, standbyX, 0, w, h));
            standbyX += w + 240;
        }

        if (items.Count == 0) return items;

        double minX = items.Min(i => i.X);
        double minY = items.Min(i => i.Y);
        double totalW = Math.Max(1, items.Max(i => i.X + i.Width) - minX);
        double totalH = Math.Max(1, items.Max(i => i.Y + i.Height) - minY);

        double scale = Math.Min((canvasWidth - PadX * 2) / totalW, (canvasHeight - PadTop - PadBottom) / totalH);
        double offsetX = (canvasWidth - totalW * scale) / 2.0;
        double offsetY = PadTop + (canvasHeight - PadTop - PadBottom - totalH * scale) / 2.0;

        // A minimum size keeps the texts of small or distant displays readable
        return items.Select(i => i with
        {
            X = offsetX + (i.X - minX) * scale,
            Y = offsetY + (i.Y - minY) * scale,
            Width = Math.Max(128, i.Width * scale - 8),
            Height = Math.Max(74, i.Height * scale - 8)
        }).ToList();
    }
}
