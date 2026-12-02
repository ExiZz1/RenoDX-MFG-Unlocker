using System.IO;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record SemanticDependencyClosure(string Scope,bool Closed,string Identity,SemanticSourceWitness[] Witnesses,
    string[] LookupBindings,string[] OpenDependencies,string SemanticIdentity);

/// <summary>Closed pure-reader subset only. Runtime/member/indirect dependencies stay open.</summary>
internal static class SemanticProofClosure
{
    internal static SemanticDependencyClosure Capture(CppContractIndex index,CppBlock root)
    {
        var finite=new CppFiniteSemantics(index).Function(root);var pending=new Queue<CppBlock>();pending.Enqueue(root);
        var seen=new HashSet<CppBlock>();var witnesses=new List<SemanticSourceWitness>();var bindings=new List<string>();var open=new HashSet<string>(finite.Requirements,StringComparer.Ordinal);
        if(!finite.Complete)open.Add("PureRootSemanticsIncomplete");
        var functions=index.Blocks.Where(b=>b.Kind=="function").ToArray();
        while(pending.Count>0){
            index.Budget.Check();var owner=pending.Dequeue();if(!seen.Add(owner))continue;if(seen.Count>64){open.Add("DependencyClosureBudget");break;}
            witnesses.Add(SemanticWitnesses.Function(index,owner));
            if(owner.Conditions.Length>0||owner.Body.Any(t=>t.Conditions.Length>0||t.Text.StartsWith('#')))open.Add("BuildContextOpen");
            foreach(var token in owner.Body.Where(t=>t.Identifier)){
                foreach(var source in index.ConstantSources([token],owner.Scope).Where(s=>s!=token.Source&&index.Texts.ContainsKey(s.File)))witnesses.Add(SemanticWitnesses.Region(index,source,source,"ResolvedConstant"));
                if(index.MacroSources.TryGetValue(token.Text,out var macro)&&index.Texts.ContainsKey(macro.File)){witnesses.Add(SemanticWitnesses.Region(index,macro,macro,"MacroDefinition"));open.Add("MacroExpansionSemanticsOpen");}
            }
            foreach(var call in index.Calls.Where(c=>ReferenceEquals(c.Owner,owner))){
                if(call.Name is "GetPrivateProfileIntW" or "::GetPrivateProfileIntW"){
                    bindings.Add("Win32UINT32ProfileReader-v1");if(index.Macros.ContainsKey("GetPrivateProfileIntW")||index.ObjectMacros.Contains("GetPrivateProfileIntW"))open.Add("ShadowedIntrinsic");continue;
                }
                var candidates=functions.Where(f=>call.Name==f.Name||call.Name==f.Scope+"::"+f.Name).ToArray();
                bindings.Add(call.Name+"=>"+string.Join("|",candidates.Select(f=>f.Scope+"::"+f.Name+":"+CppContractIndex.Text(f.Header)).Order(StringComparer.Ordinal)));
                if(candidates.Length!=1){open.Add("UnresolvedOrAmbiguousCallee:"+call.Name);continue;}
                pending.Enqueue(candidates[0]);
            }
        }
        var unique=witnesses.DistinctBy(w=>w.File+":"+w.Start.Line+":"+w.Start.Column+":"+w.Role).ToArray();
        var signature=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Scope="PureConfigReaderFunction",Parts=unique.Select(w=>w.Role+":"+w.TokenIdentity).Order(StringComparer.Ordinal),Bindings=bindings.Distinct().Order(StringComparer.Ordinal)}));
        return new("PureConfigReaderFunction",open.Count==0,signature,unique,bindings.Distinct().Order(StringComparer.Ordinal).ToArray(),open.Order(StringComparer.Ordinal).ToArray(),finite.Complete?EvidencePolicy.Id(Encoding.UTF8.GetBytes(finite.Canonical)):"");
    }
    internal static string Save(AdaptiveEvidenceStore store,string snapshot,SemanticDependencyClosure closure)
    {
        ValidateWitnesses(store.Load(snapshot),closure);
        var rules=AdaptiveSemanticAnalyzer.RulePrefix+closure.Identity;
        store.SaveProof(new("phase3b-closed-reader",rules,snapshot,closure.Closed?DeclarationState.Recognized:DeclarationState.Partial,
            closure.Witnesses.Take(120).Select(w=>w.File+"@"+w.Start.Line+":"+w.Start.Column+"#"+w.MemberSha256+"#"+w.RegionSha256).Prepend("SemanticIdentity="+closure.SemanticIdentity).ToArray(),
            closure.OpenDependencies.Prepend("Scope="+closure.Scope).Prepend("NoOperationPermission").Take(128).ToArray()));return rules;
    }
    // A receipt hit after fresh binding/closure validation. This does not skip source analysis or grant permission.
    internal static bool ReuseReceipt(AdaptiveEvidenceStore store,string previousSnapshot,SemanticDependencyClosure previous,string currentSnapshot,SemanticDependencyClosure current)
    {
        ValidateWitnesses(store.Load(previousSnapshot),previous);ValidateWitnesses(store.Load(currentSnapshot),current);
        if(!previous.Closed||!current.Closed||previous.Identity!=current.Identity||previous.SemanticIdentity!=current.SemanticIdentity)return false;
        var old=store.LoadProof(previousSnapshot,"phase3b-closed-reader",AdaptiveSemanticAnalyzer.RulePrefix+previous.Identity);
        if(old is null||old.State!=DeclarationState.Recognized||!old.Evidence.Contains("SemanticIdentity="+previous.SemanticIdentity))return false;
        Save(store,currentSnapshot,current);return true;
    }
    private static void ValidateWitnesses(EvidenceSnapshot snapshot,SemanticDependencyClosure closure)
    {
        if(closure.Witnesses.Length is <1 or >120||!EvidencePolicy.Hash(closure.Identity))throw new InvalidDataException("Invalid semantic closure.");
        foreach(var witness in closure.Witnesses){var source=snapshot.Sources.SingleOrDefault(s=>s.Path==witness.File);
            if(source is null||source.Sha256!=witness.MemberSha256)throw new InvalidDataException("Dependency source binding changed.");}
        var index=new CppContractIndex(snapshot.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal),new ContractBudget(default));
        var first=closure.Witnesses[0];var roots=index.Blocks.Where(b=>b.Kind=="function"&&b.Header.FirstOrDefault()?.Source==first.Start&&b.End==first.End).ToArray();
        if(roots.Length!=1)throw new InvalidDataException("Proof root is not uniquely bound.");
        var fresh=Capture(index,roots[0]);
        if(fresh.Closed!=closure.Closed||fresh.Scope!=closure.Scope||fresh.Identity!=closure.Identity||fresh.SemanticIdentity!=closure.SemanticIdentity
            ||!fresh.Witnesses.SequenceEqual(closure.Witnesses)||!fresh.LookupBindings.SequenceEqual(closure.LookupBindings)||!fresh.OpenDependencies.SequenceEqual(closure.OpenDependencies))
            throw new InvalidDataException("Semantic dependency closure differs from source revalidation.");
    }
}
