using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase4DChecks
{
    private const string Prefix="src/addons/mfgunlock/";
    private static readonly List<object> Metrics=[];
    private static string Root=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
    private static Dictionary<string,string> Source(string tag="1.10.1")=>Read(Path.Combine(Root,"phase3","training",tag+".case.json"));
    private static Dictionary<string,string> Capsule()=>Source().Where(p=>p.Key==Prefix+"backend_selection.hpp"||p.Key==Prefix+"config_store.hpp").ToDictionary(p=>p.Key,p=>p.Value);
    private static Dictionary<string,string> Read(string path){using var json=JsonDocument.Parse(File.ReadAllText(path));return json.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);}
    private static BoundaryRequest Request(string member="backend_selection.hpp",string mode="ReadMode",string effective="Effective")=>new("Hosted.Backend.PreferenceReader",BoundaryAdapter.BackendPreferenceReader,[new(mode,Prefix+member),new(effective,Prefix+member)]);
    private static IslandObservation Observe(Dictionary<string,string> source,BoundaryRequest? request=null)=>new ReviewAnalysisSession(source).Observe(request??Request());
    private static void Check(bool v,string reason){if(!v)throw new InvalidOperationException(reason);}
    private static void Save(){if(Environment.GetEnvironmentVariable("RENODX_PHASE4D_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Metrics,new JsonSerializerOptions{WriteIndented=true}));}
    private static string Classify(IslandObservation baseline,IslandObservation next)=>!next.Closure.Complete?"Unknown":baseline.Closure.Identity==next.Closure.Identity?"Compatible":"Changed";
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase4d genuine reader boundary closes without writer startup binary or owner approval",Real);
        yield return("phase4d twenty predefined real reader positive transformations preserve applicability",Positive);
        yield return("phase4d critical source bindings build effects and paths never replay unchanged review",Negative);
        yield return("phase4d forged review receipts evidence corruption and widened scope grant no permissions",Evidence);
        yield return("phase4d shared reader observations remain immutable cancellation and ABA safe",Session);
    }
    private static void Real(){
        foreach(var tag in new[]{"1.10.0","1.10.1"}){
            var session=new ReviewAnalysisSession(Source(tag));var observation=session.Observe(Request());
            Metrics.Add(new{Corpus="RealReader",Tag=tag,observation.InputIdentity,observation.Closure.Complete,observation.Closure.Identity,Open=observation.Closure.OpenCriticalLinks,Inventory=observation.Closure.Inventory});
            Check(observation.Closure.Complete,"Real "+tag+" boundary open: "+string.Join(";",observation.Closure.OpenCriticalLinks));
            Check(observation.Closure.Inventory.Count(f=>f.Category=="Function")==5,"Selected helper closure changed");
            Check(observation.Closure.Inventory.Any(f=>f.Category=="Semantic"&&f.Detail.Contains("ReadMode-second-path-unguarded",StringComparison.Ordinal)),"Directory failure nuance erased");
            var certificate=Certificate(observation);var result=new ReviewApplicabilityService(new PendingOwnerReviewVerifier()).Evaluate(observation,certificate);
            Check(result.State==ReviewApplicability.PendingOwnerApproval&&!result.AuthorizesWrite,"Candidate became owner approval");
            var all=HostedCapabilityObservations.Read(session);Check(all.All(a=>a.Applicability.State==ReviewApplicability.PendingOwnerApproval),"Reader success approved whole Hosted");
        }Save();
    }
    private static IEnumerable<(string Name,Func<Dictionary<string,string>,BoundaryRequest> Mutate)> Positives(){
        BoundaryRequest Change(Dictionary<string,string> files,Func<string,string> mutate){files[Prefix+"backend_selection.hpp"]=mutate(files[Prefix+"backend_selection.hpp"]);return Request();}
        yield return("line-comments",f=>Change(f,s=>s.Replace("inline Kind Parse","// independent comment\ninline Kind Parse")));
        yield return("block-comments",f=>Change(f,s=>s.Replace("return Parse(value);","/* reviewed trivia */ return Parse(value);")));
        yield return("whitespace",f=>Change(f,s=>s.Replace("  ","\t").Replace("return ","return\t")));
        yield return("line-endings",f=>Change(f,s=>s.Replace("\r\n","\n").Replace("\n","\r\n")));
        yield return("view-local",f=>Change(f,s=>s.Replace("value","preferenceValue")));
        yield return("string-local",f=>Change(f,s=>s.Replace("text","bufferText")));
        yield return("directory-buffer-local",f=>Change(f,s=>s.Replace(" path"," executablePath").Replace("(path","(executablePath").Replace(" path."," executablePath.").Replace(" path)"," executablePath)")));
        yield return("read-directory-local",f=>Change(f,s=>s.Replace("dir","folder")));
        yield return("namespace-rename",f=>Change(f,s=>s.Replace("mfgunlock::backend","mfgunlock::futurepreference")));
        yield return("reader-helper-rename",f=>Change(f,s=>s.Replace(" Read()"," DecodeSaved()").Replace("(Read()","(DecodeSaved()")));
        yield return("decoder-helper-rename",f=>Change(f,s=>s.Replace(" Parse("," Decode(").Replace("return Parse(","return Decode(")));
        yield return("path-helper-rename",f=>Change(f,s=>s.Replace("Directory()","ExecutableFolder()")));
        yield return("classification-zero-equivalent",f=>Change(f,s=>s.Replace("!value.empty()","value.empty() == false")));
        yield return("comparison-zero-equivalent",f=>Change(f,s=>s.Replace("!_wcsicmp(text.c_str(), L\"DLSSG\")","_wcsicmp(text.c_str(), L\"DLSSG\") == 0")));
        yield return("comparison-reverse-zero",f=>Change(f,s=>s.Replace("!_wcsicmp(text.c_str(), L\"XeMFG\")","0 == _wcsicmp(text.c_str(), L\"XeMFG\")")));
        yield return("backend-equality-reverse",f=>Change(f,s=>s.Replace("Read() == Kind::XeMfg","Kind::XeMfg == Read()")));
        yield return("xmx-equality-reverse",f=>Change(f,s=>s.Replace("return GetPrivateProfileIntW","return 1 == GetPrivateProfileIntW").Replace(".c_str()) == 1 ?",".c_str()) ?")));
        yield return("independent-source-addition",f=>{f[Prefix+"future_independent.hpp"]="namespace future { int DiagnosticOnly(){return 17;} }";return Request();});
        yield return("source-relocation",f=>{f[Prefix+"preference_relocated.hpp"]=f[Prefix+"backend_selection.hpp"];f.Remove(Prefix+"backend_selection.hpp");return Request("preference_relocated.hpp");});
        yield return("release-number-only",f=>{f[Prefix+"version.hpp"]="constexpr int ReleaseLabel=1988;";return Request();});
        yield return("enum-value-alias",f=>Change(f,s=>s.Replace("Kind { DlssG, XeMfg, Invalid }","Kind { DlssG, XeMfg, Invalid, DlssAlias = DlssG }").Replace("return Kind::DlssG;","return Kind::DlssAlias;")));
        yield return("writer-independent-body-change",f=>Change(f,s=>s.Replace("return config::Save(Directory()/L\"MFGAdaUnlock.ini\",{{L\"Backend\",L\"Selected\",value==Kind::XeMfg?L\"XeMFG\":L\"DLSSG\"}});","return false;")));
    }
    private static void Positive(){var baseline=Observe(Capsule());var count=0;foreach(var mutation in Positives()){
            var source=Capsule();var request=mutation.Mutate(source);var next=Observe(source,request);var state=Classify(baseline,next);
            Metrics.Add(new{Corpus="PositiveReader",mutation.Name,State=state,Open=next.Closure.OpenCriticalLinks});Check(state=="Compatible",mutation.Name+": "+state+" "+string.Join(";",next.Closure.OpenCriticalLinks));count++;
        }Check(count>=20,"Positive matrix incomplete");Save();}
    private static IEnumerable<(string Name,string From,string To)> Negatives(){
        yield return("fallback-change","? Kind::DlssG : value","? Kind::XeMfg : value");
        yield return("backend-literal-change","L\"XeMFG\")) return","L\"OTHER\")) return");
        yield return("case-sensitive-api","_wcsicmp(","wcscmp(");
        yield return("xmx-threshold-change",".c_str()) == 1 ?",".c_str()) == 2 ?");
        yield return("xmx-nonzero-change",".c_str()) == 1 ?",".c_str()) != 0 ?");
        yield return("xmx-default-change","L\"XmxGenerator\", 0","L\"XmxGenerator\", 1");
        yield return("configuration-source-change","L\"MFGAdaUnlock.ini\"","L\"Other.ini\"");
        yield return("selected-key-change","L\"Selected\"","L\"OtherBackend\"");
        yield return("unknown-own-helper","return Parse(value);","return NewOwnHelper(value);");
        yield return("global-state-read","return Parse(value);","if (unknownGlobal) return Kind::XeMfg; return Parse(value);");
        yield return("write-side-effect","return Parse(value);","WritePrivateProfileStringW(L\"X\",L\"Y\",L\"1\",nullptr); return Parse(value);");
        yield return("build-branch","inline Mode ReadMode()","#if UNKNOWN_VARIANT\ninline Mode ReadMode()");
        yield return("intrinsic-macro","#pragma once","#pragma once\n#define _wcsicmp InjectedCompare");
        yield return("function-pointer-binding","enum class Kind","inline int (*_wcsicmp)(const wchar_t*,const wchar_t*);\nenum class Kind");
        yield return("overload-prototype","inline Kind Read()","Kind Parse(const wchar_t* other);\ninline Kind Read()");
        yield return("operator-side-effect","enum class Kind","int operator/(int x,int y);\nenum class Kind");
        yield return("namespace-std-shadow","enum class Kind","namespace std { int injected; }\nenum class Kind");
        yield return("nested-std-shadow","enum class Kind","namespace mfgunlock::backend::std { int injected; }\nenum class Kind");
        yield return("using-lookup-change","enum class Kind","using namespace thirdparty;\nenum class Kind");
        yield return("enum-build-change","enum class Kind","#if UNKNOWN_ENUM\nenum class Kind");
        yield return("enum-underlying-change","enum class Kind {","enum class Kind : unsigned {");
        yield return("buffer-overflow-contract","value, 32,","value, 64,");
        yield return("unguarded-front","!value.empty() && iswspace(value.front())","iswspace(value.front()) && !value.empty()");
        yield return("loop-side-effect","value.remove_prefix(1);","value.remove_prefix(1); UnknownEffect();");
        yield return("external-path-api-change","GetModuleFileNameW(nullptr","OtherGetModuleFileNameW(nullptr");
        yield return("profile-api-change","GetPrivateProfileStringW(","OtherProfileRead(");
        yield return("local-api-shadow","text","_wcsicmp");
        yield return("keyword-local","text","switch");
        yield return("octal-integer-binding","L\"XmxGenerator\", 0","L\"XmxGenerator\", 00");
        yield return("local-function-shadow","const auto dir = Directory();","const auto Directory = Directory();");
        yield return("unknown-callback","return Parse(value);","callback(); return Parse(value);");
    }
    private static void Negative(){var baseline=Observe(Capsule());foreach(var mutation in Negatives()){
            var source=Capsule();var text=source[Prefix+"backend_selection.hpp"];Check(text.Contains(mutation.From,StringComparison.Ordinal),"Unapplied negative "+mutation.Name);source[Prefix+"backend_selection.hpp"]=text.Replace(mutation.From,mutation.To,StringComparison.Ordinal);
            var next=Observe(source);var state=Classify(baseline,next);Metrics.Add(new{Corpus="NegativeReader",mutation.Name,State=state,Open=next.Closure.OpenCriticalLinks});Check(state!="Compatible",mutation.Name+" incorrectly replayed");
        }
        var missing=Capsule();missing.Remove(Prefix+"config_store.hpp");var absent=Observe(missing);Check(!absent.Closure.Complete,"Missing include accepted");Metrics.Add(new{Corpus="NegativeReader",Name="missing-include",State="Unknown",Open=absent.Closure.OpenCriticalLinks});Save();
    }
    private static OwnerReviewCertificate Certificate(IslandObservation o)=>new("real-reader-candidate-only",o.Island,ReviewBoundaryValidator.Epoch,o.Closure.Identity,ReviewApproval.PendingOwnerApproval,
        o.Closure.Inventory.Where(f=>f.Category=="Effect").Select(f=>f.Detail).ToImmutableArray(),o.Closure.Inventory.Where(f=>f.Category=="Assumption").Select(f=>f.Detail).ToImmutableArray(),["NoBinaryOrRuntimeAttestation"],[]);
    private static EvidenceSnapshot Snapshot(string version,Dictionary<string,string> files)=>new(1,new(EvidencePolicy.Repository,version,version,1,2,"synthetic.addon64",EvidencePolicy.AssetUrl(version,"synthetic.addon64"),new(new string('A',64),4096,version,"Amd64","SyntheticBindingNotBinaryAttestation"),new string('b',40),new string('c',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),files.Select(p=>{var bytes=Encoding.UTF8.GetBytes(p.Value);return new SourceBlobIdentity(p.Key,EvidencePolicy.GitBlob(bytes),EvidencePolicy.Id(bytes),p.Value);}).ToArray());
    private static void Evidence(){var files=Capsule();var session=new ReviewAnalysisSession(files);var o=session.Observe(Request());var cert=Certificate(o);var service=new ReviewApplicabilityService(new PendingOwnerReviewVerifier());
        Check(service.Evaluate(o,cert with{Approval=ReviewApproval.Approved}).State==ReviewApplicability.PendingOwnerApproval,"Forged certificate accepted");
        Check(service.Evaluate(o,cert with{Island="Hosted.Loader"}).State==ReviewApplicability.Unknown,"Scope widening accepted");
        var widened=session.Observe(Request() with{Roots=Request().Roots.Add(new("SelectMode",Prefix+"backend_selection.hpp"))});Check(!widened.Closure.Complete,"Writer scope widened via root metadata");
        var changed=Capsule();changed[Prefix+"backend_selection.hpp"]=changed[Prefix+"backend_selection.hpp"].Replace("? Kind::DlssG : value","? Kind::XeMfg : value");var next=Observe(changed);Check(next.InputIdentity!=o.InputIdentity&&next.Closure.Identity!=o.Closure.Identity,"Stale source evidence reused");
        var root=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RenoDX-Phase4D",Guid.NewGuid().ToString("N")));try{
            var store=new AdaptiveEvidenceStore(root);var old=store.Put(Snapshot("1.10.1",files));var newer=store.Put(Snapshot("1.10.2",changed));
            var a=AdaptiveReviewEvidence.Evaluate(store,old,Request(),cert);var b=AdaptiveReviewEvidence.Evaluate(store,old,Request(),cert);
            Check(a.Receipt.State==ReviewApplicability.PendingOwnerApproval&&b.RevalidatedReceiptHit&&!b.SkippedSourceAnalysis,"Pending receipt freshness lost");
            var current=AdaptiveReviewEvidence.Evaluate(store,newer,Request(),cert);Check(current.Receipt.ClosureIdentity!=a.Receipt.ClosureIdentity,"Old source receipt reused");
            var rules=AdaptiveSemanticAnalyzer.RulePrefix+"4a:"+EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(cert));
            var forged=a.Receipt with{State=ReviewApplicability.Replayed};
            store.SaveProof(new("phase4a-review",rules,old,DeclarationState.Recognized,[JsonSerializer.Serialize(forged)],["ShadowOnly"]));
            Check(AdaptiveReviewEvidence.Evaluate(store,old,Request(),cert).Receipt.State==ReviewApplicability.PendingOwnerApproval,"Forged receipt became authority");
            foreach(var path in Directory.GetFiles(Path.Combine(root,"proofs")))File.WriteAllBytes(path,[0,1,2]);
            var recovery=AdaptiveReviewEvidence.Evaluate(store,old,Request(),cert);Check(recovery.RecoveredCorruptReceipt&&recovery.Receipt.State==ReviewApplicability.PendingOwnerApproval,"Corrupt receipt bypassed fresh validation");
            Check(store.Find("1.10.1").HistoricalIdentity==old&&store.Find("1.10.2").HistoricalIdentity==newer,"Offline source coexistence lost");
        }finally{var prefix=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RenoDX-Phase4D"))+Path.DirectorySeparatorChar;if(!root.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unsafe cleanup");if(Directory.Exists(root))Directory.Delete(root,true);}
        Save();
    }
    private static void Session(){var files=Capsule();var session=new ReviewAnalysisSession(files);var first=session.Observe(Request());var warm=session.Observe(Request());Check(ReferenceEquals(first,warm)&&session.ParseCount==1&&session.ObservationHits==1,"Reader reparsed or regenerated exact observation");
        files[Prefix+"backend_selection.hpp"]="corrupt";Check(session.Observe(Request()).Closure.Identity==first.Closure.Identity,"Mutable source leaked into session");
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();try{session.Observe(Request(),cancelled.Token);throw new InvalidOperationException("Cancelled reader ran");}catch(OperationCanceledException){}
        var coordinator=new ShadowAnalysisCoordinator();var a=coordinator.Begin("A");_ = coordinator.Begin("B");var current=coordinator.Begin("A");Check(!coordinator.TryPublish(a,0,0,()=>throw new Exception("stale"))&&coordinator.IsCurrent(current),"ABA stale observation published");Save();
    }
    internal static void Case(string input,string output){
        var files=Read(input);GC.Collect();var retainedBefore=GC.GetTotalMemory(true);var allocation=GC.GetAllocatedBytesForCurrentThread();var watch=Stopwatch.StartNew();var session=new ReviewAnalysisSession(files);var parse=watch.Elapsed.TotalMilliseconds;
        var observation=session.Observe(Request());var cold=watch.Elapsed.TotalMilliseconds;var allocated=GC.GetAllocatedBytesForCurrentThread()-allocation;var retained=GC.GetTotalMemory(true)-retainedBefore;
        watch.Restart();allocation=GC.GetAllocatedBytesForCurrentThread();var warm=session.Observe(Request());var warmMs=watch.Elapsed.TotalMilliseconds;var warmAlloc=GC.GetAllocatedBytesForCurrentThread()-allocation;
        var certificate=Certificate(observation);watch.Restart();var receipt=new ReviewApplicabilityService(new PendingOwnerReviewVerifier()).Evaluate(observation,certificate);var applicability=watch.Elapsed.TotalMilliseconds;
        watch.Restart();allocation=GC.GetAllocatedBytesForCurrentThread();
        var fresh=IslandObservation.FromSession(session,Request());var revalidated=new ReviewApplicabilityService(new PendingOwnerReviewVerifier()).Evaluate(fresh,certificate);var freshMs=watch.Elapsed.TotalMilliseconds;var freshAlloc=GC.GetAllocatedBytesForCurrentThread()-allocation;
        Check(fresh.Closure.Identity==observation.Closure.Identity&&revalidated.State==ReviewApplicability.PendingOwnerApproval,"Fresh source applicability changed contract");
        var result=new{FreshApplicabilityMs=freshMs,FreshApplicabilityAllocatedBytes=freshAlloc,observation.InputIdentity,observation.Closure.Complete,observation.Closure.Identity,Inventory=observation.Closure.Inventory,Open=observation.Closure.OpenCriticalLinks,State=observation.Closure.Complete?"ReadyForOwnerReview":"NeedsBoundaryEvidence",OwnerState=receipt.State.ToString(),session.ParseCount,session.ObservationHits,ParseMs=parse,ColdMs=cold,ColdAllocatedBytes=allocated,RetainedBytes=retained,WarmMs=warmMs,WarmAllocatedBytes=warmAlloc,ApplicabilityMs=applicability,PeakWorkingSet=Process.GetCurrentProcess().PeakWorkingSet64,ProductionPermissions=0};
        File.WriteAllText(output,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(result.State+": "+string.Join(";",result.Open));
    }
}
