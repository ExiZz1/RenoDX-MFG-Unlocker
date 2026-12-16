using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

/// <summary>Bounded transient memoization over one immutable source identity. Not another Evidence Store.</summary>
internal sealed class ReviewAnalysisSession
{
    internal ImmutableDictionary<string,string> Source {get;}
    internal string InputIdentity {get;}
    internal CppContractIndex Index {get;}
    internal CppBlock[] Functions {get;}
    internal ILookup<string,CppBlock> Symbols {get;}
    internal ILookup<string,CppBlock> Names {get;}
    internal ILookup<CppBlock?,CppCall> Calls {get;}
    internal Dictionary<ContractSpan,CppBlock> Headers {get;}
    internal Dictionary<string,CppBlock[]> Consumers {get;}
    internal ILookup<string,ContractDiagnostic> Diagnostics {get;}
    private readonly SemaphoreSlim gate=new(1,1);
    private readonly Dictionary<CppBlock,SemanticSourceWitness> functions=[];
    private readonly Dictionary<(ContractSpan,ContractSpan,string),SemanticSourceWitness> regions=[];
    private readonly Dictionary<string,string> memberHashes=[];
    private readonly Dictionary<string,int[]> lines=[];
    private readonly Dictionary<string,IslandObservation> observations=[];
    private SemanticDependency[]? catalogs;
    private SemanticAnalysis? semantics;
    private SettingsContractObservations? settingsContracts;
    private PrelaunchEligibilityEvidence? prelaunchSettings;
    private IndexedScalarAnalysis? indexedScalars;
    internal int SettingsContractHits {get;private set;}
    internal int ParseCount=>1;
    internal int ObservationHits {get;private set;}
    internal int WitnessHits {get;private set;}
    internal ReviewAnalysisSession(IReadOnlyDictionary<string,string> source,CancellationToken cancellation=default)
    {
        Source=source.ToImmutableDictionary(StringComparer.Ordinal);
        Index=new(Source,new ContractBudget(cancellation));InputIdentity=AdaptiveSemanticAnalyzer.InputIdentity(Source);
        Functions=Index.Blocks.Where(b=>b.Kind=="function").ToArray();Symbols=Functions.ToLookup(Symbol,StringComparer.Ordinal);Names=Functions.ToLookup(f=>f.Name,StringComparer.Ordinal);
        Calls=Index.Calls.ToLookup(c=>c.Owner);Headers=Functions.Where(f=>f.Header.Length>0).GroupBy(f=>f.Header[0].Source).ToDictionary(g=>g.Key,g=>g.First());
        Consumers=Functions.SelectMany(f=>f.Body.Where(t=>t.Identifier).Select(t=>t.Text).Distinct(StringComparer.Ordinal).Select(id=>(id,f))).GroupBy(p=>p.id,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.Select(p=>p.f).ToArray(),StringComparer.Ordinal);
        Diagnostics=Index.Diagnostics.ToLookup(d=>d.Source.File,StringComparer.Ordinal);
    }
    internal static string Symbol(CppBlock f)=>(f.Scope.Length==0?"":f.Scope+"::")+f.Name;
    internal IslandObservation Observe(BoundaryRequest request,CancellationToken cancellation=default)
    {
        gate.Wait(cancellation);try{
            Index.Budget.BeginOperation(cancellation);var key=JsonSerializer.Serialize(request);
            if(observations.TryGetValue(key,out var cached)){ObservationHits++;return cached;}
            var result=IslandObservation.FromSession(this,request);if(observations.Count<64)observations.Add(key,result);return result;
        }finally{gate.Release();}
    }
    internal SettingsContractObservations SettingsContracts(CancellationToken cancellation=default){
        gate.Wait(cancellation);try{
            Index.Budget.BeginOperation(cancellation);
            if(settingsContracts is not null){SettingsContractHits++;return settingsContracts;}
            semantics??=AdaptiveSemanticAnalyzer.Analyze(Source,cancellation,Index);
            return settingsContracts=SettingsContractValidator.Analyze(this,semantics,cancellation);
        }finally{gate.Release();}
    }
    internal PrelaunchEligibilityEvidence PrelaunchSettings(CancellationToken cancellation=default){
        gate.Wait(cancellation);try{
            Index.Budget.BeginOperation(cancellation);
            if(prelaunchSettings is not null)return prelaunchSettings;
            semantics??=AdaptiveSemanticAnalyzer.Analyze(Source,cancellation,Index);
            settingsContracts??=SettingsContractValidator.Analyze(this,semantics,cancellation);
            indexedScalars ??= SettingsContractValidator.AnalyzeIndexedScalars(this, semantics, settingsContracts);
            return prelaunchSettings=SettingsContractValidator.PrelaunchEvidence(this,semantics,settingsContracts,indexedScalars,cancellation);
        }finally{gate.Release();}
    }
    internal SemanticAnalysis Semantics(CancellationToken cancellation=default){
        gate.Wait(cancellation);try{Index.Budget.BeginOperation(cancellation);semantics??=AdaptiveSemanticAnalyzer.Analyze(Source,cancellation,Index);catalogs??=semantics.Dependencies;return semantics;}finally{gate.Release();}
    }
    internal IndexedScalarAnalysis IndexedScalars(CancellationToken cancellation=default)
    {
        gate.Wait(cancellation);
        try
        {
            Index.Budget.BeginOperation(cancellation);
            if(indexedScalars is not null)return indexedScalars;
            semantics??=AdaptiveSemanticAnalyzer.Analyze(Source,cancellation,Index);
            settingsContracts??=SettingsContractValidator.Analyze(this,semantics,cancellation);
            return indexedScalars=SettingsContractValidator.AnalyzeIndexedScalars(this,semantics,settingsContracts);
        }
        finally{gate.Release();}
    }
    internal ImmutableArray<SemanticDependency> Dependencies(CancellationToken cancellation=default){gate.Wait(cancellation);try{Index.Budget.BeginOperation(cancellation);return Catalogs().ToImmutableArray();}finally{gate.Release();}}
    internal SemanticDependency[] Catalogs()=>catalogs??=SemanticCatalogAnalyzer.Read(Source,Index);
    internal SemanticSourceWitness Function(CppBlock block){
        if(functions.TryGetValue(block,out var cached)){WitnessHits++;return cached;}
        return functions[block]=Region(block.Header.FirstOrDefault()?.Source??block.Source,block.End??block.Body.LastOrDefault()?.Source??block.Source,"FunctionDefinition");
    }
    internal SemanticSourceWitness Region(ContractSpan start,ContractSpan end,string role){
        var key=(start,end,role);if(regions.TryGetValue(key,out var cached)){WitnessHits++;return cached;}
        var text=Source[start.File];
        if(!memberHashes.TryGetValue(start.File,out var hash)){hash=EvidencePolicy.Id(Encoding.UTF8.GetBytes(text));memberHashes[start.File]=hash;}
        if(!lines.TryGetValue(start.File,out var offsets)){var list=new List<int>{0};for(var i=0;i<text.Length;i++)if(text[i]=='\n')list.Add(i+1);lines[start.File]=offsets=list.ToArray();}
        var begin=offsets[start.Line-1]+start.Column-1;var stop=offsets[end.Line-1]+end.Column-1+end.Length;
        var tokens=Index.Documents[start.File];
        int Lower(ContractSpan at){var lo=0;var hi=tokens.Length;while(lo<hi){var m=(lo+hi)/2;var s=tokens[m].Source;if(s.Line<at.Line||s.Line==at.Line&&s.Column<at.Column)lo=m+1;else hi=m;}return lo;}
        var first=Lower(start);var last=Lower(end);while(last<tokens.Length&&SemanticWitnesses.Before(tokens[last].Source,end))last++;
        var identity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(tokens[first..last].Select(t=>new{t.Text,t.Literal,t.Conditions})));
        var witness=new SemanticSourceWitness(start.File,start,end,hash,EvidencePolicy.Id(Encoding.UTF8.GetBytes(text[begin..stop])),identity,role);
        if(regions.Count<12000)regions[key]=witness;return witness;
    }
}
