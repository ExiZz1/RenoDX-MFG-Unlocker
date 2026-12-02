using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase62Checks
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    private static readonly List<object> Records=[];
    private static readonly Dictionary<string,Dictionary<string,string>> Inputs=[];
    private const string Prefix="src/addons/mfgunlock/";
    private static string Root=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
    private static void Save(object row){Records.Add(row);if(Environment.GetEnvironmentVariable("RENODX_PHASE62_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Records,Json));}
    private static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    private static Dictionary<string,string> Source(string tag){if(Inputs.TryGetValue(tag,out var old))return new(old);var file=Path.Combine(Root,tag=="1.12.0"?"independent-1.12.0/holdout-source.case.json":tag=="1.11.0"?"phase3c/holdout-source.case.json":"phase3/training/1.10.1.case.json");if(!File.Exists(file))throw new SkipCheckException("Pinned official source input unavailable");using var d=JsonDocument.Parse(File.ReadAllBytes(file));return new(Inputs[tag]=d.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!));}
    private static Dictionary<string,string> Thin(){var all=Source("1.12.0");return all.Where(p=>p.Key is Prefix+"advanced_settings.hpp" or Prefix+"backend_selection.hpp" or Prefix+"config_store.hpp" or Prefix+"panel_ui.hpp" or Prefix+"i18n/strings.hpp" or Prefix+"i18n/string_keys.hpp" or Prefix+"i18n/strings_en.inl").ToDictionary(p=>p.Key,p=>p.Value);}
    private static SettingsContractObservations Analyze(Dictionary<string,string> source){var session=new ReviewAnalysisSession(source);return session.SettingsContracts();}
    private static Dictionary<string,string> Change(Dictionary<string,string> input,string member,string before,string after){var result=new Dictionary<string,string>(input);var path=Prefix+member;Check(result[path].Contains(before,StringComparison.Ordinal),"Mutation target absent: "+before);result[path]=result[path].Replace(before,after,StringComparison.Ordinal);return result;}
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase6.2 pinned source storage and presentation observations remain independently readonly",Real);
        yield return("phase6.2 semantic storage identity survives local names formatting and independent presentation text",Positive);
        yield return("phase6.2 critical reader save cache failure and build changes do not retain proof",StorageNegatives);
        yield return("phase6.2 presentation value mapping guards and unknown consumers invalidate only dependencies",PresentationNegatives);
        yield return("phase6.2 declaration changes lifecycle gaps and authority remain separated",Declarations);
        yield return("phase6.2 cold validation warm session reuse cancellation and unchanged legacy gate",Performance);
    }
    private static void Real(){var rows=new List<object>();SettingsContractObservations? previous=null;foreach(var tag in new[]{"1.10.1","1.11.0","1.12.0"}){
        var session=new ReviewAnalysisSession(Source(tag));var result=session.SettingsContracts();Save(new{Case="RealRaw",Tag=tag,Result=result});
        Check(result.Mechanism("Storage.Current").Complete,"Current incomplete: "+string.Join(';',result.Mechanism("Storage.Current").Open));
        Check(result.Mechanism("Storage.Store").Complete,"Store incomplete: "+string.Join(';',result.Mechanism("Storage.Store").Open));
        Check(result.Mechanism("Presentation.ValueFlow").Complete,"Local value mapping incomplete");
        Check(result.Mechanisms.All(m=>!m.AuthorizesWrite)&&!result.AuthorizesWrite,"Readonly contract authorized write");
        rows.Add(new{Tag=tag,Storage=result.Mechanism("Storage.Store").State,Identity=result.Mechanism("Storage.Store").SemanticIdentity,Presentation=result.Mechanism("Presentation.Consumer").State,Open=result.Mechanism("Presentation.Consumer").Open,SameStorageAsPrior=previous is null||SettingsContractObservations.Compare(previous.Mechanism("Storage.Store"),result.Mechanism("Storage.Store"))==SettingsProofState.ProvenUnderAssumptions});previous=result;
    }Save(new{Case="RealSummary",Rows=rows,IndependentHoldout=false,NewPermissions=0});}
    private static void Positive(){var source=Thin();var baseline=Analyze(source);var variants=new List<(string Name,Dictionary<string,string> Files)>();
        var locals=new Dictionary<string,string>(source);foreach(var pair in new[]{("values","cacheValues"),("found","cacheHit"),("text","wideBuffer"),("option","settingArg"),("selected","choiceIndex")})locals[Prefix+"advanced_settings.hpp"]=Regex.Replace(locals[Prefix+"advanced_settings.hpp"],@"\b"+pair.Item1+@"\b",pair.Item2);variants.Add(("local-roles",locals));
        variants.Add(("comments-format",Change(source,"advanced_settings.hpp","inline void DrawOption","// independent formatting\ninline void DrawOption")));
        variants.Add(("text-only",Change(source,"i18n/strings_en.inl","The add-on could not write its NR shim","Unrelated source help wording")));
        variants.Add(("independent-presentation-effect",Change(source,"advanced_settings.hpp","ImGui::PopID();","UnknownPresentationEffect(); ImGui::PopID();")));
        var renamed=new Dictionary<string,string>(source);foreach(var member in renamed.Keys.ToArray())foreach(var pair in new[]{("Current","ReadPreference"),("Store","PersistPreference"),("Save","CommitPreferences"),("SaveFailed","LastFailure"),("Changed","PreferenceChanged")})renamed[member]=Regex.Replace(renamed[member],@"\b"+pair.Item1+@"\b",pair.Item2);variants.Add(("function-role-locators",renamed));
        foreach(var variant in variants){var fresh=Analyze(variant.Files);Check(SettingsContractObservations.Compare(baseline.Mechanism("Storage.Store"),fresh.Mechanism("Storage.Store"))==SettingsProofState.ProvenUnderAssumptions,"Independent variant lost storage: "+variant.Name);Save(new{Case="Positive",variant.Name,Storage=fresh.Mechanism("Storage.Store").State,Presentation=fresh.Mechanism("Presentation.Consumer").State});}
    }
    private static void StorageNegatives(){var source=Thin();var baseline=Analyze(source);var cases=new[]{
        ("reader-default","advanced_settings.hpp","option.fallback,text,64","L\"different\",text,64","Storage.Current"),
        ("reader-key","advanced_settings.hpp","option.section,option.key,option.fallback","option.key,option.section,option.fallback","Storage.Current"),
        ("cache-before-save","advanced_settings.hpp","SaveFailed()=!config::Save","Current(option)=value; SaveFailed()=!config::Save","Storage.Store"),
        ("failed-save-continues","advanced_settings.hpp","if(SaveFailed()) return;","if(!SaveFailed()) return;","Storage.Store"),
        ("changed-on-failure","advanced_settings.hpp","if(SaveFailed()) return;","if(SaveFailed()) { Changed()=true; return; }","Storage.Store"),
        ("unknown-store-helper","advanced_settings.hpp","Current(option)=value; Changed()=true;","UnknownStorageEffect(); Current(option)=value; Changed()=true;","Storage.Store"),
        ("missing-save-guard","config_store.hpp","if(!flushed) return false;","if(flushed) return false;","Storage.Save"),
        ("native-save-target","config_store.hpp","e.value,temp.c_str()","e.value,path.c_str()","Storage.Save"),
        ("global-side-effect","config_store.hpp","std::lock_guard guard(writeLock);","std::lock_guard guard(writeLock); GlobalEffect();","Storage.Save"),
        ("missing-header","config_store.hpp","#include <mutex>","// missing mutex header","Storage.Save"),
        ("wrong-global-scope","config_store.hpp","inline std::mutex writeLock;","namespace other { inline std::mutex writeLock; }","Storage.Save"),
        ("global-initializer","config_store.hpp","inline std::mutex writeLock;","inline std::mutex writeLock=MakeUnknownMutex();","Storage.Save"),
        ("state-type","advanced_settings.hpp","inline bool& Changed()","inline int& Changed()","Storage.State"),
        ("native-macro","config_store.hpp","#include <windows.h>","#include <windows.h>\n#define MoveFileExW UnsafeMove","Storage.Save"),
        ("build-condition","advanced_settings.hpp","inline void Store(","#if UNKNOWN_STORAGE_BUILD\ninline void Store(","Storage.Store")};
        foreach(var c in cases){var files=Change(source,c.Item2,c.Item3,c.Item4);if(c.Item1=="build-condition")files[Prefix+c.Item2]=files[Prefix+c.Item2].Replace("inline void DrawOption(","#endif\ninline void DrawOption(",StringComparison.Ordinal);var result=Analyze(files);Check(!result.Mechanism(c.Item5).Complete,"Critical mutation retained proof: "+c.Item1);Check(SettingsContractObservations.Compare(baseline.Mechanism(c.Item5),result.Mechanism(c.Item5))!=SettingsProofState.ProvenUnderAssumptions,"Critical mutation called compatible");Save(new{Case="NegativeStorage",Name=c.Item1,Mechanism=c.Item5,State=result.Mechanism(c.Item5).State,Open=result.Mechanism(c.Item5).Open});}
        var fileChange=Change(source,"advanced_settings.hpp","L\"MFGAdaUnlock.ini\"","L\"Other.ini\"");var changed=Analyze(fileChange);Check(SettingsContractObservations.Compare(baseline.Mechanism("Storage.Store"),changed.Mechanism("Storage.Store"))==SettingsProofState.Changed,"Known file semantic change not distinguished from Unknown");
        var missing=new Dictionary<string,string>(source);missing.Remove(Prefix+"config_store.hpp");Check(!Analyze(missing).Mechanism("Storage.Store").Complete,"Missing source-owned Save accepted");
        Save(new{Case="KnownChange",FileChange=SettingsProofState.Changed,MissingSourceHelperRejected=true});}
    private static void PresentationNegatives(){var source=Thin();var baseline=Analyze(source);Check(baseline.Mechanism("Presentation.ValueFlow").Complete,"Baseline local mapping incomplete");var cases=new[]{
        ("ordinal-instead-of-value","Store(option,option.choices[selected].value)","Store(option,std::to_wstring(selected))"),
        ("wrong-option","Store(option,option.choices[selected].value)","Store(other,option.choices[selected].value)"),
        ("range-guard","number=std::clamp(number,option.minimum,option.maximum);","number=number;"),
        ("short-count","option.choiceCount<=4","option.choiceCount<=8"),
        ("unknown-consumer-helper","ImGui::PopID();","UnknownNewHelper(); ImGui::PopID();")};
        foreach(var c in cases){var result=Analyze(Change(source,"advanced_settings.hpp",c.Item2,c.Item3));Check(!result.Mechanism("Presentation.ValueFlow").Complete,"Unsafe mapping accepted: "+c.Item1);Check(result.Mechanism("Storage.Store").SemanticIdentity==baseline.Mechanism("Storage.Store").SemanticIdentity,"Presentation failure invalidated storage: "+c.Item1);Save(new{Case="NegativePresentation",Name=c.Item1,ValueFlow=result.Mechanism("Presentation.ValueFlow").State,StoragePreserved=true});}
        var helper=Analyze(Change(source,"panel_ui.hpp","if(pressed) value=!value;","if(pressed) value=false;"));Check(!helper.Mechanism("Presentation.ToggleHelper").Complete&&!helper.Mechanism("Presentation.ToggleHelper").Properties.ContainsKey("LocalValueFlow")&&!helper.Mechanism("Presentation.Consumer").Complete,"Changed helper became proof");Save(new{Case="HelperChange",StoragePreserved=helper.Mechanism("Storage.Store").SemanticIdentity==baseline.Mechanism("Storage.Store").SemanticIdentity,Presentation=helper.Mechanism("Presentation.Consumer").State});}
    private static void Declarations(){var source=Thin();var baseline=Analyze(source);var changed=Analyze(Change(source,"advanced_settings.hpp","L\"XeFG\",L\"XeFGStock2xModel\",Str::kIntelSStock2xModel_8fea,Str::kUsesIntelSOwn2x_e79e,L\"0\"","L\"XeFG\",L\"XeFGStock2xModel\",Str::kIntelSStock2xModel_8fea,Str::kUsesIntelSOwn2x_e79e,L\"1\""));
        var old=baseline.Declarations.Single(d=>d.Key=="XeFGStock2xModel");var next=changed.Declarations.Single(d=>d.Key==old.Key);Check(old.Identity!=next.Identity&&changed.Mechanism("Storage.Store").SemanticIdentity==baseline.Mechanism("Storage.Store").SemanticIdentity,"Declaration and generic storage were conflated");
        var enumChange=Analyze(Change(source,"advanced_settings.hpp","Str::kStandardLevel_d4m2,L\"2\"","Str::kStandardLevel_d4m2,L\"8\""));var e=enumChange.Declarations.Single(d=>d.Key=="StreamlineLog");Check(e.Values.Contains("8")&&e.Identity!=baseline.Declarations.Single(d=>d.Key==e.Key).Identity&&enumChange.Mechanism("Presentation.ValueFlow").Complete,"Nonordinal enum values were lost or inferred from index");
        foreach(var (before,after) in new[]{("L\"XeFG\",L\"XeFGStock2xModel\"","L\"OtherSection\",L\"XeFGStock2xModel\""),("L\"XeFG\",L\"XeFGStock2xModel\"","L\"XeFG\",L\"OtherKey\"")}){var row=Analyze(Change(source,"advanced_settings.hpp",before,after));Check(!row.Declarations.Any(d=>d.Section==old.Section&&d.Key==old.Key&&d.Identity==old.Identity),"Changed section/key kept row identity");}
        Check(!baseline.Mechanism("Application.Lifecycle").Complete&&baseline.Declarations.Any(d=>d.Section=="DLSS5"&&d.Key=="Network"),"Lifecycle/NR missing");
        var native=MfgUpstreamSettingsAnalyzer.Analyze(new("1.12.0","9562305389069658c1dc41db7f37a7690b8f09a2",source));Check(native.ParsedCount==71&&native.Editable.Count==0,"Read-only validator changed authoritative gate");
        Save(new{Case="Declarations",DefaultChangeDetected=true,GenericStoragePreserved=true,NRClassifiedOnly=true,LifecycleUnknown=true,ProductionCandidates=native.Editable.Count,NewPermissions=0});}
    private static void Performance(){var watch=Stopwatch.StartNew();var session=new ReviewAnalysisSession(Source("1.12.0"));var parse=watch.Elapsed.TotalMilliseconds;watch.Restart();var first=session.SettingsContracts();var cold=watch.Elapsed.TotalMilliseconds;watch.Restart();var second=session.SettingsContracts();var warm=watch.Elapsed.TotalMilliseconds;Check(ReferenceEquals(first,second)&&session.ParseCount==1&&session.SettingsContractHits==1,"Warm reuse reparsed source");using var cts=new CancellationTokenSource();cts.Cancel();try{session.SettingsContracts(cts.Token);throw new Exception("Cancellation ignored");}catch(OperationCanceledException){}
        Save(new{Case="Performance",IndexMs=parse,ColdValidationWithSharedSemanticsMs=cold,WarmMs=warm,session.ParseCount,session.SettingsContractHits,Rows=first.Declarations.Length,NewPersistentCaches=0,NoUiThreadIntegration=true});}
}
