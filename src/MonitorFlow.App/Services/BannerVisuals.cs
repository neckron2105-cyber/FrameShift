using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace MonitorFlow.App.Services;

internal static class BannerVisuals
{
    internal static readonly Color Ice = Color.FromArgb(255, 105, 213, 255);
    internal static readonly Color Violet = Color.FromArgb(255, 184, 164, 255);
    internal static readonly Color Emerald = Color.FromArgb(255, 97, 237, 178);
    internal static readonly Color Amber = Color.FromArgb(255, 255, 190, 103);
    internal static readonly Color Coral = Color.FromArgb(255, 255, 128, 121);

    internal static Color Tint(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    internal static LinearGradientBrush Gradient(Color start, Color end) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 0.2),
        GradientStops =
        {
            new GradientStop { Color = start },
            new GradientStop { Color = end, Offset = 1 }
        }
    };

    internal static string VideoMode(int? width, int? height, double? hz, bool hdr)
    {
        var parts = new List<string>();
        if (width > 0 && height > 0)
        {
            parts.Add((width, height) switch
            {
                (3840, 2160) => "4K",
                (2560, 1440) => "QHD",
                (1920, 1080) => "1080p",
                _ => $"{width}×{height}"
            });
        }
        if (hz > 0) parts.Add($"{Math.Round(hz.Value)} Hz");
        if (hdr) parts.Add("HDR");
        return string.Join(" · ", parts);
    }

    internal static void Animate(Storyboard story, DependencyObject target, string property,
        double from, double to, int duration, bool exit = false)
    {
        var animation = new DoubleAnimation
        {
            From = from, To = to,
            Duration = TimeSpan.FromMilliseconds(duration),
            EasingFunction = new CubicEase { EasingMode = exit ? EasingMode.EaseIn : EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        story.Children.Add(animation);
    }

    internal static Storyboard? Transition(FrameworkElement element, double offset,
        bool horizontal = false, Action? onExit = null, ScaleTransform? check = null)
    {
        if (!new UISettings().AnimationsEnabled)
        {
            onExit?.Invoke();
            return null;
        }

        bool exit = onExit is not null;
        var story = new Storyboard();
        int duration = exit ? 200 : horizontal ? 180 : 220;
        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        Animate(story, element, "Opacity", exit ? 1 : 0, exit ? 0 : 1, duration, exit);
        Animate(story, slide, horizontal ? "X" : "Y", exit ? 0 : offset, exit ? offset : 0, duration, exit);
        if (check is not null) Animate(story, check, "ScaleX", 0, 1, 300);
        if (onExit is not null) story.Completed += (_, _) => onExit();
        story.Begin();
        return story;
    }
}
