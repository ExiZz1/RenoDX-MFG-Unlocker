using System.Diagnostics;
using System.IO;

namespace RenoDXMfgUnlocker;

internal enum HealthState { Verified, Detected, Update, Attention, Missing, Unchecked, Unavailable, Conflict }
internal enum HealthArea { Addon, ReShade, Nvidia, Intel, Settings, Recovery }
internal enum LibraryCheckState { NotChecked, NeedsExecutable, OutOfDate, Unavailable, Checked }
internal sealed record HealthFinding(HealthArea Area, HealthState State, string Message, string Detail = "");
internal sealed record GameHealthReport(string? Executable, ReShadeGraphicsApi Api, DateTimeOffset ScannedUtc,
    bool Available, bool AddonFound, string AddonVersion, string ReShadeVersion, string StreamlineVersions, HealthFinding[] Findings)
{
    public AddonTargetEvidence? AddonEvidence { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal GameFileInventory? Inventory {get;init;}
    public DateTimeOffset InspectionStartedUtc { get; init; }
    internal bool IsStale(LibraryGame game, DateTimeOffset now) =>
        !string.Equals(game.Executable, Executable, StringComparison.OrdinalIgnoreCase) || Api != game.Api ||
        AddonEvidence is { } identity && !identity.IsCurrent() ||
        ScannedUtc > now || now - ScannedUtc >= TimeSpan.FromHours(24) || game.ChangedUtc >= ScannedUtc;

    internal static LibraryCheckState State(LibraryGame game, DateTimeOffset now)
    {
        if (!Directory.Exists(game.Root) || game.Executable is not null && !GameLibrary.ValidExecutable(game.Root, game.Executable))
            return LibraryCheckState.Unavailable;
        if (game.Executable is null) return LibraryCheckState.NeedsExecutable;
        if (game.Health is not { } report) return LibraryCheckState.NotChecked;
        if (report.IsStale(game, now)) return LibraryCheckState.OutOfDate;
        return report.Available ? LibraryCheckState.Checked : LibraryCheckState.Unavailable;
    }
}

internal sealed class GameHealthService(MfgDynamicSettingsCatalog catalog, Func<string, BackupRestoreService?> backups,
    Func<DateTimeOffset>? clock = null)
{
    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.UtcNow);

    internal async Task<GameHealthReport> ScanAsync(LibraryGame game, Version? latestAddon, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!GameLibrary.ValidExecutable(game.Root, game.Executable))
            return new(game.Executable, game.Api, now(), false, false, "", "", "",
                [new(HealthArea.Addon, HealthState.Unavailable, "Select an accessible executable for this game.")]);

        var started=now();
        GameFileInventory? inventory = null;
        var findings = new List<HealthFinding>();
        async Task Inspect(HealthArea area, Func<Task> read)
        {
            token.ThrowIfCancellationRequested();
            try { await read().ConfigureAwait(false); }
            catch (Exception ex) when (GameLibrary.IsStorageError(ex) || ex is System.Security.Cryptography.CryptographicException
                or System.ComponentModel.Win32Exception or BadImageFormatException)
            {
                findings.Add(new(area, HealthState.Unavailable, "This check could not read the required evidence."));
            }
        }
        void Add(HealthArea area, HealthState state, string message, string detail = "") =>
            findings.Add(new(area, state, message, detail));
        Task Read(Action action) { action(); return Task.CompletedTask; }

        var exe = game.Executable!;
        var folder = Path.GetDirectoryName(exe)!;
        var root = game.Root;
        string addonVersion = "", reshadeVersion = "", streamline = "";
        var addonPresent = false;
        string? standaloneVersion = null;
        AddonTargetEvidence? addonEvidence=null;
        await Inspect(HealthArea.Addon, () => Read(() =>
        {
            var copies = RuntimeDiagnosticsService.FindAddonCopies(root, exe);
            addonPresent = copies.Count != 0;
            addonEvidence=AddonTargetEvidence.Read(root,exe);
            addonVersion=addonEvidence.Version;
            Add(HealthArea.Addon, addonPresent ? HealthState.Detected : HealthState.Missing, "MFG Unlock beside the selected executable", addonVersion);
            if (copies.Count > 1) Add(HealthArea.Addon, HealthState.Attention, RuntimeDiagnosticsService.DuplicateAddonWarning, string.Join(", ", copies.Take(12)));
            if (addonPresent && CopiesUpdateAvailable(copies, addonVersion, latestAddon) && latestAddon is not null)
                Add(HealthArea.Addon, HealthState.Update, "A newer official MFG Unlock release is available.", latestAddon.ToString(latestAddon.Revision > 0 ? 4 : 3));
            else if (addonPresent && (latestAddon is null || !MfgSettingsCapabilityCatalog.TryStableVersion(addonVersion, out _)))
                Add(HealthArea.Addon, HealthState.Unchecked, "An official addon update could not be confirmed.");
        }));
        await Inspect(HealthArea.ReShade, () => Read(() =>
        {
            var report = new ReShadeDetectionService().Scan(root, exe, game.Api);
            reshadeVersion = string.Join(", ", report.Files.Where(f => f.IsReShade).Select(f => TechnicalVersionDisplay.Format(f.Version)).Distinct());
            Add(HealthArea.ReShade, report.State switch
            {
                ReShadeDetectionState.FullAddonVerified or ReShadeDetectionState.StandardVerified => HealthState.Verified,
                ReShadeDetectionState.NotFound => game.Api == ReShadeGraphicsApi.Unknown ? HealthState.Unchecked : HealthState.Missing,
                ReShadeDetectionState.Conflict => HealthState.Conflict,
                ReShadeDetectionState.NotVerified => HealthState.Unchecked,
                _ => HealthState.Detected
            }, report.State switch
            {
                ReShadeDetectionState.FullAddonVerified => "ReShade Full Add-on binary verified on disk.",
                ReShadeDetectionState.StandardVerified => "ReShade Standard binary verified on disk.",
                _ => "ReShade files and proxy evidence"
            }, reshadeVersion);
            if (report.HasConflicts && report.Files.Any(f => f.Kind == ReShadeProxyKind.FullAddonVerified))
                Add(HealthArea.ReShade, HealthState.Verified, "ReShade Full Add-on binary verified on disk.", reshadeVersion);
            foreach (var file in report.Files.Where(f => f.BlocksGuidedSetup || f.Kind is ReShadeProxyKind.UnknownThirdParty or ReShadeProxyKind.IdentifiedThirdParty))
                Add(HealthArea.ReShade, HealthState.Attention, "A proxy needs review before using ReShade Setup.", Path.GetFileName(file.Path));
            var standalone = report.Files.Where(f => f.Kind == ReShadeProxyKind.StandaloneCandidate).ToArray();
            if (standalone.Length == 1) standaloneVersion = standalone[0].Version;
            if (standalone.Length > 0 && !addonPresent)
                findings.RemoveAll(f => f.Area == HealthArea.Addon && f.State == HealthState.Missing);
            foreach (var file in standalone)
                Add(HealthArea.Addon, addonPresent ? HealthState.Conflict : HealthState.Detected, "Standalone file found. Runtime loading is not verified.",
                    Path.GetFileName(file.Path) + " · " + file.Version);
            if (report.CriticalInspectionFailure)
                Add(HealthArea.ReShade, HealthState.Unavailable, "This check could not read the required evidence.");
        }));
        await Inspect(HealthArea.Nvidia, () => Read(() =>
        {
            var scan = new NvidiaComponentScanner(skipBackupDirectories: true).Scan(exe, root, token);
            inventory=scan.Inventory?.WithLibraryContext(game,token);
            if (scan.Error is not null)
            {
                Add(HealthArea.Nvidia, HealthState.Unavailable, "This check could not read the required evidence.");
                return;
            }
            var candidates = scan.Entries.Where(e => !e.IsBackup && e.Status == "Found" && 
                (e.Name.StartsWith("sl.", StringComparison.OrdinalIgnoreCase) || e.Name.StartsWith("nvngx_", StringComparison.OrdinalIgnoreCase))).ToArray();
            var local = candidates.Where(e => string.Equals(Path.GetDirectoryName(e.Path), folder, StringComparison.OrdinalIgnoreCase)).ToArray();
            streamline = string.Join(", ", local.Where(e => e.Name.StartsWith("sl.", StringComparison.OrdinalIgnoreCase))
                .Select(e => TechnicalVersionDisplay.Format(e.Version)).Where(v => v is not ("Unknown version" or "" or "—")).Distinct().Take(8));
            foreach (var entry in local.Take(24))
                Add(HealthArea.Nvidia, HealthState.Detected, entry.Name, TechnicalVersionDisplay.Format(entry.Version));
            if (local.Length == 0) Add(HealthArea.Nvidia, scan.Warnings.Count == 0 ? HealthState.Missing : HealthState.Unchecked,
                "No NVIDIA components were confirmed beside the selected executable.");
            if (candidates.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                Add(HealthArea.Nvidia, HealthState.Attention, "Multiple runtime copies were found. The loaded copy is unknown.");
            var core = local.Where(e => e.Name is "sl.interposer.dll" or "sl.common.dll" or "sl.dlss_g.dll")
                .Select(e => TechnicalVersionDisplay.Format(e.Version)).Where(v => Version.TryParse(v, out _)).Distinct().ToArray();
            if (core.Length > 1)
                Add(HealthArea.Nvidia, HealthState.Attention, "Streamline core files report different versions.", string.Join(", ", core));
            Add(HealthArea.Nvidia, HealthState.Unchecked, "Compatible NVIDIA updates require a separate verified installation preview.");
        }));
        await Inspect(HealthArea.Intel, async () =>
        {
            var verifier = new IntelRuntimeService(folder);
            foreach (var asset in IntelRuntimeService.Assets.Where(asset => asset.Version.Length != 0))
            {
                token.ThrowIfCancellationRequested();
                var path = Path.Combine(folder, asset.Name);
                StreamlineStagingEvidenceService.EnsureNoReparsePoints(root, path);
                if (!HasFile(path)) { Add(HealthArea.Intel, HealthState.Missing, asset.Name); continue; }
                try
                {
                    await verifier.VerifyFileAsync(path, asset, token).ConfigureAwait(false);
                    Add(HealthArea.Intel, HealthState.Verified, asset.Name, asset.Version);
                }
                catch (InvalidDataException)
                {
                    Add(HealthArea.Intel, HealthState.Attention, "This Intel file differs from the pinned package.", asset.Name + " · " + ReadVersion(path));
                }
            }
            var xess = Path.Combine(folder, "libxess.dll");
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(root, xess);
            var xessFound = HasFile(xess);
            Add(HealthArea.Intel, xessFound ? HealthState.Detected : HealthState.Missing, "libxess.dll", xessFound ? ReadVersion(xess) : "");
        });
        await Inspect(HealthArea.Settings, () => Read(() =>
        {
            if (standaloneVersion is not null)
            {
                foreach (var name in new[] { "MFGUnlock-Core.ini", "MFGAdaUnlock.ini" })
                {
                    var path = Path.Combine(folder, name);
                    EvidencePolicy.SafePath(path);
                    Add(HealthArea.Settings, HasFile(path) ? HealthState.Detected : HealthState.Missing, name);
                }
                return;
            }
            if (!MfgSettingsCapabilityCatalog.TryStableVersion(addonVersion, out _))
            {
                Add(HealthArea.Settings, HealthState.Unchecked, "Settings checks require a known addon version.");
                return;
            }
            var documents = new[] { new MfgUnlockSettingsService(false, catalog), new MfgUnlockSettingsService(true, catalog) }
                .Select(service => (Service: service, Snapshot: service.Load(Path.Combine(folder, service.ConfigFileName), root, addonVersion))).ToArray();
            var xmx = documents.Any(document => MfgUnlockSettingsService.XmxSelected(document.Snapshot.Settings));
            foreach (var (service, snapshot) in documents)
            {
                token.ThrowIfCancellationRequested();
                var name = service.ConfigFileName;
                Add(HealthArea.Settings, !snapshot.ConfigExists ? HealthState.Missing : snapshot.IsSupportedAddonVersion ? HealthState.Detected : HealthState.Unchecked, name);
                if (!snapshot.ConfigExists || !snapshot.IsSupportedAddonVersion) continue;
                var invalid = snapshot.Settings.Where(s => !s.IsValid).Select(s => s.Definition.Key).ToArray();
                if (invalid.Length != 0) Add(HealthArea.Settings, HealthState.Attention, "The configuration contains invalid values.", string.Join(", ", invalid));
                if (snapshot.UnknownSettings.Count > 0) Add(HealthArea.Settings, HealthState.Detected, "Unknown settings — read-only", name + " · " + snapshot.UnknownSettings.Count);
                if (invalid.Length != 0) continue;
                foreach (var entry in snapshot.Settings.Where(e => e.IsExplicitlySet && e.EffectiveValue != e.Definition.DefaultValue).Take(30))
                {
                    var result = MfgSettingsAvailability.Evaluate(service, snapshot, entry.Definition, new Dictionary<string, string>(),
                        true, true, true, false, xmx);
                    if (!result.CanEdit && entry.Definition.CatalogEntry?.Type != "ReadOnly")
                        Add(HealthArea.Settings, HealthState.Attention, "A saved setting has an unmet prerequisite.", name + " · " + entry.Definition.Key);
                }
            }
        }));
        await Inspect(HealthArea.Recovery, () => Read(() =>
        {
            var rows = backups(root)?.ListTransactions(root, token) ?? [];
            if (rows.Count == 0) Add(HealthArea.Recovery, HealthState.Missing, "No local recovery transactions were found.");
            else
            {
                var verified = rows.Count(r => r.ManifestVerified);
                Add(HealthArea.Recovery, verified == rows.Count ? HealthState.Verified : HealthState.Attention,
                    "Recovery manifests verified / recorded", $"{verified}/{rows.Count}");
                var original = rows.SelectMany(r => r.Files).Count(file => file.OriginalBackupVerified);
                if (original > 0) Add(HealthArea.Recovery, HealthState.Verified, "Verified original backups", original.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (rows.Any(r => r.Files.Any(file => file.Action == "Blocked")))
                    Add(HealthArea.Recovery, HealthState.Conflict, "A recovery transaction has a restore conflict.");
            }
        }));
        token.ThrowIfCancellationRequested();
        return new(game.Executable, game.Api, now(), true, addonPresent, addonVersion, reshadeVersion, streamline, [.. findings]) {AddonEvidence=addonEvidence,InspectionStartedUtc=started,Inventory=inventory};
    }

    internal static bool CopiesUpdateAvailable(IReadOnlyList<string> copies, string installed, Version? latest) =>
        copies.Count == 1 && latest is not null && MfgSettingsCapabilityCatalog.TryStableVersion(installed, out var version) &&
        new Version(latest.Major, latest.Minor, latest.Build, Math.Max(0, latest.Revision)) > version;

    private static string ReadVersion(string file) => TechnicalVersionDisplay.Format(FileVersionInfo.GetVersionInfo(file).FileVersion);

    private static bool HasFile(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                throw new InvalidDataException("A directory occupies an expected component filename.");
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal static async Task ScanBatchAsync(IEnumerable<LibraryGame> games, Func<LibraryGame, CancellationToken, Task<GameHealthReport>> scan,
        Action<LibraryGame, GameHealthReport> completed, CancellationToken token)
    {
        foreach (var game in games)
        {
            token.ThrowIfCancellationRequested();
            GameHealthReport report;
            try { report = await scan(game, token); }
            catch (Exception ex) when (GameLibrary.IsStorageError(ex))
            {
                report = new(game.Executable, game.Api, DateTimeOffset.UtcNow, false, false, "", "", "",
                    [new(HealthArea.Addon, HealthState.Unavailable, "This check could not read the required evidence.")]);
            }
            token.ThrowIfCancellationRequested();
            completed(game, report);
        }
    }
}

