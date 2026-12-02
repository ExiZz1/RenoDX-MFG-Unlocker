using System.Collections.Immutable;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

/// <summary>Trusted, bounded boundary adapters. No generic C++ execution or certificate-supplied completeness.</summary>
internal static class ReviewBoundaryValidator
{
    internal const string Epoch="review-boundary-v1";
    internal static IslandObservation Observe(IReadOnlyDictionary<string,string> source,BoundaryRequest request)=>IslandObservation.FromSource(source,request);
    internal static T Analyze<T>(ReviewAnalysisSession session,BoundaryRequest request,
        Func<string,ImmutableArray<BoundaryFact>,ImmutableArray<string>,ImmutableArray<ImmutableArray<string>>,T> create)
    {
        if(!Enum.IsDefined(request.Adapter)||string.IsNullOrWhiteSpace(request.Island)||request.Island.Length>120||request.Roots.IsDefaultOrEmpty||request.Roots.Length>16||request.Roots.Any(r=>r is null||string.IsNullOrWhiteSpace(r.Symbol)||r.Symbol.Length>180))throw new InvalidDataException("Invalid boundary request.");
        if(request.Adapter==BoundaryAdapter.BackendPreferenceReader)return BackendPreferenceBoundary.Analyze(session,request,create);
        if(request.Adapter==BoundaryAdapter.HostedActivationWanted)return ActivationWantedBoundary.Analyze(session,request,create);
        var source=session.Source;var index=session.Index;var functions=session.Functions;
        var facts=new List<BoundaryFact>();var open=new HashSet<string>(StringComparer.Ordinal);var selected=new HashSet<CppBlock>();var queue=new Queue<CppBlock>();
        var edges=new Dictionary<string,List<string>>(StringComparer.Ordinal);var included=new HashSet<string>(StringComparer.Ordinal);var includeEdges=new Dictionary<string,List<string>>();var callbackTargets=new Dictionary<string,string>(StringComparer.Ordinal);
        var semanticRoots=new List<string>();var globals=new Dictionary<string,string>(StringComparer.Ordinal);var researchGlobals=new HashSet<string>();
        string Symbol(CppBlock f)=>(f.Scope.Length==0?"":f.Scope+"::")+f.Name;
        void Fact(string category,string detail,params SemanticSourceWitness[] witnesses)=>facts.Add(new(category,EvidencePolicy.Id(Encoding.UTF8.GetBytes(category+":"+detail)),detail,witnesses.ToImmutableArray()));
        CppBlock[] Resolve(string name,string? scope=null){
            if(scope is not null&&!name.StartsWith("::",StringComparison.Ordinal)){
                var parts=scope.Split("::",StringSplitOptions.RemoveEmptyEntries);
                for(var n=parts.Length;n>=0;n--){var prefix=string.Join("::",parts.Take(n));var full=prefix.Length==0?name:prefix+"::"+name;var found=session.Symbols[full].ToArray();if(found.Length>0)return found;}
                return [];
            }
            return (name.Contains("::",StringComparison.Ordinal)?session.Symbols[name.TrimStart(':')]:session.Names[name]).ToArray();
        }
        if(request.Adapter==BoundaryAdapter.DependencyCatalog){
            var catalogs=session.Catalogs().Where(c=>request.Roots.Any(r=>r.Member==c.Source.File)).ToArray();
            foreach(var catalog in catalogs){Fact("Dependency",catalog.Identity);foreach(var member in catalog.Files)Fact("DependencyMember",JsonSerializer.Serialize(member));if(!catalog.Valid)open.Add("CatalogMetadataInvalid");}
            open.Add("LoaderABIAndBuildAgreementNotClosed");if(catalogs.Length==0)open.Add("CatalogMissing");
            var id=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{request.Island,request.Adapter,Catalogs=catalogs.Select(c=>new{c.Identity,c.Valid,c.Unresolved})}));
            return create(id,facts.ToImmutableArray(),open.Order(StringComparer.Ordinal).ToImmutableArray(),[]);
        }
        void Enqueue(CppBlock f){if(!selected.Contains(f))queue.Enqueue(f);}
        void Include(string member,int depth){
            if(depth>16||included.Count>=64){open.Add("IncludeBudget");return;}if(!included.Add(member))return;
            if(!index.Documents.TryGetValue(member,out var tokens)){open.Add("MissingInclude:"+member);return;}
            foreach(var diagnostic in session.Diagnostics[member])if(diagnostic.Code is not("BuildVariantUnresolved"))open.Add("SourceDiagnostic:"+diagnostic.Code+":"+member);
            foreach(var directive in tokens.Where(t=>t.Text.StartsWith('#'))){
                var text=directive.Text;
                if(text=="#pragma once")continue;
                if(text.StartsWith("#include",StringComparison.Ordinal)){
                    Fact("Include",text);
                    var match=Regex.Match(text,"^#include\\s+\"([A-Za-z0-9_./-]+)\"$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
                    if(!match.Success){open.Add("ExternalOrUnsupportedInclude:"+text);continue;}
                    var value=match.Groups[1].Value;if(value.Split('/').Any(p=>p is "." or "..")){open.Add("UnsafeInclude");continue;}
                    var path=member[..(member.LastIndexOf('/')+1)]+value;Fact("Include",path);if(!includeEdges.TryGetValue(member,out var paths))includeEdges[member]=paths=[];
                    if(paths.Contains(path)&&!index.Documents.GetValueOrDefault(path,[]).Any(t=>t.Text=="#pragma once"))open.Add("RepeatedIncludeWithoutGuard");paths.Add(path);
                    if(!source.ContainsKey(path))open.Add("MissingInclude:"+path);else Include(path,depth+1);
                }else if(text.StartsWith("#define ",StringComparison.Ordinal)){Fact("Macro",text);open.Add("MacroSemanticsUnsupported:"+text.Split(' ',StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1));}
                else{Fact("BuildCondition",text);open.Add("BuildContextUnresolved:"+text);}
            }
        }
        foreach(var root in request.Roots){var candidates=Resolve(root.Symbol).Where(f=>root.Member is null||root.Member==f.Source.File).ToArray();
            if(candidates.Length!=1){open.Add((candidates.Length==0?"MissingRoot:":"AmbiguousRoot:")+root.Symbol);continue;}Enqueue(candidates[0]);}
        // Source call closure is independent of proof dependencies; recursion is condensed below.
        while(queue.Count>0){
            index.Budget.Check();var f=queue.Dequeue();if(!selected.Add(f))continue;if(selected.Count>96){open.Add("FunctionClosureBudget");break;}
            Include(f.Source.File,0);var symbol=Symbol(f);edges.TryAdd(symbol,[]);Fact("Function",symbol,session.Function(f));
            foreach(var token in f.Header.Concat(f.Body)){
                if(token.Conditions.Length>0)open.Add("BuildContextUnresolved:"+symbol);
                if(token.Identifier&&(index.ObjectMacros.Contains(token.Text)||index.Macros.ContainsKey(token.Text)))open.Add("MacroBinding:"+token.Text);
            }
            foreach(var call in session.Calls[f]){
                if(call.Name is "GetPrivateProfileIntW" or "::GetPrivateProfileIntW"){
                    if(functions.Any(x=>x.Name=="GetPrivateProfileIntW")||index.ObjectMacros.Contains("GetPrivateProfileIntW")||index.Macros.ContainsKey("GetPrivateProfileIntW"))open.Add("ShadowedIntrinsic");
                    Fact("Assumption","Win32.ProfileInt.UINT32.v1");Fact("Effect","ReadProfileInt");continue;
                }
                var candidates=Resolve(call.Name,f.Scope);Fact("Binding",symbol+"->"+call.Name+"="+string.Join("|",candidates.Select(Symbol).Order(StringComparer.Ordinal)));
                if(candidates.Length==1){
                    var target=candidates[0];
                    if(request.Adapter==BoundaryAdapter.PureConfigReader&&target.Source.File==f.Source.File&&SemanticWitnesses.Before(call.Source,target.Header[0].Source))open.Add("ForwardBindingOutsidePureSubset:"+call.Name);
                    if(target.Source.File!=f.Source.File){
                        var reachable=new HashSet<string>();var pending=new Queue<string>();pending.Enqueue(f.Source.File);
                        while(pending.Count>0){var p=pending.Dequeue();if(!reachable.Add(p))continue;foreach(var child in includeEdges.GetValueOrDefault(p)??[])pending.Enqueue(child);}
                        if(!reachable.Contains(target.Source.File))open.Add("CrossUnitBindingContextUnknown:"+call.Name);
                    }
                    edges[symbol].Add(Symbol(target));Enqueue(target);
                }
                else open.Add((candidates.Length==0?"UnknownCall:":"AmbiguousCall:")+call.Name);
            }
        }
        // Validate the ambient declaration subset, including all included units. Never assume unknown
        // globals/initializers/types harmless. This is a bounded capsule, not an entire build variant.
        foreach(var member in included.ToArray()){
            if(!index.Documents.TryGetValue(member,out var document))continue;
            void Ambient(CppToken[] tokens,int depth){
                if(depth>32){open.Add("AmbientDepthBudget");return;}
                for(var i=0;i<tokens.Length;){index.Budget.Check();var token=tokens[i];
                    if(token.Text.StartsWith('#')||token.Text==";"){i++;continue;}
                    if(token.Text=="namespace"){
                        var brace=Array.FindIndex(tokens,i,t=>t.Text=="{");var end=brace>=0?CppContractIndex.Matching(tokens,brace):-1;
                        if(end<0){open.Add("NamespaceIncomplete");return;}Ambient(tokens[(brace+1)..end],depth+1);i=end+1;continue;
                    }
                    var block=session.Headers.GetValueOrDefault(token.Source);
                    if(block is not null&&block.Header.LastOrDefault()?.Text==")"){var end=Array.FindIndex(tokens,i,t=>t.Source==block.End);if(end<0){open.Add("FunctionExtentUnknown");return;}i=end+1;continue;}
                    var stop=Array.FindIndex(tokens,i,t=>t.Text==";");if(stop<0){open.Add("AmbientDeclarationIncomplete");return;}
                    var declaration=tokens[i..stop];var eq=Array.FindIndex(declaration,t=>t.Text=="=");
                    if(eq>=2&&declaration.Take(eq).Any(t=>t.Text is "const" or "constexpr")&&declaration.Take(eq).All(t=>t.Identifier)&&declaration.Take(eq-1).All(t=>t.Text is "inline" or "static" or "const" or "constexpr" or "int" or "bool" or "unsigned")){
                        var name=declaration[eq-1].Text;var value=index.Constant(declaration[(eq+1)..]);
                        if(value is null||!decimal.TryParse(value,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out _))open.Add("UnknownGlobalInitializer:"+name);
                        else {globals[name]=value;Fact("Global",name+"="+value,session.Region(token.Source,declaration[^1].Source,"GlobalInitializer"));Fact("Initializer",name+"="+value);Fact("Constant",name+"="+value);}
                    }else if(request.Adapter==BoundaryAdapter.FiniteCallEffects&&declaration.Length==10&&declaration[0].Text=="void"&&declaration[1].Text=="("&&declaration[2].Text=="*"&&declaration[4].Text==")"&&declaration[5].Text=="("&&declaration[6].Text==")"&&declaration[7].Text=="="&&declaration[8].Text=="&"){
                        callbackTargets[declaration[3].Text]=declaration[9].Text;Fact("CallbackAssignment",declaration[3].Text+"=>"+declaration[9].Text);Fact("Type","Callback:void()");
                    }else if(declaration.Length==4&&declaration[0].Text=="void"&&declaration[2].Text=="("&&declaration[3].Text==")"&&Resolve(declaration[1].Text).Length==1){Fact("Type","Prototype:"+declaration[1].Text);}
                    else{
                        Fact("GlobalOrType",CppContractIndex.Text(declaration));open.Add("UnknownGlobalTypeOrInitializer:"+token.Source.Line);
                        var cut=Array.FindIndex(declaration,t=>t.Text is "=" or "{");if(cut>0&&declaration.Take(cut).LastOrDefault(t=>t.Identifier) is {} possible)researchGlobals.Add(possible.Text);
                    }
                    i=stop+1;
                }
            }
            Ambient(document,0);
        }
        if(request.Adapter==BoundaryAdapter.PureConfigReader){
            if(selected.Any(f=>f.Body.Any(t=>t.Literal is not null&&!t.Text.StartsWith("L\"",StringComparison.Ordinal))))open.Add("NonWideLiteralOutsideProfile");
            foreach(var f in selected)foreach(var token in f.Body.Where(t=>t.Identifier))foreach(var declaration in index.ConstantSources([token],f.Scope))
                if(declaration.File==token.Source.File&&(declaration.Line>token.Source.Line||declaration.Line==token.Source.Line&&declaration.Column>token.Source.Column))open.Add("ForwardConstantBindingUnknown:"+token.Text);
            foreach(var root in request.Roots){var candidates=Resolve(root.Symbol).Where(f=>root.Member is null||f.Source.File==root.Member).ToArray();if(candidates.Length!=1)continue;
                var expression=new CppFiniteSemantics(index).Function(candidates[0]);
                if(!expression.Complete)foreach(var reason in expression.Requirements)open.Add(reason);
                else semanticRoots.Add(expression.Canonical);
            }
            Fact("Type","ClosedScalarProfile:bool,int,unsigned");
        }else if(request.Adapter==BoundaryAdapter.FiniteCallEffects){
            // No execution or termination claim. Only zero-argument void calls/return in this adapter.
            foreach(var f in selected){
                var header=f.Header.Where(t=>t.Text is not("inline" or "static")).ToArray();
                if(header.Length!=4||header[0].Text!="void"||header[2].Text!="("||header[3].Text!=")")open.Add("CallEffectSignatureUnknown");
                foreach(var statement in CppContractIndex.Split(f.Body,";")){
                    if(statement.Length==0||statement.Length==1&&statement[0].Text=="return")continue;
                    if(statement.Length!=3||!statement[0].Identifier||statement[1].Text!="("||statement[2].Text!=")"){open.Add("UnknownSourceEffect");continue;}
                    Fact("Effect","Call:"+statement[0].Text);
                }
                semanticRoots.Add(Symbol(f)+":"+CppContractIndex.Text(f.Body));
            }
        }else{
            open.Add("ResearchAdapterHasNoClosureAuthority");
            foreach(var f in selected)semanticRoots.Add(Symbol(f)+":"+session.Function(f).TokenIdentity);
            foreach(var global in index.Aggregates.Where(g=>selected.Any(f=>f.Body.Any(t=>t.Text==g.Name)))){
                Fact("Global",global.Scope+"::"+global.Name+":"+global.Type);Fact("Initializer",CppContractIndex.Text(global.Value));
                foreach(var consumer in session.Consumers.GetValueOrDefault(global.Name)??[]){
                    var witness=session.Function(consumer);Fact("CallbackConsumer",Symbol(consumer),witness);
                    semanticRoots.Add("GlobalConsumer:"+Symbol(consumer)+":"+witness.TokenIdentity);
                    if(!selected.Contains(consumer))open.Add("GlobalConsumerOutsideClosure:"+Symbol(consumer));
                    if(consumer.Body.Any(t=>t.Text is "=" or "store"))Fact("CallbackAssignment",Symbol(consumer)+":"+global.Name,witness);
                }
            }
            foreach(var global in researchGlobals.Where(g=>selected.Any(f=>f.Body.Any(t=>t.Text==g))))foreach(var consumer in session.Consumers.GetValueOrDefault(global)??[]){
                var witness=session.Function(consumer);Fact("CallbackConsumer",Symbol(consumer),witness);semanticRoots.Add("GlobalBinding:"+Symbol(consumer)+":"+witness.TokenIdentity);
                if(!selected.Contains(consumer))open.Add("UnresolvedGlobalConsumer:"+Symbol(consumer));
                if(consumer.Body.Any(t=>t.Text is "=" or "store"))Fact("CallbackAssignment",global+":"+Symbol(consumer),witness);
            }
            semanticRoots.AddRange(facts.Where(f=>f.Category is "BuildCondition" or "Macro" or "Global" or "Initializer" or "Include" or "GlobalOrType").Select(f=>f.Category+":"+f.Detail));
        }
        foreach(var callback in callbackTargets){
            open.Add("IndirectCallbackRequiresReviewedAdapter");
            var targets=Resolve(callback.Value);if(targets.Length!=1)open.Add("CallbackTargetUnresolved:"+callback.Key);
            // Callback consumers/assignments outside the discovered closure cannot be silently ignored.
            foreach(var f in session.Consumers.GetValueOrDefault(callback.Key)??[]){Fact("CallbackConsumer",Symbol(f));if(!selected.Contains(f))open.Add("CallbackConsumerOutsideClosure:"+Symbol(f));}
            if(selected.Any(f=>f.Body.Any(t=>t.Text==callback.Key)))open.Add("IndirectCallbackRequiresReviewedAdapter");
        }
        foreach(var category in new[]{"Macro","Include","Global","Initializer","Type","CallbackAssignment","CallbackConsumer","BuildCondition","Effect","Assumption"})if(!facts.Any(f=>f.Category==category))Fact(category,"NoneObservedInSupportedCapsule");
        // Only semantic roots/effect contracts participate in pure-equivalence identity. Physical member
        // hashes remain provenance witnesses, not a release whitelist. New globals/effects still fail closure.
        var components=Components(edges);
        if(components.Any(c=>c.Length>1)||edges.Any(e=>e.Value.Contains(e.Key)))Fact("Assumption","MayRecur.NoTerminationProof");
        var identity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Epoch,request.Island,request.Adapter,Roots=semanticRoots.Distinct().Order(StringComparer.Ordinal),
            Effects=facts.Where(f=>f.Category is "Effect" or "Assumption").Select(f=>f.Detail).Distinct().Order(StringComparer.Ordinal),Context="ClosedCapsuleNoBuildBranches"}));
        return create(identity,facts.DistinctBy(f=>f.Category+":"+f.Identity).ToImmutableArray(),open.Order(StringComparer.Ordinal).ToImmutableArray(),components);
    }
    private static ImmutableArray<ImmutableArray<string>> Components(Dictionary<string,List<string>> edges)
    {
        var number=0;var indices=new Dictionary<string,int>();var low=new Dictionary<string,int>();var active=new HashSet<string>();var stack=new Stack<string>();var result=new List<ImmutableArray<string>>();
        void Visit(string id){indices[id]=low[id]=number++;stack.Push(id);active.Add(id);
            foreach(var child in edges.GetValueOrDefault(id)??[]){if(!indices.ContainsKey(child)){Visit(child);low[id]=Math.Min(low[id],low[child]);}else if(active.Contains(child))low[id]=Math.Min(low[id],indices[child]);}
            if(low[id]!=indices[id])return;var component=new List<string>();string value;do{value=stack.Pop();active.Remove(value);component.Add(value);}while(value!=id);result.Add(component.Order(StringComparer.Ordinal).ToImmutableArray());
        }
        foreach(var id in edges.Keys)if(!indices.ContainsKey(id))Visit(id);return result.ToImmutableArray();
    }
}
