using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using MonitorFlow.App.Pages;
using MonitorFlow.App.Services;
using MonitorFlow.Core.Models;
using MonitorFlow.Core.Services;

// Built only with -c TrayTest, like TrayLifecycle.cs. Opens every page and dialog in both languages
// and fails if one throws, shows a raw text key or leaves a text in the other language.
namespace MonitorFlow.App
{
    public partial class App
    {
        private async Task VerifyPagesAsync()
        {
            var problems = new List<string>();
            VerifyTextTables(problems);
            var sample = AddPageFixtures(Controller.Config);
            var frame = (Frame)((FrameworkElement)_mainWindow!.Content).FindName("ContentFrame");

            foreach (var language in new[] { AppLanguage.English, AppLanguage.Spanish })
            {
                Loc.SetLanguage(language);
                await Task.Delay(100); // The window reloads the current page
                Controller.Logger.Clear(); // Earlier entries keep the language they were written in

                var monitors = await OpenPageAsync<MonitorsPage>(frame, "page-monitors", problems);
                await VerifyDialogsAsync(frame, monitors.TestDialogs, problems);

                var profiles = await OpenPageAsync<ProfilesPage>(frame, "page-profiles-list", problems);
                profiles.SelectForTest(sample.Id);
                await CaptureAsync(_mainWindow, "page-profiles");
                VerifyTexts(frame, "profile editor", problems);
                await VerifyDialogsAsync(frame, profiles.TestDialogs, problems);

                var rules = await OpenPageAsync<RulesPage>(frame, "page-rules", problems);
                await VerifyDialogsAsync(frame, rules.TestDialogs, problems);

                await OpenPageAsync<ActivityPage>(frame, "page-activity-empty", problems);
                await Controller.ApplyProfileAsync(Controller.Config.Profiles[0], wasAutomatic: false); // It has no actions
                await CaptureAsync(_mainWindow, "page-activity");
                VerifyTexts(frame, "activity log", problems);

                await OpenPageAsync<SettingsPage>(frame, "page-settings", problems);
                VerifyTexts(_mainWindow.Content, "main window", problems);
            }

            // One run reports every wrong text
            if (problems.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, problems));
        }

        // Disabled rules for a display and an app that do not exist: nothing can fire.
        private static DisplayProfile AddPageFixtures(AppConfig config)
        {
            var sample = new DisplayProfile
            {
                Name = "Sample",
                Monitors =
                [
                    new() { MonitorId = "test-tv", MonitorFriendlyName = "Test TV", Action = MonitorAction.Enable, IsPrimary = true,
                        OverrideDisplaySettings = true, Width = 3840, Height = 2160, HdrState = HdrAction.Enable },
                    new() { MonitorId = "test-desk", MonitorFriendlyName = "Test Desk", Action = MonitorAction.Disconnect }
                ],
                AppsToLaunch = [new() { ExecutablePath = "test.exe", Enabled = false }],
                AppsToClose = [new() { ProcessName = "test-a", Enabled = false }, new() { ProcessName = "test-b", ForceKill = true, Enabled = false }]
            };
            config.Profiles.Add(sample);
            config.KnownMonitors.Add(new() { MonitorId = "test-tv", FriendlyName = "Test TV", OutputTechnology = "HDMI" });

            foreach (var mode in Enum.GetValues<RuleRevertMode>())
            {
                foreach (var trigger in Enum.GetValues<RuleTriggerEvent>())
                {
                    config.Rules.Add(new() { Name = "Sample", IsEnabled = false, TriggerMonitorId = "test-tv", TriggerMonitorName = "Test TV",
                        TriggerEvent = trigger, TargetProfileId = sample.Id, RevertMode = mode, RevertProfileId = sample.Id, DelayMs = 500 });
                }
                config.ProcessRules.Add(new() { Name = "Sample", IsEnabled = false, ProcessName = "frameshift-no-such-app",
                    TargetProfileId = sample.Id, RevertMode = mode, RevertProfileId = sample.Id });
                config.XInputTrigger.ControllerAssignments.Add(new() { ControllerId = $"test-{mode}", ControllerName = "Pad", IsEnabled = false,
                    TargetProfileId = sample.Id, RevertMode = mode, RevertProfileId = sample.Id, AutoSwitchWithoutPrompt = mode == RuleRevertMode.DoNothing });
            }
            return sample;
        }

        private async Task<TPage> OpenPageAsync<TPage>(Frame frame, string name, List<string> problems) where TPage : Page
        {
            frame.Navigate(typeof(TPage));
            await WaitForAsync(() => frame.Content is TPage { IsLoaded: true }, name);
            await CaptureAsync(_mainWindow!, name);
            VerifyTexts(frame, name, problems);
            return (TPage)frame.Content;
        }

        private static async Task VerifyDialogsAsync(Frame frame, IReadOnlyDictionary<string, Action> dialogs, List<string> problems)
        {
            foreach (var (name, open) in dialogs)
            {
                open();
                await WaitForAsync(() => OpenDialog(frame.XamlRoot) is not null, $"open dialog: {name}");
                await Task.Delay(300);
                var dialog = OpenDialog(frame.XamlRoot)!;
                VerifyTexts(dialog, name, problems);
                dialog.Hide();
                await WaitForAsync(() => OpenDialog(frame.XamlRoot) is null, $"close dialog: {name}");
            }
        }

        private static ContentDialog? OpenDialog(XamlRoot root) => VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
            .SelectMany(p => Elements(p.Child)).OfType<ContentDialog>().FirstOrDefault();

