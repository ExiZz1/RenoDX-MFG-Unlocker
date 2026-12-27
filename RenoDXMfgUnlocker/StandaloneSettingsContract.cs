using System.IO;

namespace RenoDXMfgUnlocker;

[Flags]
internal enum StandaloneEditors
{
    None = 0, FidelityFx = 1, GenerationMethod = 2, Borderless = 4, Panel = 8,
    XeMfgInputs = 16, NativeLatency = 32, NativeOutput = 64, HelperScene = 128,
    All = FidelityFx | GenerationMethod | Borderless | Panel | XeMfgInputs | NativeLatency | NativeOutput
}

internal static class StandaloneSettingsContract
{
    internal const string Key = "FidelityFX";
    internal const string Unavailable = "Standalone settings need a verified host and editor contract.";
    internal const string Missing = "The selected MFG host is not installed beside this executable.";
    internal const string Ambiguous = "Multiple hosts or conflicting proxy files were found beside this executable.";
    internal const string Api = "The selected graphics API is not verified for this Standalone release.";
    internal const string Provenance = "Analyze the installed Standalone to verify its official release and SHA-256.";
    internal const string Unreviewed = "This release has no verified Standalone settings editor contract.";
    internal const string Prefix = "src/addons/mfgunlock/";

    // Match the source closure of each reviewed route independently of the release label.
    // Official binary and source binding are checked separately.
    private const string Backend = "C2E5F99245F1E165C0211701CC6DF01311A3F4F53CE825E8E0AB945AA19607B9";
    private const string Host = "AD85A210AF012776B0A4666BC54BC2A26B195895F8EC97CC816E31D8DBD8B491";
    private const string Addon = "590D0CF45DE7BC6B9DD497D3337FC230EFFD7DDC4DFAF5E80AF2085ABFDB5E01";
    private const string Storage = "E506B0D9D2663AA64EA3DB182001D85BA2726A59F4B6469BD672EA57EFC17C67";
    private const string Advanced = "98E2C45B5208F8A2FCFC923A194AFE96AF20377AB540924A97D960C24BC029E3";
    private const string Xmx = "24D832BDD323E6394BFC2C8B0332A4C1F3DA0F48A25FFE1D093F04636017742A";

    internal static bool Matches(EvidenceSnapshot snapshot, string path, string digest) => snapshot.Sources.Any(s =>
        s.Path == Prefix + path && s.Sha256.Equals(digest, StringComparison.OrdinalIgnoreCase));

