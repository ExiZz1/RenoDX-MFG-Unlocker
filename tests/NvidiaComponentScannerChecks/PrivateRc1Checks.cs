using System.IO;
using System.Text.Json;
using System.Xml.Linq;
using RenoDXMfgUnlocker;

internal static class PrivateRc1Checks
{
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
    private static string AppSource => Path.Combine(Root, "src/RenoDXMfgUnlocker");

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("private rc1 parsed upstream status stays separate from approval and real failures", SourceStatus);
        yield return ("private rc1 settings SHA-256 displays two complete lines without changing the digest", Digest);
        yield return ("private rc1 profile history and inspector titles follow all eight languages", Titles);
    }

    private static void SourceStatus()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(HistoricalFixtures.Root, "independent-1.12.1/source.case.json")));
        var snapshot = new UpstreamSourceSnapshot(doc.RootElement.GetProperty("tag").GetString()!,
            doc.RootElement.GetProperty("commit").GetString()!,
            doc.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!));
        var analysis = MfgUpstreamSettingsAnalyzer.Analyze(snapshot);
        Check(analysis is { Status: UpstreamAnalysisStatus.Unsupported, DeclarationAnalysisComplete: true, ParsedCount: 73, DeclarationCount: 73 },
            "The exact pinned analysis outcome changed");
        Check(!analysis.CanReview && !analysis.CanRequestApproval(1) && !analysis.CanApplyCachedApproval && analysis.Editable.Count == 0,
            "Presentation must not authorize 1.12.1 source editors");

        var altered = new Dictionary<string, string>(snapshot.Files);
        var path = MfgUpstreamSettingsAnalyzer.OptionPath;
        altered[path] = altered[path].Replace("L\"Intensity\"", "L\"LocalTone\"", StringComparison.Ordinal);
        var duplicate = MfgUpstreamSettingsAnalyzer.Analyze(snapshot with { Files = altered });
        Check(duplicate.ParsedCount == 73 && !duplicate.DeclarationAnalysisComplete &&
            MfgUpstreamSettingsPresentation.StatusKey(duplicate, 0) == "Partial source analysis. Editing approval is unavailable.",
            "Parsed count alone must not hide a declaration problem");
        altered.Remove(path);
        var unknown = MfgUpstreamSettingsAnalyzer.Analyze(snapshot with { Files = altered });
        Check(unknown.ParsedCount == 0 && MfgUpstreamSettingsPresentation.StatusKey(unknown, 0) == "The upstream source format is unsupported.",
            "A genuinely unsupported source needs an explicit failure");
        Check(MfgUpstreamSettingsPresentation.StatusKey(analysis with { Status = UpstreamAnalysisStatus.Incomplete }, 0) ==
            "Could not verify that source analysis is complete.", "Incomplete status must stay distinct");

        var language = new UiLocalization();
        var key = MfgUpstreamSettingsPresentation.StatusKey(analysis, 0);
        var baseline = MfgDynamicSettingsCatalog.BuiltIn;
        foreach (var culture in UiLocalization.Cultures)
        {
            language.SetCulture(culture, false);
            Check(language.GetCatalog(culture).ContainsKey(key), "Missing status localization: " + culture);
            var status = language.Format(key, analysis.ParsedCount);
            var summary = MfgUpstreamSettingsPresentation.Summary(analysis, baseline, 0, false, language);
            Check(summary.Contains("73", StringComparison.Ordinal) && !summary.Contains("{0}", StringComparison.Ordinal),
                "Summary has no real declaration count: " + culture);
            Check(summary.StartsWith(status + "\n", StringComparison.Ordinal) &&
                MfgUpstreamSettingsPresentation.Render(analysis, baseline, null, [], language).Contains(status, StringComparison.Ordinal),
                "Status, dialog and detail rendering disagree: " + culture);
        }
    }

    private static void Digest()
    {
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("RC1 settings preview"u8));
        var lines = PrelaunchPresentation.Sha256Details(digest).Split('\n');
        Check(lines is ["SHA-256", { Length: 32 }, { Length: 32 }] && lines[1] + lines[2] == digest,
            "The display must carry all original digits on two balanced lines");
        var window = File.ReadAllText(Path.Combine(AppSource, "MainWindow.xaml.cs"));
        Check(window.Contains("PrelaunchPresentation.SettingsDetails(prepared,LocalizedPresentation.Language)", StringComparison.Ordinal) &&
            window.Contains("prepared.Confirm(prepared.Digest)", StringComparison.Ordinal), "Confirmation no longer uses the intact digest");
    }

    private static void Titles()
    {
        var language = new UiLocalization();
        var strings = new MfgSettingsStrings(language);
        var ids = new[] { "ProfilesTitle", "HistoryTitle", "VerifiedProfileInspector" };
        var notices = 0;
        strings.PropertyChanged += (_, e) => { if (e.PropertyName == "Item[]") notices++; };
        foreach (var culture in UiLocalization.Cultures.Reverse())
        {
            language.SetCulture(culture, false);
            strings.RefreshLanguage();
            foreach (var id in ids)
            {
                var key = MfgSettingsStrings.ResourceKeys[id];
                Check(language.GetCatalog(culture).TryGetValue(key, out var value) && strings[id] == value &&
                    (culture == "en-US" || value != key), "Heading falls back to English: " + culture + " " + id);
            }
        }
        Check(notices == 8, "Indexer did not notify on refresh");
        var xaml = XDocument.Load(Path.Combine(AppSource, "MainWindow.xaml"));
        foreach (var id in ids)
            Check(xaml.Descendants().Any(e => e.Name.LocalName == "TextBlock" &&
                ((string?)e.Attribute("Text"))?.Contains($"MfgStrings[{id}]", StringComparison.Ordinal) == true &&
                e.Attributes().Any(a => a.Name.LocalName == "LocalizedPresentation.PreserveOriginal" && a.Value == "True")),
                "Heading has no direct localized binding: " + id);
        Check(File.ReadAllText(Path.Combine(AppSource, "MainWindow.RuntimeDiagnostics.cs"))
            .Contains("panel.ExpertButton.SetBinding(ContentControl.ContentProperty, new Binding(\"MfgStrings[VerifiedProfileInspector]\")", StringComparison.Ordinal),
            "Inspector action has no direct localized binding");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
