using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record SemanticReader(string? File,string? Section,string? Key,string? Default,string Type,string Predicate,
    string Restart,string[] BuildConditions,string[] Unresolved,ContractSpan Source,string Owner);
internal sealed record SemanticChoice(string Value,string LabelExpression,string? ResolvedLabel);
internal sealed record SemanticSetting(string? File,string Section,string Key,string Type,string? Default,decimal? Minimum,decimal? Maximum,
    SemanticChoice[] Choices,string LabelExpression,string DescriptionExpression,string? Label,string? Description,
    string Units,string Restart,string[] Dependencies,string[] BuildConditions,ContractSpan[] Sources,bool MetadataComplete,
    bool SemanticsComplete,bool ReadOnly,string[] Unresolved,string Identity,ContractSpan? DeclarationEnd=null);
internal sealed record SemanticWriterObservation(string? File,string[] Assignments,ContractSpan Source,bool Compound,string[] Unresolved);
internal sealed record SemanticFeature(string Id,DeclarationState Declaration,string[] Properties,string[] Unresolved,ContractSpan[] Sources,
    string DescriptorIdentity,bool CompleteWithinScope,string Scope,string Owner="",string PredicateScope="")
{
    internal CapabilityDecision Decision=>CapabilityDecision.Shadow(Id) with {Declaration=Declaration,Reasons=["Phase3ShadowNoOperationPermission","ProofScope="+Scope]};
}
internal sealed record SemanticAnalysis(string Analyzer,string InputIdentity,SemanticSetting[] Settings,SemanticReader[] Readers,
    SemanticWriterObservation[] Writers,SemanticDependency[] Dependencies,SemanticFeature[] Features,ContractDiagnostic[] Diagnostics,
    long ElapsedMilliseconds,long AllocatedBytes,bool BudgetExceeded,SemanticRelationships? Relationships=null,
    ConfigOperationProof[]? ConfigOperations=null,HostedObligationReport? HostedObligations=null,ModulePredicateProof[]? ModulePredicates=null)
{
    internal bool AuthorizesWrite=>false;
}

