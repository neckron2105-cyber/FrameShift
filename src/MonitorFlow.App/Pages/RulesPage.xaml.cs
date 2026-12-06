using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;
using Windows.UI;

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

    private void UpdateXInputStatusBadge()
    {
        var controllers = App.Controller.XInputService.GetConnectedControllers();
        int connectedCount = Math.Max(controllers.Count, App.Controller.XInputService.GetConnectedSlots().Count);
        XInputStatusText.Text = connectedCount > 0
            ? Loc.F("Rules.ControllersConnected", connectedCount)
            : Loc.T("Rules.NoControllerNow");

        string snapshot = string.Join("|", controllers.Select(c => c.DeviceId));
        if (!string.Equals(snapshot, _lastControllerSnapshot, StringComparison.Ordinal))
        {
            _lastControllerSnapshot = snapshot;
            RenderControllerAssignments();
        }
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

    private void RenderAppRules()
    {
        AppRulesListPanel.Children.Clear();
        var rules = App.Controller.Config.ProcessRules.OrderBy(r => r.Priority).ToList();
        if (rules.Count == 0)
        {
            AppRulesListPanel.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
                BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(18, 14, 18, 14),
                Child = new TextBlock
                {
                    Text = Loc.T("Rules.AppRulesEmpty"),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
                }
            });
            return;
        }

        foreach (var rule in rules)
        {
            AppRulesListPanel.Children.Add(BuildAppRuleCard(rule));
        }
    }

    private Border BuildAppRuleCard(ProcessTriggerRule rule)
    {
        var targetProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
        var revertProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.RevertProfileId);
        bool isActiveNow = App.Controller.ProcessRuleEngine.IsRuleCurrentlyActive(rule.Id);

        string revertText = rule.RevertMode switch
        {
            RuleRevertMode.RestorePreviousProfile => Loc.T("Rules.OnCloseRestore"),
            RuleRevertMode.ApplySpecificProfile => Loc.F("Rules.OnCloseApply", revertProfile?.Name ?? "—"),
            _ => Loc.T("Rules.OnCloseNothing")
        };

        var card = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 14, 18, 14)
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 5 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(ConsoleIcons.Create(ConsoleIconKind.Controller, 16));
        titleRow.Children.Add(new TextBlock
        {
            Text = rule.Name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });

        if (isActiveNow)
        {
            titleRow.Children.Add(new TextBlock
            {
                Text = "· " + Loc.T("Rules.ActiveNow"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        left.Children.Add(titleRow);
        left.Children.Add(new TextBlock
        {
            Text = Loc.F("Rules.WhenOpens", ProcessService.NormalizeProcessName(rule.ProcessName), targetProfile?.Name ?? "—"),
            FontSize = 13
        });
        left.Children.Add(new TextBlock
        {
            Text = revertText,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

        var enableSwitch = new ToggleSwitch { IsOn = rule.IsEnabled, OnContent = "", OffContent = "", MinWidth = 44 };
        enableSwitch.Toggled += (_, _) =>
        {
            rule.IsEnabled = enableSwitch.IsOn;
            App.Controller.SaveConfig();
        };
        right.Children.Add(enableSwitch);

        var testBtn = new Button { Content = Loc.T("Rules.Test") };
        testBtn.Click += async (_, _) =>
        {
            if (targetProfile is null) return;
            await App.Controller.ApplyProfileAsync(targetProfile, wasAutomatic: false);
        };
        right.Children.Add(testBtn);

        var editBtn = new Button { Content = Loc.T("Rules.Edit") };
        editBtn.Click += async (_, _) => await ShowAppRuleEditorDialogAsync(rule);
        right.Children.Add(editBtn);

        var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 } };
        delBtn.Click += (_, _) =>
        {
            App.Controller.Config.ProcessRules.Remove(rule);
            App.Controller.SaveConfig();
            RenderRules();
        };
        right.Children.Add(delBtn);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        card.Child = grid;
        return card;
    }

    private async void NewAppRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Profiles.EmptyTitle"));
            return;
        }
        await ShowAppRuleEditorDialogAsync(null);
    }

    private async Task ShowAppRuleEditorDialogAsync(ProcessTriggerRule? existing)
    {
        var profiles = App.Controller.Config.Profiles;
        if (profiles.Count == 0) return;

        var runningApps = App.Controller.ProcessService.GetRunningUserAppNames();

        var nameBox = new TextBox
        {
            Header = Loc.T("Rules.RuleName"),
            Text = existing?.Name ?? "Auto Modo juego"
        };

        var runningPicker = new ComboBox
        {
            Header = Loc.T("Rules.RunningAppsPicker"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        runningPicker.Items.Add("—");
        foreach (var app in runningApps)
        {
            runningPicker.Items.Add(app);
        }
        runningPicker.SelectedIndex = 0;

        var procBox = new TextBox
        {
            Header = Loc.T("Rules.ProcessNameHeader"),
            PlaceholderText = "cyberpunk2077",
            Text = existing?.ProcessName ?? string.Empty
        };

        runningPicker.SelectionChanged += (_, _) =>
        {
            if (runningPicker.SelectedIndex > 0 && runningPicker.SelectedItem is string picked)
            {
                procBox.Text = picked;
                if (existing is null)
                {
                    nameBox.Text = $"Auto: {picked}";
                }
            }
        };

        var targetCombo = new ComboBox { Header = Loc.T("Rules.TargetProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selTarget = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            targetCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.TargetProfileId) selTarget = i;
        }
        targetCombo.SelectedIndex = selTarget;

        var revertCombo = new ComboBox { Header = Loc.T("Rules.OnExitAction"), HorizontalAlignment = HorizontalAlignment.Stretch };
        revertCombo.Items.Add(Loc.T("Rules.RevertRestore"));
        revertCombo.Items.Add(Loc.T("Rules.RevertSpecific"));
        revertCombo.Items.Add(Loc.T("Rules.RevertNothing"));
        revertCombo.SelectedIndex = existing?.RevertMode switch
        {
            RuleRevertMode.ApplySpecificProfile => 1,
            RuleRevertMode.DoNothing => 2,
            _ => 0
        };

        var revertProfileCombo = new ComboBox { Header = Loc.T("Rules.RevertProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selRev = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            revertProfileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.RevertProfileId) selRev = i;
        }
        revertProfileCombo.SelectedIndex = selRev;
        revertProfileCombo.Visibility = revertCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        revertCombo.SelectionChanged += (_, _) =>
            revertProfileCombo.Visibility = revertCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

        var content = new StackPanel
        {
            Spacing = 12,
            Width = 468,
            Children =
            {
                DialogChrome.CreateSection(Loc.T("Dialog.SectionProcess"), nameBox, runningPicker, procBox),
                DialogChrome.CreateSection(Loc.T("Dialog.SectionAction"), targetCombo, revertCombo, revertProfileCombo)
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7FC",
            title: existing is null ? Loc.T("Rules.AppRuleDialogNew") : Loc.T("Rules.AppRuleDialogEdit"),
            subtitle: Loc.T("Dialog.AppRuleSub"),
            content: content,
            primaryButtonText: Loc.T("Rules.Save"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        string normalizedProc = ProcessService.NormalizeProcessName(procBox.Text);
        if (string.IsNullOrWhiteSpace(normalizedProc))
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Rules.ProcessRequired"));
            return;
        }

        var chosenTarget = profiles[Math.Max(0, targetCombo.SelectedIndex)];
        var chosenRevert = profiles[Math.Max(0, revertProfileCombo.SelectedIndex)];

        var rule = existing ?? new ProcessTriggerRule();
        rule.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? $"Auto: {normalizedProc}" : nameBox.Text.Trim();
        rule.ProcessName = normalizedProc;
        rule.TargetProfileId = chosenTarget.Id;
        rule.RevertMode = revertCombo.SelectedIndex switch
        {
            1 => RuleRevertMode.ApplySpecificProfile,
            2 => RuleRevertMode.DoNothing,
            _ => RuleRevertMode.RestorePreviousProfile
        };
        rule.RevertProfileId = rule.RevertMode == RuleRevertMode.ApplySpecificProfile ? chosenRevert.Id : null;

        if (existing is null)
        {
            App.Controller.Config.ProcessRules.Add(rule);
        }

        App.Controller.SaveConfig();
        RenderRules();
        ShowInfo(InfoBarSeverity.Success, Loc.F("Rules.AppRuleSaved", rule.Name));
    }

    private Border BuildRuleCard(AutomationRule rule)
    {
        var targetProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.TargetProfileId);
        var revertProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == rule.RevertProfileId);
        bool isActiveNow = App.Controller.RuleEngine.IsRuleCurrentlyActive(rule.Id);

        string triggerVerb = rule.TriggerEvent == RuleTriggerEvent.MonitorConnected
            ? "se ENCIENDA / CONECTE"
            : "se APAGUE / DESCONECTE";

        string revertText = rule.TriggerEvent == RuleTriggerEvent.MonitorConnected
            ? rule.RevertMode switch
            {
                RuleRevertMode.RestorePreviousProfile => "Al apagarse: restaurar estado/perfil anterior",
                RuleRevertMode.ApplySpecificProfile => $"Al apagarse: aplicar '{revertProfile?.Name ?? "(perfil no encontrado)"}'",
                _ => "Al apagarse: no revertir"
            }
            : "Regla de desconexión directa";

        var card = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 14, 18, 14)
        };

        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 6 };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(ConsoleIcons.Create(ConsoleIconKind.Rules, 16));
        titleRow.Children.Add(new TextBlock
        {
            Text = rule.Name,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        titleRow.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 2, 7, 2),
            Child = new TextBlock { Text = $"Prioridad {rule.Priority}", FontSize = 11 }
        });

        if (isActiveNow)
        {
            titleRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(45, 16, 185, 129)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = "Activa ahora",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 16, 185, 129))
                }
            });
        }

        left.Children.Add(titleRow);
        left.Children.Add(new TextBlock
        {
            Text = $"SI '{rule.TriggerMonitorName}' {triggerVerb}  →  Aplicar perfil '{targetProfile?.Name ?? "(perfil eliminado)"}'",
            FontSize = 13
        });
        left.Children.Add(new TextBlock
        {
            Text = rule.DelayMs > 0 ? $"{revertText} · Retardo {rule.DelayMs} ms" : revertText,
            FontSize = 12,
            Opacity = 0.72
        });

        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        // Right controls
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

        var enableSwitch = new ToggleSwitch { IsOn = rule.IsEnabled, OnContent = "", OffContent = "", MinWidth = 44 };
        enableSwitch.Toggled += (_, _) =>
        {
            rule.IsEnabled = enableSwitch.IsOn;
            App.Controller.SaveConfig();
        };
        right.Children.Add(enableSwitch);

        var testBtn = new Button { Content = "Probar" };
        testBtn.Click += async (_, _) =>
        {
            if (targetProfile is null)
            {
                ShowInfo(InfoBarSeverity.Warning, "El perfil asignado a esta regla ya no existe.");
                return;
            }
            await App.Controller.ApplyProfileAsync(targetProfile, wasAutomatic: false);
        };
        right.Children.Add(testBtn);

        var editBtn = new Button { Content = "Editar" };
        editBtn.Click += async (_, _) => await ShowRuleEditorDialogAsync(rule);
        right.Children.Add(editBtn);

        var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 } };
        delBtn.Click += (_, _) =>
        {
            App.Controller.Config.Rules.Remove(rule);
            App.Controller.SaveConfig();
            RenderRules();
        };
        right.Children.Add(delBtn);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        card.Child = grid;
        return card;
    }

    private void AutomationMasterSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggle) return;
        App.Controller.Config.Settings.AutomationEnabled = AutomationMasterSwitch.IsOn;
        App.Controller.SaveConfig();
    }

    private async void NewRuleButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, "Primero crea al menos un Perfil en la pestaña 'Perfiles' o usa 'Asistente: TV de Sala'.");
            return;
        }

        await ShowRuleEditorDialogAsync(null);
    }

    private async Task ShowRuleEditorDialogAsync(AutomationRule? existing)
    {
        var monitors = App.Controller.GetAllKnownAndLiveMonitors();
        var profiles = App.Controller.Config.Profiles;

        if (monitors.Count == 0 || profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, "Necesitas al menos una pantalla detectada y un perfil guardado.");
            return;
        }

        var nameBox = new TextBox
        {
            Header = Loc.T("Rules.RuleName"),
            Text = existing?.Name ?? "Encender TV de sala"
        };

        var monitorCombo = new ComboBox { Header = Loc.T("Dialog.TriggerMonitor"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selMon = 0;
        for (int i = 0; i < monitors.Count; i++)
        {
            monitorCombo.Items.Add($"{monitors[i].FriendlyName} ({monitors[i].OutputTechnology})");
            if (existing is not null && string.Equals(monitors[i].MonitorId, existing.TriggerMonitorId, StringComparison.OrdinalIgnoreCase))
            {
                selMon = i;
            }
        }
        monitorCombo.SelectedIndex = selMon;

        var eventCombo = new ComboBox { Header = Loc.T("Dialog.WhenEvent"), HorizontalAlignment = HorizontalAlignment.Stretch };
        eventCombo.Items.Add(Loc.T("Dialog.EventConnect"));
        eventCombo.Items.Add(Loc.T("Dialog.EventDisconnect"));
        eventCombo.SelectedIndex = existing?.TriggerEvent == RuleTriggerEvent.MonitorDisconnected ? 1 : 0;

        var targetCombo = new ComboBox { Header = Loc.T("Rules.TargetProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selTarget = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            targetCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.TargetProfileId) selTarget = i;
        }
        targetCombo.SelectedIndex = selTarget;

        var revertCombo = new ComboBox { Header = Loc.T("Dialog.OnMonitorOff"), HorizontalAlignment = HorizontalAlignment.Stretch };
        revertCombo.Items.Add(Loc.T("Rules.RevertRestore"));
        revertCombo.Items.Add(Loc.T("Rules.RevertSpecific"));
        revertCombo.Items.Add(Loc.T("Rules.RevertNothing"));
        revertCombo.SelectedIndex = existing?.RevertMode switch
        {
            RuleRevertMode.ApplySpecificProfile => 1,
            RuleRevertMode.DoNothing => 2,
            _ => 0
        };

        var revertProfileCombo = new ComboBox { Header = Loc.T("Rules.RevertProfile"), HorizontalAlignment = HorizontalAlignment.Stretch };
        int selRev = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            revertProfileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.RevertProfileId) selRev = i;
        }
        revertProfileCombo.SelectedIndex = selRev;
        revertProfileCombo.Visibility = revertCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        revertCombo.SelectionChanged += (_, _) =>
            revertProfileCombo.Visibility = revertCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

        var priorityBox = new NumberBox
        {
            Header = Loc.T("Dialog.PriorityLabel"),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Minimum = 1,
            Maximum = 100,
            Value = existing?.Priority ?? 10
        };
        var delayBox = new NumberBox
        {
            Header = Loc.T("Dialog.DelayLabel"),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Minimum = 0,
            Maximum = 15000,
            SmallChange = 500,
            Value = existing?.DelayMs ?? 0
        };

        var content = new StackPanel
        {
            Spacing = 12,
            Width = 480,
            Children =
            {
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionTrigger"),
                    nameBox,
                    DialogChrome.CreateTwoColumnRow(monitorCombo, eventCombo)),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionAction"),
                    targetCombo,
                    revertCombo,
                    revertProfileCombo),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionAdvanced"),
                    DialogChrome.CreateTwoColumnRow(priorityBox, delayBox))
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE945",
            title: existing is null ? Loc.T("Dialog.MonitorRuleNew") : Loc.T("Dialog.MonitorRuleEdit"),
            subtitle: Loc.T("Dialog.MonitorRuleSub"),
            content: content,
            primaryButtonText: Loc.T("Rules.Save"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var chosenMon = monitors[Math.Max(0, monitorCombo.SelectedIndex)];
        var chosenTarget = profiles[Math.Max(0, targetCombo.SelectedIndex)];
        var chosenRevert = profiles[Math.Max(0, revertProfileCombo.SelectedIndex)];

        var rule = existing ?? new AutomationRule();
        rule.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? $"Regla {chosenMon.FriendlyName}" : nameBox.Text.Trim();
        rule.TriggerMonitorId = chosenMon.MonitorId;
        rule.TriggerMonitorName = chosenMon.FriendlyName;
        rule.TriggerEdidManufactureId = chosenMon.EdidManufactureId;
        rule.TriggerEdidProductCodeId = chosenMon.EdidProductCodeId;
        rule.TriggerEvent = eventCombo.SelectedIndex == 1 ? RuleTriggerEvent.MonitorDisconnected : RuleTriggerEvent.MonitorConnected;
        rule.TargetProfileId = chosenTarget.Id;
        rule.RevertMode = revertCombo.SelectedIndex switch
        {
            1 => RuleRevertMode.ApplySpecificProfile,
            2 => RuleRevertMode.DoNothing,
            _ => RuleRevertMode.RestorePreviousProfile
        };
        rule.RevertProfileId = rule.RevertMode == RuleRevertMode.ApplySpecificProfile ? chosenRevert.Id : null;
        rule.Priority = !double.IsNaN(priorityBox.Value) ? (int)priorityBox.Value : 10;
        rule.DelayMs = !double.IsNaN(delayBox.Value) ? (int)delayBox.Value : 0;

        if (existing is null)
        {
            App.Controller.Config.Rules.Add(rule);
        }

        App.Controller.SaveConfig();
        RenderRules();
        ShowInfo(InfoBarSeverity.Success, $"Regla '{rule.Name}' guardada.");
    }

    private async void LivingRoomWizardButton_Click(object sender, RoutedEventArgs e)
    {
        var monitors = App.Controller.GetAllKnownAndLiveMonitors();
        if (monitors.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, "No hay pantallas detectadas aún.");
            return;
        }

        var tvCombo = new ComboBox { Header = Loc.T("Dialog.WizardTvLabel"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var m in monitors)
        {
            tvCombo.Items.Add($"{m.FriendlyName} ({m.OutputTechnology})");
        }
        tvCombo.SelectedIndex = monitors.Count - 1;

        var hdrCheck = new CheckBox { Content = Loc.T("Dialog.WizardHdrCheck"), IsChecked = false };

        var audioDevices = App.Controller.CurrentAudioDevices;
        var tvAudioCombo = new ComboBox { Header = Loc.T("Dialog.WizardTvAudio"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var workAudioCombo = new ComboBox { Header = Loc.T("Dialog.WizardWorkAudio"), HorizontalAlignment = HorizontalAlignment.Stretch };
        tvAudioCombo.Items.Add(Loc.T("Dialog.WizardNoChange"));
        workAudioCombo.Items.Add(Loc.T("Dialog.WizardNoChange"));
        foreach (var a in audioDevices)
        {
            tvAudioCombo.Items.Add(a);
            workAudioCombo.Items.Add(a);
        }
        tvAudioCombo.SelectedIndex = 0;
        workAudioCombo.SelectedIndex = audioDevices.Count > 0 ? 1 : 0;

        var appBox = new TextBox
        {
            Header = Loc.T("Dialog.WizardAppLabel"),
            PlaceholderText = "steam://open/bigpicture"
        };

        var videoTestStatus = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        var testVideoBtn = new Button { Content = Loc.T("Dialog.WizardTestVideo") };
        testVideoBtn.Click += (_, _) =>
        {
            var chosenTv = monitors[Math.Max(0, tvCombo.SelectedIndex)];
            var liveTv = App.Controller.DisplayService.GetMonitors(includeModes: false)
                .FirstOrDefault(m => m.IsAvailable && m.Matches(chosenTv.MonitorId, chosenTv.EdidManufactureId, chosenTv.EdidProductCodeId));

            if (liveTv is null)
            {
                videoTestStatus.Text = Loc.F("Dialog.WizardVideoFail", chosenTv.FriendlyName);
                videoTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                videoTestStatus.Visibility = Visibility.Visible;
                return;
            }

            var testEntries = new List<MonitorProfileEntry>
            {
                new()
                {
                    MonitorId = liveTv.MonitorId,
                    MonitorFriendlyName = liveTv.FriendlyName,
                    EdidManufactureId = liveTv.EdidManufactureId,
                    EdidProductCodeId = liveTv.EdidProductCodeId,
                    Action = MonitorAction.Enable,
                    IsPrimary = true
                }
            };
            var res = App.Controller.DisplayService.ApplyDisplayConfiguration(testEntries);
            videoTestStatus.Text = res.Success
                ? Loc.F("Dialog.WizardVideoOk", chosenTv.FriendlyName)
                : res.Message;
            videoTestStatus.Foreground = new SolidColorBrush(res.Success
                ? Color.FromArgb(255, 34, 197, 94)
                : Color.FromArgb(255, 245, 158, 11));
            videoTestStatus.Visibility = Visibility.Visible;
            App.Controller.RefreshDevices(includeModes: false);
        };

        var audioTestStatus = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        var testAudioBtn = new Button { Content = Loc.T("Dialog.WizardTestAudio") };
        testAudioBtn.Click += async (_, _) =>
        {
            if (tvAudioCombo.SelectedItem is not AudioDeviceInfo chosenAudio)
            {
                audioTestStatus.Text = Loc.T("Dialog.WizardAudioSelectFirst");
                audioTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                audioTestStatus.Visibility = Visibility.Visible;
                return;
            }

            testAudioBtn.IsEnabled = false;
            try
            {
                var res = await App.Controller.AudioService.SetDefaultPlaybackDeviceAsync(chosenAudio.Id, retryTimeoutMs: 2500);
                if (res.Success)
                {
                    App.Controller.SoundService.Play(AppSoundEffect.ProfileSwitched);
                    audioTestStatus.Text = Loc.F("Dialog.WizardAudioOk", chosenAudio.Name);
                    audioTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
                }
                else
                {
                    audioTestStatus.Text = Loc.F("Dialog.WizardAudioFail", chosenAudio.Name);
                    audioTestStatus.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                }
                audioTestStatus.Visibility = Visibility.Visible;
            }
            finally
            {
                testAudioBtn.IsEnabled = true;
            }
        };

        var wizardContent = new StackPanel
        {
            Spacing = 12,
            Width = 480,
            Children =
            {
                DialogChrome.CreateSection(Loc.T("Dialog.SectionTv"), tvCombo, hdrCheck, testVideoBtn, videoTestStatus),
                DialogChrome.CreateSection(
                    Loc.T("Dialog.SectionAudioLaunch"),
                    DialogChrome.CreateTwoColumnRow(tvAudioCombo, workAudioCombo),
                    testAudioBtn,
                    audioTestStatus,
                    appBox)
            }
        };

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7F4",
            title: Loc.T("Dialog.WizardTitle"),
            subtitle: Loc.T("Dialog.WizardSub"),
            content: wizardContent,
            primaryButtonText: Loc.T("Dialog.WizardCreate"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var tvMonitor = monitors[Math.Max(0, tvCombo.SelectedIndex)];
        var tvAudio = tvAudioCombo.SelectedItem as AudioDeviceInfo;
        var workAudio = workAudioCombo.SelectedItem as AudioDeviceInfo;

        var (work, tv, rule) = App.Controller.CreateLivingRoomTvWizard(
            tvMonitor,
            hdrCheck.IsChecked == true,
            tvAudio,
            workAudio,
            appBox.Text);

        RenderRules();
        ShowInfo(InfoBarSeverity.Success,
            $"¡Listo! Se crearon '{work.Name}', '{tv.Name}' y la regla automática '{rule.Name}'.");
    }

    private static void ShowInfo(InfoBarSeverity severity, string message)
    {
        App.ShowNotification(severity, message);
    }

    private void RenderXInputCard()
    {
        _suppressXInputEvents = true;
        try
        {
            var cfg = App.Controller.Config.XInputTrigger;
            var profiles = App.Controller.Config.Profiles;

            int connectedCount = App.Controller.XInputService.GetConnectedSlots().Count;
            XInputStatusText.Text = connectedCount > 0
                ? $"· {connectedCount} control(es) conectado(s)"
                : "· Ningún control conectado ahora";

            XInputEnableSwitch.IsOn = cfg.IsEnabled;
            XInputAskConfirmCheck.IsChecked = cfg.AskConfirmation;
            XInputGamepadConfirmCheck.IsChecked = cfg.AllowGamepadConfirm;
            XInputRevertCheck.IsChecked = cfg.RevertOnAllDisconnected;
            XInputProtectGameRevertCheck.IsChecked = cfg.ProtectRevertInGames;
            XInputProtectGameRevertCheck.IsEnabled = cfg.RevertOnAllDisconnected;
            XInputTimeoutBox.Value = Math.Clamp(cfg.PromptTimeoutSeconds, 5, 60);

            XInputTargetProfileCombo.Items.Clear();
            int targetIdx = -1;
            for (int i = 0; i < profiles.Count; i++)
            {
                XInputTargetProfileCombo.Items.Add(profiles[i].Name);
                if (profiles[i].Id == cfg.TargetProfileId) targetIdx = i;
            }
            if (targetIdx < 0 && profiles.Count > 0)
            {
                targetIdx = profiles.FindIndex(p =>
                    p.Name.Contains("TV", StringComparison.OrdinalIgnoreCase) ||
                    p.Name.Contains("Sala", StringComparison.OrdinalIgnoreCase) ||
                    p.Monitors.Count(m => m.Action == MonitorAction.Enable) == 1);
                if (targetIdx < 0) targetIdx = 0;
            }
            XInputTargetProfileCombo.SelectedIndex = targetIdx;

            XInputRevertProfileCombo.Items.Clear();
            XInputRevertProfileCombo.Items.Add("Restaurar estado/perfil anterior");
            int revertIdx = 0;
            for (int i = 0; i < profiles.Count; i++)
            {
                XInputRevertProfileCombo.Items.Add(profiles[i].Name);
                if (profiles[i].Id == cfg.RevertProfileId) revertIdx = i + 1;
            }
            XInputRevertProfileCombo.SelectedIndex = revertIdx;
            XInputRevertProfileCombo.IsEnabled = cfg.RevertOnAllDisconnected;

            RenderControllerAssignments();
        }
        finally
        {
            _suppressXInputEvents = false;
        }
    }

    private void RenderControllerAssignments()
    {
        ControllerAssignmentsPanel.Children.Clear();
        var assignments = App.Controller.Config.XInputTrigger.ControllerAssignments;
        var liveControllers = App.Controller.XInputService.GetConnectedControllers();

        if (assignments.Count == 0)
        {
            ControllerAssignmentsPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("Rules.PerControllerEmpty"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            });
            return;
        }

        foreach (var item in assignments)
        {
            bool isConnectedNow = liveControllers.Any(c =>
                string.Equals(c.DeviceId, item.ControllerId, StringComparison.OrdinalIgnoreCase) ||
                (!c.IsUniqueHardwareId && item.VendorId != 0 && c.VendorId == item.VendorId && c.ProductId == item.ProductId));

            var profile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == item.TargetProfileId);

            var rowCard = new Border
            {
                Background = (Brush)Application.Current.Resources["GraphiteRecessedBrush"],
                BorderBrush = (Brush)Application.Current.Resources["GraphiteSubtleBorderBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10)
            };

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            var topLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

            topLine.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(isConnectedNow
                    ? Color.FromArgb(255, 34, 197, 94)
                    : Color.FromArgb(255, 100, 112, 132)),
                VerticalAlignment = VerticalAlignment.Center
            });

            topLine.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.ControllerName) ? "Control" : item.ControllerName,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });

            string platformLabel = item.IsPlayStation ? "PlayStation" : "Xbox / XInput";
            string connLabel = isConnectedNow ? Loc.T("Rules.PerControllerConnectedNow") : Loc.T("Rules.PerControllerOffline");
            topLine.Children.Add(new TextBlock
            {
                Text = $"· {platformLabel} · {connLabel}",
                FontSize = 11.5,
                Foreground = isConnectedNow
                    ? new SolidColorBrush(Color.FromArgb(255, 34, 197, 94))
                    : (Brush)Application.Current.Resources["GraphiteMutedTextBrush"],
                VerticalAlignment = VerticalAlignment.Center
            });

            left.Children.Add(topLine);

            string modeLabel = item.AutoSwitchWithoutPrompt
                ? Loc.T("Rules.PerControllerAutoBadge")
                : Loc.T("Rules.PerControllerAskBadge");
            left.Children.Add(new TextBlock
            {
                Text = $"→  {profile?.Name ?? "—"}   ·   {modeLabel}",
                FontSize = 12.5,
                Foreground = (Brush)Application.Current.Resources["GraphiteSecondaryTextBrush"]
            });

            var revProfile = App.Controller.Config.Profiles.FirstOrDefault(p => p.Id == item.RevertProfileId);
            string offText = item.RevertMode switch
            {
                RuleRevertMode.ApplySpecificProfile => Loc.F("Rules.PerControllerOffApply", revProfile?.Name ?? "—"),
                RuleRevertMode.DoNothing => Loc.T("Rules.PerControllerOffNothing"),
                _ => Loc.T("Rules.PerControllerOffRestore")
            };
            left.Children.Add(new TextBlock
            {
                Text = offText,
                FontSize = 11.5,
                Foreground = (Brush)Application.Current.Resources["GraphiteMutedTextBrush"]
            });

            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };

            var sw = new ToggleSwitch { IsOn = item.IsEnabled, OnContent = "", OffContent = "", MinWidth = 44 };
            sw.Toggled += (_, _) =>
            {
                item.IsEnabled = sw.IsOn;
                App.Controller.SaveConfig();
            };
            right.Children.Add(sw);

            var editBtn = new Button { Content = Loc.T("Rules.Edit") };
            editBtn.Click += async (_, _) => await ShowControllerAssignmentDialogAsync(item);
            right.Children.Add(editBtn);

            var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 13 } };
            delBtn.Click += (_, _) =>
            {
                App.Controller.Config.XInputTrigger.ControllerAssignments.Remove(item);
                App.Controller.SaveConfig();
                RenderControllerAssignments();
            };
            right.Children.Add(delBtn);

            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            rowCard.Child = grid;
            ControllerAssignmentsPanel.Children.Add(rowCard);
        }
    }

    private async void AssignControllerButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, Loc.T("Profiles.EmptyTitle"));
            return;
        }

        await ShowControllerAssignmentDialogAsync(null);
    }

    private async Task ShowControllerAssignmentDialogAsync(ControllerProfileAssignment? existing)
    {
        var profiles = App.Controller.Config.Profiles;
        if (profiles.Count == 0) return;

        var detectedControllers = App.Controller.XInputService.GetConnectedControllers().ToList();

        var controllerCombo = new ComboBox
        {
            Header = Loc.T("Rules.PerControllerPicker"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var noCtrlWarning = new TextBlock
        {
            Text = Loc.T("Rules.PerControllerNoneDetected"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            Visibility = Visibility.Collapsed
        };

        var nicknameBox = new TextBox
        {
            Header = Loc.T("Rules.PerControllerNickname"),
            PlaceholderText = "Control Sala",
            Text = existing?.ControllerName ?? string.Empty
        };

        void PopulateDetectedControllers()
        {
            detectedControllers = App.Controller.XInputService.GetConnectedControllers().ToList();
            controllerCombo.Items.Clear();

            if (existing is not null)
            {
                string existingTag = existing.VendorId != 0
                    ? $"{existing.ControllerName} ({existing.VendorId:X4}:{existing.ProductId:X4})"
                    : existing.ControllerName;
                controllerCombo.Items.Add(existingTag);
                controllerCombo.SelectedIndex = 0;
                controllerCombo.IsEnabled = false;
                noCtrlWarning.Visibility = Visibility.Collapsed;
                return;
            }

            foreach (var c in detectedControllers)
            {
                string idHint = c.VendorId != 0 ? $" ({c.VendorId:X4}:{c.ProductId:X4})" : string.Empty;
                controllerCombo.Items.Add($"{c.DisplayName}{idHint}");
            }

            if (detectedControllers.Count > 0)
            {
                controllerCombo.SelectedIndex = 0;
                controllerCombo.IsEnabled = true;
                noCtrlWarning.Visibility = Visibility.Collapsed;
                if (string.IsNullOrWhiteSpace(nicknameBox.Text))
                {
                    nicknameBox.Text = detectedControllers[0].DisplayName;
                }
            }
            else
            {
                controllerCombo.IsEnabled = false;
                noCtrlWarning.Visibility = Visibility.Visible;
            }
        }

        controllerCombo.SelectionChanged += (_, _) =>
        {
            if (existing is null &&
                controllerCombo.SelectedIndex >= 0 &&
                controllerCombo.SelectedIndex < detectedControllers.Count)
            {
                nicknameBox.Text = detectedControllers[controllerCombo.SelectedIndex].DisplayName;
            }
        };

        var detectBtn = new Button
        {
            Content = Loc.T("Rules.PerControllerDetectBtn"),
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = existing is null ? Visibility.Visible : Visibility.Collapsed
        };

        var profileCombo = new ComboBox
        {
            Header = Loc.T("Rules.TargetProfile"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        int profIdx = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            profileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.TargetProfileId)
            {
                profIdx = i;
            }
        }
        profileCombo.SelectedIndex = profIdx;

        var autoSwitchCheck = new CheckBox
        {
            Content = Loc.T("Rules.PerControllerAutoSwitch"),
            IsChecked = existing?.AutoSwitchWithoutPrompt ?? false
        };

        var revertModeCombo = new ComboBox
        {
            Header = Loc.T("Rules.PerControllerOnOffHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        revertModeCombo.Items.Add(Loc.T("Rules.RevertRestore"));
        revertModeCombo.Items.Add(Loc.T("Rules.RevertSpecific"));
        revertModeCombo.Items.Add(Loc.T("Rules.RevertNothing"));
        revertModeCombo.SelectedIndex = existing?.RevertMode switch
        {
            RuleRevertMode.ApplySpecificProfile => 1,
            RuleRevertMode.DoNothing => 2,
            _ => 0
        };

        var revertProfileCombo = new ComboBox
        {
            Header = Loc.T("Rules.PerControllerRevertProfile"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        int revProfIdx = 0;
        for (int i = 0; i < profiles.Count; i++)
        {
            revertProfileCombo.Items.Add(profiles[i].Name);
            if (existing is not null && profiles[i].Id == existing.RevertProfileId)
            {
                revProfIdx = i;
            }
        }
        revertProfileCombo.SelectedIndex = revProfIdx;
        revertProfileCombo.Visibility = revertModeCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        revertModeCombo.SelectionChanged += (_, _) =>
        {
            revertProfileCombo.Visibility = revertModeCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        };

        var pickerRow = new Grid { ColumnSpacing = 8 };
        pickerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pickerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(controllerCombo, 0);
        Grid.SetColumn(detectBtn, 1);
        pickerRow.Children.Add(controllerCombo);
        pickerRow.Children.Add(detectBtn);

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(DialogChrome.CreateSection(
            Loc.T("Rules.PerControllerSectionDevice"),
            pickerRow,
            noCtrlWarning,
            nicknameBox));
        body.Children.Add(DialogChrome.CreateSection(
            Loc.T("Rules.PerControllerSectionProfile"),
            profileCombo,
            autoSwitchCheck));
        body.Children.Add(DialogChrome.CreateSection(
            Loc.T("Rules.PerControllerSectionRevert"),
            revertModeCombo,
            revertProfileCombo));

        var dialog = DialogChrome.CreateDialog(
            XamlRoot,
            iconGlyph: "\uE7FC",
            title: existing is null ? Loc.T("Rules.PerControllerDialogTitle") : Loc.T("Rules.PerControllerDialogEditTitle"),
            subtitle: Loc.T("Rules.PerControllerDialogSub"),
            content: body,
            primaryButtonText: Loc.T("Rules.Save"),
            closeButtonText: Loc.T("Monitors.Cancel"));

        void RefreshDialogCanSave()
        {
            dialog.IsPrimaryButtonEnabled = existing is not null || detectedControllers.Count > 0;
        }

        detectBtn.Click += (_, _) =>
        {
            PopulateDetectedControllers();
            RefreshDialogCanSave();
        };

        PopulateDetectedControllers();
        RefreshDialogCanSave();

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var targetProfile = profiles[Math.Max(0, profileCombo.SelectedIndex)];
        bool autoSwitch = autoSwitchCheck.IsChecked == true;
        var revertMode = revertModeCombo.SelectedIndex switch
        {
            1 => RuleRevertMode.ApplySpecificProfile,
            2 => RuleRevertMode.DoNothing,
            _ => RuleRevertMode.RestorePreviousProfile
        };
        string? revertProfileId = revertMode == RuleRevertMode.ApplySpecificProfile &&
            revertProfileCombo.SelectedIndex >= 0 && revertProfileCombo.SelectedIndex < profiles.Count
            ? profiles[revertProfileCombo.SelectedIndex].Id
            : null;

        if (existing is not null)
        {
            existing.ControllerName = string.IsNullOrWhiteSpace(nicknameBox.Text) ? existing.ControllerName : nicknameBox.Text.Trim();
            existing.TargetProfileId = targetProfile.Id;
            existing.AutoSwitchWithoutPrompt = autoSwitch;
            existing.RevertMode = revertMode;
            existing.RevertProfileId = revertProfileId;
            App.Controller.SaveConfig();
            RenderControllerAssignments();
            ShowInfo(InfoBarSeverity.Success, Loc.F("Rules.PerControllerSaved", existing.ControllerName, targetProfile.Name));
            return;
        }

        if (controllerCombo.SelectedIndex < 0 || controllerCombo.SelectedIndex >= detectedControllers.Count)
        {
            return;
        }

        var picked = detectedControllers[controllerCombo.SelectedIndex];
        string nick = string.IsNullOrWhiteSpace(nicknameBox.Text) ? picked.DisplayName : nicknameBox.Text.Trim();

        // Replace existing entry for the exact same physical controller ID so there are no duplicates
        var list = App.Controller.Config.XInputTrigger.ControllerAssignments;
        var duplicate = list.FirstOrDefault(a => string.Equals(a.ControllerId, picked.DeviceId, StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
        {
            duplicate.ControllerName = nick;
            duplicate.TargetProfileId = targetProfile.Id;
            duplicate.VendorId = picked.VendorId;
            duplicate.ProductId = picked.ProductId;
            duplicate.IsPlayStation = picked.GlyphStyle == ControllerGlyphStyle.PlayStation;
            duplicate.AutoSwitchWithoutPrompt = autoSwitch;
            duplicate.RevertMode = revertMode;
            duplicate.RevertProfileId = revertProfileId;
            duplicate.IsEnabled = true;
        }
        else
        {
            list.Add(new ControllerProfileAssignment
            {
                ControllerId = picked.DeviceId,
                ControllerName = nick,
                VendorId = picked.VendorId,
                ProductId = picked.ProductId,
                IsPlayStation = picked.GlyphStyle == ControllerGlyphStyle.PlayStation,
                TargetProfileId = targetProfile.Id,
                AutoSwitchWithoutPrompt = autoSwitch,
                RevertMode = revertMode,
                RevertProfileId = revertProfileId,
                IsEnabled = true
            });
        }

        App.Controller.SaveConfig();
        RenderControllerAssignments();
        ShowInfo(InfoBarSeverity.Success, Loc.F("Rules.PerControllerSaved", nick, targetProfile.Name));
    }

    private void XInputConfigChanged(object sender, RoutedEventArgs e)
    {
        SaveXInputSettings();
    }

    private void XInputConfigChanged(object sender, SelectionChangedEventArgs e)
    {
        SaveXInputSettings();
    }

    private void XInputTimeoutBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        SaveXInputSettings();
    }

    private void SaveXInputSettings()
    {
        if (_suppressXInputEvents) return;

        var cfg = App.Controller.Config.XInputTrigger;
        var profiles = App.Controller.Config.Profiles;

        cfg.IsEnabled = XInputEnableSwitch.IsOn;
        cfg.AskConfirmation = XInputAskConfirmCheck.IsChecked == true;
        cfg.AllowGamepadConfirm = XInputGamepadConfirmCheck.IsChecked == true;
        cfg.RevertOnAllDisconnected = XInputRevertCheck.IsChecked == true;
        cfg.ProtectRevertInGames = XInputProtectGameRevertCheck.IsChecked == true;
        XInputRevertProfileCombo.IsEnabled = cfg.RevertOnAllDisconnected;
        XInputProtectGameRevertCheck.IsEnabled = cfg.RevertOnAllDisconnected;

        if (!double.IsNaN(XInputTimeoutBox.Value))
        {
            cfg.PromptTimeoutSeconds = Math.Clamp((int)Math.Round(XInputTimeoutBox.Value), 5, 60);
        }

        cfg.TargetProfileId = XInputTargetProfileCombo.SelectedIndex >= 0 && XInputTargetProfileCombo.SelectedIndex < profiles.Count
            ? profiles[XInputTargetProfileCombo.SelectedIndex].Id
            : null;

        cfg.RevertProfileId = XInputRevertProfileCombo.SelectedIndex > 0 && (XInputRevertProfileCombo.SelectedIndex - 1) < profiles.Count
            ? profiles[XInputRevertProfileCombo.SelectedIndex - 1].Id
            : null;

        App.Controller.SaveConfig();
    }

    private async void TestXInputPromptButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Controller.Config.Profiles.Count == 0)
        {
            ShowInfo(InfoBarSeverity.Warning, "Primero crea al menos un Perfil (o usa el 'Asistente: TV de Sala') para probar el aviso.");
            return;
        }

        bool accepted = await App.Controller.TestXInputPromptAsync();
        ShowInfo(
            accepted ? InfoBarSeverity.Success : InfoBarSeverity.Informational,
            accepted ? "Confirmación aceptada y perfil aplicado." : "Aviso cancelado o cerrado por tiempo límite.");
    }
}
