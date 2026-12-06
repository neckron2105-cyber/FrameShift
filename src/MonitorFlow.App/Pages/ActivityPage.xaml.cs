using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using Windows.UI;

namespace MonitorFlow.App.Pages;

public sealed partial class ActivityPage : Page
{
    public ActivityPage()
    {
        InitializeComponent();
        Loaded += ActivityPage_Loaded;
        Unloaded += ActivityPage_Unloaded;
    }

    private void ActivityPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Controller.Logger.EntryAdded += Logger_EntryAdded;
        CheckNowIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Refresh, 15);
        ActivityTitleText.Text = Loc.T("Activity.Title");
        ActivitySubtitleText.Text = Loc.T("Activity.Subtitle");
        CheckNowBtnText.Text = Loc.T("Activity.CheckNow");
        ClearLogsBtnText.Text = Loc.T("Activity.Clear");
        RenderLogs();
    }

    private void ActivityPage_Unloaded(object sender, RoutedEventArgs e)
    {
        App.Controller.Logger.EntryAdded -= Logger_EntryAdded;
    }

    private void Logger_EntryAdded(object? sender, ActivityLogEntry e)
    {
        DispatcherQueue.TryEnqueue(RenderLogs);
    }

    private void RenderLogs()
    {
        LogListPanel.Children.Clear();
        var entries = App.Controller.Logger.GetEntries();

        if (entries.Count == 0)
        {
            LogListPanel.Children.Add(new TextBlock
            {
                Text = "Sin eventos registrados todavía.",
                Opacity = 0.7,
                Margin = new Thickness(8)
            });
            return;
        }

        foreach (var entry in entries)
        {
            var (bg, fg) = entry.Level switch
            {
                ActivityLevel.Success => (Color.FromArgb(40, 16, 185, 129), Color.FromArgb(255, 16, 185, 129)),
                ActivityLevel.Warning => (Color.FromArgb(40, 245, 158, 11), Color.FromArgb(255, 245, 158, 11)),
                ActivityLevel.Error => (Color.FromArgb(45, 239, 68, 68), Color.FromArgb(255, 248, 113, 113)),
                _ => (Color.FromArgb(30, 56, 189, 248), Color.FromArgb(255, 56, 189, 248))
            };

            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(8, 6, 8, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(125) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            row.Children.Add(new TextBlock
            {
                Text = entry.TimeText,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center
            });

            var badge = new Border
            {
                Background = new SolidColorBrush(bg),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = entry.Category,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(fg)
                }
            };
            Grid.SetColumn(badge, 1);
            row.Children.Add(badge);

            var msg = new TextBlock
            {
                Text = entry.Message,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13
            };
            Grid.SetColumn(msg, 2);
            row.Children.Add(msg);

            LogListPanel.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["LayerFillColorAltBrush"],
                CornerRadius = new CornerRadius(6),
                Child = row
            });
        }
    }

    private async void CheckNowButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Controller.ForceEvaluateRulesNowAsync();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        App.Controller.Logger.Clear();
        RenderLogs();
    }
}
