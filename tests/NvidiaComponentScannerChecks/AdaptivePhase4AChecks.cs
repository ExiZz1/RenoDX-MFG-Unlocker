using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase4AChecks
{
    private const string Prefix="src/addons/mfgunlock/";
    private const string Code="namespace N { const int Threshold=0; bool Helper(){return GetPrivateProfileIntW(L\"DLSSG\",L\"SyntheticGate\",0,L\"MFGAdaUnlock.ini\")!=Threshold;} bool Gate(){const bool local=Helper();return local;} bool Independent(){return false;} }";
    private static readonly BoundaryRequest Request=new("Fixture.Reader",BoundaryAdapter.PureConfigReader,[new("N::Gate")]);
    private sealed class SyntheticVerifier:IReviewCertificateVerifier {public bool IsAuthenticOwnerReview(OwnerReviewCertificate c)=>c.Id=="synthetic-reviewed";}
    private static readonly ReviewApplicabilityService Simulated=new(new SyntheticVerifier());
    private static readonly List<object> Metrics=[];
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase4a twenty predefined positive transformations replay bounded synthetic review",Positives);
        yield return("phase4a critical negative boundary matrix never replays review",Negatives);
        yield return("phase4a source recursion SCC and proof cycles remain distinct",Cycles);
        yield return("phase4a capability dimensions dependencies and consent remain independent",Decisions);
        yield return("phase4a forged completion and unsigned approvals cannot close boundaries",Forgery);
        yield return("phase4a existing evidence store supports offline coexistence and corrupt receipt recovery",Cache);
        yield return("phase4a real Hosted islands remain pending with scoped change observations",Hosted);
        yield return("phase4a reason identifiers are localized in eight languages",Languages);
    }
    private static void Check(bool b,string reason){if(!b)throw new InvalidOperationException(reason);}
    private static Dictionary<string,string> Files(string code=Code)=>new(){{Prefix+"capsule.hpp",code}};
    private static IslandObservation Observe(Dictionary<string,string> files,BoundaryRequest? request=null)=>ReviewBoundaryValidator.Observe(files,request??Request);
    private static OwnerReviewCertificate Certificate(IslandObservation o)=>new("synthetic-reviewed",o.Island,ReviewBoundaryValidator.Epoch,o.Closure.Identity,ReviewApproval.Approved,
        o.Closure.Inventory.Where(f=>f.Category=="Effect").Select(f=>f.Detail).ToImmutableArray(),o.Closure.Inventory.Where(f=>f.Category=="Assumption").Select(f=>f.Detail).ToImmutableArray(),["NoBinaryOrRuntimeAttestation"],[]);
    private static void Positives(){var baseline=Observe(Files());Check(baseline.Closure.Complete,string.Join(";",baseline.Closure.OpenCriticalLinks));var certificate=Certificate(baseline);
        var cases=new List<Dictionary<string,string>>{
            Files("// leading\n"+Code),Files(Code.Replace("return local;","return /* note */ local;")),Files("/* scope */\n"+Code),Files(Code.Replace(";",";\r\n")),Files(Code.Replace(" ","\t")),Files(Code.Replace(";",";\n\n")),Files(Code+"   \n"),
            Files(Code.Replace("local","pending")),Files(Code.Replace("local","desired")),Files(Code.Replace("local","flag123")),Files(Code.Replace("return local;","return (local);")),Files(Code.Replace("!=Threshold","!=(0)")),
            Files(Code+" bool Extra(){return true;}"),new(){{Prefix+"capsule.hpp",Code.Replace(" bool Independent(){return false;}"," ")},{Prefix+"unused.hpp","bool Independent(){return false;}"}},
            Files(Code.Replace("bool Helper()","bool Independent(){return false;} bool Helper()").Replace(" bool Independent(){return false;} }"," }")),new(){{Prefix+"capsule.hpp",Code},{Prefix+"new.hpp","bool Unused(){return true;}"}},
            Files(Code.Replace("namespace N", "namespace /*comment*/ N")),Files(Code.Replace("bool Helper(){return", "bool Inner(){return").Replace("bool Gate(){", "bool Helper(){return Inner();} bool Gate(){")),
            Files(Code.Replace("Helper","Renamed")),new(){{Prefix+"capsule.hpp","#include \"helper.hpp\"\nnamespace N {bool Gate(){const bool local=Helper();return local;} }"},{Prefix+"helper.hpp","#pragma once\nnamespace N {const int Threshold=0;bool Helper(){return GetPrivateProfileIntW(L\"DLSSG\",L\"SyntheticGate\",0,L\"MFGAdaUnlock.ini\")!=Threshold;} }"}}
        };
        Check(cases.Count==20,"Predefined corpus count changed.");
        for(var i=0;i<cases.Count;i++){var o=Observe(cases[i]);var r=Simulated.Evaluate(o,certificate);Metrics.Add(new{Corpus="Positive",Case=i,State=r.State.ToString(),Open=o.Closure.OpenCriticalLinks});Check(r.State==ReviewApplicability.Replayed,"Positive "+i+": "+r.State+":"+string.Join(";",o.Closure.OpenCriticalLinks));}
    }
    private static void Negatives(){var baseline=Observe(Files());var cert=Certificate(baseline);
        var negative=new Dictionary<string,Dictionary<string,string>>{
            ["missing helper"]=Files(Code.Replace("bool Helper(){return GetPrivateProfileIntW(L\"DLSSG\",L\"SyntheticGate\",0,L\"MFGAdaUnlock.ini\")!=Threshold;}","")),
            ["missing global"]=Files(Code.Replace("const int Threshold=0;","")),["missing macro"]=Files(Code.Replace("!=Threshold","!=ABSENT_MACRO")),
            ["unknown effect"]=Files(Code.Replace("return local;","Evil();return local;")),["ambiguous symbol"]=Files(Code+"namespace Other {bool Helper(){return true;}}"),
            ["global effect"]=Files(Code+" int initialized=Evil();"),["unknown type"]=Files(Code+" Strange global;"),["macro"]=Files("#define Threshold 0\n"+Code),
            ["function macro"]=Files("#define Helper() true\n"+Code),["build"]=Files("#if NEW_VARIANT\n"+Code+"\n#endif"),["missing include"]=Files("#include \"absent.hpp\"\n"+Code),
            ["external include"]=Files("#include <unknown.h>\n"+Code),["shadow API"]=Files("#define GetPrivateProfileIntW Evil\n"+Code),
            ["default"]=Files(Code.Replace(",0,L",",1,L")),["backend"]=Files(Code.Replace("SyntheticGate","Selected")),["activation"]=Files(Code.Replace("!=Threshold","==Threshold")),
            ["fallback"]=Files(Code.Replace(",0,L",",-1,L")),["loader"]=Files(Code.Replace("Helper();","UnknownLoader();")),["ownership"]=Files(Code.Replace("Helper();","GetModuleHandleW(L\"sl.interposer.dll\");")),
            ["callback"]=Files(Code.Replace("return local;","callback();return local;")),["malformed"]=Files(Code+"{"),["initializer"]=Files(Code.Replace("Threshold=0","Threshold=ExternalValue()")),
            ["source type"]=Files(Code.Replace("const int Threshold","const Strange Threshold")),["hidden statement"]=Files(Code.Replace("return local;","return local;Evil();")),
            ["narrow argument type"]=Files(Code.Replace("L\"DLSSG\"","\"DLSSG\"")),
            ["forward helper binding"]=Files("namespace N {bool Gate(){return Helper();}bool Helper(){return true;}}")};
        foreach(var pair in negative){var o=Observe(pair.Value);var r=Simulated.Evaluate(o,cert);Metrics.Add(new{Corpus="Negative",Case=pair.Key,State=r.State.ToString(),Open=o.Closure.OpenCriticalLinks});Check(r.State!=ReviewApplicability.Replayed,"False positive replay:"+pair.Key);}
    }
    private static void Cycles(){var request=new BoundaryRequest("Fixture.Calls",BoundaryAdapter.FiniteCallEffects,[new("A")]);
        var o=Observe(Files("void B();void A(){B();}void B(){A();}"),request);Check(o.Closure.Complete,string.Join(";",o.Closure.OpenCriticalLinks));Check(o.Closure.SourceComponents.Any(c=>c.Length==2),"Source SCC not condensed.");
        var cert=Certificate(o);Check(Simulated.Evaluate(o,cert).State==ReviewApplicability.Replayed,"Closed call inventory rejected source recursion.");
        var a=Observe(Files("void B();void A(){B();}void B(){A();}"),request with{Island="A"});var b=Observe(Files("void B();void A(){B();}void B(){A();}"),request with{Island="B"});var ca=Certificate(a) with{Dependencies=["B"]};var cb=Certificate(b) with{Dependencies=["A"]};
        Check(Simulated.EvaluateAll(new Dictionary<string,IslandObservation>{{"A",a},{"B",b}},new Dictionary<string,OwnerReviewCertificate>{{"A",ca},{"B",cb}}).All(r=>r.State==ReviewApplicability.Contradictory),"Circular proof replayed.");
        foreach(var code in new[]{"void (*callback)()=&Missing;void A(){callback();}","void B(){}void (*callback)()=&B;void A(){callback();}","void B(){} void C(){} void (*callback)()=&C;void A(){callback();}"})Check(!Observe(Files(code),request).Closure.Complete,"Opaque callback closure accepted.");
    }
    private static void Decisions(){var sources=new[]{new CapabilitySource("Hosted",SourceCompatibility.Unknown,[],[]),new CapabilitySource("Independent",SourceCompatibility.AutomaticallySupported,[],[]),new CapabilitySource("Dependent",SourceCompatibility.AutomaticallySupported,[new("Hosted")],[])};
        var context=new CapabilityContext("snapshot","Preview","target",null,null,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,RuntimeActivity.NotObserved,null);
        var decisions=AdaptiveCapabilityEngine.Evaluate(sources,context);Check(decisions[1].Source==SourceCompatibility.AutomaticallySupported&&decisions[2].Source==SourceCompatibility.NeedsReview,"Independent capabilities conflated.");
        Check(decisions.All(d=>d.Provenance==ProvenanceState.Unknown&&d.BuildVariant==EvidenceSatisfaction.Unknown&&d.Runtime==RuntimeActivity.NotObserved&&!d.AuthorizesWrite&&d.LegacyProjection().Permission==OperationPermission.NotEvaluated),"Evidence dimensions promoted.");
        var cycle=new[]{new CapabilitySource("A",SourceCompatibility.AutomaticallySupported,[new("B")],[]),new CapabilitySource("B",SourceCompatibility.AutomaticallySupported,[new("A")],[])};
        Check(AdaptiveCapabilityEngine.Evaluate(cycle,context).All(d=>d.Source==SourceCompatibility.Contradictory),"Capability proof cycle not rejected.");
        var consent=new UserConsent("wrong","Preview","target",DateTimeOffset.UtcNow);Check(AdaptiveCapabilityEngine.Evaluate(sources,context with{Consent=consent}).All(d=>d.Consent!=EvidenceSatisfaction.Satisfied),"Stale consent reused.");
        var affected=ReviewApplicabilityService.Invalidated(new Dictionary<string,ImmutableArray<string>>{{"Loader",["Module"]},{"Hosted",["Loader"]},{"Independent",[]}},["Module"]);Check(affected.SequenceEqual(new[]{"Hosted","Loader","Module"}),"Invalidation not selective.");
        var real=ReviewApplicabilityService.Invalidated(HostedCapabilityObservations.Dependencies,["Hosted.ModuleOwnership"]);
        Check(real.Contains("Hosted.Loader")&&real.Contains("Hosted.HooksInputs")&&!real.Contains("Hosted.Backend")&&!real.Contains("Hosted.SDK"),"Hosted requirements lost isolation.");
    }
    private static void Forgery(){var o=Observe(Files());var cert=Certificate(o);Check(new ReviewApplicabilityService(new PendingOwnerReviewVerifier()).Evaluate(o,cert).State==ReviewApplicability.PendingOwnerApproval,"Certificate approved itself.");
        var rejected=false;try{JsonSerializer.Deserialize<ReviewedBoundaryClosure>("{\"Complete\":true}");}catch(Exception e)when(e is NotSupportedException or JsonException){rejected=true;}Check(rejected,"Untrusted completion deserialized.");
        Check(Simulated.Evaluate(o,cert with{ReviewedIdentity=new string('A',64)}).State!=ReviewApplicability.Replayed,"Omitted/forged witnesses accepted.");
    }
    private static EvidenceSnapshot Snapshot(string version,Dictionary<string,string> source)=>new(1,new(EvidencePolicy.Repository,version,version,1,2,"synthetic.addon64",EvidencePolicy.AssetUrl(version,"synthetic.addon64"),new(new string('A',64),4096,version,"Amd64","SyntheticFixture"),new string('b',40),new string('c',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),source.Select(p=>{var bytes=Encoding.UTF8.GetBytes(p.Value);return new SourceBlobIdentity(p.Key,EvidencePolicy.GitBlob(bytes),EvidencePolicy.Id(bytes),p.Value);}).ToArray());
    private static void Cache(){var path=Path.Combine(Path.GetTempPath(),"RenoDX-Phase4A",Guid.NewGuid().ToString("N"));try{
        var store=new AdaptiveEvidenceStore(path);var old=store.Put(Snapshot("1.10.0",Files()));var next=store.Put(Snapshot("1.10.1",Files()));var cert=Certificate(Observe(Files()));
        var watch=Stopwatch.StartNew();var a=AdaptiveReviewEvidence.Evaluate(store,old,Request,cert,new SyntheticVerifier());var miss=watch.ElapsedMilliseconds;watch.Restart();var b=AdaptiveReviewEvidence.Evaluate(store,old,Request,cert,new SyntheticVerifier());var hit=watch.ElapsedMilliseconds;
        Check(a.Receipt.State==ReviewApplicability.Replayed&&b.RevalidatedReceiptHit&&!b.SkippedSourceAnalysis,"Receipt semantics incorrect.");
        foreach(var file in Directory.GetFiles(Path.Combine(path,"proofs")))File.WriteAllBytes(file,[0,1,2]);
        var recovery=AdaptiveReviewEvidence.Evaluate(store,old,Request,cert,new SyntheticVerifier());Check(recovery.RecoveredCorruptReceipt&&recovery.Receipt.State==ReviewApplicability.Replayed,"Corrupt receipt not recovered through fresh validation.");
        Check(store.Find("1.10.0").Snapshot is not null&&store.Find("1.10.1").HistoricalIdentity==next,"Version evidence lost.");
        Check(AdaptiveReviewEvidence.Evaluate(store,old,Request,cert).Receipt.State==ReviewApplicability.PendingOwnerApproval,"Cached mock approval bypassed default verifier.");
        Metrics.Add(new{Corpus="Cache",OfflineVersions=2,RevalidatedReceiptHits=1,SkippedSourceAnalysis=0,CorruptReceiptRecoveries=1,FirstMs=miss,RevalidatedMs=hit});
    }finally{if(Directory.Exists(path))Directory.Delete(path,true);}}
    private static void Hosted(){var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
        foreach(var tag in new[]{"1.10.0","1.10.1"}){
            using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"phase3/training",tag+".case.json")));var files=document.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
            var allocated=GC.GetAllocatedBytesForCurrentThread();var watch=Stopwatch.StartNew();var assessments=HostedCapabilityObservations.Read(files);Metrics.Add(new{Corpus="RealHosted",Tag=tag,ElapsedMs=watch.ElapsedMilliseconds,AllocatedBytes=GC.GetAllocatedBytesForCurrentThread()-allocated,Islands=assessments.Select(a=>new{a.Mechanism,Complete=a.Observation.Closure.Complete,State=a.Applicability.State.ToString(),Open=a.Observation.Closure.OpenCriticalLinks})});
            Check(assessments.Length==8&&assessments.All(a=>a.Applicability.State==ReviewApplicability.PendingOwnerApproval&&!a.Applicability.AuthorizesWrite),"Real islands fabricated approval.");
            if(tag=="1.10.1")RealMutations(files,assessments);
        }
    }
    private static void RealMutations(Dictionary<string,string> files,ImmutableArray<HostedIslandAssessment> baseline)
    {
        var cases=new (string Group,string Island,string Member,string Before,string After)[]{
            ("module","ModuleOwnership","sl_module.hpp","!= nullptr && GetModuleHandleW","!= nullptr || GetModuleHandleW"),
            ("module","ModuleOwnership","sl_module.hpp","return host;","return nullptr;"),
            ("module","ModuleOwnership","sl_module.hpp","g_host.store(module,","g_host.store(nullptr,"),
            ("loader","Loader","sl_host.hpp","LoadLibraryExW(","UnknownLoader("),
            ("loader","Loader","sl_host.hpp","if (slmodule::StartedByAnother())","if (!slmodule::StartedByAnother())"),
            ("loader","Loader","sl_host.hpp","get(\"slInit\")","get(\"slInitV3\")"),
            ("callback","ModuleOwnership","sl_module.hpp","rehook();","UnknownCallback();"),
            ("callback","ModuleOwnership","sl_module.hpp","g_rehook.load(std::memory_order_acquire)","UnknownBinding()"),
            ("callback","ModuleOwnership","sl_module.hpp","g_rehook{nullptr}","g_rehook{UnknownCallback}"),
            ("backend","Backend","backend_selection.hpp","return Kind::DlssG;","return Kind::XeMfg;"),
            ("backend","Activation","sl_host.hpp","L\"AddFrameGeneration\", 0","L\"AddFrameGeneration\", 1"),
            ("backend","Backend","backend_selection.hpp","Kind::Invalid ? Kind::DlssG","Kind::Invalid ? Kind::XeMfg"),
            ("migration","Migration","addon.cpp","L\"AddFrameGeneration\", -1","L\"AddFrameGeneration\", 0"),
            ("migration","Migration","addon.cpp","L\"AddFrameGeneration\", L\"1\"","L\"AddFrameGeneration\", L\"0\""),
            ("migration","Migration","addon.cpp","L\"ForceFrameGeneration\", nullptr","L\"HostStreamline\", nullptr"),
            ("build","Build","sl_host.hpp","inline void OnDevice(","#define NEW_BUILD_MODE 1\ninline void OnDevice("),
            ("build","Build","sl_host.hpp","#pragma once","#pragma once\n#include \"missing_contract.hpp\""),
            ("build","Build","sl_host.hpp","#pragma once","#pragma once\n#define LoadLibraryExW UnknownLoader"),
            ("SDK","SDK","xemfg/streamline_catalog.json","\"required\":true","\"required\":false"),
            ("SDK","SDK","xemfg/streamline_catalog.json","\"schema\": 1","\"schema\": 1, \"abi\": 3"),
            ("SDK","SDK","xemfg/streamline_catalog.json","https://github.com/NVIDIA-RTX/Streamline","https://untrusted.invalid/Streamline")};
        foreach(var c in cases){
            var name="Hosted."+c.Island;var original=baseline.Single(a=>a.Mechanism==name).Observation;
            var path=Prefix+c.Member;Check(files[path].Contains(c.Before,StringComparison.Ordinal),"No-op real mutation:"+c.Group+":"+c.Before);
            var changed=new Dictionary<string,string>(files);changed[path]=files[path].Replace(c.Before,c.After,StringComparison.Ordinal);
            var fresh=Observe(changed,original.Request);var simulated=Simulated.Evaluate(fresh,Certificate(original));
            var detected=original.Closure.Identity!=fresh.Closure.Identity;
            Metrics.Add(new{Corpus="RealCriticalMutation",Group=c.Group,Island=name,ChangedObservation=detected,State=simulated.State.ToString(),Open=fresh.Closure.OpenCriticalLinks.Length});
            Check(detected,"Critical observation unchanged:"+c.Group+":"+c.Before);
            Check(simulated.State!=ReviewApplicability.Replayed,"Real incomplete boundary falsely replayed.");
        }
    }
    private static void Languages(){var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../RenoDXMfgUnlocker/Localization"));
        foreach(var path in Directory.GetFiles(root,"??-??.json")){using var json=JsonDocument.Parse(File.ReadAllText(path));foreach(var reason in Enum.GetValues<AdaptiveReason>())Check(json.RootElement.TryGetProperty(AdaptiveCapabilityEngine.ReasonKey(reason),out var text)&&!string.IsNullOrWhiteSpace(text.GetString()),"Missing reason localization:"+path+":"+reason);}
        if(Environment.GetEnvironmentVariable("RENODX_PHASE4A_RESULTS") is {} output)File.WriteAllText(output,JsonSerializer.Serialize(Metrics,new JsonSerializerOptions{WriteIndented=true}));
    }
}