    private static bool RecognizedIntelPair(EvidenceSnapshot snapshot)
    {
        if(snapshot.Binding.AssetName!=MfgReleaseAsset.StandaloneName)return false;
        try{
            EvidencePolicy.Validate(snapshot);
            var files=snapshot.Sources.Where(s=>s.Path==Prefix+"backend_selection.hpp"||s.Path==Prefix+"xemfg/backend.cpp"||
                s.Path==Prefix+"standalone/standalone_main.cpp").ToDictionary(s=>s.Path,s=>s.Text);
            var index=new CppContractIndex(files,new ContractBudget(default));
            string Tokens(string path)=>string.Join(" ",index.Documents[Prefix+path].Select(t=>t.Text));
            var host=Tokens("standalone/standalone_main.cpp");
            var directory=Tokens("backend_selection.hpp");
            var loader=Tokens("xemfg/backend.cpp");
            if(!host.Contains("L\"MFGUNLOCK_ADDON\"")||!host.Contains("ReShadeCoreDllMain")||
               !directory.Contains("GetModuleFileNameW ( nullptr , path . data ( ) , DWORD ( path . size ( ) ) ) ; if ( ! n || n >= path . size ( ) ) return { } ; path . resize ( n ) ; return std :: filesystem :: path ( path ) . parent_path ( ) ;")||
               !loader.Contains("const auto dir = mfgunlock :: backend :: Directory ( ) ; const auto runtimePath = [ & ] ( const wchar_t * name , HMODULE mapped ) { if ( mapped ) return ModulePath ( mapped ) ; for ( const auto & parent : { dir , dir / L\"_storage_\" } ) { const auto candidate = parent / name ; if ( std :: filesystem :: is_regular_file ( candidate ) ) return candidate ; } return std :: filesystem :: path { } ; } ;")||
               !loader.Contains("fgPath = runtimePath ( L\"libxess_fg.dll\" , mappedFg ) , llPath = runtimePath ( L\"libxell.dll\" , mappedLl ) ;"))return false;
            using var json=System.Text.Json.JsonDocument.Parse(snapshot.Sources.Single(x=>x.Path==Prefix+"xemfg/dependency_catalog.json").Text);
            var root=json.RootElement;
            var members=root.GetProperty("files").EnumerateArray().ToArray();
            if(root.GetProperty("schema").GetInt32()!=1||root.GetProperty("commit").GetString()!=IntelRuntimeService.Commit||
                root.GetProperty("base_url").GetString()!=IntelRuntimeService.BaseUrl||members.Length!=IntelRuntimeService.Assets.Count)return false;
            foreach(var asset in IntelRuntimeService.Assets){
                var row=members.Single(x=>x.GetProperty("name").GetString()==asset.Name);
                bool dll=asset.Name.EndsWith(".dll");
                if(row.GetProperty("sha256").GetString()!=asset.Sha256 || row.GetProperty("source").GetString()!=asset.Source ||
                    row.GetProperty("required").GetBoolean()!=dll||dll&&row.GetProperty("version").GetString()!=asset.Version)return false;
            }
            return new[]{"fg","ll"}.All(x=>loader.Contains(x+" = mapped"+(x=="fg"?"Fg":"Ll")+" ? mapped"+(x=="fg"?"Fg":"Ll")+" : LoadLibraryExW ( "+x+"Path . c_str ( ) , nullptr , LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS ) ;"));
        }catch(Exception e)when(e is InvalidDataException or InvalidOperationException or KeyNotFoundException or System.Text.Json.JsonException or FormatException or OverflowException){return false;}
    }
    // Both pre-launch Intel routes use the pinned pair from the executable directory.
    // Review the actual loader and dependency catalog independently of configuration editors.
    internal static bool HasReviewedIntelLoader(EvidenceSnapshot snapshot) => RecognizedIntelPair(snapshot) ||
        snapshot.Binding.AssetName == MfgReleaseAsset.StandaloneName &&
        Matches(snapshot, "standalone/standalone_main.cpp", Host) && Matches(snapshot, "backend_selection.hpp", Backend) &&
        Matches(snapshot, "addon.cpp", Addon) && Matches(snapshot, "xmx_generator.hpp", Xmx) &&
        Matches(snapshot, "xemfg/backend.cpp", "6FAFA7D2F1D3FAB1296C9FDF6EF7F06C5F61F5D97B3545C6E71F5522E7E1E7B2") &&
        Matches(snapshot, "xemfg/dependency_catalog.json", "87D388F9359083634BFDC571CC061E4A5D5516484169821DE5126322A9F16B45");

    internal static readonly MfgUnlockSettingDefinition[] PanelDefinitions =
    [
        PanelDefinition("Window", "Floating MFG panel", "Enables the floating MFG panel.", "Boolean", "1",
            [new("0","Off"), new("1","On")]),
        PanelDefinition("WindowKey", "Floating panel key", "Sets the Windows virtual-key code for the floating panel. Home is 36.", "Integer", "36",
            [], 0, 254),
        PanelDefinition("WindowModifier", "Floating panel modifier", "Sets the modifier for the floating panel shortcut.", "Enum", "2",
            [new("0","None"), new("1","Shift"), new("2","Ctrl"), new("3","Alt")])
    ];

    private static MfgUnlockSettingDefinition PanelDefinition(string key, string label, string description, string type,
        string fallback, MfgUnlockSettingChoice[] choices, decimal? min = null, decimal? max = null) =>
        new(key, label, description, fallback, true, choices, "Panel",
            new("MFGAdaUnlock.ini","Panel",key,type,fallback,"0.0.0",null,"General",description,
                "https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/e045990d2d67f20a29c6ab35701cfda17c10e951/src/addons/mfgunlock/advanced_settings.hpp#L112-L117",
                true, type == "Enum" ? choices.Select(choice => choice.Value).ToArray() : null, min, max));

    internal static (MfgUnlockSettingsService Writer, MfgUnlockSettingsSnapshot Snapshot) ReadSettings(
        GameContext game, StandaloneFile file, MfgDynamicSettingsCatalog catalog, StandaloneEditors editors, MfgUnlockSettingDefinition[]? extras = null)
    {
        var writer = MfgUnlockSettingsService.ForStandalone(catalog, editors);
        if (editors!=StandaloneEditors.None && extras!=null) writer.SetAdaptive(extras);
        var path = Path.Combine(game.RuntimeDirectory, "MFGAdaUnlock.ini");
        return (writer, editors == StandaloneEditors.None
            ? writer.ReadStandalone(path, game.Root, file.Artifact.Version) : writer.Load(path, game.Root, file.Artifact.Version));
    }

