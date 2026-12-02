using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal enum ObligationVerdict { Proven, Changed, Incomplete, Unknown, Contradictory, NotApplicable }
internal sealed record SemanticSourceWitness(string File,ContractSpan Start,ContractSpan End,string MemberSha256,
    string RegionSha256,string TokenIdentity,string Role);
internal sealed record SemanticObligation(string Id,bool Critical,ObligationVerdict Verdict,string Scope,string[] Facts,
    string[] Dependencies,string[] Unresolved,string[] PendingAssumptions,SemanticSourceWitness[] Sources,string Recognizer);
internal sealed record HostedObligationReport(string SourceBuildVariant,SemanticObligation[] Obligations)
{
    internal bool CompleteSourceContract {
        get {
            if(SourceBuildVariant.StartsWith("Unknown",StringComparison.Ordinal)||!Obligations.Any(o=>o.Critical)||Obligations.Select(o=>o.Id).Distinct().Count()!=Obligations.Length)return false;
            var all=Obligations.ToDictionary(o=>o.Id,StringComparer.Ordinal);var visiting=new HashSet<string>(StringComparer.Ordinal);
            bool Closed(string id){
                if(!all.TryGetValue(id,out var o)||!visiting.Add(id))return false;
                var valid=o.Verdict is ObligationVerdict.Proven or ObligationVerdict.NotApplicable&&o.Unresolved.Length==0&&o.PendingAssumptions.Length==0
                    &&o.Recognizer==HostedSemanticObligations.Recognizer&&o.Sources.Length>0&&o.Sources.All(s=>EvidencePolicy.Hash(s.MemberSha256)&&EvidencePolicy.Hash(s.RegionSha256)&&EvidencePolicy.Hash(s.TokenIdentity))
                    &&o.Dependencies.All(Closed);visiting.Remove(id);return valid;
            }
            return Obligations.Where(o=>o.Critical).All(o=>Closed(o.Id));
        }
    }
    internal bool AuthorizesWrite=>false;
}

internal static class SemanticWitnesses
{
    internal static SemanticSourceWitness Region(CppContractIndex index,ContractSpan start,ContractSpan end,string role)
    {
        var text=index.Texts[start.File];
        static int Offset(string text,ContractSpan p){var at=0;for(var line=1;line<p.Line;line++){at=text.IndexOf('\n',at);if(at<0)throw new System.IO.InvalidDataException("Invalid proof source span.");at++;}return at+p.Column-1;}
        var begin=Offset(text,start);var stop=Offset(text,end)+end.Length;
        if(end.File!=start.File||begin<0||stop<begin||stop>text.Length)throw new System.IO.InvalidDataException("Invalid proof source extent.");
        var tokens=index.Documents.TryGetValue(start.File,out var document)?document.Where(t=>Before(start,t.Source)&&Before(t.Source,end)).Select(t=>new{t.Text,t.Literal,t.Conditions}):null;
        return new(start.File,start,end,EvidencePolicy.Id(Encoding.UTF8.GetBytes(text)),EvidencePolicy.Id(Encoding.UTF8.GetBytes(text[begin..stop])),
            tokens is null?EvidencePolicy.Id(Encoding.UTF8.GetBytes(text[begin..stop])):EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(tokens)),role);
    }
    internal static SemanticSourceWitness Function(CppContractIndex index,CppBlock block)=>Region(index,block.Header.FirstOrDefault()?.Source??block.Source,block.End??block.Body.LastOrDefault()?.Source??block.Source,"FunctionDefinition");
    internal static bool Before(ContractSpan a,ContractSpan b)=>a.Line<b.Line||a.Line==b.Line&&a.Column<=b.Column;
}

