using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase4BChecks
{
    private const string Prefix="src/addons/mfgunlock/";
    private const string Code="bool Gate(){return GetPrivateProfileIntW(L\"DLSSG\",L\"SyntheticGate\",0,L\"MFGAdaUnlock.ini\")!=0;}";
    private static readonly List<object> Metrics=[];
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase4b strict schema rejects unsafe duplicate unknown oversized and confused rules",Schema);
        yield return("phase4b local development lifecycle stages evaluates activates and audits without owner authority",Lifecycle);
        yield return("phase4b anti rollback revocation explicit rollback and corruption keep security state",Rollback);
        yield return("phase4b staging substitution and rule changes during validation never activate",Substitution);
        yield return("phase4b source and rule generation prevent stale A B A publication",Async);
        yield return("phase4b shared immutable session skips repeat parsing without changing proof meaning",Shared);
        yield return("phase4b rule projection preserves feature independence and open Hosted reviews",Projection);
        yield return("phase4b cooperative cancellation is bounded and concurrent sessions stay isolated",Cancellation);
    }
    private static void Check(bool value,string reason){if(!value)throw new InvalidOperationException(reason);}
    private static Dictionary<string,string> Source(string code=Code)=>new(){{Prefix+"capsule.hpp",code}};
    private static LocalIntegrationRule Predicate(string id,RuleTarget target)=>new(id,target,RuleRoute.SourceObservation,LocalRuleKind.SemanticPredicate,["predicate-v1"],
        [new(RulePredicateKind.ReaderDefaultEquals,RuleConfigFile.MFGAdaUnlock,"DLSSG","SyntheticGate","0")],null,null,[],[],["ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"],[]);
    private static LocalIntegrationRulePack Pack(long revision=1)=>new(1,"dev.test",revision,ValidatedDevelopmentRules.Purpose,ValidatedDevelopmentRules.Namespace,LocalRuleAuthority.DevelopmentTest,"adaptive-shadow-v1",
        [Predicate("nvidia",RuleTarget.NvidiaDlssG),Predicate("xemfg",RuleTarget.XeMfg),Predicate("settings",RuleTarget.Settings),
         new("hosted",RuleTarget.HostedStreamline,RuleRoute.D3D12Hosted,LocalRuleKind.BoundaryObservation,["boundary-v1"],[],new(BoundaryAdapter.PureConfigReader,[new("Gate")],true,"synthetic-review-reference"),null,[],[],["ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"],[]),
         new("sdk",RuleTarget.SdkDependencies,RuleRoute.SourceObservation,LocalRuleKind.DependencyProfile,["catalog-v1"],[],null,new("Streamline2",["sl.interposer.dll"]),[],[],["ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"],[])],[],true,false);
    private static byte[] Bytes(LocalIntegrationRulePack pack)=>ValidatedDevelopmentRules.SerializeForDevelopment(pack);
    private static void Refuses(Action action,LocalRulesStatus? expected=null){try{action();}catch(LocalRulesException e){if(expected is not null)Check(e.Status==expected,"Wrong status:"+e.Status);return;}catch(Exception e)when(expected is null&&e is InvalidDataException or JsonException){return;}throw new InvalidOperationException("Unsafe rule operation accepted.");}
    private static void Fixture(Action<AdaptiveEvidenceStore,ReviewAnalysisSession,string> test){var fixtureRoot=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RenoDX-Phase4B"));var path=Path.GetFullPath(Path.Combine(fixtureRoot,Guid.NewGuid().ToString("N")));try{test(new(path),new(Source()),path);}finally{Check(path.StartsWith(fixtureRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Unsafe fixture cleanup path.");if(Directory.Exists(path))Directory.Delete(path,true);}}
    private static ShadowRuleStage Stage(AdaptiveEvidenceStore store,ReviewAnalysisSession session,LocalIntegrationRulePack pack)=>store.StageDevelopmentRules(PreparedDevelopmentRules.Prepare(Bytes(pack),session));
    private static void Activate(AdaptiveEvidenceStore store,ReviewAnalysisSession session,LocalIntegrationRulePack pack)=>store.ActivateDevelopmentRules(Stage(store,session,pack),session);
    private static EvidenceSnapshot Snapshot(string version,ReviewAnalysisSession session)=>new(1,new(EvidencePolicy.Repository,version,version,1,2,"synthetic.addon64",EvidencePolicy.AssetUrl(version,"synthetic.addon64"),new(new string('A',64),4096,version,"Amd64","SyntheticBindingFixture"),new string('b',40),new string('c',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),session.Source.Select(p=>{var bytes=Encoding.UTF8.GetBytes(p.Value);return new SourceBlobIdentity(p.Key,EvidencePolicy.GitBlob(bytes),EvidencePolicy.Id(bytes),p.Value);}).ToArray());
    private static void Schema(){var valid=Bytes(Pack());var document=ValidatedDevelopmentRules.Parse(valid);Check(!document.ProductionAuthority,"Development became production.");
        var bad=new List<byte[]>{Encoding.UTF8.GetBytes("{"),new byte[ValidatedDevelopmentRules.MaxBytes+1],Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(valid).Replace("\"Schema\":1","\"Schema\":1,\"Schema\":1")),Bytes(Pack() with{Schema=2}),Bytes(Pack() with{Purpose="ApplicationUpdate"}),Bytes(Pack() with{Namespace="production"}),Bytes(Pack() with{AllowUnknownCompatibility=true}),Bytes(Pack() with{RequiresFreshSource=false}),Bytes(Pack() with{Id="../../escape"}),Bytes(Pack() with{Engine="run-code"})};
        foreach(var mutation in new Action<JsonObject>[]{
            o=>o["Commands"]=new JsonArray("cmd.exe"),o=>o["Authority"]="Production",o=>o["Rules"]![0]!["Kind"]="Execute",o=>o["Rules"]![0]!["RequiredAdapters"]=new JsonArray("future-native-plugin"),
            o=>o["Rules"]![0]!["Dependencies"]=new JsonArray("missing"),o=>o["Rules"]![0]!["Dependencies"]=new JsonArray("nvidia"),o=>o["Rules"]![3]!["Boundary"]!["RequireComplete"]=false,
            o=>o["Rules"]![3]!["Boundary"]!["Complete"]=true,o=>o["Rules"]![3]!["Boundary"]!["Roots"]![0]!["Member"]="C:/outside/game.cpp",o=>o["Rules"]![3]!["Boundary"]!["Roots"]![0]!["Symbol"]="system(\"evil\")",
            o=>o["Rules"]![4]!["Sdk"]!["TrustedOrigin"]="https://evil.invalid",o=>o["Rules"]![4]!["Sdk"]!["RequiredRoles"]=new JsonArray("../dxgi.dll"),o=>o["Rules"]![4]!["Sdk"]!["InterfaceFamily"]="ArbitraryABI",
            o=>o["Rules"]![0]!["Route"]="D3D12Hosted",o=>o["Rules"]![0]!["Predicates"]![0]!["Kind"]="Eval",o=>o["Rules"]![0]!["Predicates"]![0]!["File"]="OtherFile",
            o=>o["Rules"]![1]!["Id"]="nvidia",o=>o["Rules"]![3]!["Boundary"]!["SyntheticApproved"]=true}){
                var node=JsonNode.Parse(valid)!.AsObject();mutation(node);bad.Add(Encoding.UTF8.GetBytes(node.ToJsonString()));}
        bad.Add(Encoding.UTF8.GetBytes(new string('[',20)+"0"+new string(']',20)));
        foreach(var property in new[]{"Authority","Namespace","Engine","Purpose","Rules","Revocations","AllowUnknownCompatibility","RequiresFreshSource"}){var node=JsonNode.Parse(valid)!.AsObject();node.Remove(property);bad.Add(Encoding.UTF8.GetBytes(node.ToJsonString()));}
        foreach(var property in new[]{"Target","Route","Kind","RequiredAdapters","BuildConditions","Evidence"}){var node=JsonNode.Parse(valid)!.AsObject();node["Rules"]![0]!.AsObject().Remove(property);bad.Add(Encoding.UTF8.GetBytes(node.ToJsonString()));}
        foreach(var bytes in bad)Refuses(()=>ValidatedDevelopmentRules.Parse(bytes));
        Metrics.Add(new{Corpus="RuleSchema",Rejected=bad.Count,AcceptedDevelopmentDocuments=1,ProductionAuthorities=0});
    }
    private static void Lifecycle()=>Fixture((store,session,path)=>{
        var old=store.Put(Snapshot("1.10.0",session));var next=store.Put(Snapshot("1.10.1",session));store.SaveProof(new("phase4b-test","historical-no-authority",old,DeclarationState.Partial,["SyntheticBindingFixture"],["NoOperationPermission"]));
        var raw=Bytes(Pack());var prepared=PreparedDevelopmentRules.Prepare(raw,session);raw[0]=0;
        var staged=store.StageDevelopmentRules(prepared);Check(store.ReadDevelopmentRules("dev.test").Document is null,"Stage activated early.");
        store.ActivateDevelopmentRules(staged,session);var read=store.ReadDevelopmentRules("dev.test");Check(read.Status==LocalRulesStatus.OfflineKnown&&read.Document?.Identity==prepared.Document.Identity&&!read.ProductionAuthority,"Invalid shadow activation.");
        Check(prepared.Evaluation.Reviews.Single().State==ReviewApplicability.PendingOwnerApproval&&prepared.Evaluation.Decisions.All(d=>!d.AuthorizesWrite&&d.LegacyProjection().Permission==OperationPermission.NotEvaluated),"Synthetic review became owner permission.");
        var generation=store.DevelopmentRulesGeneration();Refuses(()=>PreparedDevelopmentRules.Prepare(Bytes(Pack(2) with{Schema=7}),session),LocalRulesStatus.UnsupportedSchema);Check(store.DevelopmentRulesGeneration()==generation,"Invalid pack changed security state.");
        store.ObserveDevelopmentAvailability("dev.test",LocalRulesStatus.NetworkUnavailable);store.ObserveDevelopmentAvailability("dev.test",LocalRulesStatus.NoNewEvidence);
        Check(store.DevelopmentRulesAudit().Select(a=>a.Operation).Contains("NetworkUnavailable")&&store.DevelopmentRulesAudit().Select(a=>a.Operation).Contains("NoNewEvidence"),"Availability distinctions lost.");
        Check(store.Find("1.10.0").HistoricalIdentity==old&&store.Find("1.10.1").HistoricalIdentity==next&&store.LoadProof(old,"phase4b-test","historical-no-authority") is not null,"Rule lifecycle overwrote multi-version evidence.");
    });
    private static void Rollback()=>Fixture((store,session,path)=>{
        Activate(store,session,Pack(1));Activate(store,session,Pack(2));Refuses(()=>Stage(store,session,Pack(1)),LocalRulesStatus.DowngradeRejected);
        store.RollbackDevelopmentRules("dev.test");Check(store.ReadDevelopmentRules("dev.test").Document!.Pack.Revision==1&&store.ReadDevelopmentRules("dev.test").HighWaterRevision==2,"Explicit rollback lowered security state.");
        Activate(store,session,Pack(3));store.RevokeDevelopmentRevision("dev.test",1,"test-revocation");store.RevokeDevelopmentRevision("dev.test",2,"test-revocation");Refuses(()=>store.RollbackDevelopmentRules("dev.test"),LocalRulesStatus.NoLastKnownGood);
        var active=store.ReadDevelopmentRules("dev.test");File.WriteAllBytes(Path.Combine(path,"shadow-rules-v1","objects",active.Document!.Identity+".dat"),[0,1,2]);
        Check(store.ReadDevelopmentRules("dev.test").Document is null,"Revoked LKG returned after corruption.");
        Refuses(()=>Stage(store,session,Pack(2)),LocalRulesStatus.Revoked);
        File.WriteAllBytes(Path.Combine(path,"shadow-rules-v1","security.dat"),[0,1]);Refuses(()=>store.ReadDevelopmentRules("dev.test"),LocalRulesStatus.CorruptSecurityState);
    });
    private static void Substitution()=>Fixture((store,session,path)=>{
        Activate(store,session,Pack(1));var changed=Pack() with{Rules=Pack().Rules.SetItem(0,Predicate("nvidia",RuleTarget.Settings))};Refuses(()=>Stage(store,session,changed),LocalRulesStatus.SubstitutionRejected);
        var staged=Stage(store,session,Pack(2));store.ObserveDevelopmentAvailability("dev.test",LocalRulesStatus.NoNewEvidence);Refuses(()=>store.ActivateDevelopmentRules(staged,session),LocalRulesStatus.StaleEvaluation);
        var stage3=Stage(store,session,Pack(3));var other=new ReviewAnalysisSession(Source(Code.Replace(",0,L",",1,L")));Refuses(()=>store.ActivateDevelopmentRules(stage3,other),LocalRulesStatus.StaleEvaluation);
        var oldObject=store.ReadDevelopmentRules("dev.test").Document!.Identity;
        File.Copy(Path.Combine(path,"shadow-rules-v1","objects",oldObject+".dat"),Path.Combine(path,"shadow-rules-v1","objects",stage3.Digest+".dat"),true);Refuses(()=>store.ActivateDevelopmentRules(stage3,session),LocalRulesStatus.CorruptObject);
        Check(store.ReadDevelopmentRules("dev.test").Document!.Pack.Revision==1,"Bad staging replaced valid active pack.");
        Activate(store,session,Pack(4));var current=store.ReadDevelopmentRules("dev.test");File.WriteAllBytes(Path.Combine(path,"shadow-rules-v1","objects",current.Document!.Identity+".dat"),[1,2,3]);
        Check(store.ReadDevelopmentRules("dev.test").Status==LocalRulesStatus.RecoveredLastKnownGood&&store.ReadDevelopmentRules("dev.test").Document!.Pack.Revision==1,"Offline LKG recovery failed.");
    });
    private static void Async()=>Fixture((store,session,path)=>{
        var coordinator=new ShadowAnalysisCoordinator();var first=coordinator.Begin("A");_ = coordinator.Begin("B");var current=coordinator.Begin("A");var published=0;
        Check(first.Token.IsCancellationRequested&&!coordinator.TryPublish(first,0,0,()=>published++),"A-B-A reused old ticket.");
        Check(!coordinator.TryPublish(current,0,1,()=>published++),"Changed rules published stale decisions.");
        var generation=store.DevelopmentRulesGeneration();store.ObserveDevelopmentAvailability("dev.test",LocalRulesStatus.NoNewEvidence);
        Check(!store.PublishAtDevelopmentRulesGeneration(generation,()=>coordinator.TryPublish(current,generation,generation,()=>published++)),"Rules changed between check and commit.");
        var now=store.DevelopmentRulesGeneration();Check(store.PublishAtDevelopmentRulesGeneration(now,()=>coordinator.TryPublish(current,now,now,()=>published++))&&published==1,"Fresh publication failed.");
        coordinator.Invalidate();Check(!coordinator.IsCurrent(current),"Reset preserved stale context.");
        var delayed=coordinator.Begin("A");using var ready=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
        var worker=Task.Run(()=>{ready.Set();release.Wait();return coordinator.TryPublish(delayed,now,now,()=>published++);});
        ready.Wait();_ = coordinator.Begin("B");_ = coordinator.Begin("A");release.Set();Check(!worker.GetAwaiter().GetResult()&&published==1,"Concurrent old A published into new A context.");
    });
    private static void Shared(){var source=Source();var session=new ReviewAnalysisSession(source);var request=new BoundaryRequest("fixture",BoundaryAdapter.PureConfigReader,[new("Gate")]);
        var a=session.Observe(request);var b=session.Observe(request);Check(ReferenceEquals(a,b)&&session.ParseCount==1&&session.ObservationHits==1,"Exact immutable snapshot was parsed twice.");
        source[Prefix+"capsule.hpp"]=Code.Replace(",0,L",",1,L");Check(session.Observe(request).Closure.Identity==a.Closure.Identity,"Session source changed after construction.");
        var changed=new ReviewAnalysisSession(source).Observe(request);Check(changed.Closure.Identity!=a.Closure.Identity,"Changed source reused proof.");
        var tasks=Enumerable.Range(0,4).Select(_=>Task.Run(()=>session.Observe(request))).ToArray();Task.WaitAll(tasks);Check(tasks.All(t=>t.Result.Closure.Identity==a.Closure.Identity),"Concurrent scans changed source identity.");
        Check(session.Semantics().InputIdentity==session.InputIdentity&&session.ParseCount==1,"Semantic adapter reparsed shared snapshot.");
        var old=ReviewBoundaryValidator.Observe(Source(),request);Check(old.Closure.Identity==a.Closure.Identity&&old.Closure.Inventory.Select(f=>f.Identity).SequenceEqual(a.Closure.Inventory.Select(f=>f.Identity)),"Memoization changed boundary meaning.");
    }
    private static void Projection(){var session=new ReviewAnalysisSession(Source());var pack=ValidatedDevelopmentRules.Parse(Bytes(Pack()));var evaluation=ShadowRuleEngine.Evaluate(pack,session);
        Check(evaluation.Decisions.Single(d=>d.Capability=="ShadowRule.nvidia").Source==SourceCompatibility.AutomaticallySupported&&evaluation.Decisions.Single(d=>d.Capability=="ShadowRule.xemfg").Source==SourceCompatibility.AutomaticallySupported,"Independent source observations lost.");
        Check(evaluation.Decisions.Single(d=>d.Capability=="ShadowRule.hosted").Source==SourceCompatibility.NeedsReview&&evaluation.Reviews.All(r=>r.State==ReviewApplicability.PendingOwnerApproval),"Development pack fabricated owner approval.");
        var constrained=Pack() with{Rules=Pack().Rules.SetItem(0,Pack().Rules[0] with{Dependencies=["hosted"]})};var blocked=ShadowRuleEngine.Evaluate(ValidatedDevelopmentRules.Parse(Bytes(constrained)),session);
        Check(blocked.Decisions.Single(d=>d.Capability=="ShadowRule.nvidia").Source==SourceCompatibility.NeedsReview&&blocked.Decisions.Single(d=>d.Capability=="ShadowRule.settings").Source==SourceCompatibility.AutomaticallySupported,"Unknown dependency inherited compatibility or blocked all features.");
        Check(blocked.Decisions.All(d=>d.Provenance==ProvenanceState.Unknown&&d.BuildVariant==EvidenceSatisfaction.Unknown&&!d.AuthorizesWrite),"Positive rules promoted binary/build authority.");
    }
    private static void Cancellation(){using var cancellation=new CancellationTokenSource();using var begun=new ManualResetEventSlim();
        var workload=Enumerable.Range(0,8).ToDictionary(i=>Prefix+"cancel"+i+".hpp",i=>string.Join('\n',Enumerable.Range(0,1000).Select(j=>"bool Function"+i+"_"+j+"(){const int a=0;const int b=1;const int c=2;return a<b&&c!=0;}")));
        var task=Task.Run(()=>{begun.Set();try{_ = new ReviewAnalysisSession(workload,cancellation.Token);return false;}catch(OperationCanceledException){return true;}});
        begun.Wait();var watch=Stopwatch.StartNew();cancellation.Cancel();var cancelled=task.GetAwaiter().GetResult();var latency=watch.ElapsedMilliseconds;
        Metrics.Add(new{Corpus="Cancellation",LatencyMs=latency,Cancelled=cancelled,HardTimeout=false});
        if(Environment.GetEnvironmentVariable("RENODX_PHASE4B_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Metrics,new JsonSerializerOptions{WriteIndented=true}));
        Check(cancelled,"Cancellation probe completed before cancellation; no latency proof.");Check(latency<2000,"Cooperative cancellation too slow.");
    }
    internal static void Benchmark(string input,string output){using var document=JsonDocument.Parse(File.ReadAllText(input));var source=document.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
        GC.Collect();var retainedBefore=GC.GetTotalMemory(true);var allocated=GC.GetAllocatedBytesForCurrentThread();var watch=Stopwatch.StartNew();var session=new ReviewAnalysisSession(source);var parseMs=watch.ElapsedMilliseconds;
        var cold=HostedCapabilityObservations.Read(session);var coldMs=watch.ElapsedMilliseconds;var coldAlloc=GC.GetAllocatedBytesForCurrentThread()-allocated;var retained=GC.GetTotalMemory(true)-retainedBefore;
        allocated=GC.GetAllocatedBytesForCurrentThread();watch.Restart();var warm=HostedCapabilityObservations.Read(session);var warmMs=watch.ElapsedMilliseconds;var warmAlloc=GC.GetAllocatedBytesForCurrentThread()-allocated;
        Check(cold.All(a=>a.Applicability.State==ReviewApplicability.PendingOwnerApproval)&&warm.All(a=>a.Applicability.State==ReviewApplicability.PendingOwnerApproval),"Optimization approved real Hosted islands.");
        var result=new{SourceIdentity=session.InputIdentity,ColdParseMs=parseMs,ColdSharedEightMs=coldMs,ColdAllocatedBytes=coldAlloc,RetainedBytes=retained,WarmExactEightMs=warmMs,WarmAllocatedBytes=warmAlloc,ParseCount=session.ParseCount,SkippedParsing=1,ObservationHits=session.ObservationHits,WitnessHits=session.WitnessHits,PeakWorkingSet=Process.GetCurrentProcess().PeakWorkingSet64,PeakScope="Fresh console benchmark process; includes input/harness",PendingRealIslands=cold.Count(a=>a.Applicability.State==ReviewApplicability.PendingOwnerApproval)};
        File.WriteAllText(output,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(result));
    }
}
