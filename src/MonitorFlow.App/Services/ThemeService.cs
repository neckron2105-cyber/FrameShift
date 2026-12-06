using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.Core.Models;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace MonitorFlow.App.Services;

/// <summary>
/// Gestiona el modo de tema (Oscuro Graphite Pro, Claro Studio o Seguir Sistema) en vivo
/// actualizando pinceles semánticos y ElementTheme sin reiniciar la aplicación.
/// </summary>
public sealed class ThemeService
{
    private readonly DispatcherQueue _dispatcher;
    private readonly UISettings _uiSettings = new();

    public AppThemeMode ConfiguredMode { get; private set; } = AppThemeMode.Dark;
    public bool IsLightTheme { get; private set; }
    public ElementTheme EffectiveElementTheme => IsLightTheme ? ElementTheme.Light : ElementTheme.Dark;

    public event EventHandler<bool>? ThemeChanged;

    public ThemeService(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _uiSettings.ColorValuesChanged += (_, _) =>
        {
            if (ConfiguredMode == AppThemeMode.System)
            {
                ApplyTheme(AppThemeMode.System);
            }
        };
    }

    public void ApplyTheme(AppThemeMode mode)
    {
        ConfiguredMode = mode;
        bool nextLight = mode switch
        {
            AppThemeMode.Light => true,
            AppThemeMode.Dark => false,
            _ => IsSystemLightMode()
        };

        IsLightTheme = nextLight;

        void UpdateOnUi()
        {
            var res = Application.Current.Resources;
            if (nextLight)
            {
                // Studio Daylight Light Palette
                SetBrush(res, "GraphiteBgBrush", Color.FromArgb(255, 238, 241, 246));
                SetBrush(res, "GraphiteSurfaceBrush", Color.FromArgb(255, 244, 246, 250));
                SetBrush(res, "GraphiteHeaderBrush", Color.FromArgb(255, 255, 255, 255));
                SetBrush(res, "GraphiteCardBrush", Color.FromArgb(255, 255, 255, 255));
                SetBrush(res, "GraphiteRecessedBrush", Color.FromArgb(255, 241, 244, 249));
                SetBrush(res, "GraphiteBorderBrush", Color.FromArgb(255, 213, 220, 230));
                SetBrush(res, "GraphiteSubtleBorderBrush", Color.FromArgb(255, 226, 232, 240));
                SetBrush(res, "GraphiteMutedTextBrush", Color.FromArgb(255, 91, 101, 119));
                SetBrush(res, "GraphitePrimaryTextBrush", Color.FromArgb(255, 17, 24, 39));
                SetBrush(res, "GraphiteSecondaryTextBrush", Color.FromArgb(255, 51, 65, 85));
                SetBrush(res, "GraphiteTertiaryTextBrush", Color.FromArgb(255, 100, 116, 139));
                SetBrush(res, "GraphiteStageHeaderBrush", Color.FromArgb(255, 248, 250, 252));
                SetBrush(res, "GraphiteGridLineBrush", Color.FromArgb(255, 223, 229, 238));
                SetBrush(res, "GraphiteToastBgBrush", Color.FromArgb(250, 255, 255, 255));
                SetBrush(res, "GraphiteToastBorderBrush", Color.FromArgb(255, 203, 213, 225));
                SetBrush(res, "ContentDialogBackground", Color.FromArgb(255, 255, 255, 255));
                SetBrush(res, "ContentDialogTopOverlay", Color.FromArgb(255, 255, 255, 255));
                SetBrush(res, "ContentDialogBorderBrush", Color.FromArgb(255, 203, 213, 225));
                SetBrush(res, "ContentDialogSeparatorBorderBrush", Color.FromArgb(255, 226, 232, 240));

                SetBrush(res, "CardBackgroundFillColorDefaultBrush", Color.FromArgb(255, 255, 255, 255));
                SetBrush(res, "CardStrokeColorDefaultBrush", Color.FromArgb(255, 213, 220, 230));
                SetBrush(res, "LayerFillColorAltBrush", Color.FromArgb(255, 241, 244, 249));
                SetBrush(res, "DividerStrokeColorDefaultBrush", Color.FromArgb(255, 226, 232, 240));

                SetBrush(res, "NavigationViewDefaultPaneBackground", Color.FromArgb(255, 248, 250, 252));
                SetBrush(res, "NavigationViewContentBackground", Color.FromArgb(255, 244, 246, 250));
                SetBrush(res, "NavigationViewContentGridBorderBrush", Color.FromArgb(255, 226, 232, 240));
                SetBrush(res, "NavigationViewItemBackgroundSelected", Color.FromArgb(255, 232, 238, 247));
                SetBrush(res, "NavigationViewItemBackgroundSelectedPointerOver", Color.FromArgb(255, 223, 231, 244));
            }
            else
            {
                // Graphite Pro v2 Dark Palette
                SetBrush(res, "GraphiteBgBrush", Color.FromArgb(255, 11, 13, 17));
                SetBrush(res, "GraphiteSurfaceBrush", Color.FromArgb(255, 18, 21, 28));
                SetBrush(res, "GraphiteHeaderBrush", Color.FromArgb(255, 14, 17, 23));
                SetBrush(res, "GraphiteCardBrush", Color.FromArgb(255, 23, 27, 35));
                SetBrush(res, "GraphiteRecessedBrush", Color.FromArgb(255, 16, 19, 25));
                SetBrush(res, "GraphiteBorderBrush", Color.FromArgb(255, 36, 42, 54));
                SetBrush(res, "GraphiteSubtleBorderBrush", Color.FromArgb(255, 28, 33, 43));
                SetBrush(res, "GraphiteMutedTextBrush", Color.FromArgb(255, 139, 148, 166));
                SetBrush(res, "GraphitePrimaryTextBrush", Color.FromArgb(255, 243, 244, 246));
                SetBrush(res, "GraphiteSecondaryTextBrush", Color.FromArgb(255, 180, 190, 206));
                SetBrush(res, "GraphiteTertiaryTextBrush", Color.FromArgb(255, 107, 118, 139));
                SetBrush(res, "GraphiteStageHeaderBrush", Color.FromArgb(255, 14, 17, 23));
                SetBrush(res, "GraphiteGridLineBrush", Color.FromArgb(255, 21, 25, 34));
                SetBrush(res, "GraphiteToastBgBrush", Color.FromArgb(245, 24, 30, 41));
                SetBrush(res, "GraphiteToastBorderBrush", Color.FromArgb(255, 45, 54, 71));
                SetBrush(res, "ContentDialogBackground", Color.FromArgb(255, 21, 25, 33));
                SetBrush(res, "ContentDialogTopOverlay", Color.FromArgb(255, 21, 25, 33));
                SetBrush(res, "ContentDialogBorderBrush", Color.FromArgb(255, 40, 48, 64));
                SetBrush(res, "ContentDialogSeparatorBorderBrush", Color.FromArgb(255, 30, 36, 48));

                SetBrush(res, "CardBackgroundFillColorDefaultBrush", Color.FromArgb(255, 23, 27, 35));
                SetBrush(res, "CardStrokeColorDefaultBrush", Color.FromArgb(255, 36, 42, 54));
                SetBrush(res, "LayerFillColorAltBrush", Color.FromArgb(255, 16, 19, 25));
                SetBrush(res, "DividerStrokeColorDefaultBrush", Color.FromArgb(255, 29, 34, 44));

                SetBrush(res, "NavigationViewDefaultPaneBackground", Color.FromArgb(255, 14, 17, 23));
                SetBrush(res, "NavigationViewContentBackground", Color.FromArgb(255, 18, 21, 28));
                SetBrush(res, "NavigationViewContentGridBorderBrush", Color.FromArgb(255, 29, 34, 44));
                SetBrush(res, "NavigationViewItemBackgroundSelected", Color.FromArgb(255, 28, 33, 44));
                SetBrush(res, "NavigationViewItemBackgroundSelectedPointerOver", Color.FromArgb(255, 35, 41, 54));
            }

            ThemeChanged?.Invoke(this, nextLight);
        }

        if (_dispatcher.HasThreadAccess) UpdateOnUi();
        else _dispatcher.TryEnqueue(UpdateOnUi);
    }

    private bool IsSystemLightMode()
    {
        try
        {
            var bg = _uiSettings.GetColorValue(UIColorType.Background);
            double lum = (0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B) / 255.0;
            return lum > 0.5;
        }
        catch
        {
            return false;
        }
    }

    private static void SetBrush(ResourceDictionary res, string key, Color color)
    {
        if (res.TryGetValue(key, out object? existing) && existing is SolidColorBrush brush)
        {
            brush.Color = color;
        }
        else
        {
            res[key] = new SolidColorBrush(color);
        }
    }
}
