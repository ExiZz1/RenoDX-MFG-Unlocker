using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RenoDXMfgUnlocker;

internal static class Dev153Checks
{
    private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev153 diagnostics collects through the real STA page and refreshes export", Diagnostics);
        yield return ("dev153 navigation and game changes discard stale diagnostic work", DiagnosticTargetChanges);
        yield return ("dev153 recovery titles use authenticated setting names and choices", RecoveryTitles);
        yield return ("dev153 preferences and support remain usable across eight locales at minimum and wide sizes", PageLayout);
    }

    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
    }

    private static void WaitUntil(Func<bool> done)
    {
        var start = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && start.Elapsed < TimeSpan.FromSeconds(5))
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Diagnostics() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var service = (BackupRestoreService)typeof(MainWindow).GetMethod("CreateBackupService", NonPublicInstance)!.Invoke(window, [fixture.Root])!;
        service.ExecuteAsync(fixture.Root, [new("sl.interposer.dll", [1, 2, 3])]).GetAwaiter().GetResult();
        Click((Button)window.FindName("ShellDiagnosticsButton"));
        var content = (DependencyObject)((ContentControl)window.FindName("DiagnosticsPage")).Content;
        var export = Descendants<Button>(content).Single(b => Equals(b.Content, "Export diagnostic report"));
        var refresh = Descendants<Button>(content).Single(b => Equals(b.Content, "Refresh evidence"));
        WaitUntil(() => refresh.IsEnabled);
        var evidence = string.Join(" | ", Descendants<TextBlock>(content).Select(t => t.Text));
        Check(export.IsEnabled, "Export disabled after initial collection. " + evidence);
        Check(Descendants<RuntimeDiagnosticsPanel>(content).Count() == 1, "Missing diagnostics content.");
        Click(refresh);
        WaitUntil(() => refresh.IsEnabled);
        Check(export.IsEnabled && Descendants<RuntimeDiagnosticsPanel>(content).Count() == 1, "Refresh lost the diagnostics report.");
    });

    private static void DiagnosticTargetChanges() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var stage = (ContentControl)window.FindName("DiagnosticsPage");
        var open = (Button)window.FindName("ShellDiagnosticsButton");
        Click(open);
        var first = (DependencyObject)stage.Content;
        var firstExport = Descendants<Button>(first).Single(b => Equals(b.Content, "Export diagnostic report"));
        Click((Button)window.FindName("HomeNavButton"));
        Click(open);
        Check(ReferenceEquals(first, stage.Content), "Reopening the same target discarded the view.");

        var next = Path.Combine(Path.GetTempPath(), "RenoDX-Diagnostics-STA", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(next);
        var exe = Path.Combine(next, "OtherGame.exe");
        File.WriteAllText(exe, "Synthetic executable fixture");
        typeof(MainWindow).GetField("selectedGameRoot", NonPublicInstance)!.SetValue(window, next);
        typeof(MainWindow).GetField("selectedExe", NonPublicInstance)!.SetValue(window, exe);
        Click(open);
        var second = (DependencyObject)stage.Content;
        var secondExport = Descendants<Button>(second).Single(b => Equals(b.Content, "Export diagnostic report"));
        WaitUntil(() => secondExport.IsEnabled);
        Check(!ReferenceEquals(first, second) && !firstExport.IsEnabled && secondExport.IsEnabled,
            "An obsolete scan published an export or the current scan did not finish.");
        Check(Descendants<TextBlock>(second).Any(label => label.Text == exe), "The report belongs to a different target.");
    });

    private static void RecoveryTitles() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var service = (BackupRestoreService)typeof(MainWindow).GetMethod("CreateBackupService", NonPublicInstance)!.Invoke(window, [fixture.Root])!;
        var target = Path.Combine(fixture.Root, "ReShade.ini");
        File.WriteAllText(target, "[RenoDX.MFGUnlock]\nEnabled=0\nTemporalFix=1\n");
        var installed = System.Text.Encoding.UTF8.GetBytes("[RenoDX.MFGUnlock]\nEnabled=1\nTemporalFix=0\n");
        var tx = service.ExecuteAsync(fixture.Root, [new("ReShade.ini", installed)]).GetAwaiter().GetResult();
        var snapshots = service.ReadRecoveryConfigurations(fixture.Root, tx.TransactionId);
        var changes = new MfgUnlockSettingsService().DescribeRecoveryChanges(snapshots.Single(), "1.8.0");
        var info = service.ListTransactions(fixture.Root).Single();
        foreach (var culture in UiLocalization.Cultures)
        {
            var language = new UiLocalization();
            language.SetCulture(culture, false);
            var title = RecoveryDescription.Title(info, changes, language);
            Check(title.Contains(language.Lookup("Addon enabled"), StringComparison.Ordinal) &&
                title.Contains(language.Lookup("Off") + " → " + language.Lookup("On"), StringComparison.Ordinal) &&
                title.Contains(language.Format("{0} more verified settings", 1), StringComparison.Ordinal),
                "The transaction title lost a localized verified setting in " + culture);
            Check(RecoveryDescription.Title(info with { ManifestVerified = false }, changes, language) ==
                language.Lookup("Unknown operation"), "Unauthenticated values leaked into a transaction title.");
        }

        Click((Button)window.FindName("ShellRecoveryButton"));
        var page = (DependencyObject)((ContentControl)window.FindName("RecoveryPage")).Content;
        var list = Descendants<ListBox>(page).Single();
        WaitUntil(() => list.Items.Count == 1);
        var item = (ListBoxItem)list.Items[0];
        Check(((TextBlock)item.Content).Text.Contains("Off → On", StringComparison.Ordinal), "The list did not show verified choices.");
    });

    private static void PageLayout() => WpfCheckHost.Run(() =>
    {
        var language = LocalizedPresentation.Language;
        var applyLocalization = typeof(LocalizedPresentation).GetMethod("VisitTree",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        try
        {
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                var window = WpfCheckHost.CreateWindow();
                var tree = (FrameworkElement)window.Content;
                try
                {
                    foreach (var (buttonName, pageName) in new[] { ("ApplicationSettingsNavButton", "PreferencesPage"), ("ShellCommunityButton", "CommunityPage") })
                    {
                        Click((Button)window.FindName(buttonName));
                        var page = (ScrollViewer)window.FindName(pageName);
                        foreach (var size in new[] { new Size(900, 650), new Size(1350, 800) })
                        foreach (var collapsed in new[] { true, false })
                        {
                            typeof(MainWindow).GetField("shellCollapsedPreference", NonPublicInstance)!.SetValue(window, collapsed);
                            typeof(MainWindow).GetMethod("RenderShellNavigation", NonPublicInstance)!.Invoke(window, [size.Width]);
                            tree.Measure(size);
                            tree.Arrange(new Rect(size));
                            applyLocalization.Invoke(null, [page]);
                            tree.UpdateLayout();
                            Check(page.Visibility == Visibility.Visible && page.ActualWidth > 0 &&
                                page.ExtentWidth <= page.ViewportWidth + 1, $"Page {pageName} overflowed at {size} in {culture}.");
                            var actionCount = pageName == "PreferencesPage" ? 9 : 4;
                            Check(Descendants<Button>(page).Count(button => button.Focusable && button.IsEnabled) == actionCount,
                                $"Page {pageName} lost keyboard actions in {culture}.");
                            var translated = pageName == "PreferencesPage" ? "Official upstream notifications" : "Open repository";
                            Check(Descendants<TextBlock>(page).Any(label => label.Text == language.Lookup(translated)) ||
                                Descendants<Button>(page).Any(button => Equals(button.Content, language.Lookup(translated))),
                                $"Page {pageName} did not apply {culture}.");
                        }
                    }
                }
                finally { window.Close(); }
            }
        }
        finally
        {
            language.SetCulture("en-US", false);
        }
    });
}
