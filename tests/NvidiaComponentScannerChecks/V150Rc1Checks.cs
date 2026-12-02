using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RenoDXMfgUnlocker;

internal static class V150Rc1Checks
{
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("v150rc1 changed configuration and recovery disagreement are scoped without weakening Restore", Recovery);
        yield return ("v150rc1 ReShade provider evidence remains candidate and session specific", Provider);
        yield return ("v150rc1 stable update ordering and EXE tool ranking are safe", VersionAndTarget);
        yield return ("v150rc1 shared progress accent and localized headings work in both indicator modes", Presentation);
    }

    private static void Check(bool pass, string reason)
    {
        if (!pass) throw new InvalidOperationException(reason);
    }

    private static void Recovery()
    {
        var configuration = new BackupRestoreFilePreview("bin/ReShade.ini", "Blocked", "Changed since transaction", "SHA mismatch");
        Check(MainWindow.DiagnosticTransactionChange(configuration).Severity == RuntimeMessageSeverity.Information,
            "A normal configuration change received an error.");
        var dll = configuration with { RelativeTargetPath = "bin/sl.interposer.dll" };
        Check(MainWindow.DiagnosticTransactionChange(dll).Severity == RuntimeMessageSeverity.Warning,
            "External DLL changes are not contextual warnings.");
        Check(MainWindow.RecoveryStatusText(true, [configuration], "Conflict / review") == "Changed since transaction"
            && MainWindow.RecoveryStatusText(false, [configuration], "Conflict / review") == "Manifest is NOT verified.",
            "Recovery explanation lost integrity precedence.");
    }

    private static void Provider()
    {
        var exe = Path.Combine(Path.GetTempPath(), "RenoDX-fixture", "game.exe");
        var now = DateTimeOffset.UtcNow;
        RuntimeDiagnosticReport Scan(string tail) => RuntimeDiagnosticsService.Analyze(exe, "1.0.0.0",
            new(491, now.AddMinutes(-2), "Synthetic match"), [new(Path.Combine(Path.GetDirectoryName(exe)!, "ReShade.log"),
                $"12:00:00:000 [491] | INFO  | Initializing crosire's ReShade version '6.8.0.0' into '{exe}' (0xAA) ...\n" + tail, now)], now);
        const string refusal = "mfgunlock: architecture gate refused for old-provider/nvngx_dlssg.dll";
        var mixed = Scan(refusal + "\nmfgunlock: verified mapped DLSS-G provider candidate version 310.9.16.0\n");
        Check(mixed.Messages.Any(message => message.Severity == RuntimeMessageSeverity.Information && message.Details == refusal)
             && !mixed.Statuses.Any(status => status.Contains(": Active reported")) &&
             mixed.Evidence.Any(line => line.StartsWith("ReShade recorded session")), "Mixed historical evidence changed whole-runtime status.");
        var failed = Scan(refusal);
        Check(failed.Messages.Any(message => message.Severity == RuntimeMessageSeverity.Warning && message.Details == refusal),
            "The candidate-specific refusal is not shown.");
        var ended = Scan("12:05:00:000 [491] | INFO  | Exiting ...\r\n" + refusal);
        Check(ended.Messages.All(message => message.Details != refusal), "A record after the session boundary was attributed to the session.");
    }

    private static void VersionAndTarget()
    {
        var rc = ApplicationVersion.Parse("v1.5.0-rc.1")!;
        var dev = ApplicationVersion.Parse("v1.5.0-dev.10")!;
        var old = ApplicationVersion.Parse("v1.4.0")!;
        Check(rc.CompareTo(old) > 0 && dev.CompareTo(old) > 0 &&
            ApplicationVersion.Parse("v1.5.0")!.CompareTo(rc) > 0 &&
            ApplicationVersion.Parse("v1.5.0-rc.10")!.CompareTo(rc) > 0, "Stable and prerelease update ordering is incorrect.");
        var folder = Path.Combine(Path.GetTempPath(), "RenoDX-RC1-exe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var name in new[] { "Main.exe", "OtherMain.exe", "Downloader.exe", "PerformanceTester.exe", "Configurator.exe", "Cleanup.exe" })
                File.WriteAllText(Path.Combine(folder, name), "fixture only");
            var filtered = ExecutableCandidatePolicy.Discover(folder);
            Check(filtered.Count == 2 && ExecutableCandidatePolicy.Discover(folder, true).Count == 6 &&
                GameExecutableSelection.Automatic(folder, "manual", filtered, null) is null, "Auxiliary filtering guessed an ambiguous EXE or removed manual choices.");
        }
        finally { Directory.Delete(folder, true); }
    }

    private static void Presentation() => WpfCheckHost.Run(() =>
    {
        var progress = new ProgressBar { Width = 200, Height = 6, Value = 25 };
        var panel = new StackPanel();
        panel.Children.Add(progress);
        var heading = new Expander { Header = "Configuration details" };
        panel.Children.Add(heading);
        heading.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var locale = LocalizedPresentation.Language;
        try
        {
            foreach (var current in UiLocalization.Cultures)
            {
                locale.SetCulture(current, false);
                heading.Header = "Configuration details";
                LocalizedPresentation.RefreshGeneratedItems(panel);
                Check(Equals(heading.Header, locale.Lookup("Configuration details")), "Dynamic expander heading lacks localization.");
            }
            foreach (var indeterminate in new[] { false, true })
            {
                progress.IsIndeterminate = indeterminate;
                progress.Measure(new Size(200, 40));
                progress.Arrange(new Rect(0, 0, 200, 6));
                progress.ApplyTemplate();
                progress.UpdateLayout();
                var indicator = progress.Template.FindName("PART_Indicator", progress) as Border;
                Check(indicator?.Background is SolidColorBrush actual && Application.Current.FindResource("Purple") is SolidColorBrush expected &&
                    expected.Color == actual.Color, "The progress indicator is using a system accent.");
            }
        }
        finally { heading.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); locale.SetCulture("en-US", false); }
    });
}
