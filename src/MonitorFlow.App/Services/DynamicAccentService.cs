using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace MonitorFlow.App.Services;

public sealed record DynamicThemePalette(
    Color Accent,
    Color AccentHover,
    Color AccentPressed,
    Color AccentSoft,
    Color AccentBorder,
    Color AccentText,
    Color TextOnAccent,
    string SourceLabel);

/// <summary>
/// Extrae dinámicamente el color dominante vibrante del fondo de pantalla actual de Windows
/// (TranscodedWallpaper / SPI_GETDESKWALLPAPER) con fallback al acento de Windows,
/// actualizando los recursos de la interfaz en vivo cuando el usuario cambia el wallpaper.
/// </summary>
public sealed class DynamicAccentService : IDisposable
{
    private const uint SPI_GETDESKWALLPAPER = 0x0073;

    private readonly DispatcherQueue _dispatcher;
    private readonly UISettings _uiSettings = new();
    private FileSystemWatcher? _themesWatcher;
    private CancellationTokenSource? _reloadDebounceCts;
    private bool _useWallpaperColor = true;
    private bool _isLightMode;
    private bool _disposed;

    public DynamicThemePalette CurrentPalette { get; private set; } = CreateMonochromePalette(false);

    public event EventHandler<DynamicThemePalette>? PaletteChanged;

    public DynamicAccentService(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        _uiSettings.ColorValuesChanged += (_, _) => ScheduleRefresh();
        StartWallpaperWatcher();
    }

    public async Task RefreshAsync(bool useWallpaperColor, bool? isLightMode = null)
    {
        _useWallpaperColor = useWallpaperColor;
        if (isLightMode.HasValue)
        {
            _isLightMode = isLightMode.Value;
        }

        bool light = _isLightMode;

        if (!useWallpaperColor)
        {
            ApplyPaletteOnUiThread(CreateMonochromePalette(light));
            return;
        }

        DynamicThemePalette palette = await Task.Run(async () =>
        {
            var extracted = await TryExtractWallpaperAccentAsync();
            if (extracted.HasValue)
            {
                return BuildVibrantPalette(extracted.Value, Loc.T("Accent.Wallpaper"), light);
            }

            try
            {
                var winAccent = _uiSettings.GetColorValue(UIColorType.AccentLight2);
                return BuildVibrantPalette(winAccent, Loc.T("Accent.Windows"), light);
            }
            catch
            {
                return CreateMonochromePalette(light);
            }
        });

        ApplyPaletteOnUiThread(palette);
    }

    private void ApplyPaletteOnUiThread(DynamicThemePalette palette)
    {
        CurrentPalette = palette;

        void UpdateResources()
        {
            var res = Application.Current.Resources;
            SetBrushColor(res, "DynamicAccentBrush", palette.Accent);
            SetBrushColor(res, "DynamicAccentHoverBrush", palette.AccentHover);
            SetBrushColor(res, "DynamicAccentPressedBrush", palette.AccentPressed);
            SetBrushColor(res, "DynamicAccentSoftBrush", palette.AccentSoft);
            SetBrushColor(res, "DynamicAccentBorderBrush", palette.AccentBorder);
            SetBrushColor(res, "DynamicAccentTextBrush", palette.AccentText);
            SetBrushColor(res, "DynamicTextOnAccentBrush", palette.TextOnAccent);

            // Sync WinUI standard theme brushes so AccentButtonStyle, ToggleSwitch & NavView update live
            SetBrushColor(res, "AccentFillColorDefaultBrush", palette.Accent);
            SetBrushColor(res, "AccentFillColorSecondaryBrush", palette.AccentHover);
            SetBrushColor(res, "AccentFillColorTertiaryBrush", palette.AccentPressed);
            SetBrushColor(res, "TextOnAccentFillColorPrimaryBrush", palette.TextOnAccent);
            SetBrushColor(res, "TextOnAccentFillColorSecondaryBrush", palette.TextOnAccent);
            SetBrushColor(res, "AccentTextFillColorPrimaryBrush", palette.AccentText);
            SetBrushColor(res, "NavigationViewSelectionIndicatorForeground", palette.Accent);

            SetBrushColor(res, "ToggleSwitchFillOn", palette.Accent);
            SetBrushColor(res, "ToggleSwitchFillOnPointerOver", palette.AccentHover);
            SetBrushColor(res, "ToggleSwitchFillOnPressed", palette.AccentPressed);
            SetBrushColor(res, "ToggleSwitchStrokeOn", palette.Accent);
            SetBrushColor(res, "ToggleSwitchStrokeOnPointerOver", palette.AccentHover);
            SetBrushColor(res, "ToggleSwitchKnobFillOn", palette.TextOnAccent);
            SetBrushColor(res, "ToggleSwitchKnobFillOnPointerOver", palette.TextOnAccent);
            SetBrushColor(res, "ToggleSwitchKnobFillOnPressed", palette.TextOnAccent);

            PaletteChanged?.Invoke(this, palette);
        }

        if (_dispatcher.HasThreadAccess)
        {
            UpdateResources();
        }
        else
        {
            _dispatcher.TryEnqueue(UpdateResources);
        }
    }

