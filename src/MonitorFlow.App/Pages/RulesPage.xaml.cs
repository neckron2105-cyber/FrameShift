using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;

namespace MonitorFlow.App.Pages;

public sealed partial class RulesPage : Page
{
    private bool _suppressToggle;
    private bool _suppressXInputEvents;
    private string _lastControllerSnapshot = string.Empty;
    private readonly DispatcherTimer _xInputStatusTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    public RulesPage()
    {
        InitializeComponent();
        Loaded += RulesPage_Loaded;
        Unloaded += RulesPage_Unloaded;
        _xInputStatusTimer.Tick += (_, _) => UpdateXInputStatusBadge();
    }

    private void RulesPage_Loaded(object sender, RoutedEventArgs e)
    {
        App.Controller.StateChanged += Controller_StateChanged;
        PopulatePageIcons();
        ApplyLocalizedLabels();
        RenderRules();
        _xInputStatusTimer.Start();
    }

    private void PopulatePageIcons()
    {
        TvWizardIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Wizard, 15);
        NewAppRuleIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 15);
        NewMonitorRuleIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Rules, 15, monochromeOnAccent: true);
        GamepadCardIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 24);
        TestPromptIconHost.Child = ConsoleIcons.Create(ConsoleIconKind.Controller, 15);
    }

    private void ApplyLocalizedLabels()
    {
        RulesTitleText.Text = Loc.T("Rules.Title");
        RulesSubtitleText.Text = Loc.T("Rules.Subtitle");
        TvWizardBtnText.Text = Loc.T("Rules.TvWizard");
        NewAppRuleBtnText.Text = Loc.T("Rules.NewAppRule");
        NewMonitorRuleBtnText.Text = Loc.T("Rules.NewMonitorRule");
        EngineTitleText.Text = Loc.T("Rules.EngineTitle");
        EngineDescText.Text = Loc.T("Rules.EngineDesc");
        AutomationMasterSwitch.OnContent = Loc.T("Monitors.On");
        AutomationMasterSwitch.OffContent = Loc.T("Rules.Paused");
        AppRulesHeaderText.Text = Loc.T("Rules.AppRulesHeader");
        GamepadCardTitleText.Text = Loc.T("Rules.GamepadTitle");
        GamepadCardDescText.Text = Loc.T("Rules.GamepadDesc");
        XInputEnableSwitch.OnContent = Loc.T("Monitors.On");
        XInputEnableSwitch.OffContent = Loc.T("Monitors.Off");
        XInputTargetProfileCombo.Header = Loc.T("Rules.OfferProfile");
        XInputRevertProfileCombo.Header = Loc.T("Rules.OnDisconnectAll");
        XInputTimeoutBox.Header = Loc.T("Rules.TimeoutSec");
        XInputAskConfirmCheck.Content = Loc.T("Rules.AskBeforeSwitch");
        XInputGamepadConfirmCheck.Content = Loc.T("Rules.HoldConfirmCheck");
        XInputRevertCheck.Content = Loc.T("Rules.RevertOnDisconnect");
        XInputProtectGameRevertCheck.Content = Loc.T("Rules.ProtectRevertInGames");
        TestPromptBtnText.Text = Loc.T("Rules.TestPrompt");
        PerControllerHeaderText.Text = Loc.T("Rules.PerControllerTitle");
        AssignControllerBtnText.Text = Loc.T("Rules.PerControllerAssignBtn");
        PerControllerCaveatText.Text = Loc.T("Rules.PerControllerCaveat");
        MonitorRulesHeaderText.Text = Loc.T("Rules.MonitorRulesHeader");
    }

    private void RulesPage_Unloaded(object sender, RoutedEventArgs e)
    {
        _xInputStatusTimer.Stop();
        App.Controller.StateChanged -= Controller_StateChanged;
    }

    private void Controller_StateChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RenderRules);
    }

    private void RenderRules()
    {
        _suppressToggle = true;
        AutomationMasterSwitch.IsOn = App.Controller.Config.Settings.AutomationEnabled;
        _suppressToggle = false;

        RenderXInputCard();
        RenderAppRules();

        RulesListPanel.Children.Clear();

        var rules = App.Controller.Config.Rules.OrderBy(r => r.Priority).ToList();
        if (rules.Count == 0)
        {
            RulesListPanel.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(24),
                Child = new StackPanel
                {
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        ConsoleIcons.Create(ConsoleIconKind.Rules, 34),
                        new TextBlock
                        {
                            Text = Loc.T("Rules.MonitorRulesEmptyTitle"),
                            FontSize = 16,
                            FontWeight = FontWeights.SemiBold,
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = Loc.T("Rules.MonitorRulesEmptyDesc"),
                            TextWrapping = TextWrapping.Wrap,
                            MaxWidth = 540,
                            TextAlignment = TextAlignment.Center,
                            Opacity = 0.75
                        }
                    }
                }
            });
            return;
        }

        foreach (var rule in rules)
        {
            RulesListPanel.Children.Add(BuildRuleCard(rule));
        }
    }

    private void AutomationMasterSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggle) return;
        App.Controller.Config.Settings.AutomationEnabled = AutomationMasterSwitch.IsOn;
        App.Controller.SaveConfig();
    }

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }
}
