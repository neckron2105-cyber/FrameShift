using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class MonitorsPage
{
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
}
