using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RenoDXMfgUnlocker;

internal enum IntegrationEvidenceLevel { AutomaticallyProven, VerifiedUnderAssumptions, OwnerReviewed, Incomplete, Changed, Unknown, Contradictory }
internal sealed record IntegrationAssumption(string Id,string ExternalApi,string Boundary,string[] Routes,bool Validated,string[] Evidence);
internal sealed record IntegrationNode(string Id,string Route,IntegrationEvidenceLevel Level,bool SourceClosureComplete,
    string[] Dependencies,string[] Assumptions,string[] SourceMembers,string[] Reasons,string SemanticIdentity);
internal sealed record IntegrationRoute(string Id,string[] RequiredNodes,string[] Exclusions);
internal sealed record ExperimentalIntegrationContract(int Schema,string Capability,IntegrationRoute[] Routes,
    IntegrationAssumption[] Assumptions,string[] ReviewedPredicates,string[] LoaderRequirements,string[] BuildRestrictions,string[] RevalidationRules);
internal sealed record IntegrationRouteDecision(string Route,IntegrationEvidenceLevel Level,string[] Reasons,string[] Nodes,string[] Assumptions)
{internal bool AuthorizesWrite=>false;}
internal sealed record VerifiedIntegrationReport(string Analyzer,string InputIdentity,string SourceContext,string BinaryBuild,
    string RuntimeReadiness,IntegrationNode[] Nodes,IntegrationRouteDecision[] Routes)
{internal bool AuthorizesWrite=>false;}

