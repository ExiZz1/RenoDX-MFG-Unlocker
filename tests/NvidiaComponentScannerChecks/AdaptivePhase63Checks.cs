using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase63Checks
{
    private const string Prefix="src/addons/mfgunlock/";
    private static readonly List<object> Results=[];
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    private static string Root=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
    private static Dictionary<string,string> Source(string tag="1.12.0"){
        var path=Path.Combine(Root,tag=="1.12.0"?"independent-1.12.0/holdout-source.case.json":tag=="1.11.0"?"phase3c/holdout-source.case.json":"phase3/training/1.10.1.case.json");
        if(!File.Exists(path))throw new SkipCheckException("Pinned source regression input absent");using var json=JsonDocument.Parse(File.ReadAllBytes(path));return json.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
    }
    private static void Record(object value){Results.Add(value);if(Environment.GetEnvironmentVariable("RENODX_PHASE63_RESULTS") is {} file)File.WriteAllText(file,JsonSerializer.Serialize(Results,Json));}
    private static void Check(bool condition,string reason){if(!condition)throw new Exception(reason);}
    private static PrelaunchEligibilityEvidence Read(Dictionary<string,string> source)=>new ReviewAnalysisSession(source).PrelaunchSettings();
    private static Dictionary<string,string> Change(Dictionary<string,string> input,string member,string before,string after){var next=new Dictionary<string,string>(input);var path=Prefix+member;Check(next[path].Contains(before,StringComparison.Ordinal),"Mutation target absent: "+before);next[path]=next[path].Replace(before,after,StringComparison.Ordinal);return next;}
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase6.3 pinned prelaunch source evidence remains separate from UI runtime and authority",Real);
        yield return("phase6.3 targeted wrapper lookup toggle and unknown consumer effects retain honest boundaries",Consumers);
        yield return("phase6.3 fixed reader mutations invalidate only actual dependencies and never grant writes",Readers);
        yield return("phase6.3 new names enum domains DLSS5 exclusions and shared session preserve production gates",FutureAndAuthority);
    }
    private static void Real(){var prior=new Dictionary<string,string>();foreach(var tag in new[]{"1.10.1","1.11.0","1.12.0"}){
        var watch=Stopwatch.StartNew();var session=new ReviewAnalysisSession(Source(tag));session.Semantics();session.SettingsContracts();var prepared=watch.Elapsed.TotalMilliseconds;watch.Restart();var result=session.PrelaunchSettings();var cold=watch.Elapsed.TotalMilliseconds;watch.Restart();var warm=session.PrelaunchSettings();var warmMs=watch.Elapsed.TotalMilliseconds;
        Record(new{Case="Real",Tag=tag,PreparedMs=prepared,ColdMs=cold,WarmMs=warmMs,Result=result});
        Check(ReferenceEquals(result,warm)&&result.ParseCount==1,"Prelaunch reparsed shared source");
        Check(result.Settings.All(s=>!s.AuthorizesWrite&&!s.ActuallyEditable)&&!result.AuthorizesWrite,"Readonly source proof granted authority");
        Check(result.Settings.Any(s=>s.SufficientSourceEvidence),"No fixed initial-read source contract recognized");
        foreach(var setting in result.Settings.Where(s=>s.SufficientSourceEvidence)){var id=setting.File+"|"+setting.Section+"|"+setting.Key;if(prior.TryGetValue(id,out var previous))Check(previous==setting.SourceContractIdentity,"Unchanged fixed configuration property lost semantic identity");prior[id]=setting.SourceContractIdentity!;}
    }}
    private static void Consumers(){var source=Source();var baseline=Read(source);
        foreach(var id in new[]{"Consumer.TextLookup.ConfigurationEffects","Consumer.Wrapper.ConfigurationEffects","Consumer.Toggle.ConfigurationEffects","Consumer.Segmented.ConfigurationEffects"})Check(baseline.ConsumerBoundaries.Single(b=>b.Id==id).Complete,"Bounded consumer slice not closed: "+id+":"+string.Join(';',baseline.ConsumerBoundaries.Single(b=>b.Id==id).Open));
        var changed=Read(Change(source,"panel_ui.hpp","GetFontSize()*28.f","GetFontSize()*30.f"));
        Check(baseline.Settings.Where(s=>s.SufficientSourceEvidence).All(s=>changed.Settings.Single(c=>c.File==s.File&&c.Section==s.Section&&c.Key==s.Key).SourceContractIdentity==s.SourceContractIdentity),"Layout changed independent native reader contract");
        var bad=Read(Change(source,"panel_ui.hpp","if(pressed) value=!value;","UnknownConfigurationHelper(); if(pressed) value=!value;"));
        Check(!bad.ConsumerBoundaries.Single(b=>b.Id=="Consumer.Toggle.ConfigurationEffects").Complete,"Unknown helper considered renderer safe");
        Check(!bad.Settings.Any(s=>s.SufficientSourceEvidence),"Potential automatic config mutation ignored");
        Check(!bad.AuthorizesWrite&&bad.Settings.All(s=>!s.ActuallyEditable),"Unknown helper created authority");
        Record(new{Case="ConsumerMutation",LayoutPreservesFixedReader=true,UnknownToggleRejected=true,UnknownSegmentedRemainsIncomplete=!baseline.ConsumerBoundaries.Single(b=>b.Id=="Consumer.Segmented.IndexAndEffects").Complete,Boundaries=baseline.ConsumerBoundaries});
        var segment=Read(Change(source,"panel_ui.hpp","{ value=i; changed=true; }","{ value=count; changed=true; }"));Check(!segment.ConsumerBoundaries.Single(b=>b.Id=="Consumer.Segmented.ConfigurationEffects").Complete&&!segment.Settings.Any(s=>s.SufficientSourceEvidence),"Out-of-range segmented assignment accepted");
        var text=Read(Change(source,"i18n/strings.hpp","return TextIn(Effective(), key);","UnknownTextEffect(); return TextIn(Effective(), key);"));Check(!text.ConsumerBoundaries.Single(b=>b.Id=="Consumer.TextLookup.ConfigurationEffects").Complete&&!text.Settings.Any(s=>s.SufficientSourceEvidence),"Unknown translator effect was assumed harmless");
        Record(new{Case="TargetedConsumerNegatives",SegmentedIndexRejected=true,UnknownTextEffectRejected=true,UnknownConfigurationHelpersNeverIndependent=true});
    }
    private static void Readers(){var source=Source();var baseline=Read(source);var id=baseline.Settings.Single(s=>s.Key=="FidelityFX"&&s.File=="MFGAdaUnlock.ini");Check(id.SufficientSourceEvidence,"Fixed native bool baseline incomplete");
        foreach(var (name,before,after) in new[]{("default","L\"FidelityFX\",1","L\"FidelityFX\",0"),("unknown-effect","return GetPrivateProfileIntW(L\"Adapters\"","UnknownReaderEffect(); return GetPrivateProfileIntW(L\"Adapters\""),("wrong-section","L\"Adapters\",L\"FidelityFX\"","L\"Elsewhere\",L\"FidelityFX\"")}){
            var fresh=Read(Change(source,"xemfg/native_ffx.cpp",before,after));Check(!fresh.Settings.Single(s=>s.File==id.File&&s.Section==id.Section&&s.Key==id.Key).SufficientSourceEvidence,"Reader critical mutation accepted: "+name);
            var unaffected=baseline.Settings.First(s=>s.SufficientSourceEvidence&&s.Key!=id.Key);Check(fresh.Settings.Single(s=>s.File==unaffected.File&&s.Section==unaffected.Section&&s.Key==unaffected.Key).SourceContractIdentity==unaffected.SourceContractIdentity,"Independent reader lost evidence");Record(new{Case="ReaderNegative",Name=name,UnaffectedPreserved=true});
        }
        var store=Read(Change(source,"advanced_settings.hpp","SaveFailed()=!config::Save","Current(option)=value; SaveFailed()=!config::Save"));Check(!store.Settings.Any(s=>s.SufficientSourceEvidence),"Unknown Store ordering retained prelaunch evidence");Record(new{Case="StorageMutation",SourceCandidates=0,Authority=0});
        var startup=Change(source,"xemfg/native_ffx.cpp","bool Enabled() {","void StartupReset() { WritePrivateProfileStringW(L\"Adapters\",L\"FidelityFX\",L\"0\",(backend::Directory()/L\"MFGAdaUnlock.ini\").c_str()); }\nbool Enabled() {");
        var reset=Read(startup);Check(!reset.Settings.Single(s=>s.File==id.File&&s.Section==id.Section&&s.Key==id.Key).SufficientSourceEvidence,"Resolved competing startup writer ignored");Check(reset.Settings.Single(s=>s.Key=="PreAdaAdmission"&&s.File==id.File).SufficientSourceEvidence,"Independent key blocked by a scoped writer");Record(new{Case="CompetingWriter",AffectedKeyBlocked=true,IndependentKeyPreserved=true,NoFullStartupClaim=true});
    }
    private static void FutureAndAuthority(){var source=Source();var baseline=Read(source);var renamed=new Dictionary<string,string>(source);foreach(var path in renamed.Keys.ToArray())renamed[path]=renamed[path].Replace("FidelityFX","FutureIndependentScalar",StringComparison.Ordinal);var next=Read(renamed);Check(next.Settings.Single(s=>s.Key=="FutureIndependentScalar"&&s.File=="MFGAdaUnlock.ini").SufficientSourceEvidence,"New key required C# mapping");
        var network=baseline.Settings.Single(s=>s.Section=="DLSS5"&&s.Key=="Network");Check(network.WriterType=="Enum"&&!network.SufficientSourceEvidence,"Network inferred Boolean editor");
        Check(baseline.Settings.Where(s=>s.Section=="DLSS5").All(s=>!s.SufficientSourceEvidence&&!s.ActuallyEditable),"DLSS5 gained unsupported authority");
        Check(baseline.Settings.Where(s=>s.Properties.Any(p=>p.Contains("FunctionLocalStaticFirstReadPerProcess",StringComparison.Ordinal))).All(s=>!s.SufficientSourceEvidence),"Process-latched setting silently promoted");
        var enumChange=Read(Change(source,"advanced_settings.hpp","Str::kStandardLevel_d4m2,L\"2\"","Str::kStandardLevel_d4m2,L\"8\""));Check(enumChange.Settings.Single(s=>s.Key=="StreamlineLog").Values.Contains("8"),"Ordinal substituted for exact enum value");
        var old=MfgUpstreamSettingsAnalyzer.Analyze(new("1.12.0","9562305389069658c1dc41db7f37a7690b8f09a2",source));Check(old.ParsedCount==71&&old.Editable.Count==0,"Authoritative eligibility changed");
        Record(new{Case="Authority",FutureNameRecognized=true,NetworkType=network.WriterType,DLSS5NewEditors=0,ProductionParsed=old.ParsedCount,ProductionCandidates=old.Editable.Count,NewPermissions=0});
    }
}