    private static void SetBrushColor(ResourceDictionary res, string key, Color color)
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

    private void StartWallpaperWatcher()
    {
        try
        {
            string themesDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Themes");

            if (!Directory.Exists(themesDir)) return;

            _themesWatcher = new FileSystemWatcher(themesDir)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            _themesWatcher.Changed += (_, _) => ScheduleRefresh();
            _themesWatcher.Created += (_, _) => ScheduleRefresh();
            _themesWatcher.Renamed += (_, _) => ScheduleRefresh();
        }
        catch { }
    }

    private void ScheduleRefresh()
    {
        if (!_useWallpaperColor || _disposed) return;

        _reloadDebounceCts?.Cancel();
        _reloadDebounceCts?.Dispose();
        _reloadDebounceCts = new CancellationTokenSource();
        var token = _reloadDebounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(700, token);
                await RefreshAsync(_useWallpaperColor);
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    private static async Task<Color?> TryExtractWallpaperAccentAsync()
    {
        string? path = ResolveWallpaperPath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            // Read bytes into memory first so we never lock TranscodedWallpaper
            byte[] bytes;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[fs.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = await fs.ReadAsync(bytes.AsMemory(read, bytes.Length - read));
                    if (n == 0) break;
                    read += n;
                }
            }

            using var ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            ras.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(ras);

            const uint sampleSize = 48;
            var transform = new BitmapTransform
            {
                ScaledWidth = sampleSize,
                ScaledHeight = sampleSize,
                InterpolationMode = BitmapInterpolationMode.Linear
            };

            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            byte[] pixels = pixelData.DetachPixelData();
            return ComputeDominantVibrantColor(pixels);
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveWallpaperPath()
    {
        string transcoded = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Themes", "TranscodedWallpaper");

        string? spiPath = null;
        try
        {
            char[] buf = new char[512];
            if (SystemParametersInfoW(SPI_GETDESKWALLPAPER, (uint)buf.Length, buf, 0))
            {
                int nullIdx = Array.IndexOf(buf, '\0');
                spiPath = nullIdx >= 0 ? new string(buf, 0, nullIdx) : new string(buf);
            }
        }
        catch { }

        bool hasTrans = File.Exists(transcoded);
        bool hasSpi = !string.IsNullOrWhiteSpace(spiPath) && File.Exists(spiPath);

        if (hasTrans && hasSpi)
        {
            return File.GetLastWriteTimeUtc(transcoded) >= File.GetLastWriteTimeUtc(spiPath!)
                ? transcoded
                : spiPath;
        }

        return hasTrans ? transcoded : (hasSpi ? spiPath : null);
    }

    private static Color? ComputeDominantVibrantColor(byte[] bgra)
    {
        const int bins = 24;
        var binWeight = new double[bins];
        var binR = new double[bins];
        var binG = new double[bins];
        var binB = new double[bins];

        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            double b = bgra[i] / 255.0;
            double g = bgra[i + 1] / 255.0;
            double r = bgra[i + 2] / 255.0;

            RgbToHsl(r, g, b, out double h, out double s, out double l);

            // Skip near-black, near-white, and dull grey pixels
            if (l < 0.10 || l > 0.90 || s < 0.16) continue;

            double lScore = 1.0 - Math.Abs(l - 0.52) * 1.4;
            double weight = Math.Pow(s, 1.5) * Math.Max(0.15, lScore);

            int bin = (int)(h / (360.0 / bins)) % bins;
            binWeight[bin] += weight;
            binR[bin] += r * weight;
            binG[bin] += g * weight;
            binB[bin] += b * weight;
        }

        int bestBin = -1;
        double bestWeight = 0;
        for (int i = 0; i < bins; i++)
        {
            if (binWeight[i] > bestWeight)
            {
                bestWeight = binWeight[i];
                bestBin = i;
            }
        }

        if (bestBin < 0 || bestWeight < 1.5)
        {
            return null;
        }

        double avgR = binR[bestBin] / bestWeight;
        double avgG = binG[bestBin] / bestWeight;
        double avgB = binB[bestBin] / bestWeight;

        return Color.FromArgb(
            255,
            (byte)Math.Clamp(Math.Round(avgR * 255), 0, 255),
            (byte)Math.Clamp(Math.Round(avgG * 255), 0, 255),
            (byte)Math.Clamp(Math.Round(avgB * 255), 0, 255));
    }

