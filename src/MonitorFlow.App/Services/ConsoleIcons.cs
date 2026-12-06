using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace MonitorFlow.App.Services;

public enum ConsoleIconKind
{
    Monitors,
    Profiles,
    Rules,
    Activity,
    Settings,
    Controller,
    Audio,
    Capture,
    Refresh,
    Wizard,
    Keyboard,
    Palette,
    Power,
    WindowLayout,
    Shield,
    ConsoleMode,
    Bell,
    Folder,
    Plus
}

/// <summary>
/// Familia B — Console Solid Cutout: íconos vectoriales nativos para WinUI 3
/// construidos 100 % en PathGeometry/Shapes nativos (sin XamlReader), con acento dinámico sincronizado al tema/fondo.
/// </summary>
public static class ConsoleIcons
{
    public static UIElement Create(ConsoleIconKind kind, double size = 18, bool monochromeOnAccent = false)
    {
        var primary = monochromeOnAccent
            ? new SolidColorBrush(Color.FromArgb(255, 11, 13, 17))
            : GetBrush("GraphitePrimaryTextBrush", Color.FromArgb(255, 243, 244, 246));

        var accent = monochromeOnAccent
            ? new SolidColorBrush(Color.FromArgb(255, 11, 13, 17))
            : GetBrush("DynamicAccentBrush", Color.FromArgb(255, 56, 189, 248));

        var cutout = monochromeOnAccent
            ? GetBrush("DynamicAccentBrush", Color.FromArgb(255, 56, 189, 248))
            : GetBrush("GraphiteHeaderBrush", Color.FromArgb(255, 14, 17, 23));

        var muted = monochromeOnAccent
            ? new SolidColorBrush(Color.FromArgb(140, 11, 13, 17))
            : GetBrush("GraphiteMutedTextBrush", Color.FromArgb(255, 139, 148, 166));

        var canvas = new Canvas { Width = 24, Height = 24 };

        switch (kind)
        {
            case ConsoleIconKind.Monitors:
                AddRect(canvas, 2.5, 4, 19, 13, 2.5, primary);
                AddRect(canvas, 5, 6.5, 14, 8, 1.0, cutout);
                AddRect(canvas, 14.5, 8, 3.0, 5.0, 0.8, accent);
                AddRect(canvas, 8.5, 18.5, 7, 2.0, 1.0, primary);
                break;

            case ConsoleIconKind.Profiles:
                AddRect(canvas, 3, 4, 11, 16, 2.2, accent);
                AddRect(canvas, 16, 4, 5, 7, 1.5, muted, 0.65);
                AddRect(canvas, 16, 13, 5, 7, 1.5, primary, 0.88);
                break;

            case ConsoleIconKind.Rules:
                AddPolyline(canvas, [new(4, 6.5), new(11.5, 6.5), new(15.8, 12), new(19, 12)], primary, 2.3);
                AddPolyline(canvas, [new(4, 17.5), new(11.5, 17.5), new(15.8, 12), new(19, 12)], accent, 2.3);
                AddCircle(canvas, 18.8, 12.0, 3.0, accent);
                break;

            case ConsoleIconKind.Activity:
                AddRect(canvas, 3, 5, 3.5, 3.5, 1.0, accent);
                AddRect(canvas, 8.8, 5.5, 12.2, 2.5, 1.2, primary);
                AddRect(canvas, 3, 10.5, 3.5, 3.5, 1.0, muted, 0.65);
                AddRect(canvas, 8.8, 11.0, 9.2, 2.5, 1.2, primary, 0.72);
                AddRect(canvas, 3, 16.0, 3.5, 3.5, 1.0, muted, 0.65);
                AddRect(canvas, 8.8, 16.5, 11.0, 2.5, 1.2, primary, 0.50);
                break;

            case ConsoleIconKind.Settings:
                AddRect(canvas, 3, 5, 18, 6, 3.0, accent);
                AddCircle(canvas, 17.5, 8.0, 2.0, cutout);
                AddRect(canvas, 3, 13, 18, 6, 3.0, muted, 0.42);
                AddCircle(canvas, 6.5, 16.0, 2.0, primary);
                break;

            case ConsoleIconKind.Controller:
                AddRect(canvas, 2.2, 6.4, 19.6, 11.2, 5.4, primary);
                AddRect(canvas, 5.8, 10.7, 4.0, 1.7, 0.6, cutout);
                AddRect(canvas, 6.95, 9.55, 1.7, 4.0, 0.6, cutout);
                AddCircle(canvas, 15.6, 10.4, 1.3, accent);
                AddCircle(canvas, 17.6, 12.8, 1.3, cutout);
                break;

            case ConsoleIconKind.Audio:
                AddRect(canvas, 4.0, 10.0, 2.8, 8.0, 1.2, muted, 0.72);
                AddRect(canvas, 8.6, 6.0, 2.8, 12.0, 1.2, accent);
                AddRect(canvas, 13.2, 8.5, 2.8, 9.5, 1.2, primary);
                AddRect(canvas, 17.8, 4.5, 2.8, 13.5, 1.2, accent);
                break;

            case ConsoleIconKind.Capture:
                AddRect(canvas, 3, 5, 18, 14, 2.6, primary);
                AddRect(canvas, 5.5, 7.5, 13, 9, 1.2, cutout);
                AddCircle(canvas, 12, 12, 2.8, accent);
                break;

            case ConsoleIconKind.Refresh:
                AddArc(canvas, new(18.5, 9.5), new(6.2, 8.0), 6.8, SweepDirection.Counterclockwise, primary, 2.3);
                AddArc(canvas, new(5.5, 14.5), new(17.8, 16.0), 6.8, SweepDirection.Counterclockwise, accent, 2.3);
                AddPolygon(canvas, [new(19.6, 5.4), new(19.6, 10.8), new(14.2, 10.8)], primary);
                AddPolygon(canvas, [new(4.4, 18.6), new(4.4, 13.2), new(9.8, 13.2)], accent);
                break;

            case ConsoleIconKind.Wizard:
                AddRect(canvas, 2.5, 5.5, 15, 11, 2.2, primary);
                AddRect(canvas, 4.8, 7.8, 10.4, 6.4, 1.0, cutout);
                AddRect(canvas, 7.2, 18.0, 5.6, 1.8, 0.9, muted);
                AddPolygon(canvas, [
                    new(18.5, 3.0), new(19.6, 6.4), new(23.0, 7.5), new(19.6, 8.6),
                    new(18.5, 12.0), new(17.4, 8.6), new(14.0, 7.5), new(17.4, 6.4)
                ], accent);
                break;

            case ConsoleIconKind.Keyboard:
                AddRect(canvas, 2.5, 6.5, 19, 11, 2.2, primary);
                AddRect(canvas, 5.0, 9.0, 2.4, 2.2, 0.5, cutout);
                AddRect(canvas, 8.6, 9.0, 2.4, 2.2, 0.5, cutout);
                AddRect(canvas, 12.2, 9.0, 2.4, 2.2, 0.5, cutout);
                AddRect(canvas, 15.8, 9.0, 3.2, 2.2, 0.5, accent);
                AddRect(canvas, 6.5, 13.0, 11.0, 2.2, 0.6, cutout);
                break;

            case ConsoleIconKind.Palette:
                AddRect(canvas, 3.5, 4.0, 7.5, 7.5, 2.0, accent);
                AddRect(canvas, 13.0, 4.0, 7.5, 7.5, 2.0, primary, 0.82);
                AddRect(canvas, 3.5, 13.0, 7.5, 7.5, 2.0, muted, 0.55);
                AddRect(canvas, 13.0, 13.0, 7.5, 7.5, 2.0, primary, 0.35);
                break;

            case ConsoleIconKind.Power:
                AddArc(canvas, new(7.6, 6.8), new(16.4, 6.8), 7.2, SweepDirection.Counterclockwise, primary, 2.4, isLargeArc: true);
                AddRect(canvas, 10.8, 3.2, 2.4, 8.4, 1.2, accent);
                break;

            case ConsoleIconKind.WindowLayout:
                AddRect(canvas, 3, 4.5, 18, 15, 2.2, primary);
                AddRect(canvas, 5.2, 9.0, 6.0, 8.2, 1.0, cutout);
                AddRect(canvas, 12.8, 9.0, 6.0, 8.2, 1.0, cutout);
                AddRect(canvas, 5.2, 6.2, 5.2, 1.6, 0.8, accent);
                break;

            case ConsoleIconKind.Shield:
                AddPolygon(canvas, [new(12, 3.0), new(20, 6.0), new(20, 12.5), new(16.5, 18.2), new(12, 21.0), new(7.5, 18.2), new(4, 12.5), new(4, 6.0)], primary);
                AddPolygon(canvas, [new(12, 6.0), new(17.2, 8.0), new(17.2, 12.3), new(14.8, 16.2), new(12, 18.0)], accent);
                break;

            case ConsoleIconKind.ConsoleMode:
                AddRect(canvas, 2.5, 5.0, 19, 14, 2.6, primary);
                AddRect(canvas, 6.0, 7.5, 12.0, 9.0, 1.2, cutout);
                AddRect(canvas, 3.6, 9.0, 1.4, 6.0, 0.7, accent);
                AddRect(canvas, 19.0, 9.0, 1.4, 6.0, 0.7, accent);
                break;

            case ConsoleIconKind.Bell:
                AddRect(canvas, 3, 6, 18, 10, 5.0, primary);
                AddRect(canvas, 6, 9, 8.5, 4, 2.0, cutout);
                AddCircle(canvas, 16.8, 11.0, 2.1, accent);
                break;

            case ConsoleIconKind.Folder:
                AddRect(canvas, 3.0, 4.5, 8.2, 5.0, 1.6, primary);
                AddRect(canvas, 3.0, 6.8, 18.0, 12.7, 2.0, primary);
                AddRect(canvas, 5.5, 11.0, 13.0, 2.2, 1.0, accent);
                break;

            case ConsoleIconKind.Plus:
                AddRect(canvas, 10.7, 4.5, 2.6, 15.0, 1.2, primary);
                AddRect(canvas, 4.5, 10.7, 15.0, 2.6, 1.2, accent);
                break;
        }

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = canvas
        };
    }

    public static ConsoleIconKind? TryFromGlyph(string? glyph) => glyph switch
    {
        "\uE7F4" => ConsoleIconKind.Monitors,
        "\uE81E" => ConsoleIconKind.Profiles,
        "\uE945" => ConsoleIconKind.Rules,
        "\uE81C" => ConsoleIconKind.Activity,
        "\uE713" => ConsoleIconKind.Settings,
        "\uE7FC" => ConsoleIconKind.Controller,
        "\uE767" => ConsoleIconKind.Audio,
        "\uE722" => ConsoleIconKind.Capture,
        "\uE72C" => ConsoleIconKind.Refresh,
        "\uE765" => ConsoleIconKind.Keyboard,
        "\uE790" => ConsoleIconKind.Palette,
        "\uE7E8" => ConsoleIconKind.Power,
        "\uE737" => ConsoleIconKind.WindowLayout,
        "\uE72E" => ConsoleIconKind.Shield,
        "\uEA8F" => ConsoleIconKind.Bell,
        "\uE8B7" => ConsoleIconKind.Folder,
        "\uE710" => ConsoleIconKind.Plus,
        _ => null
    };

    private static Brush GetBrush(string key, Color fallback)
    {
        if (Application.Current?.Resources.TryGetValue(key, out object? val) == true && val is Brush b)
        {
            return b;
        }
        return new SolidColorBrush(fallback);
    }

    private static void AddRect(Canvas canvas, double x, double y, double w, double h, double radius, Brush fill, double opacity = 1.0)
    {
        var rect = new Rectangle
        {
            Width = w,
            Height = h,
            RadiusX = radius,
            RadiusY = radius,
            Fill = fill,
            Opacity = opacity
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        canvas.Children.Add(rect);
    }

    private static void AddCircle(Canvas canvas, double cx, double cy, double r, Brush fill, double opacity = 1.0)
    {
        var el = new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Fill = fill,
            Opacity = opacity
        };
        Canvas.SetLeft(el, cx - r);
        Canvas.SetTop(el, cy - r);
        canvas.Children.Add(el);
    }

    private static void AddPolyline(Canvas canvas, Point[] pts, Brush stroke, double thickness)
    {
        var poly = new Polyline
        {
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        foreach (var pt in pts) poly.Points.Add(pt);
        canvas.Children.Add(poly);
    }

    private static void AddPolygon(Canvas canvas, Point[] pts, Brush fill, double opacity = 1.0)
    {
        var poly = new Polygon
        {
            Fill = fill,
            Opacity = opacity
        };
        foreach (var pt in pts) poly.Points.Add(pt);
        canvas.Children.Add(poly);
    }

    private static void AddArc(Canvas canvas, Point start, Point end, double radius, SweepDirection dir, Brush stroke, double thickness, bool isLargeArc = false)
    {
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            SweepDirection = dir,
            IsLargeArc = isLargeArc
        });
        var geom = new PathGeometry();
        geom.Figures.Add(fig);
        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geom,
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
    }
}