    internal static StandaloneFile Observe(GameContext game)
    {
        if (game.SelectedApi is not (ReShadeGraphicsApi.Direct3D12 or ReShadeGraphicsApi.Direct3D11 or ReShadeGraphicsApi.Vulkan)) throw new InvalidDataException(Api);
        if(game.HelperScope is {} helper){
            helper.Validate(game);
            game=game with {Root=game.RuntimeDirectory,LauncherExecutable=null};
        }
        var files = StandalonePlan.FoundBeside(game.RuntimeExecutable).Take(2).ToArray();
        if (files.Length == 0) throw new InvalidDataException(Missing);
        if (files.Length != 1 || !StandalonePlan.IsSlot(Path.GetFileName(files[0].Path)) ||
            StandalonePlan.Conflicts(game, files[0].Path).Any()) throw new InvalidDataException(Ambiguous);
        return files[0];
    }

    internal static EvidenceSnapshot Bind(AdaptiveEvidenceStore store, StandaloneFile file)
    {
        var snapshot = store.ApplicationBinding(file.Artifact.Version, file.Artifact.Sha256, MfgAssetKind.Standalone).Match;
        if (snapshot is null || snapshot.Binding.Artifact != file.Artifact) throw new InvalidDataException(Provenance);
        return snapshot;
    }

    internal static StandaloneEditors ReviewedConsumers(EvidenceSnapshot snapshot) =>
        EvaluateGroups((path,digest) => path is "backend_selection.hpp" or "standalone/standalone_main.cpp"
            or "advanced_settings.hpp" or "addon.cpp" or "xemfg/native_controls.cpp" || Matches(snapshot,path,digest));

    internal static StandaloneEditors Review(EvidenceSnapshot snapshot, MfgHostCatalogStore? fallback = null)
    {
        if (snapshot.Binding.AssetName != MfgReleaseAsset.StandaloneName) return StandaloneEditors.None;
        var historical = EvaluateGroups((path, digest) => Matches(snapshot, path, digest));
        var automatic = historical == StandaloneEditors.All ? historical : historical | AdaptiveHostSettings.Evaluate(snapshot);
        if (automatic == StandaloneEditors.All || fallback is null) return automatic;
        return automatic | fallback.Applicable(snapshot).Groups;
    }

    // The catalog can supply reviewed identities, but cannot omit a required consumer.
    internal static StandaloneEditors EvaluateGroups(Func<string, string, bool> MatchesContract)
    {
        if (!MatchesContract("backend_selection.hpp", Backend) || !MatchesContract("standalone/standalone_main.cpp", Host))
            return StandaloneEditors.None;
        var result = StandaloneEditors.None;
        if (MatchesContract("advanced_settings.hpp", Advanced) &&
            MatchesContract("xemfg/native_ffx.cpp", "601361112DC6B613204FD363C5EAEDFEB7906BB0CB14B4B365FFDD1845778250"))
            result |= StandaloneEditors.FidelityFx;
        if (MatchesContract("addon.cpp", Addon) &&
            MatchesContract("xmx_generator.hpp", Xmx) &&
            MatchesContract("config_store.hpp", Storage))
            result |= StandaloneEditors.GenerationMethod;
        if (MatchesContract("addon.cpp", Addon) && MatchesContract("dlssg_display.hpp", "355842BF3F0ACF837013C2FD6AABDC09F3210F0307848CC32CDF912E950BC893"))
            result |= StandaloneEditors.Borderless;
        if (MatchesContract("addon.cpp", Addon) && MatchesContract("advanced_settings.hpp", Advanced) && MatchesContract("config_store.hpp", Storage) &&
            MatchesContract("panel_window.inl", "654826C126687768E8CD6AB65C82A407F3CEF282EDF448A31295E3140E700F64"))
            result |= StandaloneEditors.Panel;
        // The embedded add-on reaches the same XeMFG startup attachment under the reviewed D3D12 host.
        // Each group checks its consumer independently of the other groups and the release number.
        if (MatchesContract("addon.cpp", Addon) && MatchesContract("advanced_settings.hpp", Advanced) &&
            MatchesContract("xemfg/native_bridge.cpp", "428174204428FF8BBE8C7C0C8AB1E4ABB120ED1246ED7BB7FBBAE0D76512F763"))
        {
            if (MatchesContract("xemfg/native_profiles.hpp", "25FAA4B69D98C666C12DFD69A4377787417842D3F10736E8575A913D214389EC"))
                result |= StandaloneEditors.XeMfgInputs;
            if (MatchesContract("xemfg/native_controls.cpp", "5AB510A806D30ECE7636EE379A674DD301B114EEF75C655770C54D3D7CB447D0") &&
                MatchesContract("xemfg/vendor/sdk_pacing.cpp", "79A372D6E176836E673495426E01A31F113A035C82F0EE2071CD960341ABE3D4"))
                result |= StandaloneEditors.NativeLatency;
            if (MatchesContract("xemfg/native_continuity.cpp", "188BF09EE2A19AE820B7F9F86F956503C89517BFE768B9BB0F051EC66790ED43"))
                result |= StandaloneEditors.NativeOutput;
        }
        return result;
    }

