using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace MonitorFlow.App.Services;

/// <summary>
/// Constructor unificado de diálogos/formularios con la estética Graphite Pro v2 / Studio Daylight
/// (cabecera con icono + subtítulo, secciones empotradas con micro-títulos y botones consistentes).
/// </summary>
public static class DialogChrome
{
    public static ContentDialog CreateDialog(
        XamlRoot xamlRoot,
        string iconGlyph,
        string title,
        string subtitle,
        UIElement content,
        string primaryButtonText,
        string closeButtonText,
        ContentDialogButton defaultButton = ContentDialogButton.Primary,
        Color? customIconColor = null)
    {
        var palette = App.Controller.DynamicAccent.CurrentPalette;
        Color iconAccent = customIconColor ?? palette.Accent;

        var header = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 0, 0, 4) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var mappedKind = ConsoleIcons.TryFromGlyph(iconGlyph);
        UIElement iconChild = mappedKind.HasValue
            ? ConsoleIcons.Create(mappedKind.Value, 20)
            : new FontIcon
            {
                Glyph = iconGlyph,
                FontSize = 16,
                Foreground = new SolidColorBrush(iconAccent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

        var iconBox = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(26, iconAccent.R, iconAccent.G, iconAccent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(95, iconAccent.R, iconAccent.G, iconAccent.B)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = iconChild
        };
        Grid.SetColumn(iconBox, 0);
        header.Children.Add(iconBox);

        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["GraphitePrimaryTextBrush"]
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            titleStack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                FontWeight = FontWeights.Normal,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                TextWrapping = TextWrapping.Wrap
            });
        }
        Grid.SetColumn(titleStack, 1);
        header.Children.Add(titleStack);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = App.Controller.ThemeService.EffectiveElementTheme,
            Background = (Brush)Application.Current.Resources["ContentDialogBackground"],
            BorderBrush = (Brush)Application.Current.Resources["ContentDialogBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Title = header,
            Content = content,
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = closeButtonText,
            DefaultButton = defaultButton
        };

        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out object? styleObj) &&
            styleObj is Style accentStyle)
        {
            dialog.PrimaryButtonStyle = accentStyle;
        }

        return dialog;
    }

    public static Border CreateSection(string kicker, params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new TextBlock
        {
            Text = kicker.ToUpperInvariant(),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            CharacterSpacing = 80,
            Foreground = (Brush)Application.Current.Resources["GraphiteTertiaryTextBrush"]
        });

        foreach (var child in children)
        {
            stack.Children.Add(child);
        }

        return new Border
        {
            Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
            BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(14, 12, 14, 12),
            Child = stack
        };
    }

    public static Grid CreateTwoColumnRow(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
}
