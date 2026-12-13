using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using MonitorFlow.App.Services;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace MonitorFlow.App;

public sealed partial class ProfileScreen : UserControl
{
    public ProfileScreen()
    {
        InitializeComponent();
    }

    internal void SetState(string name, Color accent, bool enabled, bool primary, bool missing)
    {
        Frame.Width = primary ? 104 : enabled ? 80 : 55;
        Frame.Height = primary ? 62 : enabled ? 49 : 36;
        Frame.BorderBrush = new SolidColorBrush(missing ? BannerVisuals.Amber :
            enabled ? accent : Color.FromArgb(255, 107, 128, 157));
        Opacity = enabled ? 1 : 0.6;
        Landscape.Visibility = enabled && !missing ? Visibility.Visible : Visibility.Collapsed;
        Light.Color = accent;
        if (accent == BannerVisuals.Violet) Horizon.Color = Color.FromArgb(255, 94, 75, 185);

        var status = Loc.T(missing ? "Hud.Unavailable" : primary ? "Hud.Primary" :
            enabled ? "Hud.Active" : "Hud.Standby");
        string label = $"{name} · {status}";
        ToolTipService.SetToolTip(this, label);
        AutomationProperties.SetName(this, label);
        if (enabled && !missing && new UISettings().AnimationsEnabled)
        {
            var animation = new Storyboard();
            BannerVisuals.Animate(animation, Landscape, "Opacity", 0, 1, 250);
            animation.Begin();
        }
    }
}
