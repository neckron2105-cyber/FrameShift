using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Services;
using Windows.Foundation;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class MonitorsPage
{
    private void MonitorCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderCanvas();
    }

    private void RenderCanvas()
    {
        MonitorCanvas.Children.Clear();
        double canvasW = MonitorCanvas.ActualWidth;
        double canvasH = MonitorCanvas.ActualHeight;
        if (canvasW <= 20 || canvasH <= 20) return;

        // Strictly clip canvas drawing to its live bounds so fast resizing never bleeds outside
        MonitorCanvas.Clip = new RectangleGeometry
        {
            Rect = new Rect(0, 0, canvasW, canvasH)
        };

        bool isLight = App.Controller.ThemeService.IsLightTheme;
        var gridBrush = (Brush)Application.Current.Resources["GraphiteGridLineBrush"];
        const double step = 28;
        for (double gx = step; gx < canvasW; gx += step)
        {
            MonitorCanvas.Children.Add(new Line
            {
                X1 = gx, Y1 = 0, X2 = gx, Y2 = canvasH,
                Stroke = gridBrush,
                StrokeThickness = 1
            });
        }
        for (double gy = step; gy < canvasH; gy += step)
        {
            MonitorCanvas.Children.Add(new Line
            {
                X1 = 0, Y1 = gy, X2 = canvasW, Y2 = gy,
                Stroke = gridBrush,
                StrokeThickness = 1
            });
        }

        if (_monitors.Count == 0) return;

        var palette = App.Controller.DynamicAccent.CurrentPalette;

        foreach (var (mon, idx, rx, ry, rw, rh) in MonitorCanvasLayout.Arrange(_monitors, canvasW, canvasH))
        {
            bool isSelected = string.Equals(_selectedMonitorId, mon.MonitorId, StringComparison.OrdinalIgnoreCase);

            // Subtle monitor stand silhouette under display frame
            double standNeckW = Math.Max(10, Math.Min(18, rw * 0.08));
            double standNeckH = 8;
            double standBaseW = Math.Max(42, Math.Min(78, rw * 0.34));

            var standBrush = new SolidColorBrush(mon.IsActive
                ? (isLight ? Color.FromArgb(255, 148, 163, 184) : Color.FromArgb(255, 42, 49, 62))
                : (isLight ? Color.FromArgb(140, 186, 196, 210) : Color.FromArgb(140, 32, 37, 46)));

            var neck = new Rectangle { Width = standNeckW, Height = standNeckH, Fill = standBrush };
            Canvas.SetLeft(neck, rx + (rw - standNeckW) / 2.0);
            Canvas.SetTop(neck, ry + rh);
            MonitorCanvas.Children.Add(neck);

            var standBase = new Rectangle { Width = standBaseW, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = standBrush };
            Canvas.SetLeft(standBase, rx + (rw - standBaseW) / 2.0);
            Canvas.SetTop(standBase, ry + rh + standNeckH);
            MonitorCanvas.Children.Add(standBase);

            // Ambient glow behind primary / selected monitor
            if (mon.IsPrimary || isSelected)
            {
                var glow = new Border
                {
                    Width = rw + 8,
                    Height = rh + 8,
                    CornerRadius = new CornerRadius(9),
                    Background = new SolidColorBrush(Color.FromArgb(isLight ? (byte)22 : (byte)28, palette.Accent.R, palette.Accent.G, palette.Accent.B))
                };
                Canvas.SetLeft(glow, rx - 4);
                Canvas.SetTop(glow, ry - 4);
                MonitorCanvas.Children.Add(glow);
            }

            // Screen glass gradient (calibrated for both Light & Dark!)
            Brush screenFill;
            if (mon.IsPrimary)
            {
                var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                if (isLight)
                {
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(46, palette.Accent.R, palette.Accent.G, palette.Accent.B), Offset = 0.0 });
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 255, 255, 255), Offset = 0.85 });
                }
                else
                {
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(72, palette.Accent.R, palette.Accent.G, palette.Accent.B), Offset = 0.0 });
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 19, 25, 36), Offset = 0.72 });
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 14, 18, 26), Offset = 1.0 });
                }
                screenFill = grad;
            }
            else if (mon.IsActive)
            {
                var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                if (isLight)
                {
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 255, 255, 255), Offset = 0.0 });
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 241, 245, 249), Offset = 1.0 });
                }
                else
                {
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 29, 34, 44), Offset = 0.0 });
                    grad.GradientStops.Add(new GradientStop { Color = Color.FromArgb(255, 18, 22, 29), Offset = 1.0 });
                }
                screenFill = grad;
            }
            else
            {
                screenFill = new SolidColorBrush(isLight
                    ? Color.FromArgb(220, 244, 247, 251)
                    : Color.FromArgb(225, 15, 18, 24));
            }

            var frame = new Border
            {
                Width = rw,
                Height = rh,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(mon.IsPrimary || isSelected ? 1.75 : 1.0),
                BorderBrush = new SolidColorBrush(mon.IsPrimary || isSelected
                    ? palette.Accent
                    : mon.IsActive
                        ? (isLight ? Color.FromArgb(255, 148, 163, 184) : Color.FromArgb(255, 58, 67, 82))
                        : (isLight ? Color.FromArgb(255, 203, 213, 225) : Color.FromArgb(255, 34, 40, 51))),
                Background = screenFill,
                Padding = new Thickness(10, 8, 10, 8)
            };

            var innerGrid = new Grid();
            innerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            innerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var topStrip = new Grid();
            topStrip.Children.Add(new TextBlock
            {
                Text = idx.ToString("00"),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                Foreground = mon.IsPrimary
                    ? new SolidColorBrush(palette.AccentText)
                    : (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
                HorizontalAlignment = HorizontalAlignment.Left
            });

            if (mon.IsActive)
            {
                string rightTag = mon.HdrEnabled ? "HDR" : (mon.IsPrimary ? Loc.T("Monitors.Primary").ToUpperInvariant() : string.Empty);
                if (!string.IsNullOrEmpty(rightTag))
                {
                    topStrip.Children.Add(new TextBlock
                    {
                        Text = rightTag,
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 9.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = mon.IsPrimary
                            ? new SolidColorBrush(palette.AccentText)
                            : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                        HorizontalAlignment = HorizontalAlignment.Right
                    });
                }
            }
            Grid.SetRow(topStrip, 0);
            innerGrid.Children.Add(topStrip);

            var centerStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 2
            };
            centerStack.Children.Add(new TextBlock
            {
                Text = mon.FriendlyName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Foreground = mon.IsActive
                    ? (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
                    : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            centerStack.Children.Add(new TextBlock
            {
                Text = mon.IsActive
                    ? $"{mon.Width}×{mon.Height} · {Math.Round(mon.RefreshRateHz)} Hz"
                    : Loc.T("Monitors.Standby"),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Foreground = mon.IsActive
                    ? (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
                    : (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
                HorizontalAlignment = HorizontalAlignment.Center
            });
            Grid.SetRow(centerStack, 1);
            innerGrid.Children.Add(centerStack);

            frame.Child = innerGrid;
            frame.PointerPressed += (_, _) =>
            {
                _selectedMonitorId = mon.MonitorId;
                RenderCanvas();
                RenderCards();
            };

            Canvas.SetLeft(frame, rx);
            Canvas.SetTop(frame, ry);
            MonitorCanvas.Children.Add(frame);
        }
    }
}