/// <summary>Explicit critical-obligation ledger. Partial witnesses cannot silently become a whole Hosted proof.</summary>
internal static class HostedSemanticObligations
{
    internal const string Recognizer="hosted-obligation-ledger-v1";
    internal static HostedObligationReport Read(CppContractIndex index,SemanticSetting[] settings,SemanticReader[] readers,
        SemanticDependency[] catalogs,ConfigOperationProof[] operations)
    {
        var result=new List<SemanticObligation>();
        ContractSpan End(ContractSpan start)=>index.Calls.FirstOrDefault(c=>c.Source==start)?.End
            ??operations.FirstOrDefault(o=>o.Source==start)?.End
            ??settings.FirstOrDefault(s=>s.Sources.FirstOrDefault()==start)?.DeclarationEnd??start;
        SemanticSourceWitness[] Points(IEnumerable<ContractSpan> sources)=>sources.Distinct().Where(s=>index.Texts.ContainsKey(s.File)).Take(64).Select(s=>SemanticWitnesses.Region(index,s,End(s),"StructuralFact")).ToArray();
        void Add(string id,bool critical,ObligationVerdict verdict,string scope,string[] facts,string[] dependencies,string[] unresolved,string[] assumptions,IEnumerable<ContractSpan> sites)=>
            result.Add(new(id,critical,verdict,scope,facts,dependencies,unresolved,assumptions,Points(sites),Recognizer));
        var flag=settings.Where(s=>s.File=="MFGAdaUnlock.ini"&&s.Section=="DLSSG"&&s.Key=="AddFrameGeneration").ToArray();
        var declaration=flag.Length==1&&flag[0].Type=="Boolean"&&flag[0].Default=="0"&&flag[0].BuildConditions.Length==0
            &&!flag[0].Unresolved.Any(e=>e is "FrameworkFileUnresolved" or "DefaultUnresolved" or "OptionFieldTypesUnresolved" or "RangeUnresolved" or "InvalidEnumDefaultOrMapping" or "DefaultOutsideRange" or "DefinitionBuildConditionUnresolved" or "AmbiguousDuplicateDefinition")
            &&flag[0].Choices.Select(c=>c.Value).Order().SequenceEqual(new[]{"0","1"});
        Add("Hosted.ParameterDeclaration",false,declaration?ObligationVerdict.Proven:ObligationVerdict.Incomplete,"DeclaredMetadataOnly",
            declaration?["MFGAdaUnlock.ini|DLSSG|AddFrameGeneration","Boolean choices 0/1","Declared fallback 0"]:[],[],declaration?[]:["BooleanDeclarationNotFullyRecognized"],[],flag.SelectMany(s=>s.Sources));
        var sites=readers.Where(r=>r.File=="MFGAdaUnlock.ini"&&r.Section=="DLSSG"&&r.Key=="AddFrameGeneration").ToArray();
        var defaults=sites.Select(r=>r.Default??"?").Distinct().Order(StringComparer.Ordinal).ToArray();
        Add("Hosted.ReaderDefaults",false,defaults.Contains("-1")&&defaults.Contains("0")?ObligationVerdict.Proven:ObligationVerdict.Incomplete,
            "ObservedReaderArgumentsOnly",defaults.Select(d=>"Reader fallback="+d).ToArray(),["Hosted.ParameterDeclaration"],[],[],sites.Select(r=>r.Source));
        var migration=operations.Where(o=>o.Attempts.Any(a=>a.Section=="DLSSG"&&a.Key=="AddFrameGeneration")).ToArray();
        Add("Hosted.MigrationOperationSlice",false,migration.Length==1&&migration[0].Complete?ObligationVerdict.Proven:ObligationVerdict.Incomplete,
            "ConditionalProfileWriteAttemptsUnderDeclaredReadModel",migration.Where(o=>o.Complete).Select(o=>"Typed partition identity="+o.Identity).ToArray(),["Hosted.ReaderDefaults"],
            migration.SelectMany(o=>o.Unresolved).ToArray(),["Logical path/entry context not proved by operation slice"],migration.Select(o=>o.Source));
        Add("Hosted.Migration",true,ObligationVerdict.Incomplete,"WholeStartupMigration",[],["Hosted.MigrationOperationSlice"],
            ["DLL_PROCESS_ATTACHAndPathResolverClosureNotProven","PriorAndSubsequentStartupEffectsNotProven","FailureAndPartialWriteBehaviorNotFullyModeled"],[],sites.Select(r=>r.Source));
        foreach(var (id,key) in new[]{("Hosted.BackendMapping","Selected"),("Hosted.XmxMapping","XmxGenerator")}){
            var matched=readers.Where(r=>r.Key==key).ToArray();Add(id,true,matched.Length>0?ObligationVerdict.Incomplete:ObligationVerdict.Unknown,"ReaderAndDecoderClosure",
                matched.Select(r=>(r.File??"?")+"|"+(r.Section??"?")+"|"+r.Key+" fallback="+r.Default).Distinct().ToArray(),[],
                ["DecoderAliasesEffectiveBackendAndCompoundWriterEffectsNotFullyProven"],[],matched.Select(r=>r.Source));
        }
        var packages=catalogs.Where(c=>c.Kind=="NvidiaStreamline").ToArray();
        Add("Hosted.PackageMetadata",false,packages.Length==1&&packages[0].Valid?ObligationVerdict.Proven:packages.Any(c=>!c.Valid)?ObligationVerdict.Contradictory:ObligationVerdict.Unknown,
            "OfficialCatalogMetadataOnly",packages.Select(p=>p.PackageSource+"|"+p.SdkTag+"|"+p.Destination+"|"+p.Identity).ToArray(),[],[],[],packages.Select(p=>p.Source));
        var loaders=index.Calls.Where(c=>c.Name is "LoadLibraryW" or "LoadLibraryExW" or "::LoadLibraryExW").ToArray();
        Add("Hosted.Loader",true,loaders.Length>0?ObligationVerdict.Incomplete:ObligationVerdict.Unknown,"LoaderPrecedenceAndDirectoryEffects",[],["Hosted.PackageMetadata"],
            ["PathConstructorsModuleOwnershipAndIndirectFunctionPointersNotFullyProven","CatalogToLoaderControlFlowAgreementNotProven"],[],loaders.Select(c=>c.Source));
        foreach(var id in new[]{"Hosted.D3D12","Hosted.Vulkan","Hosted.RuntimeInputs","Hosted.Initialization","Hosted.Hooks","Hosted.HdrAndFormats","Hosted.Restart","Hosted.SourceBuildVariant"})
            Add(id,true,ObligationVerdict.Unknown,"CompleteSemanticClosure",[],[],["CriticalTypedControlFlowAndBuildClosureNotProven"],[],[]);
        return new("Unknown: explicit compiler target/defines/dependency headers not yet verified",result.ToArray());
    }
    internal static SemanticObligation[] Changes(HostedObligationReport previous,HostedObligationReport current)=>current.Obligations.Select(now=>{
        var old=previous.Obligations.SingleOrDefault(o=>o.Id==now.Id);
        if(old is null)return now;
        // Comparison detects changed evidence; it does not certify semantic equivalence or promote incomplete obligations.
        return now.Verdict==ObligationVerdict.Proven&&old.Verdict==ObligationVerdict.Proven&&!old.Facts.SequenceEqual(now.Facts)?now with{Verdict=ObligationVerdict.Changed}:now;
    }).ToArray();
}