/// <summary>Experimental declarative proof composition. No executable rules, production permission or trust registration.</summary>
internal static class VerifiedIntegrationContracts
{
    internal const string Analyzer="verified-integration-contract-v1";
    private static readonly JsonSerializerOptions Json=new(){MaxDepth=16,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    private static readonly HashSet<string> ExternalApis=["Win32.ProfileRead","Win32.ModuleObservation","Cxx.StandardLibrary","Streamline.API2","DXGI.D3D12","ReShade.Events"];
    internal static ExperimentalIntegrationContract Parse(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length>65536)throw new InvalidDataException("Contract size limit.");
        using(var document=JsonDocument.Parse(bytes.ToArray(),new JsonDocumentOptions{MaxDepth=16}))RejectDuplicateProperties(document.RootElement);
        var c=JsonSerializer.Deserialize<ExperimentalIntegrationContract>(bytes,Json)??throw new InvalidDataException("Empty contract.");
        if(c.Schema!=1||c.Capability!="HostedStreamline"||c.Routes is not{Length:>0 and <=4}||c.Assumptions is not{Length:<=16}
            ||c.ReviewedPredicates is not{Length:<=64}||c.LoaderRequirements is not{Length:<=64}||c.BuildRestrictions is not{Length:<=32}||c.RevalidationRules is not{Length:>0 and <=32})throw new InvalidDataException("Invalid contract schema.");
        if(c.Routes.Any(r=>r is null)||c.Assumptions.Any(a=>a is null)||c.Routes.Select(r=>r.Id).Distinct().Count()!=c.Routes.Length||c.Assumptions.Select(a=>a.Id).Distinct().Count()!=c.Assumptions.Length)throw new InvalidDataException("Duplicate or null contract identity.");
        foreach(var r in c.Routes)if(r.Id is not("D3D12.Hosted" or "Vulkan.Hosted")||r.RequiredNodes is not{Length:>0 and <=64}||r.Exclusions is not{Length:<=32}
            ||r.RequiredNodes.Any(s=>!Identifier(s)))throw new InvalidDataException("Unknown route or unbounded nodes.");
        foreach(var a in c.Assumptions)if(!Identifier(a.Id)||!ExternalApis.Contains(a.ExternalApi)||string.IsNullOrWhiteSpace(a.Boundary)||a.Boundary.Length>1024
            ||a.Routes is not{Length:>0 and <=4}||a.Routes.Any(r=>!c.Routes.Any(route=>route.Id==r))||a.Evidence is not{Length:>0 and <=16})throw new InvalidDataException("Unbounded or source-owned assumption.");
        foreach(var value in c.ReviewedPredicates.Concat(c.LoaderRequirements).Concat(c.BuildRestrictions).Concat(c.RevalidationRules).Concat(c.Routes.SelectMany(r=>r.Exclusions)).Concat(c.Assumptions.SelectMany(a=>a.Evidence)))
            if(value is null||value.Length>2048||value.Any(char.IsControl))throw new InvalidDataException("Invalid declarative value.");
        // An unsigned experimental document is data, not evidence validating its own assertions.
        return c with{Assumptions=c.Assumptions.Select(a=>a with{Validated=false}).ToArray()};
    }
    private static bool Identifier(string s)=>s is{Length:>0 and <=120}&&s.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '_' or '-');
    private static void RejectDuplicateProperties(JsonElement element){
        if(element.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in element.EnumerateObject()){if(!seen.Add(p.Name))throw new InvalidDataException("Duplicate contract property.");RejectDuplicateProperties(p.Value);}}
        else if(element.ValueKind==JsonValueKind.Array)foreach(var child in element.EnumerateArray())RejectDuplicateProperties(child);
    }
    internal static IntegrationRouteDecision Evaluate(ExperimentalIntegrationContract contract,IntegrationNode[] nodes,string route)
    {
        var definition=contract.Routes.SingleOrDefault(r=>r.Id==route)??throw new InvalidDataException("Unknown route.");
        if(nodes.Length>128||nodes.Any(n=>n is null||!Enum.IsDefined(n.Level)||n.Dependencies is not{Length:<=64}||n.Assumptions is not{Length:<=16}||n.SourceMembers is not{Length:<=128}||n.Reasons is not{Length:<=128})
            ||nodes.Select(n=>n.Id).Distinct().Count()!=nodes.Length)throw new InvalidDataException("Invalid obligation graph.");
        var all=nodes.ToDictionary(n=>n.Id,StringComparer.Ordinal);var visited=new HashSet<string>();var active=new HashSet<string>();var reasons=new List<string>();var assumptions=new HashSet<string>();
        bool changed=false,contradictory=false,incomplete=false,unknown=false,ownerOnly=false;
        void Visit(string id){
            if(active.Contains(id)){contradictory=true;reasons.Add("DependencyCycle:"+id);return;}if(!visited.Add(id))return;
            if(!all.TryGetValue(id,out var n)){unknown=true;reasons.Add("MissingObligation:"+id);return;}
            active.Add(id);
            if(n.Level is IntegrationEvidenceLevel.AutomaticallyProven or IntegrationEvidenceLevel.VerifiedUnderAssumptions or IntegrationEvidenceLevel.OwnerReviewed)
                if(n.SourceMembers.Length==0||!EvidencePolicy.Hash(n.SemanticIdentity)){incomplete=true;reasons.Add("SourceEvidenceAbsent:"+id);}
            if(n.Route!=route&&n.Route!="Shared"){incomplete=true;reasons.Add("RouteIsolationNotProven:"+id);}
            if(!n.SourceClosureComplete){incomplete=true;reasons.Add("SourceClosureOpen:"+id);}
            switch(n.Level){case IntegrationEvidenceLevel.Changed:changed=true;break;case IntegrationEvidenceLevel.Contradictory:contradictory=true;break;case IntegrationEvidenceLevel.Incomplete:incomplete=true;break;case IntegrationEvidenceLevel.Unknown:unknown=true;break;case IntegrationEvidenceLevel.OwnerReviewed:ownerOnly=true;break;}
            if(n.Level==IntegrationEvidenceLevel.VerifiedUnderAssumptions&&n.Assumptions.Length==0){incomplete=true;reasons.Add("AssumptionsAbsent:"+id);}
            foreach(var assumption in n.Assumptions){
                var a=contract.Assumptions.SingleOrDefault(a=>a.Id==assumption);
                if(a is null||!a.Validated||!ExternalApis.Contains(a.ExternalApi)||!a.Routes.Contains(route)||a.Evidence.Length==0){incomplete=true;reasons.Add("UnvalidatedExternalAssumption:"+assumption);}else assumptions.Add(assumption);
            }
            foreach(var dependency in n.Dependencies)Visit(dependency);active.Remove(id);
        }
        foreach(var id in definition.RequiredNodes)Visit(id);
        var level=contradictory?IntegrationEvidenceLevel.Contradictory:changed?IntegrationEvidenceLevel.Changed:incomplete?IntegrationEvidenceLevel.Incomplete:unknown?IntegrationEvidenceLevel.Unknown:ownerOnly?IntegrationEvidenceLevel.OwnerReviewed:assumptions.Count>0?IntegrationEvidenceLevel.VerifiedUnderAssumptions:IntegrationEvidenceLevel.AutomaticallyProven;
        return new(route,level,reasons.Distinct().Order(StringComparer.Ordinal).ToArray(),visited.Order(StringComparer.Ordinal).ToArray(),assumptions.Order(StringComparer.Ordinal).ToArray());
    }
    internal static string[] Invalidated(IntegrationNode[] nodes,IReadOnlySet<string> changedMembers)
    {
        var affected=nodes.Where(n=>n.SourceMembers.Any(changedMembers.Contains)).Select(n=>n.Id).ToHashSet(StringComparer.Ordinal);
        bool added;do{added=false;foreach(var n in nodes)if(n.Dependencies.Any(affected.Contains)&&affected.Add(n.Id))added=true;}while(added);
        return affected.Order(StringComparer.Ordinal).ToArray();
    }
    internal static bool AssumptionsRemainApplicable(IntegrationRouteDecision previous,IntegrationRouteDecision fresh,IntegrationNode[] previousNodes,IntegrationNode[] freshNodes)=>
        previous.Route==fresh.Route&&fresh.Level is IntegrationEvidenceLevel.AutomaticallyProven or IntegrationEvidenceLevel.VerifiedUnderAssumptions
        &&previous.Assumptions.All(fresh.Assumptions.Contains)&&previous.Nodes.SequenceEqual(fresh.Nodes)
        &&fresh.Nodes.All(id=>freshNodes.Single(n=>n.Id==id).SourceClosureComplete&&previousNodes.Single(n=>n.Id==id).SemanticIdentity==freshNodes.Single(n=>n.Id==id).SemanticIdentity);
    internal static VerifiedIntegrationReport Compare(VerifiedIntegrationReport previous,VerifiedIntegrationReport current)
    {
        var nodes=current.Nodes.Select(n=>{
            var old=previous.Nodes.SingleOrDefault(p=>p.Id==n.Id);
            return old is not null&&old.Level==IntegrationEvidenceLevel.AutomaticallyProven&&n.Level==IntegrationEvidenceLevel.AutomaticallyProven&&old.SemanticIdentity!=n.SemanticIdentity
                ?n with{Level=IntegrationEvidenceLevel.Changed,Reasons=[..n.Reasons,"ConfirmedScopedSemanticPropertyChanged"]}:n;
        }).ToArray();var contract=Template();return current with{Nodes=nodes,Routes=contract.Routes.Select(r=>Evaluate(contract,nodes,r.Id)).ToArray()};
    }
    internal static VerifiedIntegrationReport FromAnalysis(SemanticAnalysis analysis)
    {
        var nodes=new List<IntegrationNode>();
        foreach(var o in analysis.HostedObligations?.Obligations??[]){
            if(o.Id=="Hosted.Vulkan"||o.Id=="Hosted.SourceBuildVariant")continue;
            var closed=o.Verdict==ObligationVerdict.Proven&&o.PendingAssumptions.Length==0&&o.Unresolved.Length==0&&o.Sources.Length>0;
            var dependencies=o.Dependencies.Concat(o.Id switch{"Hosted.Loader" or "Hosted.Hooks"=>new[]{"D3D12.ModuleOwnership"},"Hosted.Initialization"=>new[]{"Hosted.Loader"},"Hosted.RuntimeInputs"=>new[]{"Hosted.Hooks"},"Hosted.Migration"=>new[]{"Shared.MigrationOperation"},_=>Array.Empty<string>()}).Distinct().ToArray();
            nodes.Add(new(o.Id,"D3D12.Hosted",closed?IntegrationEvidenceLevel.AutomaticallyProven:o.Verdict==ObligationVerdict.Contradictory?IntegrationEvidenceLevel.Contradictory:o.Verdict==ObligationVerdict.Changed?IntegrationEvidenceLevel.Changed:o.Verdict==ObligationVerdict.Unknown?IntegrationEvidenceLevel.Unknown:IntegrationEvidenceLevel.Incomplete,
                closed,dependencies,[],o.Sources.Select(s=>s.File).Distinct().ToArray(),o.Unresolved.Concat(o.PendingAssumptions).ToArray(),EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(o.Facts))));
        }
        var migration=(analysis.ConfigOperations??[]).Where(o=>o.Attempts.Any(w=>w.Section=="DLSSG"&&w.Key=="AddFrameGeneration")).ToArray();
        nodes.Add(new("Shared.MigrationOperation","Shared",migration.Length==1&&migration[0].Complete?IntegrationEvidenceLevel.AutomaticallyProven:IntegrationEvidenceLevel.Unknown,migration.Length==1&&migration[0].Complete,
            [],[],migration.Select(o=>o.Source.File).Distinct().ToArray(),["Scope: finite conditional write attempts; entry/path/write success remains separate"],migration.Length==1?migration[0].Identity:""));
        var observed=(analysis.ModulePredicates??[]).Where(p=>p.Complete&&p.Modules.Order(StringComparer.Ordinal).SequenceEqual(new[]{"sl.common.dll","sl.interposer.dll"})).ToArray();
        var observationLevel=observed.Length==0?IntegrationEvidenceLevel.Unknown:observed.Any(p=>p.Truth!="0001"||!p.ObservationOrder.SequenceEqual(new[]{"sl.interposer.dll","sl.common.dll"}))?IntegrationEvidenceLevel.Changed:IntegrationEvidenceLevel.AutomaticallyProven;
        nodes.Add(new("Shared.ModulePredicateObservation","Shared",observationLevel,observed.Length>0,[],[],observed.SelectMany(p=>p.Sources).Select(s=>s.File).Distinct().ToArray(),
            ["Scoped API-result expression; call-site/module lifetime ownership is separate"],string.Join("|",observed.Select(p=>p.Identity).Distinct().Order(StringComparer.Ordinal))));
        nodes.Add(new("D3D12.ModuleOwnership","D3D12.Hosted",IntegrationEvidenceLevel.Incomplete,false,["Shared.ModulePredicateObservation"],[],observed.SelectMany(p=>p.Sources).Select(s=>s.File).Distinct().ToArray(),["RecordedHostHandleAtomicStateRehookAndLoaderCallSiteClosureOpen"],""));
        nodes.Add(new("D3D12.RouteIsolation","D3D12.Hosted",IntegrationEvidenceLevel.Incomplete,false,["D3D12.ModuleOwnership"],[],[],["VulkanSharedModuleCallbackIndependenceNotProven"],""));
        nodes.Add(new("D3D12.SourceConditions","D3D12.Hosted",IntegrationEvidenceLevel.Unknown,false,[],[],[],["SelectedSourceCompileDefinesAndHeaderBindingsNotVerified"],""));
        nodes.Add(new("Vulkan.Contract","Vulkan.Hosted",IntegrationEvidenceLevel.Incomplete,false,["Shared.ModulePredicateObservation","Shared.MigrationOperation"],[],[],["SeparateExperimentalRouteRequiresOwnClosure"],""));
        if(nodes.All(n=>n.Id!="Hosted.Migration"))nodes.Add(new("Hosted.Migration","D3D12.Hosted",IntegrationEvidenceLevel.Unknown,false,[],[],[],["AnalysisUnavailable"],""));
        var contract=Template();
        return new(Analyzer,analysis.InputIdentity,"Selected source conditions: Unknown","Binary build attestation: Unknown","Runtime readiness/activity: NotObserved",nodes.ToArray(),contract.Routes.Select(r=>Evaluate(contract,nodes.ToArray(),r.Id)).ToArray());
    }
    internal static ExperimentalIntegrationContract Template()=>new(1,"HostedStreamline",
        [new("D3D12.Hosted",["Hosted.Migration","Hosted.BackendMapping","Hosted.XmxMapping","Hosted.Loader","Hosted.D3D12","Hosted.RuntimeInputs","Hosted.Initialization","Hosted.Hooks","Hosted.HdrAndFormats","Hosted.Restart","D3D12.SourceConditions","D3D12.RouteIsolation"],["Vulkan requires its own contract","No binary attestation or live FG claim"]),new("Vulkan.Hosted",["Vulkan.Contract"],["Experimental route"])],[],[],[],["Source conditions and binary build evidence are independent"],["Re-evaluate source obligations on every snapshot","Owner review cannot close unknown source effects","No filesystem or execution authority"]);
}
