using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal enum LocalRulesStatus { Empty, Staged, ActiveShadow, RecoveredLastKnownGood, HistoricalConfirmed, InvalidDocument, UnsupportedSchema, AuthorityRejected,
    DependencyRejected, DowngradeRejected, Revoked, SubstitutionRejected, CorruptObject, CorruptSecurityState, StaleEvaluation, NoLastKnownGood, NetworkUnavailable, NoNewEvidence, OfflineKnown, OfflineUnknown }
internal sealed class LocalRulesException(LocalRulesStatus status,string message):IOException(message)
{internal LocalRulesStatus Status=>status;}
internal sealed class PreparedDevelopmentRules
{
    internal ValidatedDevelopmentRules Document {get;}
    internal ShadowRuleEvaluation Evaluation {get;}
    internal string EvaluationIdentity {get;}
    private PreparedDevelopmentRules(ValidatedDevelopmentRules document,ShadowRuleEvaluation evaluation){Document=document;Evaluation=evaluation;EvaluationIdentity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(evaluation));}
    internal static PreparedDevelopmentRules Prepare(ReadOnlySpan<byte> bytes,ReviewAnalysisSession session,CancellationToken cancellation=default){
        try{var document=ValidatedDevelopmentRules.Parse(bytes);return new(document,ShadowRuleEngine.Evaluate(document,session,cancellation));}
        catch(JsonException e){throw new LocalRulesException(LocalRulesStatus.InvalidDocument,e.Message);}
        catch(InvalidDataException e){throw new LocalRulesException(e.Message switch{"UnsupportedRuleSchema"=>LocalRulesStatus.UnsupportedSchema,"RuleAuthorityOrScopeMismatch"=>LocalRulesStatus.AuthorityRejected,"UnknownRuleDependency" or "RuleDependencyCycleOrDepth"=>LocalRulesStatus.DependencyRejected,_=>LocalRulesStatus.InvalidDocument},e.Message);}
    }
}
internal sealed class ShadowRuleStage
{
    internal string Pack {get;}internal string Digest {get;}internal string Source {get;}internal string Evaluation {get;}internal long Sequence {get;}
    private ShadowRuleStage(string pack,string digest,string source,string evaluation,long sequence){Pack=pack;Digest=digest;Source=source;Evaluation=evaluation;Sequence=sequence;}
    internal static ShadowRuleStage FromCommittedState(string pack,string digest,string source,string evaluation,long sequence)=>new(pack,digest,source,evaluation,sequence);
}
internal sealed record LocalRulesRead(LocalRulesStatus Status,ValidatedDevelopmentRules? Document,long SecuritySequence,long HighWaterRevision,ImmutableArray<long> KnownRevocations)
{internal bool ProductionAuthority=>false;internal bool HistoricallyConfirmed=>Document is not null&&Document.Pack.Revision<HighWaterRevision;internal ImmutableArray<LocalRulesStatus> Issues {get;init;}=[];}
internal sealed record LocalRuleAudit(long Sequence,string Operation,string Pack,long Revision,string Digest,string Previous,string Identity,DateTimeOffset ObservedUtc);

