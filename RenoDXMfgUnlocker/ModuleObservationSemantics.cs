using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record ModulePredicateProof(bool Complete,string[] Modules,string Truth,string Identity,
    SemanticSourceWitness[] Sources,string[] Reasons,string[] ObservationOrder);

/// <summary>Boolean expressions over Win32 module-observation results, not module ownership or runtime safety.</summary>
internal static class ModuleObservationSemantics
{
    private sealed record Expr(string Op,string? Atom,Expr? A=null,Expr? B=null){
        internal bool Evaluate(IReadOnlyDictionary<string,bool> values)=>Op switch{"atom"=>values[Atom!],"true"=>true,"false"=>false,"!"=>!A!.Evaluate(values),"&&"=>A!.Evaluate(values)&&B!.Evaluate(values),"||"=>A!.Evaluate(values)||B!.Evaluate(values),_=>false};
    }
    internal static ModulePredicateProof[] Read(CppContractIndex index)
    {
        var result=new List<ModulePredicateProof>();var functions=index.Blocks.Where(b=>b.Kind=="function").ToArray();
        foreach(var root in functions){
            var modules=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var sources=new List<SemanticSourceWitness>();var reasons=new List<string>();
            var observationOrder=new List<string>();
            Expr? Function(CppBlock owner,int depth){
                index.Budget.Check();if(depth>16||owner.Conditions.Length>0||owner.Body.Any(t=>t.Conditions.Length>0||t.Text.StartsWith('#')))return null;
                var header=owner.Header.Where(t=>t.Text is not("inline" or "static" or "constexpr")).ToArray();
                if(header.FirstOrDefault()?.Text!="bool")return null;
                var locals=new Dictionary<string,Expr>(StringComparer.Ordinal);Expr? returned=null;
                Expr? Parse(CppToken[] t,int nesting){
                    index.Budget.Check();if(nesting>32||t.Length==0||t.Length>4096)return null;
                    while(t.Length>1&&t[0].Text=="("&&CppContractIndex.Matching(t,0)==t.Length-1)t=t[1..^1];
                    foreach(var op in new[]{"||","&&"}){var level=0;for(var p=t.Length-1;p>0;p--){if(t[p].Text==")")level++;if(t[p].Text=="(")level--;if(level!=0||t[p].Text!=op)continue;
                        var a=Parse(t[..p],nesting+1);var b=Parse(t[(p+1)..],nesting+1);return a is null||b is null?null:new(op,null,a,b);}}
                    if(t.Length>=3&&t[^1].Text=="nullptr"&&t[^2].Text is "==" or "!="){
                        var a=Parse(t[..^2],nesting+1);return a is null?null:t[^2].Text=="!="?a:new("!",null,a);
                    }
                    if(t[0].Text=="!"){var inner=Parse(t[1..],nesting+1);return inner is null?null:new("!",null,inner);}
                    if(t.Length==1){if(locals.TryGetValue(t[0].Text,out var value))return value;if(t[0].Text is "true" or "false")return new(t[0].Text,null);}
                    var open=Array.FindIndex(t,n=>n.Text=="(");if(open<1||CppContractIndex.Matching(t,open)!=t.Length-1)return null;
                    var name=string.Concat(t[..open].Select(n=>n.Text));var args=CppContractIndex.Split(t[(open+1)..^1]);
                    if(name is "GetModuleHandleW" or "::GetModuleHandleW"){
                        if(args.Length!=1||index.Macros.ContainsKey("GetModuleHandleW")||index.ObjectMacros.Contains("GetModuleHandleW")||functions.Any(f=>f.Name=="GetModuleHandleW"))return null;
                        var module=index.WideString(args[0],owner.Scope);if(module is null||module.Length>160||!modules.Add(module.ToLowerInvariant()))return null;
                        observationOrder.Add(module.ToLowerInvariant());return new("atom",module.ToLowerInvariant());
                    }
                    if(args.Length!=0)return null;
                    var candidates=functions.Where(f=>name==f.Name||name==f.Scope+"::"+f.Name).ToArray();return candidates.Length==1?Function(candidates[0],depth+1):null;
                }
                foreach(var statement in CppContractIndex.Split(owner.Body,";")){
                    if(statement.Length==0)continue;if(returned is not null)return null;
                    if(statement[0].Text=="return"){returned=Parse(statement[1..],0);if(returned is null)return null;continue;}
                    var eq=Array.FindIndex(statement,t=>t.Text=="=");if(eq<2||!statement.Take(eq-1).Any(t=>t.Text=="const")||statement.Take(eq).Any(t=>t.Text=="volatile"))return null;
                    var type=statement.Take(eq-1).Where(t=>t.Text is not("const" or "constexpr")).Select(t=>t.Text).ToArray();if(type.Length!=1||type[0] is not("auto" or "HMODULE" or "bool"))return null;
                    var binding=Parse(statement[(eq+1)..],0);if(binding is null||!locals.TryAdd(statement[eq-1].Text,binding))return null;
                }
                if(returned is not null)sources.Add(SemanticWitnesses.Function(index,owner));return returned;
            }
            var expr=Function(root,0);if(expr is null||modules.Count==0)continue;
            if(modules.Count>8){reasons.Add("ModulePredicateBudget");continue;}
            if(index.Diagnostics.Any(d=>d.Source.File==root.Source.File&&d.Code is "UnbalancedSyntax" or "IncompleteBlock" or "UnterminatedLiteral")){reasons.Add("MalformedModuleSource");continue;}
            var ordered=modules.Order(StringComparer.Ordinal).ToArray();var values=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);var truth=new StringBuilder();
            for(var row=0;row<(1<<ordered.Length);row++){for(var bit=0;bit<ordered.Length;bit++)values[ordered[bit]]=(row&(1<<bit))!=0;truth.Append(expr.Evaluate(values)?'1':'0');}
            var canonical=JsonSerializer.Serialize(new{Modules=ordered,Truth=truth.ToString(),ObservationOrder=observationOrder});result.Add(new(true,ordered,truth.ToString(),EvidencePolicy.Id(Encoding.UTF8.GetBytes(canonical)),sources.Distinct().ToArray(),["Scope:BooleanExpressionOverApiObservations","NotActualModuleOwnershipOrRuntimeEvidence"],observationOrder.ToArray()));
        }
        return result.DistinctBy(p=>p.Identity+":"+p.Sources.Last().File+":"+p.Sources.Last().Start.Line).ToArray();
    }
}
