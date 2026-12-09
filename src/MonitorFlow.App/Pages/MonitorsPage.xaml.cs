using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.Foundation;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class MonitorsPage : Page
{
    private static readonly int[] DpiOptions = [100, 125, 150, 175, 200, 225, 250, 300];
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private string? _selectedMonitorId;

    public MonitorsPage()
    {
        InitializeComponent();
        Loaded += MonitorsPage_Loaded;
        Unloaded += MonitorsPage_Unloaded;
    }

    private void MonitorsPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Controller.StateChanged += Controller_StateChanged;
        RefreshIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Refresh, 15);
        CaptureIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Capture, 15, monochromeOnAccent: true);
        PendingAudioIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Audio, 18);
        ApplyStaticLabels();
        RenderAll();
    }

    private void MonitorsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Controller.StateChanged -= Controller_StateChanged;
    }

    private void ApplyStaticLabels()
    {
        PageTitleText.Text = Loc.T("Monitors.Title");
        RefreshBtnText.Text = Loc.T("Monitors.Refresh");
        CaptureBtnText.Text = Loc.T("Monitors.CaptureProfile");
        ProfilesRailLabel.Text = Loc.T("Monitors.ProfilesLabel");
        TopologyHeaderText.Text = Loc.T("Monitors.TopologyHeader");
        DetectedHeaderText.Text = Loc.T("Monitors.DetectedHeader");
    }

    private void Controller_StateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RenderAll);
    }

    private void MonitorCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderCanvas();
    }

    private void RenderAll()
    {
        _monitors = App.Controller.CurrentMonitors;

        int activeCount = _monitors.Count(m => m.IsActive);
        int inactiveCount = _monitors.Count(m => !m.IsActive && m.IsAvailable);
        SubtitleText.Text = activeCount == 1
            ? Loc.F("Monitors.SummaryOne", inactiveCount)
            : Loc.F("Monitors.SummaryMany", activeCount, inactiveCount);

        var defaultAudio = App.Controller.CurrentAudioDevices.FirstOrDefault(a => a.IsDefault);
        ActiveAudioText.Text = defaultAudio is not null
            ? defaultAudio.Name
            : Loc.T("Shell.NoAudio");

        RenderQuickProfiles();
        RenderPendingAudioBanner();
        RenderCanvas();
        RenderCards();
    }

    private void RenderPendingAudioBanner()
    {
        var applier = App.Controller.ProfileApplier;
        if (applier.HasPendingAudio)
        {
            PendingAudioBanner.Visibility = Visibility.Visible;
            PendingAudioTitleText.Text = Loc.T("Monitors.PendingAudioTitle");
            PendingAudioDescText.Text = Loc.F("Monitors.PendingAudioDesc", applier.PendingAudioDeviceName ?? "HDMI");
            RetryAudioBtnText.Text = Loc.T("Monitors.RetryAudioBtn");
        }
        else
        {
            PendingAudioBanner.Visibility = Visibility.Collapsed;
        }
    }

    private async void RevertPreviousProfileButton_Click(object sender, RoutedEventArgs e)
    {
        RevertPreviousProfileButton.IsEnabled = false;
        try
        {
            var res = await App.Controller.RevertToPreviousProfileAsync();
            if (!res.Success)
            {
                ShowInfo(InfoBarSeverity.Warning, res.Message);
            }
            RenderAll();
        }
        finally
        {
            RevertPreviousProfileButton.IsEnabled = true;
        }
    }

    private async void RetryPendingAudioButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn) btn.IsEnabled = false;
        try
        {
            await App.Controller.RetryPendingAudioAsync();
            RenderAll();
        }
        finally
        {
            if (sender is Button b) b.IsEnabled = true;
        }
    }

    private void RenderQuickProfiles()
    {
        QuickProfilesPanel.Children.Clear();
        var profiles = App.Controller.Config.Profiles;
        if (profiles.Count == 0)
        {
            QuickProfilesBar.Visibility = Visibility.Collapsed;
            return;
        }

        QuickProfilesBar.Visibility = Visibility.Visible;
        var applier = App.Controller.ProfileApplier;
        if (applier.CanRevertToPrevious)
        {
            RevertPreviousProfileButton.Visibility = Visibility.Visible;
            RevertPreviousProfileBtnText.Text = Loc.F("Monitors.RevertPreviousBtn", applier.PreviousProfileName ?? "—");
        }
        else
        {
            RevertPreviousProfileButton.Visibility = Visibility.Collapsed;
        }

        var palette = App.Controller.DynamicAccent.CurrentPalette;
        bool isLight = App.Controller.ThemeService.IsLightTheme;
        string? activeId = App.Controller.ProfileApplier.ActiveProfileId;

        foreach (var profile in profiles)
        {
            bool isActive = string.Equals(profile.Id, activeId, StringComparison.OrdinalIgnoreCase);
            int enabledCount = profile.Monitors.Count(m => m.Action == MonitorAction.Enable);
            var unavailableEntries = ProfileValidator.GetUnavailableEnabledMonitors(profile, _monitors);
            bool hasUnavailable = unavailableEntries.Count > 0;

            var btn = new Button
            {
                IsEnabled = !hasUnavailable,
                Opacity = hasUnavailable ? 0.50 : 1.0,
                Padding = new Thickness(12, 6, 12, 6),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(isActive
                    ? Color.FromArgb(isLight ? (byte)28 : (byte)40, palette.Accent.R, palette.Accent.G, palette.Accent.B)
                    : (isLight ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 22, 26, 34))),
                BorderBrush = new SolidColorBrush(isActive
                    ? Color.FromArgb(isLight ? (byte)165 : (byte)185, palette.Accent.R, palette.Accent.G, palette.Accent.B)
                    : hasUnavailable
                        ? Color.FromArgb(130, 245, 158, 11)
                        : (isLight ? Color.FromArgb(255, 213, 220, 230) : Color.FromArgb(255, 36, 42, 54)))
            };

            if (hasUnavailable)
            {
                string missingNames = string.Join(", ", unavailableEntries.Select(e =>
                    string.IsNullOrWhiteSpace(e.MonitorFriendlyName) ? e.MonitorId : e.MonitorFriendlyName));
                ToolTipService.SetToolTip(btn, Loc.F("Monitors.ProfileMissingTip", missingNames));
            }

            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(isActive
                    ? palette.Accent
                    : hasUnavailable
                        ? Color.FromArgb(255, 245, 158, 11)
                        : (isLight ? Color.FromArgb(255, 148, 163, 184) : Color.FromArgb(255, 75, 85, 102)))
            });
            content.Children.Add(new TextBlock
            {
                Text = profile.Name,
                FontSize = 12.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isActive
                    ? (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
                    : (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = hasUnavailable ? "⚠" : Loc.F("Monitors.ScreensShort", enabledCount),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Foreground = hasUnavailable
                    ? new SolidColorBrush(Color.FromArgb(255, 245, 158, 11))
                    : isActive
                        ? new SolidColorBrush(palette.AccentText)
                        : (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });

            btn.Content = content;
            btn.Click += async (_, _) =>
            {
                if (isActive && !hasUnavailable) return;
                await App.Controller.ApplyProfileAsync(profile, wasAutomatic: false);
            };

            QuickProfilesPanel.Children.Add(btn);
        }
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

        var active = _monitors.Where(m => m.IsActive && m.Width > 0 && m.Height > 0).ToList();
        var inactive = _monitors.Where(m => !m.IsActive && m.IsAvailable).ToList();

        var items = new List<(MonitorInfo Monitor, int Index, double X, double Y, double W, double H)>();
        int displayNum = 1;
        foreach (var m in active)
        {
            items.Add((m, displayNum++, m.PositionX, m.PositionY, m.Width, m.Height));
        }

        double maxRight = items.Count > 0 ? items.Max(i => i.X + i.W) : 0;
        double inactiveX = maxRight + (items.Count > 0 ? 360 : 0);
        foreach (var m in inactive)
        {
            double w = m.Width > 0 ? m.Width : 2560;
            double h = m.Height > 0 ? m.Height : 1440;
            items.Add((m, displayNum++, inactiveX, 0, w, h));
            inactiveX += w + 240;
        }

        if (items.Count == 0) return;

        double minX = items.Min(i => i.X);
        double minY = items.Min(i => i.Y);
        double totalW = Math.Max(1, items.Max(i => i.X + i.W) - minX);
        double totalH = Math.Max(1, items.Max(i => i.Y + i.H) - minY);

        double padX = 28;
        double padTop = 16;
        double padBottom = 26;
        double scale = Math.Min((canvasW - padX * 2) / totalW, (canvasH - padTop - padBottom) / totalH);
        double scaledW = totalW * scale;
        double scaledH = totalH * scale;
        double offsetX = (canvasW - scaledW) / 2.0;
        double offsetY = padTop + (canvasH - padTop - padBottom - scaledH) / 2.0;

        var palette = App.Controller.DynamicAccent.CurrentPalette;

        foreach (var (mon, idx, x, y, w, h) in items)
        {
            double rx = offsetX + (x - minX) * scale;
            double ry = offsetY + (y - minY) * scale;
            double rw = Math.Max(128, w * scale - 8);
            double rh = Math.Max(74, h * scale - 8);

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

    private void RenderCards()
    {
        MonitorCardsPanel.Children.Clear();

        if (_monitors.Count == 0)
        {
            MonitorCardsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Monitors.NoMonitors"),
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            });
            return;
        }

        int index = 1;
        foreach (var mon in _monitors)
        {
            MonitorCardsPanel.Children.Add(mon.IsActive
                ? BuildActiveMonitorCard(mon, index++)
                : BuildStandbyMonitorRow(mon, index++));
        }

        // Also list known monitors that are physically powered off / disconnected so user immediately sees them as unavailable
        var offlineKnown = ProfileValidator.GetOfflineKnownMonitors(App.Controller.Config.KnownMonitors, _monitors);
        foreach (var offline in offlineKnown)
        {
            MonitorCardsPanel.Children.Add(BuildOfflineMonitorRow(offline, index++));
        }
    }

    private Border BuildOfflineMonitorRow(KnownMonitorRecord offline, int displayIndex)
    {
        var rowCard = new Border
        {
            Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, 245, 158, 11)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(18, 11, 18, 11),
            Opacity = 0.82
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = displayIndex.ToString("00"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(new TextBlock
        {
            Text = offline.FriendlyName,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(new TextBlock
        {
            Text = $"·  {offline.OutputTechnology}  ·  {Loc.T("Monitors.Unavailable")} ({Loc.T("Monitors.OfflineDetail")})",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 217, 119, 6)),
            VerticalAlignment = VerticalAlignment.Center
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var statusBtn = new Button
        {
            Content = Loc.T("Monitors.NoSignalBadge"),
            Padding = new Thickness(12, 6, 12, 6),
            IsEnabled = false
        };
        Grid.SetColumn(statusBtn, 1);
        grid.Children.Add(statusBtn);

        rowCard.Child = grid;
        return rowCard;
    }

    private Border BuildActiveMonitorCard(MonitorInfo monitor, int displayIndex)
    {
        var palette = App.Controller.DynamicAccent.CurrentPalette;
        bool isSelected = string.Equals(_selectedMonitorId, monitor.MonitorId, StringComparison.OrdinalIgnoreCase);

        var outerCard = new Border
        {
            Background = (Brush)Application.Current.Resources["GraphiteCardBrush"],
            BorderBrush = isSelected
                ? new SolidColorBrush(palette.Accent)
                : (Brush)Application.Current.Resources["GraphiteBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10)
        };

        var outerGrid = new Grid();
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftRail = new Border
        {
            CornerRadius = new CornerRadius(9, 0, 0, 9),
            Background = new SolidColorBrush(monitor.IsPrimary
                ? palette.Accent
                : Color.FromArgb(255, 100, 116, 139))
        };
        Grid.SetColumn(leftRail, 0);
        outerGrid.Children.Add(leftRail);

        var body = new StackPanel
        {
            Spacing = 14,
            Padding = new Thickness(18, 15, 18, 15)
        };

        var topGrid = new Grid { ColumnSpacing = 16 };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var infoStack = new StackPanel { Spacing = 4 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

        titleRow.Children.Add(new TextBlock
        {
            Text = displayIndex.ToString("00"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Foreground = monitor.IsPrimary
                ? new SolidColorBrush(palette.AccentText)
                : (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });

        titleRow.Children.Add(new TextBlock
        {
            Text = monitor.FriendlyName,
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });

        titleRow.Children.Add(new Ellipse
        {
            Width = 5,
            Height = 5,
            Fill = new SolidColorBrush(monitor.IsPrimary ? palette.Accent : Color.FromArgb(255, 34, 197, 94)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        });

        titleRow.Children.Add(new TextBlock
        {
            Text = monitor.IsPrimary ? Loc.T("Monitors.Primary") : Loc.T("Monitors.Active"),
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = monitor.IsPrimary
                ? new SolidColorBrush(palette.AccentText)
                : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });

        if (monitor.HdrSupported && monitor.HdrEnabled)
        {
            titleRow.Children.Add(new TextBlock
            {
                Text = "·  HDR",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        infoStack.Children.Add(titleRow);

        var specs = new List<string>
        {
            monitor.OutputTechnology,
            monitor.ResolutionSummary,
            Loc.F("Monitors.ScaleLabel", monitor.DpiScalePercent),
            Loc.F("Monitors.PosLabel", monitor.PositionX, monitor.PositionY)
        };
        if (monitor.HdrSupported && monitor.HdrEnabled && !string.IsNullOrWhiteSpace(monitor.CurrentHdrColorProfile))
        {
            specs.Add(Loc.F("Monitors.HdrProfileSpec", monitor.CurrentHdrColorProfile));
        }

        infoStack.Children.Add(new TextBlock
        {
            Text = string.Join("  ·  ", specs),
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        Grid.SetColumn(infoStack, 0);
        topGrid.Children.Add(infoStack);

        var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

        if (!monitor.IsPrimary)
        {
            var primaryBtn = new Button { Content = Loc.T("Monitors.MakePrimary"), Padding = new Thickness(12, 6, 12, 6) };
            primaryBtn.Click += async (_, _) => await MakePrimaryAsync(monitor);
            quickRow.Children.Add(primaryBtn);
        }

        bool isOnlyActiveMonitor = _monitors.Count(m => m.IsActive) <= 1;
        var toggleActiveBtn = new Button
        {
            Content = Loc.T("Monitors.Disconnect"),
            Padding = new Thickness(12, 6, 12, 6),
            IsEnabled = !isOnlyActiveMonitor
        };
        if (isOnlyActiveMonitor)
        {
            ToolTipService.SetToolTip(toggleActiveBtn, Loc.T("Monitors.CannotDisableLastTooltip"));
        }
        toggleActiveBtn.Click += async (_, _) => await ToggleMonitorActiveAsync(monitor);
        quickRow.Children.Add(toggleActiveBtn);

        Grid.SetColumn(quickRow, 1);
        topGrid.Children.Add(quickRow);
        body.Children.Add(topGrid);

        // Structured Recessed Controls Well (responsive)
        var controlsWell = new Border
        {
            Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
            BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12)
        };

        var controlsGrid = new Grid { ColumnSpacing = 18, RowSpacing = 12 };
        controlsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        controlsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var signalRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Bottom };

        var modeCombo = new ComboBox
        {
            Header = Loc.T("Monitors.ResAndHz"),
            Width = 216
        };
        var modes = monitor.AvailableModes.Count > 0
            ? monitor.AvailableModes
            : [new DisplayModeOption { Width = monitor.Width, Height = monitor.Height, RefreshRateHz = monitor.RefreshRateHz, Numerator = monitor.RefreshRateNumerator, Denominator = monitor.RefreshRateDenominator }];

        foreach (var mode in modes)
        {
            modeCombo.Items.Add(mode);
        }

        var currentMode = modes.FirstOrDefault(m =>
            m.Width == monitor.Width && m.Height == monitor.Height && Math.Abs(m.RefreshRateHz - monitor.RefreshRateHz) < 1.5);
        modeCombo.SelectedItem = currentMode ?? modes.FirstOrDefault();
        signalRow.Children.Add(modeCombo);

        var dpiCombo = new ComboBox
        {
            Header = Loc.T("Monitors.Scale"),
            Width = 102
        };
        foreach (int pct in DpiOptions)
        {
            dpiCombo.Items.Add($"{pct}%");
        }
        dpiCombo.SelectedItem = $"{monitor.DpiScalePercent}%";
        if (dpiCombo.SelectedIndex < 0) dpiCombo.SelectedIndex = 0;
        signalRow.Children.Add(dpiCombo);

        var applyBtn = new Button
        {
            Content = Loc.T("Monitors.Apply"),
            Padding = new Thickness(14, 6, 14, 6),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        applyBtn.Click += async (_, _) =>
        {
            var selectedMode = modeCombo.SelectedItem as DisplayModeOption;
            int selectedDpi = dpiCombo.SelectedIndex >= 0 ? DpiOptions[dpiCombo.SelectedIndex] : monitor.DpiScalePercent;
            await ApplyModeAndDpiWithRevertGuardAsync(monitor, selectedMode, selectedDpi);
        };
        signalRow.Children.Add(applyBtn);

        Grid.SetRow(signalRow, 0);
        Grid.SetColumn(signalRow, 0);
        controlsGrid.Children.Add(signalRow);

        if (monitor.HdrSupported)
        {
            var divider = new Border
            {
                Width = 1,
                Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                Margin = new Thickness(2, 4, 2, 2)
            };
            Grid.SetRow(divider, 0);
            Grid.SetColumn(divider, 1);
            controlsGrid.Children.Add(divider);

            var hdrZone = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, VerticalAlignment = VerticalAlignment.Bottom };

            var hdrSwitch = new ToggleSwitch
            {
                Header = Loc.T("Monitors.HdrMode"),
                OnContent = Loc.T("Monitors.On"),
                OffContent = Loc.T("Monitors.Off"),
                IsOn = monitor.HdrEnabled,
                MinWidth = 0,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            hdrSwitch.Toggled += (_, _) =>
            {
                var res = App.Controller.HdrService.SetHdrState(monitor, hdrSwitch.IsOn);
                ShowInfo(res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning, res.Message);
                App.Controller.RefreshDevices(includeModes: true);
            };
            hdrZone.Children.Add(hdrSwitch);

            if (monitor.HdrEnabled)
            {
                var installedIcc = App.Controller.ColorProfileService.GetInstalledColorProfiles();
                var iccCombo = new ComboBox
                {
                    Header = Loc.T("Monitors.HdrColorProfile"),
                    Width = 240,
                    PlaceholderText = Loc.T("Monitors.WindowsDefault")
                };

                int selectedIccIdx = -1;
                for (int idx = 0; idx < installedIcc.Count; idx++)
                {
                    iccCombo.Items.Add(installedIcc[idx]);
                    if (!string.IsNullOrWhiteSpace(monitor.CurrentHdrColorProfile) &&
                        string.Equals(installedIcc[idx], monitor.CurrentHdrColorProfile, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIccIdx = idx;
                    }
                }

                bool suppressIccEvent = true;
                iccCombo.SelectedIndex = selectedIccIdx;
                suppressIccEvent = false;

                iccCombo.SelectionChanged += (_, _) =>
                {
                    if (suppressIccEvent) return;
                    if (iccCombo.SelectedItem is string profileFile)
                    {
                        var iccRes = App.Controller.ColorProfileService.SetDefaultHdrProfile(monitor, profileFile);
                        ShowInfo(iccRes.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning, iccRes.Message);
                        App.Controller.RefreshDevices(includeModes: true);
                    }
                };

                hdrZone.Children.Add(iccCombo);
            }

            Grid.SetRow(hdrZone, 0);
            Grid.SetColumn(hdrZone, 2);
            controlsGrid.Children.Add(hdrZone);

            double stackThreshold = monitor.HdrEnabled ? 820 : 620;
            controlsWell.SizeChanged += (_, sizeArgs) =>
            {
                bool compact = sizeArgs.NewSize.Width < stackThreshold;
                divider.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                Grid.SetRow(hdrZone, compact ? 1 : 0);
                Grid.SetColumn(hdrZone, compact ? 0 : 2);
                Grid.SetColumnSpan(hdrZone, compact ? 3 : 1);
            };
        }

        controlsWell.Child = controlsGrid;
        body.Children.Add(controlsWell);

        Grid.SetColumn(body, 1);
        outerGrid.Children.Add(body);
        outerCard.Child = outerGrid;
        return outerCard;
    }

    private Border BuildStandbyMonitorRow(MonitorInfo monitor, int displayIndex)
    {
        var palette = App.Controller.DynamicAccent.CurrentPalette;
        bool isSelected = string.Equals(_selectedMonitorId, monitor.MonitorId, StringComparison.OrdinalIgnoreCase);

        var rowCard = new Border
        {
            Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
            BorderBrush = isSelected
                ? new SolidColorBrush(palette.Accent)
                : (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(18, 12, 18, 12)
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = displayIndex.ToString("00"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Foreground = (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(new TextBlock
        {
            Text = monitor.FriendlyName,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(new TextBlock
        {
            Text = $"·  {monitor.OutputTechnology}  ·  {Loc.T("Monitors.Standby")}",
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var activateBtn = new Button
        {
            Content = Loc.T("Monitors.Activate"),
            Padding = new Thickness(12, 6, 12, 6)
        };
        activateBtn.Click += async (_, _) => await ToggleMonitorActiveAsync(monitor);
        Grid.SetColumn(activateBtn, 1);
        grid.Children.Add(activateBtn);

        rowCard.Child = grid;
        return rowCard;
    }

    private async Task ToggleMonitorActiveAsync(MonitorInfo target)
    {
        var liveCheck = ProfileValidator.ValidateLiveDeactivation(_monitors, target);
        if (!liveCheck.Success)
        {
            ShowInfo(InfoBarSeverity.Warning, liveCheck.Message);
            return;
        }

        var entries = _monitors.Select(m => new MonitorProfileEntry
        {
            MonitorId = m.MonitorId,
            MonitorFriendlyName = m.FriendlyName,
            EdidManufactureId = m.EdidManufactureId,
            EdidProductCodeId = m.EdidProductCodeId,
            Action = ReferenceEquals(m, target)
                ? (target.IsActive ? MonitorAction.Disconnect : MonitorAction.Enable)
                : (m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect),
            IsPrimary = m.IsPrimary && !(ReferenceEquals(m, target) && target.IsActive),
            OverrideDisplaySettings = false,
            HdrState = HdrAction.Ignore
        }).ToList();

        var res = await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(entries));
        ShowInfo(res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning, res.Message);
        App.Controller.RefreshDevices(includeModes: true);
        if (res.Success)
        {
            App.Controller.SyncActiveProfileWithLiveState();
        }
    }

    private async Task MakePrimaryAsync(MonitorInfo target)
    {
        var entries = _monitors.Select(m => new MonitorProfileEntry
        {
            MonitorId = m.MonitorId,
            MonitorFriendlyName = m.FriendlyName,
            EdidManufactureId = m.EdidManufactureId,
            EdidProductCodeId = m.EdidProductCodeId,
            Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
            IsPrimary = ReferenceEquals(m, target),
            OverrideDisplaySettings = false,
            HdrState = HdrAction.Ignore
        }).ToList();

        var res = await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(entries));
        ShowInfo(res.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning, res.Message);
        App.Controller.RefreshDevices(includeModes: true);
        if (res.Success)
        {
            App.Controller.SyncActiveProfileWithLiveState();
        }
    }

    /// <summary>
    /// Aplica resolución/Hz y escala DPI con guarda de seguridad de 10 segundos estilo Windows:
    /// si el usuario no confirma antes de que llegue a 0, revierte automáticamente al modo previo.
    /// </summary>
    private async Task ApplyModeAndDpiWithRevertGuardAsync(MonitorInfo target, DisplayModeOption? mode, int dpi)
    {
        bool modeChanged = mode is not null &&
            (mode.Width != target.Width || mode.Height != target.Height || Math.Abs(mode.RefreshRateHz - target.RefreshRateHz) >= 1.5);
        bool dpiChanged = dpi != target.DpiScalePercent;

        if (!modeChanged && !dpiChanged)
        {
            ShowInfo(InfoBarSeverity.Informational, Loc.F("Monitors.AppliedOk", target.FriendlyName));
            return;
        }

        // Snapshot exact previous state for automatic rollback
        var previousEntries = _monitors.Select(m => new MonitorProfileEntry
        {
            MonitorId = m.MonitorId,
            MonitorFriendlyName = m.FriendlyName,
            EdidManufactureId = m.EdidManufactureId,
            EdidProductCodeId = m.EdidProductCodeId,
            Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
            IsPrimary = m.IsPrimary,
            OverrideDisplaySettings = ReferenceEquals(m, target),
            Width = ReferenceEquals(m, target) ? m.Width : null,
            Height = ReferenceEquals(m, target) ? m.Height : null,
            RefreshRateNumerator = ReferenceEquals(m, target) ? m.RefreshRateNumerator : null,
            RefreshRateDenominator = ReferenceEquals(m, target) ? m.RefreshRateDenominator : null,
            PositionX = m.PositionX,
            PositionY = m.PositionY,
            HdrState = HdrAction.Ignore
        }).ToList();
        int previousDpi = target.DpiScalePercent;

        if (modeChanged && mode is not null)
        {
            var entries = _monitors.Select(m => new MonitorProfileEntry
            {
                MonitorId = m.MonitorId,
                MonitorFriendlyName = m.FriendlyName,
                EdidManufactureId = m.EdidManufactureId,
                EdidProductCodeId = m.EdidProductCodeId,
                Action = m.IsActive ? MonitorAction.Enable : MonitorAction.Disconnect,
                IsPrimary = m.IsPrimary,
                OverrideDisplaySettings = ReferenceEquals(m, target),
                Width = ReferenceEquals(m, target) ? mode.Width : null,
                Height = ReferenceEquals(m, target) ? mode.Height : null,
                RefreshRateNumerator = ReferenceEquals(m, target) ? mode.Numerator : null,
                RefreshRateDenominator = ReferenceEquals(m, target) ? mode.Denominator : null,
                PositionX = m.PositionX,
                PositionY = m.PositionY,
                HdrState = HdrAction.Ignore
            }).ToList();

            var res = await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(entries));
            if (!res.Success)
            {
                ShowInfo(InfoBarSeverity.Error, res.Message);
                return;
            }

            await Task.Delay(350);
        }

        if (dpiChanged)
        {
            App.Controller.RefreshDevices(includeModes: false);
            var refreshed = App.Controller.CurrentMonitors.FirstOrDefault(m => m.MonitorId == target.MonitorId);
            if (refreshed is not null)
            {
                var dpiRes = App.Controller.DisplayService.SetDpiScale(refreshed, dpi);
                if (!dpiRes.Success)
                {
                    ShowInfo(InfoBarSeverity.Warning, dpiRes.Message);
                }
            }
        }

        App.Controller.RefreshDevices(includeModes: true);

        // 10-second confirmation dialog with auto-revert (Graphite Pro / Studio chrome)
        int secondsLeft = 10;
        var countdownBadge = new TextBlock
        {
            Text = $"{secondsLeft}s",
            FontFamily = new FontFamily("Consolas"),
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var bodyText = new TextBlock
        {
            Text = Loc.F("Monitors.RevertBody", secondsLeft),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"],
            VerticalAlignment = VerticalAlignment.Center
        };

        var revertGrid = new Grid { ColumnSpacing = 14 };
        revertGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        revertGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(countdownBadge, 0);
        Grid.SetColumn(bodyText, 1);
        revertGrid.Children.Add(countdownBadge);
        revertGrid.Children.Add(bodyText);

        var revertContent = new StackPanel
        {
            Width = 440,
            Children = { DialogChrome.CreateSection(target.FriendlyName, revertGrid) }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7BA",
            title: Loc.T("Monitors.RevertTitle"),
            subtitle: Loc.T("Dialog.RevertSub"),
            content: revertContent,
            primaryButtonText: Loc.T("Monitors.KeepChanges"),
            closeButtonText: Loc.T("Monitors.RevertNow"),
            defaultButton: ContentDialogButton.Close,
            customIconColor: Color.FromArgb(255, 245, 158, 11));

        bool timedOut = false;
        var countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        countdownTimer.Tick += (_, _) =>
        {
            secondsLeft--;
            if (secondsLeft <= 0)
            {
                timedOut = true;
                countdownTimer.Stop();
                dialog.Hide();
            }
            else
            {
                countdownBadge.Text = $"{secondsLeft}s";
                bodyText.Text = Loc.F("Monitors.RevertBody", secondsLeft);
            }
        };
        countdownTimer.Start();

        var dialogResult = await dialog.ShowAsync();
        countdownTimer.Stop();

        if (!timedOut && dialogResult == ContentDialogResult.Primary)
        {
            ShowInfo(InfoBarSeverity.Success, Loc.F("Monitors.AppliedOk", target.FriendlyName));
            return;
        }

        // Revert back to exact previous mode + DPI
        if (modeChanged)
        {
            await Task.Run(() => App.Controller.DisplayService.ApplyDisplayConfiguration(previousEntries));
            await Task.Delay(350);
        }

        if (dpiChanged)
        {
            App.Controller.RefreshDevices(includeModes: false);
            var refreshed = App.Controller.CurrentMonitors.FirstOrDefault(m => m.MonitorId == target.MonitorId);
            if (refreshed is not null)
            {
                App.Controller.DisplayService.SetDpiScale(refreshed, previousDpi);
            }
        }

        App.Controller.RefreshDevices(includeModes: true);
        ShowInfo(InfoBarSeverity.Warning, Loc.F("Monitors.RevertedToast", target.FriendlyName));
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        App.Controller.RefreshDevices(includeModes: true);
        ShowInfo(InfoBarSeverity.Informational, Loc.T("Monitors.RefreshedToast"));
    }

    private async void CaptureProfileButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = Loc.T("Monitors.CaptureNameHeader"),
            PlaceholderText = Loc.T("Monitors.CaptureNamePlaceholder"),
            Text = $"Perfil {App.Controller.Config.Profiles.Count + 1}"
        };

        var includeModesCheck = new CheckBox
        {
            Content = Loc.T("Monitors.CaptureIncludeOverrides"),
            IsChecked = false
        };

        var captureContent = new StackPanel
        {
            Spacing = 12,
            Width = 460,
            Children =
            {
                DialogChrome.CreateSection(Loc.T("Dialog.SectionIdentity"), nameBox),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionCaptureOptions"),
                    new TextBlock
                    {
                        Text = Loc.T("Monitors.CaptureDialogDesc"),
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12,
                        Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
                    },
                    includeModesCheck)
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE74E",
            title: Loc.T("Monitors.CaptureDialogTitle"),
            subtitle: Loc.T("Dialog.CaptureSub"),
            content: captureContent,
            primaryButtonText: Loc.T("Monitors.SaveProfile"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            var saved = App.Controller.CaptureCurrentAsProfile(nameBox.Text.Trim(), includeModesCheck.IsChecked == true);
            ShowInfo(InfoBarSeverity.Success, Loc.F("Monitors.SavedToast", saved.Name));
        }
    }

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }
}
