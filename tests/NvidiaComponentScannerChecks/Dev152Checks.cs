using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RenoDXMfgUnlocker;

internal static class Dev152Checks
{
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev152 legacy authenticated settings snapshots explain changes and restore without migration", Legacy);
        yield return ("dev152 new recovery metadata is authenticated and optional", TargetMetadata);
        yield return ("dev152 integrated tools retain selection and measured space at both widths", ToolPages);
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static (string Game, string Store) Space()
    {
        var root = Path.Combine(Path.GetTempPath(), "RenoDX-Dev152", Guid.NewGuid().ToString("N"));
        var game = Path.Combine(root, "Game");
        Directory.CreateDirectory(game);
        return (game, Path.Combine(root, "Transactions"));
    }

    private static void Legacy()
    {
        var (game, store) = Space();
        var original = Encoding.UTF8.GetBytes("[RenoDX.MFGUnlock]\nTemporalFix=0\nOtherValue=untouched\n");
        var installed = Encoding.UTF8.GetBytes("[RenoDX.MFGUnlock]\nTemporalFix=1\nOtherValue=untouched\n");
        var target = Path.Combine(game, "ReShade.ini");
        File.WriteAllBytes(target, original);
        var service = new BackupRestoreService(store);
        var tx = service.ExecuteAsync(game, [new("ReShade.ini", installed)]).GetAwaiter().GetResult();
        var manifest = Path.Combine(tx.TransactionDirectory, "manifest.json");
        var savedManifest = File.ReadAllBytes(manifest);
        var snapshot = service.ReadRecoveryConfigurations(game, tx.TransactionId).Single();
        var change = new MfgUnlockSettingsService().DescribeRecoveryChanges(snapshot, "1.8.0").Single();
        Check(change.Section == "RenoDX.MFGUnlock" && change.Definition.Key == "TemporalFix" &&
            change.Before == "0" && change.After == "1" && service.ReadRecoveryTarget(game, tx.TransactionId) is null,
            "The summary lost authenticated values or invented target metadata.");
        var exe = Path.Combine(game, "Fixture.exe");
        var history = new MfgHistoryEntry("Fixture", MfgUserData.HistoryTarget(exe), tx.TransactionId, DateTimeOffset.UtcNow, []);
        var preview = service.PreviewRestore(game, tx.TransactionId);
        Check(RecoveryDescription.MatchHistory([history], game, exe, preview) == history &&
            RecoveryDescription.MatchHistory([history], game, exe + "2", preview) is null &&
            RecoveryDescription.MatchHistory([history], game, exe, preview with { ManifestVerified = false }) is null,
            "Unbound history entered the summary.");
        Check(File.ReadAllBytes(manifest).SequenceEqual(savedManifest), "Read-only previews rewrote the manifest.");
        service.RestoreSettingsHistoryAsync(game, tx.TransactionId).GetAwaiter().GetResult();
        Check(File.ReadAllBytes(target).SequenceEqual(original) &&
            service.ReadRecoveryConfigurations(game, tx.TransactionId).Single().After.SequenceEqual(installed), "Restore changed original bytes or erased history.");
    }

    private static void TargetMetadata()
    {
        var (game, store) = Space();
        var recorded = new BackupTransactionTarget("Fixture Game", "bin/Fixture.exe");
        var service = new BackupRestoreService(store, recorded);
        var tx = service.ExecuteAsync(game, [new("component.dll", [1, 2, 3])]).GetAwaiter().GetResult();
        var manifest = Path.Combine(tx.TransactionDirectory, "manifest.json");
        var original = File.ReadAllBytes(manifest);
        Check(service.ReadRecoveryTarget(game, tx.TransactionId) == recorded, "New target metadata did not round-trip.");
        var note = Path.Combine(tx.TransactionDirectory, "target-v1.json");
        File.WriteAllText(note, File.ReadAllText(note).Replace("Fixture Game", "Modified Game", StringComparison.Ordinal));
        Check(service.ReadRecoveryTarget(game, tx.TransactionId) is null, "Modified metadata passed authentication.");
        Check(File.ReadAllBytes(manifest).SequenceEqual(original) && new BackupRestoreService(store).PreviewRestore(game, tx.TransactionId).CanRestore,
            "Optional metadata changed the v2 core manifest or restore decision.");
        var second = service.ExecuteAsync(game, [new("other.dll", [4])]).GetAwaiter().GetResult();
        File.Copy(Path.Combine(second.TransactionDirectory, "target-v1.json"), note, true);
        Check(service.ReadRecoveryTarget(game, tx.TransactionId) is null, "Target metadata was accepted under a different transaction ID.");
    }