/// <summary>Structural/finite semantic analysis. Never replaces the legacy writer or grants authority.</summary>
internal static class AdaptiveSemanticAnalyzer
{
    internal const string AnalyzerId="adaptive-structural-semantic-v1";
    internal static string RulePrefix=>"subset-v1:"+typeof(AdaptiveSemanticAnalyzer).Module.ModuleVersionId.ToString("N")[..24]+":";
    internal static SemanticAnalysis Analyze(IReadOnlyDictionary<string,string> source,CancellationToken cancellation=default,CppContractIndex? sharedIndex=null)
    {
        var watch=Stopwatch.StartNew();var allocated=GC.GetAllocatedBytesForCurrentThread();var budget=sharedIndex?.Budget??new ContractBudget(cancellation);
        var identity="";
        try{
            long size=0;if(source.Count is <1 or >384)throw new InvalidDataException("SemanticSourceFileLimit");
            foreach(var item in source){budget.Check();if(item.Value is null||Encoding.UTF8.GetByteCount(item.Value)>512*1024||(size+=Encoding.UTF8.GetByteCount(item.Value))>6*1024*1024)throw new InvalidDataException("SemanticSourceSizeLimit");}
            identity=InputIdentity(source);
            if(sharedIndex is not null&&(sharedIndex.Texts.Count!=source.Count||source.Any(p=>!sharedIndex.Texts.TryGetValue(p.Key,out var text)||text!=p.Value)))throw new InvalidDataException("SharedSourceIdentityMismatch");
            var index=sharedIndex??new CppContractIndex(source,budget);var readers=ReadReaders(index);var settings=ReadSettings(index,readers);
            var writers=ReadWriters(index);var deps=SemanticCatalogAnalyzer.Read(source,index);
            var relationships=CppSemanticRelationships.Read(index,readers,writers);var features=ReadFeatures(index,readers,writers,deps,relationships);
            var operations=ConfigOperationSemantics.ReadOperations(index);var obligations=HostedSemanticObligations.Read(index,settings,readers,deps,operations);
            var modulePredicates=ModuleObservationSemantics.Read(index);
            return new(AnalyzerId,identity,settings,readers,writers,deps,features,index.Diagnostics.ToArray(),watch.ElapsedMilliseconds,
                GC.GetAllocatedBytesForCurrentThread()-allocated,false,relationships,operations,obligations,modulePredicates);
        }catch(InvalidDataException e){return new(AnalyzerId,identity,[],[],[],[],[],[new("BudgetOrInputRejected",new("",0,0,0),e.Message)],watch.ElapsedMilliseconds,
            GC.GetAllocatedBytesForCurrentThread()-allocated,true);}
    }
    internal static SemanticAnalysis AnalyzeBound(EvidenceSnapshot snapshot,CancellationToken cancellation=default)
    {EvidencePolicy.Validate(snapshot);return Analyze(snapshot.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal),cancellation);}
    internal static string InputIdentity(IReadOnlyDictionary<string,string> source)=>EvidencePolicy.Id(Encoding.UTF8.GetBytes(string.Join("\n",
        source.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+"\0"+EvidencePolicy.Id(Encoding.UTF8.GetBytes(x.Value))))));
    internal static void PersistShadow(AdaptiveEvidenceStore store,string snapshotIdentity,SemanticAnalysis analysis)
    {
        var stored=store.Load(snapshotIdentity);
        if(InputIdentity(stored.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal))!=analysis.InputIdentity)throw new InvalidDataException("Semantic input identity differs from evidence snapshot.");
        var proofs=new List<SemanticProof>();
        foreach(var feature in analysis.Features){
            // The key is scoped to observed supporting files, NOT a claim of full runtime dependency closure.
            var closure=feature.Sources.Select(s=>s.File).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .Where(path=>stored.Sources.Any(s=>s.Path==path)).ToArray();
            var signature=EvidencePolicy.Id(Encoding.UTF8.GetBytes(string.Join("|",closure.Select(path=>path+":"+stored.Sources.Single(s=>s.Path==path).Sha256))));
            proofs.Add(new(AnalyzerId+":"+feature.Id,RulePrefix+signature,snapshotIdentity,feature.Declaration,
                feature.Sources.Take(128).Select(s=>s.File+":"+s.Line).ToArray(),feature.Unresolved.Prepend("ProofScope="+feature.Scope).Prepend("NoOperationPermission").Take(128).ToArray()));
        }
        if(analysis.HostedObligations is {} ledger)foreach(var obligation in ledger.Obligations){
            var identity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{obligation.Scope,obligation.Facts,obligation.Dependencies,obligation.Unresolved,obligation.PendingAssumptions}));
            proofs.Add(new("phase3b-obligation:"+obligation.Id,RulePrefix+identity,snapshotIdentity,
                obligation.Verdict==ObligationVerdict.Proven?DeclarationState.Recognized:obligation.Verdict==ObligationVerdict.Contradictory?DeclarationState.Contradictory:DeclarationState.Partial,
                obligation.Sources.Select(s=>s.File+":"+s.Start.Line+"#"+s.MemberSha256).Take(128).ToArray(),
                obligation.Unresolved.Concat(obligation.PendingAssumptions).Prepend("Scope="+obligation.Scope).Prepend("NoOperationPermission").Take(128).ToArray()));
        }
        store.SaveProofs(proofs);
    }
    private static SemanticReader[] ReadReaders(CppContractIndex index)
    {
        var result=new List<SemanticReader>();
        foreach(var call in index.Calls){
            index.Budget.Check();var integer=call.Name is "GetPrivateProfileIntW" or "::GetPrivateProfileIntW";
            var text=call.Name is "GetPrivateProfileStringW" or "::GetPrivateProfileStringW";
            var reshade=call.Name=="reshade::get_config_value";
            if(!integer&&!text&&!reshade)continue;
            var a=call.Arguments;if(integer&&a.Length!=4||text&&a.Length!=6||reshade&&a.Length<4)continue;
            var scope=call.Owner?.Scope??"";string? file,section,key,fallback;
            if(reshade){file="ReShade.ini";section=index.Constant(a[1],scope);key=index.Constant(a[2],scope);fallback=null;}
            else{section=index.Constant(a[0],scope);key=index.Constant(a[1],scope);fallback=index.Constant(a[2],scope);file=ResolveFile(index,a[^1],call.Owner);}
            var unresolved=new List<string>();if(index.Macros.ContainsKey(call.Name)||index.ObjectMacros.Contains(call.Name)||index.Blocks.Any(b=>b.Kind=="function"&&b.Name==call.Name))unresolved.Add("ShadowedExternalApi");if(file is null)unresolved.Add("ConfigurationFileUnresolved");if(section is null)unresolved.Add("SectionUnresolved");
            if(key is null)unresolved.Add("KeyUnresolved");if(fallback is null)unresolved.Add("DefaultUnresolved");
            if(call.Owner is null)unresolved.Add("ReaderOwnerUnresolved");
            var predicate=Predicate(index,call);
            var restart=Latched(call)?"ProcessLatched":"Unknown";
            var conditions=(call.Owner?.Conditions??[]).Concat(index.Documents[call.Source.File].First(t=>t.Source==call.Source).Conditions).Distinct().ToArray();
            if(call.Owner?.Body.Any(t=>t.Text.StartsWith("#if",StringComparison.Ordinal))==true)unresolved.Add("ConditionalBuildInsideReader");
            if(index.Diagnostics.Any(d=>d.Source.File==call.Source.File&&d.Code is "UnbalancedSyntax" or "UnterminatedComment" or "UnterminatedLiteral"))unresolved.Add("MalformedSourceRegion");
            result.Add(new(file,section,key,fallback,integer?"Integer":text?"String":"Unknown",predicate,restart,conditions,unresolved.ToArray(),call.Source,call.Owner is null?"":call.Owner.Scope+"::"+call.Owner.Name));
        }
        return result.Distinct().ToArray();
    }
    private static bool Latched(CppCall call)
    {
        if(call.Owner is not {} o)return false;var t=o.Body;
        for(var i=0;i+5<t.Length;i++)if(t[i].Text=="static"&&t.Skip(i+1).Take(3).Any(n=>n.Text=="const")){
            var eq=Array.FindIndex(t,i,n=>n.Text=="=");if(eq<0)continue;
            var brace=Array.FindIndex(t,eq,n=>n.Text=="{");if(brace<0)continue;var end=CppContractIndex.Matching(t,brace);
            if(end>brace&&call.Source.Line>=t[brace].Source.Line&&call.Source.Line<=t[end].Source.Line)return true;
        }
        return false;
    }
    internal static string? ResolveFile(CppContractIndex index,CppToken[] expression,CppBlock? owner,int depth=0)
    {
        if(depth>16)return null;
        var literals=expression.Where(t=>t.Literal?.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)==true).Select(t=>t.Literal!).Distinct(StringComparer.Ordinal).ToArray();
        if(literals.Length==1)return Path.GetFileName(literals[0]);if(literals.Length>1)return null;
        if(owner is null)return null;
        foreach(var name in expression.Where(t=>t.Identifier).Select(t=>t.Text).Distinct(StringComparer.Ordinal)){
            for(var i=0;i+1<owner.Body.Length;i++)if(owner.Body[i].Text==name&&owner.Body[i+1].Text=="="){
                var end=Array.FindIndex(owner.Body,i+2,n=>n.Text==";");if(end<0)continue;
                var result=ResolveFile(index,owner.Body[(i+2)..end],owner,depth+1);if(result is not null)return result;
            }
            var open=Array.FindIndex(owner.Header,t=>t.Text=="(");var close=open>=0?CppContractIndex.Matching(owner.Header,open):-1;
            if(close>open){var parameters=CppContractIndex.Split(owner.Header[(open+1)..close]);
                var parameter=Array.FindIndex(parameters,p=>p.LastOrDefault(t=>t.Identifier)?.Text==name);if(parameter<0)continue;
                var calls=index.Calls.Where(c=>c.Name==owner.Scope+"::"+owner.Name||c.Name.Contains("::",StringComparison.Ordinal)&&(owner.Scope+"::"+owner.Name).EndsWith("::"+c.Name,StringComparison.Ordinal)).ToArray();
                var files=calls.Where(c=>c.Arguments.Length>parameter&&c.Owner!=owner).Select(c=>ResolveFile(index,c.Arguments[parameter],c.Owner,depth+1)).Distinct().ToArray();
                if(files.Length==1&&files[0] is not null)return files[0];
            }
        }
        return null;
    }
    private static string Predicate(CppContractIndex index,CppCall call)
    {
        if(!index.Documents.TryGetValue(call.Source.File,out var t))return "Unknown";
        var start=Array.FindIndex(t,n=>n.Source==call.Source);if(start<0)return "Unknown";
        var open=Array.FindIndex(t,start,n=>n.Text=="(");if(open<0)return "Unknown";var end=CppContractIndex.Matching(t,open);
        if(end<0||end+2>=t.Length)return "Value";
        if(t[end+1].Text is "!=" or "==" or ">" or "<" or ">=" or "<="){
            if(end+3<t.Length&&t[end+3].Text is not(")" or ";" or "&&" or "||" or "," or "?" or "}"))return "Unknown";
            var rhs=index.Constant([t[end+2]],call.Owner?.Scope??"");return rhs is null?"Unknown":t[end+1].Text+rhs;
        }
        return "Value";
    }
    private static string[] Fields(CppBlock block)
    {
        var names=new List<string>();
        foreach(var statement in CppContractIndex.Split(block.Body,";")){
            if(statement.Any(t=>t.Text is "(" or "{"))continue;
            foreach(var part in CppContractIndex.Split(statement)){
                var name=part.LastOrDefault(t=>t.Identifier);if(name is not null)names.Add(name.Text);
            }
        }
        return names.ToArray();
    }
    private static bool FieldTypesSupported(CppBlock block)
    {
        var types=new List<string>();
        foreach(var statement in CppContractIndex.Split(block.Body,";")){
            if(statement.Any(t=>t.Text is "(" or "{"))continue;string previous="";
            foreach(var part in CppContractIndex.Split(statement)){
                var name=part.LastOrDefault(t=>t.Identifier);if(name is null)continue;var offset=Array.IndexOf(part,name);
                var type=CppContractIndex.Text(part[..offset]);if(type.Length==0)type=previous;else previous=type;types.Add(type);
            }
        }
        return types.Count==9&&new[]{0,1,4}.All(n=>types[n].Contains("wchar_t",StringComparison.Ordinal)&&types[n].Contains('*'))
            &&types[5].Contains('*')&&new[]{6,7,8}.All(n=>types[n]=="int")&&types[2]==types[3];
    }
    private static SemanticSetting[] ReadSettings(CppContractIndex index,SemanticReader[] readers)
    {
        var settings=new List<SemanticSetting>();
        var labelTable=LabelTable(index);
        var shapes=index.Blocks.Where(b=>b.Kind is "struct" or "class").Select(b=>(Block:b,Fields:Fields(b))).Where(x=>x.Fields.Length==9).ToArray();
        foreach(var aggregate in index.Aggregates){
            index.Budget.Check();var shape=shapes.Where(s=>s.Block.Name==aggregate.Type).ToArray();if(shape.Length!=1)continue;
            var fields=shape[0].Fields;
            var framework=index.Calls.Where(c=>c.Name.EndsWith("GetPrivateProfileStringW",StringComparison.Ordinal)&&c.Arguments.Length==6
                &&CppContractIndex.Text(c.Arguments[0]).EndsWith(". "+fields[0],StringComparison.Ordinal)
                &&CppContractIndex.Text(c.Arguments[1]).EndsWith(". "+fields[1],StringComparison.Ordinal)
                &&CppContractIndex.Text(c.Arguments[2]).EndsWith(". "+fields[4],StringComparison.Ordinal)).ToArray();
            var fileCandidates=framework.Select(c=>ResolveFile(index,c.Arguments[^1],c.Owner)).Where(f=>f is not null).Distinct().ToArray();
            string? file=fileCandidates.Length==1?fileCandidates[0]:null;
            var rows=aggregate.Value.FirstOrDefault()?.Text=="{"?CppContractIndex.Split(aggregate.Value):[aggregate.Value];
            foreach(var row in rows){
                var data=row.Length>1&&row[0].Text=="{"&&row[^1].Text=="}"?row[1..^1]:row;
                var values=CppContractIndex.Split(index.Expand(data));if(values.Length!=9)continue;
                var section=index.Constant(values[0],aggregate.Scope);var key=index.Constant(values[1],aggregate.Scope);if(section is null||key is null)continue;
                var fallback=index.Constant(values[4],aggregate.Scope);var choices=Choices(index,values[5],aggregate.Scope,labelTable);var minimum=Number(index,values[7],aggregate.Scope);var maximum=Number(index,values[8],aggregate.Scope);
                var type=choices.Length>0?choices.Select(c=>c.Value).Order().SequenceEqual(new[]{"0","1"})?"Boolean":"Enum":"Integer";
                var errors=new List<string>();if(file is null)errors.Add("FrameworkFileUnresolved");if(fallback is null)errors.Add("DefaultUnresolved");
                if(!FieldTypesSupported(shape[0].Block))errors.Add("OptionFieldTypesUnresolved");
                if(choices.Length==0&&(minimum is null||maximum is null||minimum>maximum))errors.Add("RangeUnresolved");
                if(choices.Length>0&&(!choices.Any(c=>c.Value==fallback)||choices.Select(c=>c.Value).Distinct().Count()!=choices.Length))errors.Add("InvalidEnumDefaultOrMapping");
                if(choices.Length==0){if(!decimal.TryParse(fallback,NumberStyles.Number,CultureInfo.InvariantCulture,out var def))errors.Add("NumericDefaultUnresolved");else if(minimum is {} min&&maximum is {} max&&(def<min||def>max))errors.Add("DefaultOutsideRange");}
                if(aggregate.Conditions.Length>0||shape[0].Block.Conditions.Length>0)errors.Add("DefinitionBuildConditionUnresolved");
                var actual=readers.Where(r=>r.File==file&&r.Section==section&&r.Key==key).ToArray();
                if(actual.Any(r=>r.Default is not null&&r.Default!=fallback))errors.Add("ConflictingReaderDefault");
                var unresolved=errors.Concat(new[]{"RuntimeDependenciesNotFullyProven","WriterEffectsNotFullyProven","RestartNotProven","UnitsNotProven"}).ToArray();
                var labels=CppContractIndex.Text(values[2]);var description=CppContractIndex.Text(values[3]);
                var sources=new[]{row.FirstOrDefault()?.Source??aggregate.Source}.Concat(framework.Select(f=>f.Source)).Concat(actual.Select(r=>r.Source)).ToArray();
                var canonical=JsonSerializer.Serialize(new{File=file,Section=section,Key=key,Type=type,Default=fallback,Minimum=minimum,Maximum=maximum,Values=choices.Select(c=>c.Value)});
                settings.Add(new(file,section,key,type,fallback,minimum,maximum,choices,labels,description,Label(index,values[2],aggregate.Scope,labelTable),Label(index,values[3],aggregate.Scope,labelTable),
                    "Unknown",actual.Length>0&&actual.All(r=>r.Restart=="ProcessLatched")?"ProcessLatched":"Unknown",[],aggregate.Conditions,sources,
                    errors.Count==0,false,true,unresolved,EvidencePolicy.Id(Encoding.UTF8.GetBytes(canonical)),row.LastOrDefault()?.Source));
            }
        }
        foreach(var duplicate in settings.GroupBy(s=>s.File+"|"+s.Section+"|"+s.Key).Where(g=>g.Count()>1).ToArray()){
            foreach(var item in duplicate.ToArray()){settings.Remove(item);settings.Add(item with{MetadataComplete=false,Unresolved=[..item.Unresolved,"AmbiguousDuplicateDefinition"]});}
        }
        foreach(var reader in readers.Where(r=>r.Section is not null&&r.Key is not null)){
            if(settings.Any(s=>s.File==reader.File&&s.Section==reader.Section&&s.Key==reader.Key))continue;
            settings.Add(new(reader.File,reader.Section!,reader.Key!,reader.Type,reader.Default,null,null,[],"","",null,null,"Unknown",reader.Restart,[],reader.BuildConditions,[reader.Source],
                false,false,true,[..reader.Unresolved,"NoDocumentedRangeOrChoices","RuntimeDependenciesNotFullyProven"],""));
        }
        return settings.ToArray();
    }
    private static decimal? Number(CppContractIndex i,CppToken[] t,string scope)=>decimal.TryParse(i.Constant(t,scope),NumberStyles.Number,CultureInfo.InvariantCulture,out var n)?n:null;
    private static SemanticChoice[] Choices(CppContractIndex index,CppToken[] tokens,string scope,string?[] labelTable)
    {
        var name=string.Concat(tokens.Select(t=>t.Text));var candidates=index.Aggregates.Where(a=>a.Name==name||a.Scope+"::"+a.Name==name).ToArray();
        if(candidates.Length!=1)return [];
        var result=new List<SemanticChoice>();
        foreach(var row in CppContractIndex.Split(candidates[0].Value)){
            if(row.Length<2||row[0].Text!="{"||row[^1].Text!="}")return [];
            var fields=CppContractIndex.Split(row[1..^1]);if(fields.Length!=2)return [];
            var value=index.Constant(fields[1],candidates[0].Scope);if(value is null)return [];
            result.Add(new(value,CppContractIndex.Text(fields[0]),Label(index,fields[0],candidates[0].Scope,labelTable)));
        }
        return result.ToArray();
    }
    private static string? Label(CppContractIndex index,CppToken[] expression,string scope,string?[] labelTable)
    {
        if(expression.Length==1&&expression[0].Literal is {} text)return text;
        var value=index.Constant(expression,scope);if(value is null)return null;
        if(!int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out var ordinal))return value;
        return ordinal>=0&&ordinal<labelTable.Length?labelTable[ordinal]:null;
    }
    private static string?[] LabelTable(CppContractIndex index)
    {
        var fallbackArrays=new HashSet<string>(StringComparer.Ordinal);
        foreach(var function in index.Blocks.Where(b=>b.Kind=="function"))for(var i=0;i+2<function.Body.Length;i++)
            if(function.Body[i].Text==":"&&function.Body[i+1].Identifier&&function.Body[i+2].Text=="[")fallbackArrays.Add(function.Body[i+1].Text);
        var candidates=index.Aggregates.Where(a=>fallbackArrays.Contains(a.Name)).ToArray();if(candidates.Length!=1)return [];
        var tokens=candidates[0].Value;
        if(tokens.Length==1&&tokens[0].Text.StartsWith("#include ",StringComparison.Ordinal)){
            string include;try{include=JsonSerializer.Deserialize<string>(tokens[0].Text[9..].Trim())??"";}catch(JsonException){return [];}
            var parts=candidates[0].Source.File.Split('/').SkipLast(1).Concat(include.Split('/')).ToList();var normalized=new List<string>();
            foreach(var part in parts){if(part==".."){if(normalized.Count==0)return [];normalized.RemoveAt(normalized.Count-1);}else if(part!=".")normalized.Add(part);}
            if(!index.Documents.TryGetValue(string.Join('/',normalized),out tokens!))return [];
        }
        var rows=CppContractIndex.Split(tokens.Where(t=>!t.Text.StartsWith('#')).ToArray());
        return rows.Select(row=>row.Length==1?row[0].Literal:null).ToArray();
    }
    private static SemanticWriterObservation[] ReadWriters(CppContractIndex index)
    {
        var result=new List<SemanticWriterObservation>();
        foreach(var call in index.Calls){
            if(call.Name.EndsWith("WritePrivateProfileStringW",StringComparison.Ordinal)&&call.Arguments.Length==4)
                result.Add(new(ResolveFile(index,call.Arguments[3],call.Owner),[string.Join("|",call.Arguments.Take(3).Select(a=>index.Constant(a,call.Owner?.Scope??"")??CppContractIndex.Text(a)))],call.Source,false,["WriterEffectsNotFullyProven"]));
            else if(call.Arguments.Length==2&&call.Arguments[1].FirstOrDefault()?.Text=="{"){
                var rows=CppContractIndex.Split(call.Arguments[1][1..^1]);var assignments=new List<string>();
                foreach(var row in rows){if(row.Length<2||row[0].Text!="{"||row[^1].Text!="}")continue;var fields=CppContractIndex.Split(row[1..^1]);if(fields.Length==3)assignments.Add(string.Join("|",fields.Select(f=>index.Constant(f,call.Owner?.Scope??"")??CppContractIndex.Text(f))));}
                if(assignments.Count>0)result.Add(new(ResolveFile(index,call.Arguments[0],call.Owner),assignments.ToArray(),call.Source,assignments.Count>1,["CallTargetAndWriterEffectsNotFullyProven"]));
            }
        }
        return result.ToArray();
    }
    private static SemanticFeature[] ReadFeatures(CppContractIndex index,SemanticReader[] readers,SemanticWriterObservation[] writers,SemanticDependency[] dependencies,SemanticRelationships relationships)
    {
        var result=new List<SemanticFeature>();
        var finite=new CppFiniteSemantics(index);
        var readerClosure=relationships.Functions.Where(f=>f.Readers.Length>0).Select(f=>f.Node).ToHashSet(StringComparer.Ordinal);
        bool added;do{added=false;foreach(var f in relationships.Functions)if(f.Calls.Any(c=>c.ResolvedCallee is not null&&readerClosure.Contains(c.ResolvedCallee))&&readerClosure.Add(f.Node))added=true;}while(added);
        var sourceClosure=relationships.Functions.Where(f=>readerClosure.Contains(f.Node)).Select(f=>f.Source).ToHashSet();
        foreach(var function in index.Blocks.Where(b=>b.Kind=="function"&&sourceClosure.Contains(b.Source))){
            var witness=finite.Function(function);
            if(!witness.Complete||!witness.Canonical.Contains("readInt:",StringComparison.Ordinal))continue;
            var id=EvidencePolicy.Id(Encoding.UTF8.GetBytes(witness.Canonical));
            result.Add(new("pure-config:"+id,DeclarationState.Recognized,[witness.Canonical],[],witness.Sources,id,true,"PureConfigReaderFunction"));
        }
        foreach(var reader in readers.Where(r=>r.File is not null&&r.Section is not null&&r.Key is not null&&r.Default is not null&&r.Predicate is not("Unknown" or "Value"))){
            var properties=new[]{"File="+reader.File,"Section="+reader.Section,"Key="+reader.Key,"Default="+reader.Default,"Predicate="+reader.Predicate};
            var complete=reader.Unresolved.Length==0&&reader.BuildConditions.Length==0;
            result.Add(new("reader:"+reader.File+":"+reader.Section+":"+reader.Key,complete?DeclarationState.Recognized:DeclarationState.Partial,properties,
                [..reader.Unresolved,"EnclosingRuntimeEffectsNotProven"],[reader.Source],EvidencePolicy.Id(Encoding.UTF8.GetBytes(string.Join("|",properties))),complete,"IsolatedReaderPredicateOnly",
                reader.Owner,reader.Predicate+"|Build="+string.Join("&",reader.BuildConditions.Order(StringComparer.Ordinal))));
        }
        foreach(var dependency in dependencies){result.Add(new("package:"+dependency.Identity,dependency.Valid?DeclarationState.Recognized:DeclarationState.Contradictory,
            dependency.Files.Select(f=>f.Name+"|"+f.Sha256+"|"+f.Source).ToArray(),dependency.Unresolved,[dependency.Source],dependency.Identity,dependency.Valid,"PackageMetadataOnly"));}
        var apiRoles=new Dictionary<string,string>{["NVIDIA.DLSSG"]="sl::DLSSGOptions",["NVIDIA.DynamicMFG"]="sl::DLSSGMode",
            ["Intel.XeMFG.CUDA"]="xefgSwapChainD3D12CreateContext",["XeMFG.DLSSG"]="slDLSSGSetOptions",["XMX"]="xefgSwapChain",
            ["DLSSSR.Input"]="NVSDK_NGX_Parameter_Depth",["Streamline.GameOwned"]="slInit",["Streamline.Hosted"]="LoadLibraryExW",["Vulkan"]="vkCreateInstance"};
        foreach(var (role,symbol) in apiRoles){var sites=index.Documents.Values.SelectMany(t=>t).Where(t=>t.Text==symbol||symbol.Contains("::",StringComparison.Ordinal)&&t.Text==symbol.Split("::")[^1]).Take(32).ToArray();
            var directlyRelated=relationships.Functions.Where(f=>f.Calls.Any(c=>c.Target==symbol||c.Target.EndsWith("::"+symbol,StringComparison.Ordinal))).ToArray();
            var closure=new HashSet<string>(directlyRelated.Select(f=>f.Node),StringComparer.Ordinal);var queue=new Queue<SemanticFunctionGraph>(directlyRelated);
            while(queue.Count>0&&closure.Count<256){index.Budget.Check();foreach(var call in queue.Dequeue().Calls.Where(c=>c.ResolvedCallee is not null)){
                if(closure.Add(call.ResolvedCallee!)){var target=relationships.Functions.FirstOrDefault(f=>f.Node==call.ResolvedCallee);if(target is not null)queue.Enqueue(target);}
            }}
            var related=relationships.Functions.Where(f=>closure.Contains(f.Node)).ToArray();
            result.Add(new(role,sites.Length>0?DeclarationState.Partial:DeclarationState.Unknown,
                (sites.Length>0?new[]{"PublicApiReference="+symbol}:Array.Empty<string>()).Concat(related.SelectMany(f=>f.Readers.Select(r=>"Reader="+r))).Distinct().Take(128).ToArray(),
                [sites.Length>0?"ApiAndCallGraphAreNotFullCapabilityProof":"NoSupportedCapabilityWitness","BuildVariantUnknown","RuntimeActivationUnknown","EffectsAndInputRequirementsNotFullyProven"],
                sites.Select(t=>t.Source).Concat(related.Select(f=>f.Source)).Distinct().Take(128).ToArray(),"",false,"CapabilityEvidenceGraph"));}
        result.Add(new("Streamline.Hosted.FullContract",dependencies.Any(d=>d.Kind=="NvidiaStreamline")?DeclarationState.Partial:DeclarationState.Unknown,
            dependencies.Where(d=>d.Kind=="NvidiaStreamline").Select(d=>"PackageMetadata="+d.Identity).ToArray(),
            ["BackendGuardEquivalenceNotProven","LegacyMigrationEffectsNotProven","D3D12AndVulkanClosureNotProven","LoaderPrecedenceNotProven","RuntimeInputsAndHooksNotProven","BuildVariantUnknown"],
            dependencies.Where(d=>d.Kind=="NvidiaStreamline").Select(d=>d.Source).ToArray(),"",false,"FullHostedIntegration"));
        return result.ToArray();
    }
}