        private static IEnumerable<DependencyObject> Elements(DependencyObject? root)
        {
            if (root is null) yield break;
            yield return root;
            if (root is ScrollBar or RepeatButton) yield break; // WinUI names their parts in the language of Windows
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                foreach (var element in Elements(VisualTreeHelper.GetChild(root, i))) yield return element;
            }
        }

        private static IEnumerable<string?> Texts(DependencyObject element)
        {
            // WinUI writes these names itself: "Width Mínimo0"
            if (element is not (ScrollBar or RepeatButton or TextBox or NumberBox)) yield return AutomationProperties.GetName(element);
            yield return ToolTipService.GetToolTip(element) as string;
            if (element is TextBlock text) yield return text.Text;
            if (element is ContentControl content) yield return content.Content as string;
            if (element is TextBox box) { yield return box.Text; yield return box.PlaceholderText; yield return box.Header as string; }
            if (element is NumberBox number) { yield return number.PlaceholderText; yield return number.Header as string; }
            if (element is ToggleSwitch toggle) { yield return toggle.Header as string; yield return toggle.OnContent as string; yield return toggle.OffContent as string; }
            if (element is ComboBox combo)
            {
                yield return combo.Header as string;
                foreach (var item in combo.Items) yield return item as string;
            }
        }

        private static void VerifyTexts(DependencyObject root, string where, List<string> problems)
        {
            // Names that come from Windows are in the language of Windows
            var systemNames = Controller.CurrentAudioDevices.Select(d => d.Name)
                .Concat(Controller.ColorProfileService.GetInstalledColorProfiles())
                .Concat(Controller.CurrentMonitors.SelectMany(m => new[] { m.FriendlyName, m.OutputTechnology }))
                .Where(n => !string.IsNullOrWhiteSpace(n)).OrderByDescending(n => n.Length).ToList();
            var (current, other) = Loc.IsEnglish ? (Loc.En, Loc.Es) : (Loc.Es, Loc.En);
            var own = current.Values.ToHashSet();
            var foreign = other.Values.Where(v => !own.Contains(v)).ToHashSet();

            // Loc.T returns the key itself when it does not exist
            var keyLike = new Regex($@"^({string.Join("|", Loc.Es.Keys.Select(k => k.Split('.')[0]).Distinct())})\.[A-Z]\w+$");

            var wrong = new List<string>();
            int seen = 0;
            foreach (string? raw in Elements(root).SelectMany(Texts))
            {
                if (string.IsNullOrWhiteSpace(raw) || own.Contains(raw)) { seen += raw is null ? 0 : 1; continue; }
                seen++;
                string text = systemNames.Aggregate(raw, (t, name) => t.Replace(name, "", StringComparison.OrdinalIgnoreCase));
                if (keyLike.IsMatch(text) || foreign.Contains(text) || (Loc.IsEnglish ? LooksSpanish(text) : LooksEnglish(text))) wrong.Add(raw);
            }
            if (seen < 5) throw new InvalidOperationException($"No texts found in {where}.");
            if (wrong.Count > 0) problems.Add($"{Loc.ConfiguredLanguage}, {where}: {string.Join(" | ", wrong.Distinct())}");
        }

        private static bool LooksSpanish(string text) => Regex.IsMatch(text,
            @"[áéíóúñ¿¡]|\b(el|la|los|las|un|una|de|del|al|con|sin|por|para|perfil|perfiles|pantallas?|reglas?|activad[oa]|desactivad[oa]|quitar|editar|probar|modo|sala)\b",
            RegexOptions.IgnoreCase);

        private static bool LooksEnglish(string text) => Regex.IsMatch(text,
            @"\b(the|and|with|when|your|from|profile|profiles|displays?|rules?|applied|settings|controller)\b", RegexOptions.IgnoreCase);

        private static void VerifyTextTables(List<string> problems)
        {
            static string Slots(string text) => string.Concat(Regex.Matches(text, @"\{\d").Select(m => m.Value).Distinct().Order());
            var wrong = Loc.Es.Keys.Union(Loc.En.Keys).Where(k =>
                !Loc.Es.TryGetValue(k, out var es) || !Loc.En.TryGetValue(k, out var en) || Slots(es) != Slots(en)).ToList();
            if (wrong.Count > 0) problems.Add($"Texts that differ between languages: {string.Join(", ", wrong)}");
        }
    }
}

namespace MonitorFlow.App.Pages
{
    // These handlers only open a dialog. The test closes it without accepting.
    public sealed partial class MonitorsPage
    {
        internal IReadOnlyDictionary<string, Action> TestDialogs => new Dictionary<string, Action>
        {
            ["capture profile"] = () => CaptureProfileButton_Click(this, new RoutedEventArgs())
        };
    }

    public sealed partial class ProfilesPage
    {
        internal void SelectForTest(string profileId) => ReloadProfilesList(profileId);

        internal IReadOnlyDictionary<string, Action> TestDialogs => new Dictionary<string, Action>
        {
            ["delete profile in use"] = () => DeleteProfileButton_Click(this, new RoutedEventArgs())
        };
    }

    public sealed partial class RulesPage
    {
        internal IReadOnlyDictionary<string, Action> TestDialogs => new Dictionary<string, Action>
        {
            ["new display rule"] = () => NewRuleButton_Click(this, new RoutedEventArgs()),
            ["edit display rule"] = () => _ = ShowRuleEditorDialogAsync(App.Controller.Config.Rules[0]),
            ["new app rule"] = () => NewAppRuleButton_Click(this, new RoutedEventArgs()),
            ["living room wizard"] = () => LivingRoomWizardButton_Click(this, new RoutedEventArgs()),
            ["assign controller"] = () => AssignControllerButton_Click(this, new RoutedEventArgs())
        };
    }
}
