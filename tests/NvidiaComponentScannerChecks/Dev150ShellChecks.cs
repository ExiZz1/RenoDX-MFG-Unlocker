using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using RenoDXMfgUnlocker;

internal static class Dev150ShellChecks
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev150 MFG sections preserve drafts and leave game files untouched", Drafts);
        yield return ("dev150 busy shell rejects page, section and game-navigation changes", BusyNavigation);
        yield return ("dev150 shared game context clears stale target evidence and distinguishes API selection", GameContext);
        yield return ("dev150 MFG and wizard retain usable space at 900 by 650 DIP", MinimumLayout);
    }

    private static T Named<T>(MainWindow window, string name) where T : class => (T)window.FindName(name);
    private static void Click(MainWindow window, string name) => Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Set(MainWindow window, string name, object? value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(window, value);
    private static void Invoke(MainWindow window, string name) => typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(window, null);
    private static bool Visible(MainWindow window, string name) => Named<FrameworkElement>(window, name).Visibility == Visibility.Visible;
    private static string Label(MainWindow window, string name) => Named<TextBlock>(window, name).Text;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Drafts() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var before = fixture.Hashes();
        var rows = fixture.Rows.ToArray();
        fixture.Edit("Enabled", "0");
        Click(window, "MfgSettingsNavButton");
        Click(window, "HomeNavButton");
        Click(window, "MfgSettingsNavButton");
        Check(Visible(window, "MfgSettingsPage") && fixture.Rows.SequenceEqual(rows), "Page navigation replaced pending rows.");
        foreach (var section in new[] { "Sources", "Profiles", "History", "Parameters" })
        {
            Click(window, $"Mfg{section}SectionButton");
            Check(Visible(window, section == "Parameters" ? "MfgSettingsScroll" : $"Mfg{section}Section"), $"Missing section {section}.");
            Check(Visible(window, "MfgSettingsFooter") == (section == "Parameters") && fixture.Rows.SequenceEqual(rows) && fixture.Value("Enabled") == "0",
                $"Draft or shared footer lost in {section}.");
            Check(Visible(window, "MfgParameterToolbar") == (section == "Parameters"), "Parameter tools leak into another section.");
        }
        Check(fixture.Edits().Single().Changes["Enabled"] == "0", "Pending change missing from Save.");
        Check(before.OrderBy(p => p.Key).SequenceEqual(fixture.Hashes().OrderBy(p => p.Key)), "Navigation changed target files.");
    });

    private static void BusyNavigation() => WpfCheckHost.Run(() =>
    {
        var window = WpfCheckHost.CreateWindow();
        try
        {
            Click(window, "ShellCommunityButton");
            Check(Visible(window, "CommunityPage"), "Community page unavailable.");
            Click(window, "MfgSourcesSectionButton");
            Set(window, "wizardOperationBusy", true);
            Click(window, "AboutNavButton");
            Click(window, "MfgParametersSectionButton");
            Click(window, "ShellChangeGame");
            Check(Visible(window, "CommunityPage") && Visible(window, "MfgSourcesSection"), "Busy navigation escaped the current workflow.");
            Set(window, "wizardOperationBusy", false);
            Click(window, "ShellChangeGame");
            Check(Visible(window, "HomePage") && !Visible(window, "CommunityPage"), "Game entry did not return to the existing workflow.");
        }
        finally
        {
            Set(window, "wizardOperationBusy", false);
            window.Close();
        }
    });

    private static void GameContext() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var language = LocalizedPresentation.Language;
        var exe=(string)typeof(MainWindow).GetField("selectedExe",PrivateInstance)!.GetValue(window)!;
        var root=(string)typeof(MainWindow).GetField("selectedGameRoot",PrivateInstance)!.GetValue(window)!;
        File.Copy(typeof(MainWindow).Assembly.Location,AddonTargetEvidence.AddonPath(exe),true);
        Set(window,"selectedAddonEvidence",AddonTargetEvidence.Read(root,exe));
        Invoke(window, "RenderShellGameContext");
        Check(Label(window, "ShellGameExe").EndsWith(".exe", StringComparison.OrdinalIgnoreCase), "Selected executable missing.");
        var fixtureVersion=System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location).FileVersion!;
        Check(Label(window, "ShellGameAddon").Contains(fixtureVersion, StringComparison.Ordinal), "Existing addon evidence missing.");
        var view = Named<ReShadeManagerView>(window, "ReShadeView");
        view.ApiPicker.SelectedIndex = 1;
        Check(Label(window, "ShellGameApi") == "Direct3D 12", "Explicit API selection was not reflected.");
        Set(window, "selectedExe", null);
        Invoke(window, "UpdateNvidiaComponentContext");
        Check(Label(window, "ShellGameExe") == language.Lookup("Not selected") &&
            Label(window, "ShellGameApi") == language.Lookup("Not selected") &&
            Label(window, "ShellGameAddon") == language.Lookup("Not inspected"), "Stale target evidence survived a context reset.");
    });

    private static void MinimumLayout() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var language = LocalizedPresentation.Language;
        var root = (FrameworkElement)window.Content;
        var size = new Size(900, 650);
        var render = typeof(MainWindow).GetMethod("RenderShellNavigation", PrivateInstance)!;
        var visit = typeof(LocalizedPresentation).GetMethod("VisitTree", BindingFlags.Static | BindingFlags.NonPublic)!;
        void Layout()
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            visit.Invoke(null, [root]);
            root.UpdateLayout();
        }

        try
        {
            fixture.Edit("Enabled", "0");
            Click(window, "MfgSettingsNavButton");
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                foreach (var collapsed in new[] { true, false })
                {
                    Set(window, "shellCollapsedPreference", collapsed);
                    render.Invoke(window, [size.Width]);
                    Layout();
                    var footer = Named<Grid>(window, "MfgSettingsFooter");
                    var scroll = Named<ScrollViewer>(window, "MfgSettingsScroll");
                    Check(scroll.ActualHeight >= 140, $"MFG Parameters lost its viewport in {culture}.");
                    foreach (var name in new[] { "MfgSettingsSaveButton", "MfgSettingsDiscardButton", "MfgSettingsReloadButton" })
                    {
                        var button = Named<Button>(window, name);
                        var origin = button.TranslatePoint(new Point(0, 0), root);
                        Check(button.ActualWidth > 0 && origin.X + button.ActualWidth <= root.ActualWidth &&
                            origin.Y + button.ActualHeight <= root.ActualHeight, $"Footer action {name} clipped in {culture}.");
                    }
                    Check(footer.ActualWidth > 0, "MFG footer was not arranged.");
                }
            }
            Click(window, "DllInstallationNavButton");
            Layout();
            var host = Named<ContentControl>(window, "DllInstallationPage");
            Check(host.Content is SetupWizardView, "Wizard missing from its page.");
            var wizard = (SetupWizardView)host.Content;
            Check(wizard.ContentScroll.ActualWidth >= 260 && wizard.FooterPanel.ActualHeight > 0, "Compact wizard lost content or the footer.");
            Click(window, "HomeNavButton");
            Click(window, "DllInstallationNavButton");
            Check(ReferenceEquals(host.Content, wizard), "Returning to the wizard recreated the workflow.");
        }
        finally
        {
            language.SetCulture("en-US", false);
        }
    });
}
