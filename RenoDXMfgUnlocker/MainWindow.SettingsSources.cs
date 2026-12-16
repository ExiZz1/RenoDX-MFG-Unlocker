using System.IO;
using System.Windows;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private sealed record SettingsSourceReport(GameContext Game, string Host, string Hash, long Size, DateTime WriteTime,
        UpstreamSettingsAnalysis Analysis, ReleaseBinding? Binding, StandaloneEditors Editors = StandaloneEditors.None,
        string? EditorBlock = null, MfgUnlockSettingDefinition[]? Extras = null)
    {
        internal bool IsCurrent()
        {
            try
            {
                var file = new FileInfo(Host);
                return file.Exists && file.Length == Size && file.LastWriteTimeUtc == WriteTime &&
                    (file.Attributes & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    private MfgAssetKind settingsSourceKind;
    private readonly Dictionary<MfgAssetKind, SettingsSourceReport> settingsSourceReports = [];
    private readonly Dictionary<MfgAssetKind, (string Message, bool Translate)> settingsSourceMessages = [];

    private void SelectSettingsSource(MfgAssetKind kind)
    {
        settingsSourceKind = kind;
        if (SourcesAddonMode is null || SourcesStandaloneMode is null) return;
        (kind == MfgAssetKind.Addon ? SourcesAddonMode : SourcesStandaloneMode).IsChecked = true;
        UpdateUpstreamPresentation();
    }

    private void SettingsSourceMode_Checked(object sender, RoutedEventArgs e)
    {
        settingsSourceKind = ReferenceEquals(sender, SourcesStandaloneMode) ? MfgAssetKind.Standalone : MfgAssetKind.Addon;
        UpdateUpstreamPresentation();
    }

    private void SettingsSourceFilter_Changed(object sender, RoutedEventArgs e) => UpdateUpstreamPresentation();

    private void BeginSettingsSourceAnalysis(MfgAssetKind kind)
    {
        settingsSourceReports.Remove(kind);
        settingsSourceMessages[kind] = ("Checking official addon release source on upstream GitHub…", true);
        SelectSettingsSource(kind);
    }

    private void PublishSettingsSource(MfgAssetKind kind, GameContext game, FileInfo file, string sha256,
        UpstreamSettingsAnalysis analysis, ReleaseBinding? binding, StandaloneEditors editors = StandaloneEditors.None, string? block = null, MfgUnlockSettingDefinition[]? extras = null)
    {
        settingsSourceReports[kind] = new(game, file.FullName, sha256, file.Length, file.LastWriteTimeUtc, analysis, binding, editors, block, extras);
        settingsSourceMessages.Remove(kind);
        UpdateUpstreamPresentation();
    }

    private void ReportSettingsSourceFailure(MfgAssetKind kind, string message, bool translate = true)
    {
        settingsSourceMessages[kind] = (message, translate);
        UpdateUpstreamPresentation();
    }

    private void ClearSettingsSourceReports()
    {
        catalogCheckCancellation?.Cancel();
        settingsSourceReports.Clear();
        settingsSourceMessages.Clear();
        UpdateUpstreamPresentation();
    }

    private void UpdateUpstreamPresentation()
    {
        if (currentMfgSection != MfgSection.Sources || SourceSummary is null || SourceEditingTab is null || SourceReadOnlyTab is null ||
            SourceList is null || SourceSearch is null || UpstreamSettingsDetails is null) return;

        var language = LocalizedPresentation.Language;
        var kind = settingsSourceKind;
        var report = settingsSourceReports.GetValueOrDefault(kind);
        var standalone = kind == MfgAssetKind.Standalone;
        var hostLabel = language.Lookup(standalone ? "Standalone" : "ReShade Add-on");
        var current = report is not null && HasCurrentExecutable() && report.Game == StandaloneGame() && report.IsCurrent();
        var summary = settingsSourceMessages.TryGetValue(kind, out var message)
            ? message.Translate ? language.Lookup(message.Message) : message.Message
            : language.Lookup(report is null ? "No upstream source has been checked." : "Adaptive6.Stale");
        var details = "";
        var rows = new List<(string Caption, string Label, bool Editable, string Reason)>();
        if (current && report is not null)
        {
            var baseline = signedSettingsBaseline ?? MfgDynamicSettingsCatalog.BuiltIn;
            var analysis = report.Analysis;
            var approved = !standalone && report.Binding is not null && MfgUpstreamSettingsPresentation.IsApproved(analysis, approvedUpstreamAnalysis);
            var active = approved ? baseline.WithUpstream(approvedUpstreamAnalysis!) : baseline;
            var candidates = new Dictionary<string, (MfgUnlockSettingDefinition Definition, string File, string Section, bool Allowed)>(StringComparer.OrdinalIgnoreCase);
            var baselineServices = new[] { new MfgUnlockSettingsService(false, active), new MfgUnlockSettingsService(true, active) };
            foreach (var service in standalone ? baselineServices.Append(MfgUnlockSettingsService.ForStandalone(baseline, report.Editors)) : baselineServices)
            {
                if (report.EditorBlock is null && (standalone ? service.IsStandaloneWriter : service.ConfigFileName=="MFGAdaUnlock.ini"))
                    service.SetAdaptive(report.Extras ?? []);
                foreach (var definition in service.DefinitionsFor(report.Binding?.Artifact.Version ?? analysis.Snapshot.Tag.TrimStart('v')))
                {
                    var file = service.ConfigFileName;
                    var section = service.SectionFor(definition);
                    var allowed = report.EditorBlock is null && service.SupportsVersion(report.Binding?.Artifact.Version ?? analysis.Snapshot.Tag.TrimStart('v')) && (standalone
                        ? service.IsStandaloneWriter
                        : definition.CatalogEntry?.Type != "ReadOnly");
                    var id = file + "|" + section + "|" + definition.Key;
                    if (service.IsStandaloneWriter || !candidates.ContainsKey(id)) candidates[id] = (definition, file, section, allowed);
                }
            }

            string Reason(string file) => report.EditorBlock is { } block ? language.Lookup(block) :
                standalone ? language.Lookup(file == "ReShade.ini" ? "ReShade.ini belongs to the Add-on host." :
                    "The Standalone reader or apply timing has not been verified for this setting.") :
                language.Lookup("Read-only: the catalog does not authorize editing this parameter.");
            foreach (var group in analysis.Findings.GroupBy(f => f.Id, StringComparer.OrdinalIgnoreCase))
            {
                var finding = group.First();
                var allowed = candidates.Remove(group.Key, out var known) && known.Allowed;
                var label = known.Definition is { } definition ? MfgSettingsDisplay.Label(definition, language) : finding.Label;
                rows.Add(($"{finding.File} · [{finding.Section}] {finding.Key}", label, allowed, allowed ? "" : Reason(finding.File)));
            }
            foreach (var item in candidates.Values)
                rows.Add(($"{item.File} · [{item.Section}] {item.Definition.Key}", MfgSettingsDisplay.Label(item.Definition, language),
                    item.Allowed, item.Allowed ? "" : Reason(item.File)));
            if (standalone && report.EditorBlock is null && report.Editors.HasFlag(StandaloneEditors.GenerationMethod))
            {
                rows.RemoveAll(r => r.Editable && (r.Caption.EndsWith("] Selected", StringComparison.Ordinal) ||
                    r.Caption.EndsWith("] XmxGenerator", StringComparison.Ordinal)));
                rows.Add(("MFGAdaUnlock.ini · [Backend] Selected + [DLSSG] XmxGenerator",
                    language.Lookup("Generation method"), true, ""));
            }

            summary = hostLabel + " · " + analysis.Snapshot.Tag + " · " + Path.GetFileName(report.Host) + "\n" +
                language.Format("Parsed declarations: {0} | Found INI keys: {1}", analysis.ParsedCount, MfgUpstreamSettingsPresentation.UniqueIniKeyCount(analysis));
            if (report.EditorBlock is { } blocked) summary += "\n" + language.Lookup(blocked);
            var identity = report.Binding is { } binding
                ? $"{binding.Tag} · release {binding.ReleaseId} · asset {binding.AssetId} · {binding.AssetName}"
                : language.Lookup("The installed binary has no verified official release binding.");
            details = report.Host + "\n" + identity + "\n" + PrelaunchPresentation.Sha256Details(report.Hash) + "\n\n" +
                (standalone || report.Binding is null || report.EditorBlock is not null
                    ? analysis.Snapshot.Commit + "\n" + string.Join("\n\n", analysis.Findings.Select(f =>
                        $"{f.File} · [{f.Section}] {f.Key}\n{f.Description}\n" +
                        MfgUpstreamSettingsAnalyzer.Evidence(analysis.Snapshot.Commit, f.Source, f.Line)))
                    : MfgUpstreamSettingsPresentation.Render(analysis, baseline, approved ? approvedUpstreamSnapshot : null,
                        approved ? upstreamChanges : [], language, approved ? approvedUpstreamAnalysis : null));
        }

        SourceSummary.Text = summary;
        UpstreamSettingsDetails.Text = details;
        SourceEditingTab.Content = language.Lookup("For editing") + " (" + rows.Count(r => r.Editable) + ")";
        SourceReadOnlyTab.Content = language.Lookup("Read-only") + " (" + rows.Count(r => !r.Editable) + ")";
        var entries = rows.Where(r => r.Editable == (SourceEditingTab.IsChecked == true) &&
                MfgSettingsSearch.Contains(SourceSearch.Text, language, r.Caption, r.Label, r.Reason))
            .OrderBy(r => r.Caption, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Caption + (r.Label.Length > 0 ? "\n" + r.Label : "") + (r.Reason.Length > 0 ? "\n" + r.Reason : ""));
        SourceList.Text = string.Join("\n\n", entries);
        if (SourceList.Text.Length == 0 && current) SourceList.Text = language.Lookup("No matching source settings.");
    }
}