/// <summary>Same authenticated Evidence Store, isolated DEVELOPMENT shadow namespace; never owner authority.</summary>
internal sealed partial class AdaptiveEvidenceStore
{
    private const string RulesFolder="shadow-rules-v1";
    private sealed record RuleFamily(string Id,long HighWater,Dictionary<long,string> Seen,string? Active,string? Staged,string? StagedSource,string? StagedEvaluation,string[] History,long[] Revoked);
    private sealed record RuleSecurity(int Schema,string Purpose,long Sequence,Dictionary<string,RuleFamily> Families,LocalRuleAudit[] Audit,string AuditHead);
    private string RulesStatePath=>PathFor(RulesFolder,"security.dat");
    private string RuleObjectPath(string digest){if(!EvidencePolicy.Hash(digest))throw new LocalRulesException(LocalRulesStatus.CorruptObject,"Invalid rule object address.");return PathFor(RulesFolder+"/objects",digest+".dat");}
    private RuleSecurity RuleState()
    {
        if(!File.Exists(RulesStatePath)){
            var objects=PathFor(RulesFolder,"objects");if(Directory.Exists(objects)&&Directory.EnumerateFileSystemEntries(objects).Any())throw new LocalRulesException(LocalRulesStatus.CorruptSecurityState,"Missing security state; cannot infer revocations from objects.");
            return new(1,ValidatedDevelopmentRules.Purpose,0,new(StringComparer.Ordinal),[],"");
        }
        try{
            var state=Decode<RuleSecurity>(ReadProtected(RulesStatePath,2*1024*1024+1024));
            if(state.Schema!=1||state.Purpose!=ValidatedDevelopmentRules.Purpose||state.Sequence<0||state.Families is null||state.Families.Count>64||state.Audit is null||state.Audit.Length>128||state.AuditHead is null)throw new InvalidDataException("Invalid rule security record.");
            foreach(var pair in state.Families){var f=pair.Value;if(f is null||pair.Key!=f.Id||!ValidatedDevelopmentRules.Identifier(f.Id)||!f.Id.StartsWith("dev.",StringComparison.Ordinal)||f.HighWater<0||f.Seen is null||f.Seen.Count>128||f.Seen.Any(p=>p.Key<1||p.Key>f.HighWater||!EvidencePolicy.Hash(p.Value))||f.History is not{Length:<=16}||f.History.Any(h=>!EvidencePolicy.Hash(h))||f.Revoked is not{Length:<=512}||f.Revoked.Any(v=>v<1)||f.Revoked.Distinct().Count()!=f.Revoked.Length||f.Active is not null&&!EvidencePolicy.Hash(f.Active)||f.Staged is not null&&(!EvidencePolicy.Hash(f.Staged)||!EvidencePolicy.Hash(f.StagedSource)||!EvidencePolicy.Hash(f.StagedEvaluation)))throw new InvalidDataException("Invalid rule family.");}
            for(var i=0;i<state.Audit.Length;i++){var a=state.Audit[i];if(a is null||a.Sequence<1||a.ObservedUtc.Offset!=TimeSpan.Zero||a.Identity!=AuditId(a)||i>0&&(a.Sequence!=state.Audit[i-1].Sequence+1||a.Previous!=state.Audit[i-1].Identity))throw new InvalidDataException("Invalid rule audit chain.");}
            if(state.Audit.Length>0&&(state.Audit[^1].Identity!=state.AuditHead||state.Audit[^1].Sequence!=state.Sequence))throw new InvalidDataException("Invalid audit head.");
            return state;
        }catch(Exception e)when(e is IOException or InvalidDataException or CryptographicException or JsonException or ArgumentException){throw new LocalRulesException(LocalRulesStatus.CorruptSecurityState,"Rule security state is corrupt: "+e.GetType().Name);}
    }
    private static string AuditId(LocalRuleAudit a)=>EvidencePolicy.Id(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{a.Sequence}|{a.Operation}|{a.Pack}|{a.Revision}|{a.Digest}|{a.Previous}|{a.ObservedUtc:O}")));
    private void CommitRules(RuleSecurity state,string operation,string pack,long revision,string digest)
    {
        var item=new LocalRuleAudit(state.Sequence+1,operation,pack,revision,digest,state.AuditHead,"",DateTimeOffset.UtcNow);item=item with{Identity=AuditId(item)};
        var next=state with{Sequence=item.Sequence,Audit=state.Audit.Append(item).TakeLast(128).ToArray(),AuditHead=item.Identity};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(next,EvidencePolicy.Json);if(bytes.Length>2*1024*1024)throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Rule security budget reached.");
        WriteProtected(RulesStatePath,bytes,true);
    }
    private ValidatedDevelopmentRules ReadRuleObject(string digest)
    {
        try{var bytes=ReadProtected(RuleObjectPath(digest),ValidatedDevelopmentRules.MaxBytes+1024);if(EvidencePolicy.Id(bytes)!=digest)throw new InvalidDataException("Rule content address mismatch.");return ValidatedDevelopmentRules.Parse(bytes);}
        catch(InvalidDataException e)when(e.Message=="UnsupportedRuleSchema"){throw new LocalRulesException(LocalRulesStatus.UnsupportedSchema,e.Message);}
        catch(Exception e)when(e is IOException or InvalidDataException or CryptographicException or JsonException or ArgumentException){throw new LocalRulesException(LocalRulesStatus.CorruptObject,"Invalid rule object: "+e.GetType().Name);}
    }
    internal ShadowRuleStage StageDevelopmentRules(PreparedDevelopmentRules prepared)
    {
        var doc=prepared.Document;var p=doc.Pack;using var lease=Lease();var state=RuleState();
        if(state.Sequence==0&&!File.Exists(RulesStatePath))WriteProtected(RulesStatePath,JsonSerializer.SerializeToUtf8Bytes(state,EvidencePolicy.Json),false);
        var family=state.Families.GetValueOrDefault(p.Id)??new(p.Id,0,[],null,null,null,null,[],[]);
        if(!state.Families.ContainsKey(p.Id)&&state.Families.Count>=64)throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Rule family budget reached.");
        if(family.Revoked.Contains(p.Revision))throw new LocalRulesException(LocalRulesStatus.Revoked,"Known revoked revision.");
        if(p.Revision<family.HighWater)throw new LocalRulesException(LocalRulesStatus.DowngradeRejected,"Rule revision downgrade.");
        if(family.Seen.TryGetValue(p.Revision,out var seen)&&seen!=doc.Identity)throw new LocalRulesException(LocalRulesStatus.SubstitutionRejected,"Same revision has different content.");
        if(family.Seen.Count>=128&&!family.Seen.ContainsKey(p.Revision))throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Rule history budget reached.");
        var objectPath=RuleObjectPath(doc.Identity);
        if(File.Exists(objectPath))_ = ReadRuleObject(doc.Identity);else WriteProtected(objectPath,doc.Bytes.ToArray(),false);
        var revisions=new Dictionary<long,string>(family.Seen){[p.Revision]=doc.Identity};
        state.Families[p.Id]=family with{HighWater=Math.Max(family.HighWater,p.Revision),Seen=revisions,Staged=doc.Identity,StagedSource=prepared.Evaluation.SourceIdentity,StagedEvaluation=prepared.EvaluationIdentity};
        CommitRules(state,"StageDevelopment",p.Id,p.Revision,doc.Identity);
        return ShadowRuleStage.FromCommittedState(p.Id,doc.Identity,prepared.Evaluation.SourceIdentity,prepared.EvaluationIdentity,state.Sequence+1);
    }
    internal void ActivateDevelopmentRules(ShadowRuleStage staged,ReviewAnalysisSession session,CancellationToken cancellation=default)
    {
        // Fresh evaluation happens before the commit lease, then compare the security generation.
        var doc=ReadRuleObject(staged.Digest);var prepared=PreparedDevelopmentRules.Prepare(doc.Bytes.AsSpan(),session,cancellation);
        if(prepared.Document.Pack.Id!=staged.Pack||session.InputIdentity!=staged.Source||prepared.EvaluationIdentity!=staged.Evaluation)throw new LocalRulesException(LocalRulesStatus.StaleEvaluation,"Rule/source evaluation changed.");
        using var lease=Lease();var state=RuleState();
        if(state.Sequence!=staged.Sequence||!state.Families.TryGetValue(staged.Pack,out var f)||f.Staged!=staged.Digest||f.StagedEvaluation!=staged.Evaluation||f.StagedSource!=staged.Source)throw new LocalRulesException(LocalRulesStatus.StaleEvaluation,"Rules changed during validation.");
        if(f.Revoked.Contains(doc.Pack.Revision))throw new LocalRulesException(LocalRulesStatus.Revoked,"Staged revision revoked.");
        if(ReadRuleObject(staged.Digest).Identity!=doc.Identity)throw new LocalRulesException(LocalRulesStatus.SubstitutionRejected,"Staged content changed.");
        var revoked=f.Revoked.Concat(doc.Pack.Revocations.Select(r=>r.Revision)).Distinct().Order().ToArray();if(revoked.Length>512)throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Revocation budget reached.");
        var history=(f.Active is null?f.History:new[]{f.Active}.Concat(f.History)).Distinct(StringComparer.Ordinal).Take(16).ToArray();
        state.Families[f.Id]=f with{Active=staged.Digest,Staged=null,StagedSource=null,StagedEvaluation=null,History=history,Revoked=revoked};
        CommitRules(state,"ActivateShadow",f.Id,doc.Pack.Revision,staged.Digest);
    }
    internal LocalRulesRead ReadDevelopmentRules(string id,bool offline=true)
    {
        using var lease=Lease();var state=RuleState();if(!state.Families.TryGetValue(id,out var f))return new(LocalRulesStatus.Empty,null,state.Sequence,0,[]);
        var candidates=(f.Active is null?f.History:new[]{f.Active}.Concat(f.History)).Distinct(StringComparer.Ordinal).ToArray();bool corrupt=false,revoked=false;var issues=new List<LocalRulesStatus>();
        foreach(var hash in candidates){
            ValidatedDevelopmentRules doc;try{doc=ReadRuleObject(hash);}catch(LocalRulesException e)when(e.Status is LocalRulesStatus.CorruptObject or LocalRulesStatus.UnsupportedSchema){corrupt=true;issues.Add(e.Status);continue;}
            if(doc.Pack.Id!=id||!f.Seen.TryGetValue(doc.Pack.Revision,out var expected)||expected!=hash){corrupt=true;issues.Add(LocalRulesStatus.SubstitutionRejected);continue;}if(f.Revoked.Contains(doc.Pack.Revision)){revoked=true;issues.Add(LocalRulesStatus.Revoked);continue;}
            var status=hash!=f.Active?LocalRulesStatus.RecoveredLastKnownGood:offline?LocalRulesStatus.OfflineKnown:doc.Pack.Revision<f.HighWater?LocalRulesStatus.HistoricalConfirmed:LocalRulesStatus.ActiveShadow;
            return new(status,doc,state.Sequence,f.HighWater,f.Revoked.ToImmutableArray()){Issues=issues.ToImmutableArray()};
        }
        return new(revoked?LocalRulesStatus.Revoked:corrupt?LocalRulesStatus.CorruptObject:LocalRulesStatus.NoLastKnownGood,null,state.Sequence,f.HighWater,f.Revoked.ToImmutableArray()){Issues=issues.ToImmutableArray()};
    }
    internal void RevokeDevelopmentRevision(string id,long revision,string reason)
    {
        if(!ValidatedDevelopmentRules.Identifier(id)||!id.StartsWith("dev.",StringComparison.Ordinal)||revision<1||!ValidatedDevelopmentRules.Identifier(reason))throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Invalid shadow revocation.");
        using var lease=Lease();var state=RuleState();var f=state.Families.GetValueOrDefault(id)??new(id,0,[],null,null,null,null,[],[]);
        if(!state.Families.ContainsKey(id)&&state.Families.Count>=64)throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Rule family budget reached.");
        var revocations=f.Revoked.Append(revision).Distinct().Order().ToArray();if(revocations.Length>512)throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Revocation budget reached.");
        state.Families[id]=f with{Revoked=revocations};CommitRules(state,"RevokeDevelopment",id,revision,reason);
    }
    internal void RollbackDevelopmentRules(string id)
    {
        using var lease=Lease();var state=RuleState();if(!state.Families.TryGetValue(id,out var f))throw new LocalRulesException(LocalRulesStatus.NoLastKnownGood,"No historical rule family.");
        foreach(var hash in f.History){
            ValidatedDevelopmentRules doc;try{doc=ReadRuleObject(hash);}catch(LocalRulesException){continue;}
            if(doc.Pack.Id!=id||f.Revoked.Contains(doc.Pack.Revision))continue;
            state.Families[id]=f with{Active=hash,Staged=null,StagedSource=null,StagedEvaluation=null};CommitRules(state,"ExplicitShadowRollback",id,doc.Pack.Revision,hash);return;
        }
        throw new LocalRulesException(LocalRulesStatus.NoLastKnownGood,"No non-revoked historical rule revision.");
    }
    internal ImmutableArray<LocalRuleAudit> DevelopmentRulesAudit(){using var lease=Lease();return RuleState().Audit.ToImmutableArray();}
    internal long DevelopmentRulesGeneration(){using var lease=Lease();return RuleState().Sequence;}
    internal bool PublishAtDevelopmentRulesGeneration(long expected,Func<bool> publish){using var lease=Lease();return RuleState().Sequence==expected&&publish();}
    internal ImmutableArray<LocalRulesRead> ActiveDevelopmentRules(){
        string[] ids;using(var lease=Lease())ids=RuleState().Families.Keys.Order(StringComparer.Ordinal).ToArray();
        return ids.Select(id=>ReadDevelopmentRules(id)).ToImmutableArray();
    }
    internal void ObserveDevelopmentAvailability(string id,LocalRulesStatus status)
    {
        if(!ValidatedDevelopmentRules.Identifier(id))throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Invalid audit scope.");
        if(status is not(LocalRulesStatus.NetworkUnavailable or LocalRulesStatus.NoNewEvidence or LocalRulesStatus.OfflineUnknown))throw new LocalRulesException(LocalRulesStatus.InvalidDocument,"Invalid availability observation.");
        using var lease=Lease();var state=RuleState();CommitRules(state,status.ToString(),id,0,"");
    }
}