    public static DynamicThemePalette BuildVibrantDarkPalette(Color raw, string sourceLabel) =>
        BuildVibrantPalette(raw, sourceLabel, isLightMode: false);

    public static DynamicThemePalette BuildVibrantPalette(Color raw, string sourceLabel, bool isLightMode)
    {
        RgbToHsl(raw.R / 255.0, raw.G / 255.0, raw.B / 255.0, out double h, out double s, out _);

        double sat = Math.Clamp(s, 0.52, 0.82);
        Color accent, accentHover, accentPressed, accentText, accentSoft, accentBorder, textOnAccent;

        if (isLightMode)
        {
            accent = HslToColor(h, Math.Min(0.86, sat + 0.05), 0.45);
            accentHover = HslToColor(h, Math.Min(0.86, sat + 0.05), 0.39);
            accentPressed = HslToColor(h, Math.Min(0.86, sat + 0.05), 0.34);
            accentText = HslToColor(h, Math.Min(0.88, sat + 0.08), 0.36);
            accentSoft = Color.FromArgb(26, accent.R, accent.G, accent.B);
            accentBorder = Color.FromArgb(145, accent.R, accent.G, accent.B);
            textOnAccent = Color.FromArgb(255, 255, 255, 255);
        }
        else
        {
            accent = HslToColor(h, sat, 0.60);
            accentHover = HslToColor(h, sat, 0.67);
            accentPressed = HslToColor(h, sat, 0.52);
            accentText = HslToColor(h, Math.Min(0.88, sat + 0.06), 0.72);
            accentSoft = Color.FromArgb(46, accent.R, accent.G, accent.B);
            accentBorder = Color.FromArgb(175, accent.R, accent.G, accent.B);

            double lum = (0.2126 * accent.R + 0.7152 * accent.G + 0.0722 * accent.B) / 255.0;
            textOnAccent = lum > 0.54
                ? Color.FromArgb(255, 14, 16, 21)
                : Color.FromArgb(255, 249, 250, 251);
        }

        return new DynamicThemePalette(accent, accentHover, accentPressed, accentSoft, accentBorder, accentText, textOnAccent, sourceLabel);
    }

    public static DynamicThemePalette CreateMonochromePalette(bool isLightMode = false) => isLightMode
        ? new DynamicThemePalette(
            Accent: Color.FromArgb(255, 31, 41, 55),
            AccentHover: Color.FromArgb(255, 17, 24, 39),
            AccentPressed: Color.FromArgb(255, 55, 65, 81),
            AccentSoft: Color.FromArgb(22, 31, 41, 55),
            AccentBorder: Color.FromArgb(130, 31, 41, 55),
            AccentText: Color.FromArgb(255, 31, 41, 55),
            TextOnAccent: Color.FromArgb(255, 255, 255, 255),
            SourceLabel: Loc.T("Accent.Mono"))
        : new DynamicThemePalette(
            Accent: Color.FromArgb(255, 229, 231, 235),
            AccentHover: Color.FromArgb(255, 243, 244, 246),
            AccentPressed: Color.FromArgb(255, 209, 213, 219),
            AccentSoft: Color.FromArgb(38, 229, 231, 235),
            AccentBorder: Color.FromArgb(190, 209, 213, 219),
            AccentText: Color.FromArgb(255, 243, 244, 246),
            TextOnAccent: Color.FromArgb(255, 17, 19, 23),
            SourceLabel: Loc.T("Accent.Mono"));

    private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
    {
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        double d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);

        if (max == r) h = ((g - b) / d) + (g < b ? 6 : 0);
        else if (max == g) h = ((b - r) / d) + 2;
        else h = ((r - g) / d) + 4;

        h *= 60.0;
    }

    private static Color HslToColor(double h, double s, double l)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = l - c / 2.0;

        double r, g, b;
        if (h < 60) { r = c; g = x; b = 0; }
        else if (h < 120) { r = x; g = c; b = 0; }
        else if (h < 180) { r = 0; g = c; b = x; }
        else if (h < 240) { r = 0; g = x; b = c; }
        else if (h < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }

        return Color.FromArgb(
            255,
            (byte)Math.Clamp(Math.Round((r + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b + m) * 255.0), 0, 255));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _reloadDebounceCts?.Cancel();
        _reloadDebounceCts?.Dispose();
        _themesWatcher?.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, [Out] char[] pvParam, uint fWinIni);
}
