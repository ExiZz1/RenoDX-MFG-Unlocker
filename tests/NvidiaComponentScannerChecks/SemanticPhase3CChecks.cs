using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RenoDXMfgUnlocker;

internal static class SemanticPhase3CChecks
{
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Converters={new JsonStringEnumConverter()}};
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase3c evidence levels distinguish assumptions owner review and open source effects",Levels);
        yield return("phase3c experimental documents cannot self-validate assumptions or execute rules",Documents);
        yield return("phase3c route isolation and dependency cycles are explicit",Routes);
        yield return("phase3c selective invalidation follows shared module helper dependencies",Invalidation);
        yield return("phase3c module predicates survive helpers names namespaces and Boolean rewrites",ModuleEquivalence);
        yield return("phase3c unknown module effects macros and predicates never become complete",ModuleNegatives);
        yield return("phase3c genuine helper change outside legacy fingerprint becomes Changed",Genuine);
        yield return("phase3c exact verified snapshot cache actually skips source analysis",Cache);
    }
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    private static IntegrationNode Node(string id,IntegrationEvidenceLevel level=IntegrationEvidenceLevel.AutomaticallyProven,bool closed=true,string[]? dependencies=null,string[]? assumptions=null,string route="D3D12.Hosted",string file="source.hpp")=>
        new(id,route,level,closed,dependencies??[],assumptions??[],[file],[],new string('A',64));
    private static ExperimentalIntegrationContract Contract(params IntegrationAssumption[] assumptions)=>new(1,"HostedStreamline",[new("D3D12.Hosted",["Root"],[]),new("Vulkan.Hosted",["Vulkan"],[])],assumptions,[],[],[],["Recheck all source predicates"]);
    private static void Levels(){
        var assumption=new IntegrationAssumption("sdk","Streamline.API2","slInit documented API ABI only",["D3D12.Hosted"],true,["controlled API specification fixture"]);var c=Contract(assumption);
        Check(VerifiedIntegrationContracts.Evaluate(c,[Node("Root")],"D3D12.Hosted").Level==IntegrationEvidenceLevel.AutomaticallyProven,"Auto projection missing.");
        Check(VerifiedIntegrationContracts.Evaluate(c,[Node("Root",IntegrationEvidenceLevel.VerifiedUnderAssumptions,assumptions:["sdk"])],"D3D12.Hosted").Level==IntegrationEvidenceLevel.VerifiedUnderAssumptions,"Assumptions collapsed to Auto.");
        Check(VerifiedIntegrationContracts.Evaluate(c,[Node("Root",IntegrationEvidenceLevel.OwnerReviewed)],"D3D12.Hosted").Level==IntegrationEvidenceLevel.OwnerReviewed,"Owner review became Auto.");
        Check(VerifiedIntegrationContracts.Evaluate(c,[Node("Root",IntegrationEvidenceLevel.VerifiedUnderAssumptions,false,assumptions:["sdk"])],"D3D12.Hosted").Level==IntegrationEvidenceLevel.Incomplete,"Assumption concealed open source effects.");
        Check(!VerifiedIntegrationContracts.Evaluate(c,[Node("Root")],"D3D12.Hosted").AuthorizesWrite,"Shadow authorized writes.");
        var oldNodes=new[]{Node("Root",IntegrationEvidenceLevel.VerifiedUnderAssumptions,assumptions:["sdk"])};var previous=VerifiedIntegrationContracts.Evaluate(c,oldNodes,"D3D12.Hosted");
        Check(VerifiedIntegrationContracts.AssumptionsRemainApplicable(previous,previous,oldNodes,oldNodes),"Unchanged bounded assumptions not reusable after fresh proof.");
        var changedNodes=new[]{oldNodes[0] with{SemanticIdentity=new string('B',64)}};var fresh=VerifiedIntegrationContracts.Evaluate(c,changedNodes,"D3D12.Hosted");
        Check(!VerifiedIntegrationContracts.AssumptionsRemainApplicable(previous,fresh,oldNodes,changedNodes),"Owner assumption scope followed changed source predicates automatically.");
    }
    private static void Documents(){var c=Contract(new IntegrationAssumption("sdk","Streamline.API2","bounded API behavior",["D3D12.Hosted"],true,["fixture"]));
        var parsed=VerifiedIntegrationContracts.Parse(JsonSerializer.SerializeToUtf8Bytes(c));Check(!parsed.Assumptions[0].Validated,"Unsigned data approved itself.");
        foreach(var bytes in new[]{Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c).Replace("\"Schema\":1","\"Schema\":1,\"Execute\":\"evil\"")),JsonSerializer.SerializeToUtf8Bytes(c with{Assumptions=[c.Assumptions[0] with{ExternalApi="AllUnknownSourceBehavior"}]}),new byte[65537]}){
            var rejected=false;try{VerifiedIntegrationContracts.Parse(bytes);}catch(Exception e)when(e is System.Text.Json.JsonException or InvalidDataException){rejected=true;}Check(rejected,"Unsafe rule shape accepted.");}
    }
    private static void Routes(){var c=Contract();
        var nodes=new[]{Node("Root"),Node("Vulkan",IntegrationEvidenceLevel.Unknown,false,route:"Vulkan.Hosted")};
        Check(VerifiedIntegrationContracts.Evaluate(c,nodes,"D3D12.Hosted").Level==IntegrationEvidenceLevel.AutomaticallyProven,"Independent Vulkan blocked synthetic closed D3D12 graph.");
        Check(VerifiedIntegrationContracts.Evaluate(c,[Node("Root",dependencies:["Vulkan"]),nodes[1]],"D3D12.Hosted").Level==IntegrationEvidenceLevel.Incomplete,"Unproved cross-route independence ignored.");
        Check(VerifiedIntegrationContracts.Evaluate(c,[Node("Root",dependencies:["Root"])],"D3D12.Hosted").Level==IntegrationEvidenceLevel.Contradictory,"Cycle hidden.");
    }
    private static void Invalidation(){var nodes=new[]{Node("Guard",route:"Shared",file:"owned-helper.hpp"),Node("Loader",dependencies:["Guard"]),Node("Root",dependencies:["Loader"]),Node("Unrelated",file:"independent.hpp")};
        Check(VerifiedIntegrationContracts.Invalidated(nodes,new HashSet<string>{"owned-helper.hpp"}).SequenceEqual(new[]{"Guard","Loader","Root"}),"Dependent evidence survived helper change.");
        Check(VerifiedIntegrationContracts.Invalidated(nodes,new HashSet<string>{"localization.inl"}).Length==0,"Independent file invalidated graph.");}
    private const string Module="bool Inspect(){return GetModuleHandleW(L\"sl.interposer.dll\")!=nullptr && GetModuleHandleW(L\"sl.common.dll\")!=nullptr;}";
    private static ModulePredicateProof[] Predicates(string code){var index=new CppContractIndex(new Dictionary<string,string>{{"moved/anything.hpp",code}},new ContractBudget(default));return ModuleObservationSemantics.Read(index);}
    private static void ModuleEquivalence(){var reference=Predicates(Module).Single().Identity;
        foreach(var text in new[]{"// arbitrary\nnamespace moved {"+Module.Replace("Inspect","Renamed")+"}",Module.Replace("!=nullptr &&","!=nullptr &&\n"),Module.Replace("Inspect","Helper")+" bool Inspect(){return Helper();}","bool Other(){return !(GetModuleHandleW(L\"sl.interposer.dll\")==nullptr || GetModuleHandleW(L\"sl.common.dll\")==nullptr);}","class Renamed {static bool Observe(){const auto a=GetModuleHandleW(L\"sl.interposer.dll\");const auto b=GetModuleHandleW(L\"sl.common.dll\");return a!=nullptr&&b!=nullptr;}};"})
            Check(Predicates(text).Any(p=>p.Identity==reference),"Supported module-expression refactor lost proof.");
        var index=new CppContractIndex(new Dictionary<string,string>{{"one.hpp",Module.Replace("Inspect","Helper")},{"elsewhere/two.hpp","bool Entry(){return Helper();}"}},new ContractBudget(default));
        Check(ModuleObservationSemantics.Read(index).Any(p=>p.Identity==reference&&p.Sources.Length==2),"Moved helper dependency not recognized.");
    }
    private static void ModuleNegatives(){var reference=Predicates(Module).Single().Identity;
        Check(Predicates(Module.Replace("&&","||")).All(p=>p.Identity!=reference),"Changed predicate matched.");
        foreach(var text in new[]{Module.Replace("return","UnknownEffect();return"),"#define GetModuleHandleW Evil\n"+Module,"#if UNKNOWN\n"+Module+"\n#endif"})Check(Predicates(text).Length==0,"Opaque source effect became proven.");}
    private static void Genuine(){var source=Rc2HostedChecks.ContractSource("1.10.1");var a=VerifiedIntegrationContracts.FromAnalysis(AdaptiveSemanticAnalyzer.Analyze(source.Files));
        Check(a.Nodes.Single(n=>n.Id=="Shared.ModulePredicateObservation").Level==IntegrationEvidenceLevel.AutomaticallyProven,"Genuine expression not recognized.");
        var files=source.Files.ToDictionary(p=>p.Key,p=>p.Value);var path=MfgUpstreamSettingsAnalyzer.Prefix+"sl_module.hpp";files[path]=files[path].Replace("!= nullptr && GetModuleHandleW","!= nullptr || GetModuleHandleW");
        var changed=VerifiedIntegrationContracts.FromAnalysis(AdaptiveSemanticAnalyzer.Analyze(files));
        Check(changed.Routes.Single(r=>r.Route=="D3D12.Hosted").Level==IntegrationEvidenceLevel.Changed,"Critical external helper change not propagated.");
        Check(FrameGenerationContract.Review(MfgUpstreamSettingsAnalyzer.Analyze(source with{Files=files}),"1.10.1") is not null,"Legacy comparison no longer demonstrates nine-file scope.");
    }
    private static EvidenceSnapshot Snapshot(){var text=Module;var bytes=Encoding.UTF8.GetBytes(text);return new(1,new(EvidencePolicy.Repository,"9.0.0","9.0.0",1,2,"synthetic.addon64",EvidencePolicy.AssetUrl("9.0.0","synthetic.addon64"),new(new string('A',64),4096,"9.0.0.0","Amd64","NotChecked"),new string('b',40),new string('c',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),[new(MfgUpstreamSettingsAnalyzer.Prefix+"module.hpp",EvidencePolicy.GitBlob(bytes),EvidencePolicy.Id(bytes),text)]);}
    private static void Cache(){var root=Path.Combine(Path.GetTempPath(),"RenoDX-Phase3C",Guid.NewGuid().ToString("N"));try{
        var store=new AdaptiveEvidenceStore(root);var id=store.Put(Snapshot());var first=IntegrationProofCache.Evaluate(store,id);var second=IntegrationProofCache.Evaluate(store,id);
        Check(!first.ExactSnapshotHit&&second.ExactSnapshotHit&&second.SkippedSourceAnalysis&&!second.Report.AuthorizesWrite,"Cache did not skip actual source analysis.");
        if(Environment.GetEnvironmentVariable("RENODX_PHASE3C_CACHE_METRICS") is {} output)File.WriteAllText(output,JsonSerializer.Serialize(new{MissMilliseconds=first.ElapsedMilliseconds,HitMilliseconds=second.ElapsedMilliseconds,TrueAnalysisCacheHits=1,AnalysisCallsSkipped=1,ReceiptRebinds=0},Json));
    }finally{if(Directory.Exists(root))Directory.Delete(root,true);}}
    internal static void Case(string input,string output){using var doc=JsonDocument.Parse(File.ReadAllText(input));var files=doc.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
        GC.Collect();var before=GC.GetTotalMemory(true);var analysis=AdaptiveSemanticAnalyzer.Analyze(files);var report=VerifiedIntegrationContracts.FromAnalysis(analysis);var after=GC.GetTotalMemory(true);
        File.WriteAllText(output,JsonSerializer.Serialize(new{Analysis=analysis,Integration=report,RetainedDelta=after-before},Json));}
    internal static async Task Holdout(string tag,string outputDirectory){
        var freeze=Path.Combine(outputDirectory,"FREEZE.json");if(!File.Exists(freeze))throw new InvalidOperationException("Freeze required before holdout access.");
        var first=Path.Combine(outputDirectory,"holdout-first-evaluation.json");if(File.Exists(first))throw new InvalidOperationException("First holdout result is immutable; use a separately labelled regression run.");
        object result;
        try{using var client=new MfgUpstreamSettingsClient();var source=await client.FetchAsync(tag);var input=Path.Combine(outputDirectory,"holdout-source.case.json");
            using(var stream=new FileStream(input,FileMode.CreateNew))JsonSerializer.Serialize(stream,new{tag=source.Tag,commit=source.Commit,files=source.Files});
            var analysis=AdaptiveSemanticAnalyzer.Analyze(source.Files);var report=VerifiedIntegrationContracts.FromAnalysis(analysis);
            var training=Path.Combine(outputDirectory,"../phase3/training/1.10.1.case.json");using var baseline=JsonDocument.Parse(File.ReadAllText(training));
            var previous=baseline.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
            report=VerifiedIntegrationContracts.Compare(VerifiedIntegrationContracts.FromAnalysis(AdaptiveSemanticAnalyzer.Analyze(previous)),report);
            result=new{Tag=source.Tag,Commit=source.Commit,SourceOnlyNotBinaryAttested=true,Analysis=analysis,Integration=report,AutomaticallyProven=report.Routes.Count(r=>r.Level==IntegrationEvidenceLevel.AutomaticallyProven),VerifiedUnderAssumptions=report.Routes.Count(r=>r.Level==IntegrationEvidenceLevel.VerifiedUnderAssumptions),Changed=report.Routes.Count(r=>r.Level==IntegrationEvidenceLevel.Changed),Unknown=report.Routes.Count(r=>r.Level==IntegrationEvidenceLevel.Unknown),Incomplete=report.Routes.Count(r=>r.Level==IntegrationEvidenceLevel.Incomplete)};
        }catch(Exception e){result=new{Tag=tag,Error=e.GetType().Name,Message=e.Message,AutomaticallyProven=0,VerifiedUnderAssumptions=0,Changed=0,Unknown=1,Incomplete=0};}
        using(var stream=new FileStream(first,FileMode.CreateNew))JsonSerializer.Serialize(stream,result,Json);
        Console.WriteLine("Immutable first holdout result saved: "+first);
    }
}
