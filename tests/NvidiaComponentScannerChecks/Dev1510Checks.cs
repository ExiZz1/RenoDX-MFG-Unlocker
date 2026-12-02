using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RenoDXMfgUnlocker;

internal static class Dev1510Checks
{
    private static void Assert(bool condition, string explanation)
    {
        if (!condition) throw new InvalidOperationException(explanation);
    }

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev1510 ReShade diagnostics classify template, missing, short, historical and aborted sessions", Sessions);
        yield return ("dev1510 Intel reference divergence is neutral and the pinned installer verifier still refuses it", IntelMismatch);
        yield return ("dev1510 log search traverses large snapshots and uses the installed monospace fallback", Search);
        yield return ("dev1510 diagnostic category labels and artwork actions are available in eight languages", Localization);
    }

    private static void Sessions()
    {
        var now = DateTimeOffset.Parse("2026-11-15T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var exe = Path.Combine(Path.GetTempPath(), "Diagnostic example", "Game.exe");
        var log = new RuntimeLogInput(Path.Combine(Path.GetDirectoryName(exe)!, "ReShade.log"), "", now.AddDays(-1));
        var process = new RuntimeProcessSnapshot(17, now.AddMinutes(-1), "synthetic matching process");
        RuntimeDiagnosticReport Analyze(params RuntimeLogInput[] inputs) =>
            RuntimeDiagnosticsService.Analyze(exe, "1.0.0.0", process, inputs, now);

        Assert(Analyze().Messages.Single().Severity == RuntimeMessageSeverity.Information, "Missing log reported as a problem.");
        foreach (var input in new[] { "", "Some unrecognized text.", "\n" + RuntimeDiagnosticsService.ReShadeTemplate + "\r\n" })
        {
            var report = Analyze(log with { Text = input });
            var detail = report.Messages.Single();
            Assert(detail.Severity == RuntimeMessageSeverity.Information && report.Evidence.Count == 0, "Incomplete log established a session.");
            Assert(detail.Summary.Contains("installer template", StringComparison.Ordinal) == input.Contains(RuntimeDiagnosticsService.ReShadeTemplate),
                "Installer template not distinguished from an incomplete log.");
        }

        var launch = JsonSerializer.Serialize(new { @event = "native_session", utc = "2026-11-15T11:59:00Z",
            executable = "Game.exe", executable_version = "1.0.0.0", addon = "1.7.0", pid = 17, tick = 123 });
        var native = new RuntimeLogInput(Path.Combine(Path.GetDirectoryName(exe)!, "MFGAdaUnlock-XeMFG.log"), launch, now);
        Assert(Analyze(log with { Text = RuntimeDiagnosticsService.ReShadeTemplate }, native).Messages
            .Any(message => message.Severity == RuntimeMessageSeverity.Warning), "An independently confirmed newer session did not produce a warning.");

        var header = $"12:00:00:000 [17] | INFO  | Initializing crosire's ReShade version '6.8.0.0' (64-bit) loaded from 'dxgi.dll' into '{exe}' (0xAA) ...";
        var abort = "12:00:00:001 [17] | WARN  | Another ReShade instance was already loaded from 'private.dll'! Aborting initialization ...";
        Assert(Analyze(log with { Text = header }).Messages.Single().Summary.Contains("before the current game session"), "Historical header shown as current.");
        Assert(Analyze(log with { Text = header, LastWriteUtc = now }).Messages.Single().Summary.Contains("was recorded."), "Valid header was missed.");
        var aborted = Analyze(log with { Text = header + "\n" + abort });
        Assert(aborted.Messages.Single() is { Severity: RuntimeMessageSeverity.Error, Component: "ReShade" }, "Explicit ReShade abort missed.");
        Assert(!RuntimeDiagnosticsExport.Create(aborted, new UiLocalization()).Contains("private.dll", StringComparison.Ordinal), "A private detail leaked into export.");
        Assert(Analyze(log with { Text = header.Replace("Game.exe", "Other.exe") + "\n" + abort }).Messages.Single().Severity ==
            RuntimeMessageSeverity.Information, "Unmatched EXE authorized an error.");
    }

    private static void IntelMismatch()
    {
        var root = Path.Combine(Path.GetTempPath(), "RenoDX-IntelDiagnostics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var verifier = new IntelRuntimeService(root);
            foreach (var asset in IntelRuntimeService.Assets.Where(asset => asset.Version.Length > 0))
            {
                var path = Path.Combine(root, asset.Name);
                File.WriteAllBytes(path, [1, 2, 3]);
                var diagnostic = RuntimeDiagnosticsService.InspectIntelReferenceAsync(verifier, path, asset, default).GetAwaiter().GetResult();
                Assert(diagnostic?.Severity == RuntimeMessageSeverity.Information &&
                    diagnostic.Summary == RuntimeDiagnosticsService.IntelReferenceDifference && diagnostic.Details!.Contains("SHA-256"),
                    "Reference difference was not described neutrally.");
                try
                {
                    verifier.VerifyFileAsync(path, asset).GetAwaiter().GetResult();
                    throw new Exception("The pinned installer accepted a corrupt input.");
                }
                catch (InvalidDataException) { }
                Assert(File.ReadAllBytes(path).SequenceEqual(new byte[] { 1, 2, 3 }), "Reference comparison changed the file.");
            }
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Search()
    {
        var now = DateTimeOffset.UtcNow;
        var large = new string('a', 7 * 1024 * 1024) + "\nINITIALIZED";
        RuntimeLogInput[] logs = [new("ReShade.log", large, now), new("MFGAdaUnlock-XeMFG.log", "info InitialIZed", now)];
        var feature = RuntimeDiagnosticsPanel.FindLog(logs, "initialized", 0, 0);
        Assert(feature == (0, large.Length - "INITIALIZED".Length), "Match near end of large log was missed.");
        Assert(RuntimeDiagnosticsPanel.FindLog(logs, "initialized", 0, large.Length) == (1, 5) &&
            RuntimeDiagnosticsPanel.FindLog(logs, "initialized", 1, logs[1].Text.Length) == feature &&
            RuntimeDiagnosticsPanel.FindLog(logs, "not present", 0, 0) is null, "Log search did not advance and wrap.");
        WpfCheckHost.Run(() =>
        {
            Assert(RuntimeDiagnosticsPanel.LogFont([new FontFamily("Consolas"), new FontFamily("Cascadia Mono")]).Source == "Cascadia Mono" &&
                RuntimeDiagnosticsPanel.LogFont([new FontFamily("Consolas")]).Source == "Consolas" &&
                RuntimeDiagnosticsPanel.LogFont([]).Source == "Global Monospace", "Monospace fallback order incorrect.");
            var panel = new RuntimeDiagnosticsPanel();
            RuntimeLogInput[] snapshots = [new("ReShade.log", "preamble\r\nABC xyz ABC", now),
                new("MFGAdaUnlock-XeMFG.log", "AbC", now)];
            panel.Render(new RuntimeDiagnosticReport([], [], [], snapshots));
            var tabs = (WrapPanel)panel.Children[0];
            tabs.Children.OfType<Button>().Single(button => Equals(button.Content, "Logs")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var area = panel.Children.OfType<Grid>().Single();
            var toolbar = area.Children.OfType<DockPanel>().Single();
            var input = toolbar.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
            var find = toolbar.Children.OfType<Button>().Single();
            var viewer = area.Children.OfType<TextBox>().Single();
            input.Text = "abc";
            void FindAndWait(Func<bool> applied)
            {
                find.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!applied() && clock.Elapsed < TimeSpan.FromSeconds(4))
                {
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    Thread.Sleep(2);
                }
                Assert(applied(), "Search did not select the expected raw text in the log viewer.");
            }
            FindAndWait(() => viewer.SelectionStart == 10 && viewer.SelectedText == "ABC");
            FindAndWait(() => viewer.SelectionStart == 18 && viewer.SelectedText == "ABC");
            FindAndWait(() => viewer.SelectionStart == 0 && viewer.SelectedText == "AbC");
            Assert(viewer.IsInactiveSelectionHighlightEnabled && viewer.IsReadOnly, "Inactive log search selection was hidden or editable.");
        });
    }

    private static void Localization()
    {
        var l = new UiLocalization();
        foreach (var culture in UiLocalization.Cultures)
        foreach (var key in new[] { "Set custom cover", "Restore automatic cover", "Information", "Warning", "Error",
            "Diagnostic messages", "Search the logs…", RuntimeDiagnosticsService.IntelReferenceDifference })
        {
            Assert(l.GetCatalog(culture).TryGetValue(key, out var translation) &&
                (culture == "en-US" || translation != key || Dev5LocalizationChecks.Allowed(culture, key)),
                $"Missing {culture} translation for {key}.");
        }
    }
}
