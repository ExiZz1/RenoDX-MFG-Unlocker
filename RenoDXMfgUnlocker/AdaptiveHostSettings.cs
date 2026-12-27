using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

// Evidence for editing saved preferences in a closed game. Session activity is a separate decision.
internal static class AdaptiveHostSettings
{
    private const string Prefix = StandaloneSettingsContract.Prefix;
    private static readonly object Gate = new();
    private static string? lastInput;
    private static StandaloneEditors lastResult;
    private static MfgUnlockSettingDefinition[] lastExtras = [];

    private static readonly Dictionary<string,MfgCatalogEntry> candidates=new(StringComparer.OrdinalIgnoreCase);
    internal static MfgUnlockSettingDefinition[] Additional(EvidenceSnapshot? snapshot,MfgHostCatalogStore? store=null)
    {
        if (snapshot is null) return [];
        lock (Gate)
        {
            if (Evaluate(snapshot)==StandaloneEditors.None) return [];
            if(store is null || candidates.Count==0)return lastExtras.ToArray();
            try
            {
                if(store.Load() is not { OwnerAuthenticated:true } catalog)return lastExtras.ToArray();
                var result=lastExtras.ToList();
                foreach(var def in catalog.Scalars(snapshot))
                {
                    if(result.Any(d=>d.AdaptiveIdentity==def.AdaptiveIdentity) ||
                        !candidates.TryGetValue(def.AdaptiveIdentity!,out var actual))continue;
                    var signed=def.CatalogEntry!;
                    if(actual.File==signed.File && actual.Section==signed.Section && actual.Key==signed.Key &&
                        actual.Type==signed.Type && actual.Default==signed.Default &&
                        actual.Minimum==signed.Minimum && actual.Maximum==signed.Maximum)
                        result.Add(def with { ReviewIdentity=catalog.Identity });
                }
                return result.ToArray();
            }
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or
                System.Security.Cryptography.CryptographicException or JsonException or ArgumentException)
            { return lastExtras.ToArray(); }
        }
    }

    internal static StandaloneEditors Evaluate(EvidenceSnapshot snapshot)
    {
        try
        {
            EvidencePolicy.Validate(snapshot);
            var identity = EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new {
                snapshot.Binding, Members = snapshot.Sources.Select(s => new { s.Path, s.Sha256 })
            }));
            lock (Gate)
            {
                if (identity == lastInput) return lastResult;
                var session = new ReviewAnalysisSession(snapshot.Sources.ToDictionary(s => s.Path, s => s.Text));
                var result = Review(session, snapshot);
                candidates.Clear();
                try { lastExtras = result == StandaloneEditors.None ? [] : DiscoverScalars(session,snapshot); }
                catch(Exception e) when(e is InvalidDataException or InvalidOperationException or ArgumentException or TimeoutException) { lastExtras=[]; candidates.Clear(); }
                lastResult = result;
                lastInput = identity;
                return result;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException or TimeoutException or JsonException)
        {
            return StandaloneEditors.None;
        }
    }

    private static StandaloneEditors Review(ReviewAnalysisSession session, EvidenceSnapshot snapshot)
    {
        var index = session.Index;
        if (!index.Documents.TryGetValue(Prefix+"addon.cpp",out var addon) || !addon.Any(t=>t.Text=="DLL_PROCESS_ATTACH")) return StandaloneEditors.None;
        if (snapshot.Binding.AssetName==MfgReleaseAsset.StandaloneName && (!index.Documents.TryGetValue(Prefix+"standalone/standalone_main.cpp",out var host) ||

            !host.Any(t=>t.Literal=="MFGUNLOCK_ADDON") || !host.Any(t=>t.Text=="DLL_PROCESS_ATTACH") ||
            host.Any(t=>t.Text.StartsWith("WritePrivateProfile",StringComparison.Ordinal) ||
                t.Literal?.Contains("MFGAdaUnlock.ini",StringComparison.OrdinalIgnoreCase)==true) ||
            !host.Any(t=>t.Text=="ReShadeCoreDllMain"))) return StandaloneEditors.None;

        var storage = session.SettingsContracts();
        if (!storage.Mechanism("Storage.Store").Complete ||
            storage.Mechanism("Storage.Current").Properties.GetValueOrDefault("File")!="MFGAdaUnlock.ini")
            return StandaloneEditors.None;

        var result = StandaloneEditors.None;
        var direct = DirectPreferenceRead.Discover(session);
        foreach (var read in direct)
        {
            if (CompetingWriter(session,read.Section,read.Key) || read.Id != "MFGAdaUnlock.ini|Adapters|FidelityFX" || read.Default!="1" ||
                read.Source.File != Prefix+"xemfg/native_ffx.cpp" || !read.MatchesDeclaration(session) ||
                direct.Count(other=>other.Id.Equals(read.Id,StringComparison.OrdinalIgnoreCase))!=1) continue;
            var evidence = session.PrelaunchSettings().Settings.Where(s=>s.File==read.File &&
                s.Section==read.Section && s.Key==read.Key).ToArray();
            if (evidence.Length!=1 || evidence[0].Default!=read.Default ||
                evidence[0].Open.Any(reason=>!IsPresentationOnly(reason)) ||
                !evidence[0].Properties.Any(p=>p.Contains("PureNativeFixedBooleanReader",StringComparison.Ordinal))) continue;
            result |= StandaloneEditors.FidelityFx;
        }
        var consumers = StandaloneSettingsContract.ReviewedConsumers(snapshot);
        var declarations = storage.Declarations;
        bool Domain(string section, string key, string fallback, decimal? low, decimal? high, params string[] values)
        {
            var matches = declarations.Where(s => s.File=="MFGAdaUnlock.ini" &&
                s.Section.Equals(section,StringComparison.OrdinalIgnoreCase) && s.Key.Equals(key,StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length!=1) return false;
            var d = matches[0];
            return d.MetadataComplete && d.Default==fallback && d.Minimum==(values.Length==0 ? low : 0) && d.Maximum==(values.Length==0 ? high : 0) &&
                d.Values.SequenceEqual(values) && !CompetingWriter(session,section,key);
        }
        if (consumers.HasFlag(StandaloneEditors.Borderless) && Domain("DLSSG","ForceBorderless","0",null,null,"0","1"))
            result |= StandaloneEditors.Borderless;
        if (consumers.HasFlag(StandaloneEditors.XeMfgInputs) &&
            Domain("XeFG","InvertedDepth","-1",null,null,"-1","0","1") &&
            Domain("XeFG","JitteredMotion","-1",null,null,"-1","0","1"))
            result |= StandaloneEditors.XeMfgInputs;
        if (consumers.HasFlag(StandaloneEditors.NativeOutput) &&
            Domain("Compatibility","RetainNativeOutput","-1",null,null,"-1","0","1"))
            result |= StandaloneEditors.NativeOutput;
        if (consumers.HasFlag(StandaloneEditors.NativeLatency) && Domain("XeFG","XeFGNativeLatency","0",0,16) && HasLatencyReader(index))
            result |= StandaloneEditors.NativeLatency;

        if (Domain("Panel","Window","1",null,null,"0","1") && Domain("Panel","WindowKey","36",0,254) &&
            Domain("Panel","WindowModifier","2",null,null,"0","1","2","3") && HasPanelReader(index))
            result |= StandaloneEditors.Panel;
        if (HasModeReader(session,addon)) result |= StandaloneEditors.GenerationMethod;
        return result;
    }

    private static MfgUnlockSettingDefinition[] DiscoverScalars(ReviewAnalysisSession session, EvidenceSnapshot snapshot)
    {
        var analysis = MfgUpstreamSettingsAnalyzer.Analyze(new(snapshot.Binding.Tag,snapshot.Binding.Commit,
            session.Source.Where(f=>MfgUpstreamSettingsAnalyzer.SafeSourcePath(f.Key)).ToDictionary()));
        var definitions = new List<MfgUnlockSettingDefinition>();
        var indexed = session.IndexedScalars().Reads;
        var storage = session.SettingsContracts();
        foreach (var finding in analysis.Findings)
        {
            if (finding.DeclaredMetadata is not {File:"MFGAdaUnlock.ini",Type:"Integer" or "Boolean"} entry ||
                entry.Requires is {Length: >0} || finding.TextDiagnostics.Count!=0 ||
                entry.Section is not ("FrameWarp" or "Overlay" or "Panel") ||
                analysis.Findings.Count(f=>f.Id.Equals(finding.Id,StringComparison.OrdinalIgnoreCase))!=1) continue;
            var declaration = storage.Declarations.Where(d=>d.File==entry.File && d.Section==entry.Section && d.Key==entry.Key).ToArray();
            if(declaration.Length!=1 || !declaration[0].MetadataComplete || declaration[0].Default!=entry.Default ||
                declaration[0].Type!=entry.Type || CompetingWriter(session,entry.Section,entry.Key)) continue;
            if(entry.Type=="Integer" && (declaration[0].Minimum!=entry.Minimum || declaration[0].Maximum!=entry.Maximum)) continue;
            if(entry.Type=="Boolean" && !declaration[0].Values.SequenceEqual(["0","1"])) continue;

            // Limit automatic additions to bounded numeric consumers and live switches in
            // the reviewed presentation paths. Runtime selection, startup hooks and paths stay closed.
            if(entry.Section=="FrameWarp")
            {
                var reads = indexed.Where(r=>r.File==entry.File && r.Section==entry.Section && r.Key==entry.Key).ToArray();
                if (reads.Length!=1 || reads[0].Consumer.File!=Prefix+"addon_framewarp.inl" ||
                    new[]{"Enabled","RuntimePath","TraceCsv"}.Contains(entry.Key,StringComparer.OrdinalIgnoreCase) || !session.Index.Documents.TryGetValue(reads[0].Consumer.File,out var tokens)) continue;
                var name=reads[0].Enumerator;
                var expression=entry.Type=="Integer"
                    ? FormattableString.Invariant($"std :: clamp ( Setting ( {name} ) , {entry.Minimum} , {entry.Maximum} )")
                    : $"Setting ( {name} ) != 0";
                var activation = indexed.Where(r=>r.File==entry.File && r.Section==entry.Section && r.Key=="Enabled" &&
                    r.Consumer==reads[0].Consumer).ToArray();
                if (activation.Length!=1 ||
                    !Contains(tokens,$"inline bool Enabled ( ) {{ return Setting ( {activation[0].Enumerator} ) != 0 ; }}") ||
                    !Contains(tokens,"inline void Register ( ) { using namespace internal ; if ( ! Enabled ( ) ) return ;") ||
                    !Contains(session.Index.Documents[Prefix+"addon.cpp"],"framewarp :: Register ( ) ;")) continue;
                if(!Contains(tokens,expression))
                {
                    // Only the interpretation of a real, bound scalar consumer may need review.
                    if(Contains(tokens,$"Setting ( {name} )")) candidates[finding.Id]=entry;
                    continue;
                }
            }
            else if(entry.Section=="Overlay" && entry.Type=="Integer")
            {
                if(!session.Index.Documents.TryGetValue(Prefix+"perf_overlay.inl",out var overlay) ||
                    !Contains(overlay,"namespace adv = mfgunlock :: ui :: advanced ;") ||
                    !Contains(overlay,"inline int Setting ( size_t index ) { return _wtoi ( adv :: Current ( adv :: kOverlay [ index ] ) . c_str ( ) ) ; }"))continue;
                var tables=session.Index.Aggregates.Where(a=>a.Name=="kOverlay" && a.Type=="Option").ToArray();
                if(tables.Length!=1 || tables[0].Conditions.Length>0 || tables[0].Value.Any(t=>t.Conditions.Length>0))continue;
                var ordinal=Array.FindIndex(CppContractIndex.Split(tables[0].Value),row=>row.Length>4 && row[1].Literal==entry.Section && row[3].Literal==entry.Key);
                if(ordinal<=0)continue; // first slot has its own live toggle writer
                var percentage=Contains(overlay,FormattableString.Invariant($"static_cast < float > ( std :: clamp ( Setting ( {ordinal} ) , {entry.Minimum} , {entry.Maximum} ) ) / 100.f ;"));
                var hotkey=entry.Minimum==0 && entry.Maximum==254 && Contains(overlay,$"const int key = Setting ( {ordinal} ) ; if ( key <= 0 || key > 254 ) return false ;") &&
                    Contains(overlay,"GetAsyncKeyState ( key )");
                if(!percentage && !hotkey)continue;
            }
            else if(entry.Section=="Panel" && entry.Type=="Integer" && HasPanelReader(session.Index))
            {
                var table=session.Index.Aggregates.Single(a=>a.Name=="kPanelWindow" && a.Type=="Option");
                var ordinal=Array.FindIndex(CppContractIndex.Split(table.Value),row=>row.Length>4 && row[1].Literal==entry.Section && row[3].Literal==entry.Key);
                if(ordinal<3)continue;
                if(!Contains(session.Index.Documents[Prefix+"panel_window.inl"],
                    FormattableString.Invariant($"std :: clamp ( Setting ( {ordinal} ) , {entry.Minimum} , {entry.Maximum} )")))
                {
                    if(Contains(session.Index.Documents[Prefix+"panel_window.inl"],$"Setting ( {ordinal} )")) candidates[finding.Id]=entry;
                    continue;
                }
            }
            else continue;
            definitions.Add(new(entry.Key,finding.Label,finding.Description,entry.Default,true,
                entry.Type=="Boolean" ? [new("0","Off"),new("1","On")] : [],entry.Section,entry)
                { AdaptiveIdentity = finding.Id, MetadataTrust="Verified upstream configuration reader" });
        }
        AddFeed(session,snapshot,definitions);
        AddRuntimePreferences(session,snapshot,definitions);
        return definitions.ToArray();
    }

    // INI-only preferences use a second read shape: a one-time profile read into an atomic
    // consumed by the presentation path. Never infer permission for a loader, trace or hook.
    private static void AddRuntimePreferences(ReviewAnalysisSession session,EvidenceSnapshot snapshot,List<MfgUnlockSettingDefinition> output)
    {
        const string file=Prefix+"addon_framewarp.inl";
        if (!output.Any(d=>d.Section=="FrameWarp") || !session.Index.Documents.TryGetValue(file,out var tokens) ||
            !Contains(tokens,"inline std :: wstring Ini ( ) { return ( mfgunlock :: backend :: Directory ( ) / L\"MFGAdaUnlock.ini\" ) . wstring ( ) ; }") ||
            !Contains(tokens,"inline void Locate ( ) { if ( g_located . exchange ( true ) ) return ;") ||
            !Contains(tokens,"Locate ( ) ;")) return;
        var functions=session.Functions.Where(f=>f.Source.File==file && f.Name=="Locate").ToArray();
        if(functions.Length!=1)return;
        var body=functions[0].Body;
        const string order="std :: memory_order_relaxed";
        const string section="FrameWarp";
        void Add(string key,int fallback,string description,int? maximum=null)
        {
            if(tokens.Count(t=>string.Equals(t.Literal,key,StringComparison.OrdinalIgnoreCase))!=1 || CompetingWriter(session,section,key) ||
                session.SettingsContracts().Declarations.Count(d=>d.Section.Equals(section,StringComparison.OrdinalIgnoreCase) && d.Key.Equals(key,StringComparison.OrdinalIgnoreCase))!=1 ||
                output.Any(d=>d.Section==section && d.Key.Equals(key,StringComparison.OrdinalIgnoreCase)))return;
            var id="MFGAdaUnlock.ini|"+section+"|"+key;
            var line=tokens.Single(t=>t.Literal==key).Source.Line;
            // The generic index reports this very same GetPrivateProfileIntW call as a
            // declaration with unknown file. Bind it to the verified local Ini() helper.
            var observation=session.SettingsContracts().Declarations.Single(d=>d.Section==section && d.Key==key);
            if(observation.Type!="Integer" || observation.Default!=fallback.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
               observation.File is not ("Unknown" or "MFGAdaUnlock.ini") || observation.References.Length!=1 ||
               observation.References[0].File!=file || observation.References[0].Line!=line)return;
            var entry=new MfgCatalogEntry("MFGAdaUnlock.ini",section,key,maximum==null?"Boolean":"Integer",
                fallback.ToString(System.Globalization.CultureInfo.InvariantCulture),"0.0.0",null,"Advanced",description,
                $"https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/{snapshot.Binding.Commit}/{file}#L{line}",true,
                Minimum:maximum==null?null:0,Maximum:maximum);
            output.Add(new(key,key,description,entry.Default,true,maximum==null?[new("0","Off"),new("1","On")]:[],section,entry)
                { AdaptiveIdentity=id, MetadataTrust="Verified upstream configuration reader" });
        }
        bool Flag(string key,int fallback,string field,string use,string description)
        {
            if(!Contains(body,$"{field} . store ( GetPrivateProfileIntW ( L\"FrameWarp\" , L\"{key}\" , {fallback} , Ini ( ) . c_str ( ) ) != 0 , {order} ) ;") ||
                !Contains(tokens,$"{use} {field} . load ( {order} )"))return false;
            var count=output.Count;
            Add(key,fallback,description);
            return output.Count>count;
        }
        Flag("Background",0,"g_background","if (","Use background data when matching depth and motion are available.");
        Flag("GeneratedMouseOnly",1,"g_generated_mouse","generated . count != 0 &&","Use mouse-only motion on generated frames.");
        Flag("Holes",1,"g_holes","in . fill_holes =","Fill holes behind near objects.");
        if(Contains(body,"int near_cm = GetPrivateProfileIntW ( L\"FrameWarp\" , L\"HoldNearCm\" , 75 , Ini ( ) . c_str ( ) ) ; if ( near_cm == 0 && g_viewmodel . load ( std :: memory_order_relaxed ) ) near_cm = 60 ; g_hold_near_m . store ( std :: clamp ( near_cm , 0 , 500 ) / 100.0f , std :: memory_order_relaxed ) ;") &&
            Contains(tokens,"in . hold_near_m = g_hold_near_m . load ( std :: memory_order_relaxed ) ;") &&
            Flag("ViewModel",0,"g_viewmodel","in . viewmodel_layer =","Layer the first-person model. A zero near distance becomes 60 cm."))
            Add("HoldNearCm",75,"Near distance in cm. Zero becomes 60 with ViewModel. Third-person hold may raise the effective distance.",500);
        if(Contains(body,"const int third_ms = GetPrivateProfileIntW ( L\"FrameWarp\" , L\"ThirdPersonLeadMs\" , 8 , Ini ( ) . c_str ( ) ) ; g_third_lead_us . store ( uint64_t ( std :: clamp ( third_ms , 0 , 200 ) ) * 1000 , std :: memory_order_relaxed ) ;") &&
            Contains(tokens,"lead_us = ( std :: min ) ( lead_us , double ( g_third_lead_us . load ( std :: memory_order_relaxed ) ) ) ;"))
            Add("ThirdPersonLeadMs",8,"Third-person lead limit in milliseconds, capped by the current lead.",200);
    }

    private static void AddFeed(ReviewAnalysisSession session,EvidenceSnapshot snapshot,List<MfgUnlockSettingDefinition> result)
    {
        const string dir=Prefix+"scene_feed/", live=dir+"vendor/scene_feed/live.cpp";
        var docs=session.Index.Documents;
        string Shape(string file)=>docs.TryGetValue(file,out var tokens)?string.Join(" ",tokens.Select(t=>t.Text)):"";
        var host=Shape(dir+"feed_host.cpp");var read=Shape(live);
        var shim=Shape(dir+"shim_impl.cpp");var parser=Shape(dir+"shim/ui_host.h");
        var defaults=Shape(dir+"vendor/scene_feed/live_policy.h");
        if(!shim.Contains("SettingsPath ( const char * ) { return host :: SettingsFile ( ) ; }") ||
            !host.Contains("GetModuleFileNameW ( nullptr , path , DWORD ( std :: size ( path ) ) )") ||
            !host.Contains("return file + L\"MFGAdaUnlock.ini\" ;") ||
            !read.Contains("const std :: wstring path = standalone_ui :: SettingsPath ( \"RTX40MFG-UI.ini\" ) ;") ||
            !read.Contains("standalone_ui :: ReadOnOff ( L\"SceneFeed\" , key , path . c_str ( ) , Setting :: eMissing ) ; return value == Setting :: eOn ? true : value == Setting :: eOff ? false : missing ;") ||
            !parser.Contains("GetPrivateProfileStringW ( section , key , L\"\" , value , DWORD ( std :: size ( value ) ) , path )") ||
            !parser.Contains("L\"1\" , L\"true\" , L\"on\" } ) if ( ! _wcsicmp ( value , on ) ) return Setting :: eOn ;") ||
            !parser.Contains("L\"0\" , L\"false\" , L\"off\" } ) if ( ! _wcsicmp ( value , off ) ) return Setting :: eOff ;"))return;
        foreach(var (key,description) in new[]{
            ("Dlss","Allow DLSS in Scene Feed where supported. Requires the matching runtime."),
            ("FrameGeneration","Allow generation in Scene Feed. Disable for DLSS/DLAA alone on the DLSS-G route."),
            ("GameSpeed","Limit speed for games whose simulation follows the frame rate."),
            ("Jitter","Offset the viewport while DLSS runs. Disabling may reduce vibration but roughen edges.")}){
            var field=char.ToLowerInvariant(key[0])+key[1..];
            var assignment=$"settings . {field} = ";
            if(!defaults.Contains($"bool {field} = true ;") || read.Split(assignment).Length!=2 ||
                !read.Contains($"{assignment}flag ( L\"{key}\" , settings . {field} ) ;") ||
                CompetingWriter(session,"SceneFeed",key))continue;
            var refs=docs[live].Where(t=>t.Literal==key).ToArray();
            if(refs.Length!=1||refs[0].Conditions.Length!=0)continue;
            var entry=new MfgCatalogEntry("MFGAdaUnlock.ini","SceneFeed",key,"Boolean","1","0.0.0",null,"Advanced",description,
                $"https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/{snapshot.Binding.Commit}/{live}#L{refs[0].Source.Line}",true);
            result.Add(new(key,"Scene Feed · "+key,description,"1",true,[new("0","Off"),new("1","On")],"SceneFeed",entry)
                {AdaptiveIdentity="MFGAdaUnlock.ini|SceneFeed|"+key,MetadataTrust="Verified upstream configuration reader"});
        }
    }

    private static bool CompetingWriter(ReviewAnalysisSession session,string section,string key) =>
        session.Semantics().Writers.Any(w => (w.File is null || w.File=="MFGAdaUnlock.ini") &&
            w.Assignments.Select(a=>a.Split('|')).Any(a=>a.Length>=3 &&
                a[0].Equals(section,StringComparison.OrdinalIgnoreCase) && a[1].Equals(key,StringComparison.OrdinalIgnoreCase)));

    private static bool Contains(CppToken[] tokens, string pattern)
    {
        var words = pattern.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        for (int i=0;i+words.Length<=tokens.Length;i++)
        {
            if (tokens[i].Text!=words[0]) continue;
            int j=0;
            while(j<words.Length && tokens[i+j].Text==words[j]) j++;
            if(j==words.Length && tokens.Skip(i).Take(j).All(t=>t.Conditions.Length==0)) return true;
        }
        return false;
    }

    private static bool HasLatencyReader(CppContractIndex index) =>
        index.Documents.TryGetValue(Prefix+"xemfg/native_controls.cpp",out var controls) &&
        Contains(controls,"auto Ini ( ) { return backend :: Directory ( ) / L\"MFGAdaUnlock.ini\" ; }") &&
        Contains(controls,"sdk_pacing :: RequestNativeLatency ( GetPrivateProfileIntW ( L\"XeFG\" , L\"XeFGNativeLatency\" , 0 , Ini ( ) . c_str ( ) ) ) ;") &&
        controls.Count(t=>t.Literal=="XeFGNativeLatency")==1;

    private static bool HasPanelReader(CppContractIndex index)
    {
        if (!index.Documents.TryGetValue(Prefix+"panel_window.inl",out var panel) ||
            !Contains(panel,"namespace adv = mfgunlock :: ui :: advanced ;") ||
            !Contains(panel,"inline int Setting ( size_t index ) { return _wtoi ( adv :: Current ( adv :: kPanelWindow [ index ] ) . c_str ( ) ) ; }") ||
            !Contains(panel,"return Setting ( 0 ) != 0 ;") || !Contains(panel,"const int key = Setting ( 1 ) ;") ||
            !Contains(panel,"std :: clamp ( Setting ( 2 ) , 0 , 3 )")) return false;
        var tables=index.Aggregates.Where(a=>a.Name=="kPanelWindow" && a.Type=="Option").ToArray();
        if(tables.Length!=1 || tables[0].Conditions.Length!=0) return false;
        var rows=CppContractIndex.Split(tables[0].Value);
        return rows.Length>=3 && rows.Take(3).All(r=>r.Length>4 && r[1].Literal=="Panel" && r.All(t=>t.Conditions.Length==0)) &&
            rows.Take(3).Select(r=>r[3].Literal).SequenceEqual(new[]{"Window","WindowKey","WindowModifier"});
    }

    private static bool HasModeReader(ReviewAnalysisSession session,CppToken[] addon)
    {
        var path=Prefix+"backend_selection.hpp";
        var closure=session.Observe(new("Hosted.Backend.PreferenceReader",BoundaryAdapter.BackendPreferenceReader,
            [new("ReadMode",path),new("Effective",path)])).Closure;
        if(!closure.Complete || !session.Index.Documents.TryGetValue(Prefix+"xmx_generator.hpp",out var xmx)) return false;
        var facts=closure.Inventory.Where(f=>f.Category=="Semantic").Select(f=>f.Detail).ToHashSet(StringComparer.Ordinal);
        return facts.Contains("BackendProfile=Backend/Selected;default=DLSSG;file=MFGAdaUnlock.ini;capacity=32") &&
            facts.Contains("XmxProfile=DLSSG/XmxGenerator;default=0;file=MFGAdaUnlock.ini") &&
            facts.Contains("ReadMode=1->1;otherwise=uint32-profile==1?2:0") &&
            facts.Contains("Effective=2->0;otherwise=argument") &&
            facts.Any(f=>f.StartsWith("Decode=DLSSG=>0;XeMFG=>1;otherwise=2;",StringComparison.Ordinal)) &&
            Contains(addon,"const auto saved_backend = mfgunlock :: backend :: Read ( ) ; mfgunlock :: backend :: active = mfgunlock :: backend :: Effective ( saved_backend ) ;") &&
            Contains(xmx,"inline bool Enabled ( ) { static const bool value = backend :: ReadMode ( ) == backend :: Mode :: Xmx && ! support :: g_safe_mode . load ( ) ; return value ; }") &&
            Contains(session.Index.Documents[path],"return config :: Save ( Directory ( ) / L\"MFGAdaUnlock.ini\" , { { L\"Backend\" , L\"Selected\" , value == Mode :: XeMfg ? L\"XeMFG\" : L\"DLSSG\" } , { L\"DLSSG\" , L\"XmxGenerator\" , value == Mode :: Xmx ? L\"1\" : L\"0\" } } ) ;");
    }

    // Only the direct Win32 reader reopens the file on every invocation, bypassing Current/DrawOption.
    private static bool IsPresentationOnly(string reason) =>
        reason=="PotentialAutomaticDrawOptionEffectNotClosed" ||
        reason.StartsWith("PotentialInterveningUIConfigurationEffect:",StringComparison.Ordinal);
}
