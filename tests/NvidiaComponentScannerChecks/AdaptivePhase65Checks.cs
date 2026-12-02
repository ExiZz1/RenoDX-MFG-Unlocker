using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase65Checks
{
    private const string Prefix = "src/addons/mfgunlock/";
    private static readonly string[] LookKeys = ["Intensity", "LocalTone", "LocalStructure", "Skin"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("phase6.5 pinned DLSS5 indexed scalar transfer and preset effects remain read-only", Pinned);
        yield return ("phase6.5 scalar transfer handles new names and rejects changed bounds index cache and helper effects", Mutations);
    }

    private static Dictionary<string, string> Source(string version)
    {
        var path = Path.Combine(Root, version == "1.12.0" ? "independent-1.12.0/holdout-source.case.json" : "independent-1.12.1/source.case.json");
        if (!File.Exists(path)) throw new SkipCheckException("Official pinned source record unavailable");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        return doc.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Pinned()
    {
        var records = new List<object>();
        Dictionary<string, string>? previous = null;
        foreach (var version in new[] { "1.12.0", "1.12.1" })
        {
            var source = Source(version);
            var session = new ReviewAnalysisSession(source);
            var result = session.IndexedScalars();
            var semantic = session.Semantics();
            var dlss = semantic.Settings.Where(row => row.Section == "DLSS5").ToArray();
            records.Add(new { Version = version, Result = result, DLSS5 = dlss.Where(r => r.DeclarationEnd is not null).Select(r =>
                new { r.Key, r.Type, r.Default, r.Minimum, r.Maximum, r.MetadataComplete, r.Sources }), RuntimePathObserved = dlss.Any(s => s.Key == "RuntimePath") });
            if (Environment.GetEnvironmentVariable("RENODX_PHASE65_RESULTS") is { } path)
                File.WriteAllText(path, JsonSerializer.Serialize(records, Json));
            Check(ReferenceEquals(result, session.IndexedScalars()) && session.ParseCount == 1, "Shared analysis was not reused");
            Check(result.Rows.Select(r => r.Key).Order().SequenceEqual(LookKeys.Order()), "Unexpected local transfers: " + string.Join("; ", result.Open));
            Check(result.Rows.All(r => r.Default == "100" && r.Minimum == 0 && r.Maximum == 200 &&
                r.PresetEffect.StartsWith("IndexedGroupCanStoreSameOption", StringComparison.Ordinal) &&
                r.PrelaunchState == SettingsProofState.Incomplete && !r.AuthorizesWrite), "Incorrect local range, preset, or authority");
            var current = result.Rows.ToDictionary(r => r.Key, r => r.LocalContractIdentity);
            if (previous is not null)
                Check(current.All(pair => previous[pair.Key] == pair.Value), "Unchanged local transfer lost semantic identity");
            previous = current;
            Check(dlss.Count(s => s.DeclarationEnd is not null) == (version == "1.12.0" ? 21 : 23) &&
                dlss.Any(s => s.Key == "RuntimePath"), "DLSS5 declaration or RuntimePath coverage changed");
        }
    }

    private static void Mutations()
    {
        var source = Source("1.12.1");
        IndexedScalarAnalysis Changed(string member, string before, string after)
        {
            var changed = new Dictionary<string, string>(source);
            Check(changed[Prefix + member].Contains(before, StringComparison.Ordinal), "Mutation target unavailable: " + before);
            changed[Prefix + member] = changed[Prefix + member].Replace(before, after, StringComparison.Ordinal);
            return new ReviewAnalysisSession(changed).IndexedScalars();
        }
        var renamed = Changed("advanced_settings.hpp", "L\"Intensity\"", "L\"FixtureNewQualityScalar\"");
        Check(renamed.Rows.Any(r => r.Key == "FixtureNewQualityScalar" && !r.AuthorizesWrite), "Independent key required a mapping or granted writes");
        var domain = Changed("advanced_settings.hpp", "L\"100\",MFGUNLOCK_NUMBER(0,200)", "L\"100\",MFGUNLOCK_NUMBER(0,199)");
        Check(domain.Rows.IsEmpty, "A declaration/clamp mismatch still reported a transfer");
        var range = Changed("addon_dlss5.inl", "Setting(kIntensity), 0, 200", "Setting(kIntensity), 0, 199");
        Check(!range.Rows.Any(r => r.Key == "Intensity") && range.Rows.Any(r => r.Key == "Skin"), "Unrelated scalar was lost or changed clamp accepted");
        var index = Changed("addon_dlss5.inl", "kStyle, kIntensity, kTone, kStructure", "kStyle, kIntensity=7, kTone, kStructure");
        Check(index.Rows.IsEmpty, "Explicit ordinal change treated as sequential");
        var helper = Changed("addon_dlss5.inl", "return _wtoi(", "UnknownReaderEffect(); return _wtoi(");
        Check(helper.Rows.IsEmpty, "Unknown effect treated as pure conversion");
        var cache = Changed("advanced_settings.hpp", "return values[&option]=text;", "UnstableCacheReset(); return values[&option]=text;");
        Check(cache.Rows.IsEmpty, "Unclosed cache granted local proof");
        var competing = Changed("addon_dlss5.inl", "inline bool Enabled()",
            "inline void FixtureMigration() { WritePrivateProfileStringW(L\"DLSS5\", L\"Intensity\", L\"0\", L\"MFGAdaUnlock.ini\"); }\ninline bool Enabled()");
        Check(!competing.Rows.Any(r => r.Key == "Intensity") && competing.Rows.Any(r => r.Key == "Skin") &&
            competing.Open.Any(o => o.EndsWith("CompetingLiteralWriterForScalar", StringComparison.Ordinal)),
            "Competing writer was missed or blocked unrelated local observations");
    }
}
