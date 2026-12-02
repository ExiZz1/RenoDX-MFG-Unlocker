using System.Text;

namespace RenoDXMfgUnlocker;

internal sealed record SemanticInvocation(string Target,string[] Arguments,string[] Guards,string[] Unresolved,
    string? ResolvedCallee,ContractSpan Source);
internal sealed record SemanticFunctionGraph(string Node,string Symbol,ContractSpan Source,string[] BuildConditions,
    SemanticInvocation[] Calls,string[] Readers,string[] Writers,string[] Unresolved);
internal sealed record SemanticRelationships(SemanticFunctionGraph[] Functions,string[] Unresolved)
{
    internal bool AuthorizesWrite=>false;
}

/// <summary>Bounded guard/call relationship graph. Edges are source observations, never effect-equivalence proofs.</summary>
internal static class CppSemanticRelationships
{
    internal static SemanticRelationships Read(CppContractIndex index,SemanticReader[] readers,SemanticWriterObservation[] writers)
    {
        var functions=index.Blocks.Where(b=>b.Kind=="function").ToArray();
        var callsByOwner=index.Calls.ToLookup(c=>c.Owner);
        var functionsByName=functions.ToLookup(f=>f.Scope+"::"+f.Name,StringComparer.Ordinal);
        CppBlock[] Resolve(CppCall call,CppBlock owner){
            if(call.Name.StartsWith("::",StringComparison.Ordinal))return functionsByName[call.Name].ToArray();
            var parts=owner.Scope.Split("::",StringSplitOptions.RemoveEmptyEntries);
            for(var n=parts.Length;n>=0;n--){var prefix=string.Join("::",parts.Take(n));var result=functionsByName[prefix+"::"+call.Name].ToArray();if(result.Length>0)return result;}
            return [];
        }
        var graphs=new List<SemanticFunctionGraph>();
        foreach(var function in functions){
            index.Budget.Check();var calls=callsByOwner[function].ToArray();
            // Keep disconnected declarations out of the report, not out of the structural index.
            if(calls.Length==0)continue;
            var observations=new List<SemanticInvocation>();var unresolved=new HashSet<string>(StringComparer.Ordinal);
            var body=function.Body;
            void Observe(CppToken[] tokens,string[] guards){
                if(tokens.Length==0)return;
                bool Contains(ContractSpan s)=>Before(tokens[0].Source,s)&&Before(s,tokens[^1].Source);
                foreach(var call in calls.Where(c=>Contains(c.Source))){
                    if(observations.Any(o=>o.Source==call.Source))continue;
                    var candidates=Resolve(call,function);
                    var requirements=new List<string>();if(candidates.Length!=1)requirements.Add(candidates.Length>1?"AmbiguousCallTarget":"ExternalOrUnresolvedCallEffects");
                    var arguments=call.Arguments.Select(a=>index.Constant(a,function.Scope) is {} value?"constant:"+value:CppContractIndex.Text(a)).ToArray();
                    observations.Add(new(call.Name,arguments,guards,requirements.ToArray(),candidates.Length==1?Node(candidates[0]):null,call.Source));
                }
            }
            int StatementEnd(CppToken[] t,int start){
                if(start>=t.Length)return start;
                if(t[start].Text=="{"){var close=CppContractIndex.Matching(t,start);return close<0?t.Length:close+1;}
                for(var p=start;p<t.Length;p++){
                    if(t[p].Text==";")return p+1;
                    if(CppContractIndex.Close(t[p].Text).Length>0){var close=CppContractIndex.Matching(t,p);if(close<0)return t.Length;p=close;}
                }
                return t.Length;
            }
            void Walk(CppToken[] t,string[] guards,int depth){
                index.Budget.Check();if(depth>32){unresolved.Add("GuardDepthExceeded");Observe(t,[..guards,"UnknownDepth"]);return;}
                for(var p=0;p<t.Length;){
                    index.Budget.Check();
                    if(t[p].Text.StartsWith('#')){unresolved.Add("BuildBranchUnresolved");p++;continue;}
                    if(t[p].Text=="if"&&p+1<t.Length&&t[p+1].Text=="("){
                        var end=CppContractIndex.Matching(t,p+1);if(end<0){unresolved.Add("MalformedGuard");Observe(t[p..],guards);return;}
                        var condition=t[(p+2)..end];var value=CppContractIndex.Text(condition);Observe(condition,guards);
                        var next=StatementEnd(t,end+1);var statement=t[(end+1)..next];
                        Walk(Unwrap(statement),[..guards,value],depth+1);
                        var terminal=IsTerminal(statement);
                        if(next<t.Length&&t[next].Text=="else"){
                            var otherEnd=StatementEnd(t,next+1);Walk(Unwrap(t[(next+1)..otherEnd]),[..guards,"!("+value+")"],depth+1);
                            p=otherEnd;
                        }else{
                            // A direct return/throw makes its inverse dominate subsequent statements.
                            if(terminal)guards=[..guards,"!("+value+")"];
                            p=next;
                        }
                        continue;
                    }
                    var stop=StatementEnd(t,p);if(stop<=p)break;
                    var part=t[p..stop];
                    if(part.FirstOrDefault()?.Text is "for" or "while" or "switch" or "try")unresolved.Add("ControlFlowOutsideFiniteSubset");
                    Observe(part,guards);p=stop;
                }
            }
            Walk(body,[],0);
            var ownedReaders=readers.Where(r=>r.Source.File==function.Source.File&&Before(body[0].Source,r.Source)&&Before(r.Source,body[^1].Source)).Select(r=>(r.File??"?")+"|"+(r.Section??"?")+"|"+(r.Key??"?")).Distinct().ToArray();
            var ownedWriters=writers.Where(w=>w.Source.File==function.Source.File&&Before(body[0].Source,w.Source)&&Before(w.Source,body[^1].Source)).SelectMany(w=>w.Assignments).ToArray();
            graphs.Add(new(Node(function),function.Scope+"::"+function.Name,function.Source,function.Conditions,observations.ToArray(),ownedReaders,ownedWriters,
                [..unresolved,"GuardTextIsNotPredicateEquivalence","CallerEffectsAndBuildVariantNotProven"]));
        }
        return new(graphs.ToArray(),["NotAFullCppControlFlowGraph","VirtualCallsMacrosTemplatesAndAliasingUnresolved","NoOperationPermissions"]);
    }
    private static string Node(CppBlock block)=>EvidencePolicy.Id(Encoding.UTF8.GetBytes(block.Source.File+":"+block.Source.Line+":"+block.Source.Column));
    private static bool Before(ContractSpan a,ContractSpan b)=>a.Line<b.Line||a.Line==b.Line&&a.Column<=b.Column;
    private static CppToken[] Unwrap(CppToken[] statement)=>statement.Length>=2&&statement[0].Text=="{"&&CppContractIndex.Matching(statement,0)==statement.Length-1?statement[1..^1]:statement;
    private static bool IsTerminal(CppToken[] statement){statement=Unwrap(statement);return statement.FirstOrDefault()?.Text is "return" or "throw";}
}