    internal static bool Supports(StandaloneEditors editors, MfgUnlockSettingDefinition definition, string section)
    {
        if (definition.IsUpstreamSource || !definition.RequiresRestart) return false;
        if (editors == StandaloneEditors.HelperScene)
            return section=="SceneFeed" && definition.AdaptiveIdentity=="MFGAdaUnlock.ini|SceneFeed|"+definition.Key;
        if (definition.AdaptiveIdentity is {} id) return editors!=StandaloneEditors.None && id=="MFGAdaUnlock.ini|"+section+"|"+definition.Key;
        if (section == "Panel")
            return editors.HasFlag(StandaloneEditors.Panel) && PanelDefinitions.Any(d => d.Key == definition.Key);
        if (section == "DLSSG" && definition.Key == "ForceBorderless")
            return editors.HasFlag(StandaloneEditors.Borderless) && definition.CatalogEntry is null &&
                definition.DefaultValue == "0" && definition.Choices.Select(c => c.Value).SequenceEqual(["0", "1"]);
        if (definition.Key == Key && section == "Adapters")
            return editors.HasFlag(StandaloneEditors.FidelityFx) &&
                definition.CatalogEntry is { Type: "Boolean", Default: "1" } entry && (entry.Requires?.Length ?? 0) == 0;
        if (definition.CatalogEntry is { File: "MFGAdaUnlock.ini" } shared && (shared.Requires?.Length ?? 0) == 0 &&
            shared.Section == section && shared.Key == definition.Key)
        {
            if (section == "XeFG" && definition.Key == "XeFGNativeLatency")
                return editors.HasFlag(StandaloneEditors.NativeLatency) &&
                    shared is { Type: "Integer", Default: "0", Minimum: 0, Maximum: 16 };

            var group = (section, definition.Key) switch
            {
                ("XeFG", "InvertedDepth" or "JitteredMotion") => StandaloneEditors.XeMfgInputs,
                ("Compatibility", "RetainNativeOutput") => StandaloneEditors.NativeOutput,
                _ => StandaloneEditors.None
            };
            if (group != StandaloneEditors.None)
                return editors.HasFlag(group) && shared is { Type: "Enum", Default: "-1", Values: { } values } &&
                    values.SequenceEqual(["-1", "0", "1"]);
        }
        if (!editors.HasFlag(StandaloneEditors.GenerationMethod) || definition.CatalogEntry is not null) return false;
        var choices = definition.Choices.Select(c => c.Value);
        return (section, definition.Key, definition.DefaultValue) switch
        {
            ("Backend", "Selected", "DLSSG") => choices.SequenceEqual(["DLSSG", "XeMFG"]),
            ("DLSSG", "XmxGenerator", "0") => choices.SequenceEqual(["0", "1"]),
            _ => false
        };
    }

    internal static void RequireMethodPair(IReadOnlyDictionary<string,string> changes)
    {
        var selected = changes.TryGetValue("Selected", out var backend);
        var generator = changes.TryGetValue("XmxGenerator", out var xmx);
        if (!selected && !generator) return;
        if (!selected || !generator || (backend, xmx) is not (("DLSSG", "0") or ("DLSSG", "1") or ("XeMFG", "0")))
            throw new InvalidDataException("Profile changes conflict with the selected generation method.");
    }

    internal static void IncludeMethodPair(Dictionary<string,string> changes, IEnumerable<(string Key, string? Value)> values)
    {
        if (!changes.Keys.Any(MfgSettingsLayout.IsMethodKey)) return;
        foreach (var (key, value) in values)
            if (MfgSettingsLayout.IsMethodKey(key) && value is not null) changes[key] = value;
    }
}