    private static void ToolPages() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var root = (FrameworkElement)window.Content;
        void Click(string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Layout(Size size)
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
        var service = (BackupRestoreService)typeof(MainWindow).GetMethod("CreateBackupService", flags)!.Invoke(window, [fixture.Root])!;
        Directory.CreateDirectory(Path.Combine(fixture.Root, "bin"));
        service.ExecuteAsync(fixture.Root, [new("bin/fixture.dll", [1, 2, 3])]).GetAwaiter().GetResult();
        fixture.Edit("Enabled", "0");
        Click("ShellRecoveryButton");
        var recovery = (ContentControl)window.FindName("RecoveryPage");
        var list = Find<ListBox>((DependencyObject)recovery.Content);
        Wait(() => list.Items.Count == 1);
        list.SelectedIndex = 0;
        var item = (ListBoxItem)list.SelectedItem;
        foreach (var size in new[] { new Size(900, 650), new Size(1350, 800) })
        {
            foreach (var collapsed in new[] { true, false })
            {
                typeof(MainWindow).GetField("shellCollapsedPreference", flags)!.SetValue(window, collapsed);
                typeof(MainWindow).GetMethod("RenderShellNavigation", flags)!.Invoke(window, [size.Width]);
                Layout(size);
                item.ApplyTemplate();
                var frame = (Border)item.Template.FindName("Cell", item);
                Check(frame.Background.ToString() == "#FF29233A" && list.ActualWidth <= recovery.ActualWidth,
                    "Selection color or layout reverted to the WPF default.");
            }
        }
        Click("ShellDiagnosticsButton");
        Check(((ContentControl)window.FindName("DiagnosticsPage")).Visibility == Visibility.Visible, "Diagnostics did not open in the shell.");
        Click("ApplicationSettingsNavButton");
        var preferences = (FrameworkElement)window.FindName("PreferencesPage");
        Check(preferences.Visibility == Visibility.Visible, "Application settings did not open in the shell.");
        try
        {
            LocalizedPresentation.Language.SetCulture("uk-UA", false);
            Layout(new(900, 650));
            Check(preferences.Visibility == Visibility.Visible && fixture.Value("Enabled") == "0", "Changing language lost page or draft state.");
        }
        finally { LocalizedPresentation.Language.SetCulture("en-US", false); }
        Click("ShellRecoveryButton");
        Wait(() => list.SelectedIndex == 0);
        Check(ReferenceEquals(list, Find<ListBox>((DependencyObject)recovery.Content)), "Returning rebuilt the transaction page.");
    });

    private static T Find<T>(DependencyObject parent) where T : DependencyObject
    {
        T? FindChild(DependencyObject current) => current as T ?? LogicalTreeHelper.GetChildren(current)
            .OfType<DependencyObject>().Select(FindChild).FirstOrDefault(child => child is not null);
        return FindChild(parent) ?? throw new InvalidOperationException("Expected control not found.");
    }

    private static void Wait(Func<bool> ready)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && timeout.Elapsed < TimeSpan.FromSeconds(5))
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(5);
        }
        Check(ready(), "Timed out waiting for isolated page data.");
    }
}
