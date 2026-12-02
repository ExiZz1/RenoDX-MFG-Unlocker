using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed class PreparedSignedRules
{
    internal VerifiedAdaptiveRules Document {get;}
    internal ShadowRuleEvaluation Evaluation {get;}
    internal string EvaluationIdentity {get;}
    private PreparedSignedRules(VerifiedAdaptiveRules document,ShadowRuleEvaluation evaluation){Document=document;Evaluation=evaluation;EvaluationIdentity=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(evaluation));}
    internal static PreparedSignedRules Evaluate(VerifiedAdaptiveRules document,ReviewAnalysisSession session,CancellationToken cancellation=default){
        if(document.Payload.Purpose!=AdaptiveSignedProtocol.PackPurpose)throw new AdaptiveSignatureException("NotRulePack");
        return new(document,ShadowRuleEngine.Evaluate(document,session,cancellation));
    }
}
internal sealed record SignedRulesRead(LocalRulesStatus Status,VerifiedAdaptiveRules? Document,long Generation,long HighWater,ImmutableArray<long> Revoked,ImmutableArray<string> Issues)
{internal bool ProductionAuthority=>false;}
internal sealed record SignedRuleStage(string Authority,string Pack,string Digest,string Source,string Evaluation,long Generation);

/// <summary>Local isolated test-authority lifecycle in the existing Evidence Store. Never a production rule source.</summary>
internal sealed partial class AdaptiveEvidenceStore
{
    private sealed record SignedFamily(long HighWater,Dictionary<long,string> Seen,string? Active,string? Staged,string? Source,string? Evaluation,string[] History,long[] Revoked);
    private sealed record SignedSecurity(int Schema,string Authority,long Sequence,Dictionary<string,AdaptivePublicKey> Keys,
        Dictionary<string,SignedFamily> Families,Dictionary<string,long> ControlHighWater,LocalRuleAudit[] Audit,string AuditHead);
    private string SignedFolder(AdaptiveTestAuthority a)=>"signed-test-rules-v1/"+a.Identity;
    private string SignedStatePath(AdaptiveTestAuthority a)=>PathFor(SignedFolder(a),"security.dat");
    private string SignedObjectPath(AdaptiveTestAuthority a,string digest){if(!EvidencePolicy.Hash(digest))throw new AdaptiveSignatureException("CorruptObject");return PathFor(SignedFolder(a)+"/objects",digest+".dat");}
    private static SignedFamily NewSignedFamily()=>new(0,[],null,null,null,null,[],[]);
    private SignedSecurity SignedState(AdaptiveTestAuthority a){
        try{
            if(!File.Exists(SignedStatePath(a))){
                var dir=PathFor(SignedFolder(a),"");if(Directory.Exists(dir)&&Directory.EnumerateFileSystemEntries(dir).Any())throw new AdaptiveSignatureException("CorruptTrustState");
                return new(1,a.Identity,0,new(){{a.Root.Id,a.Root}},[],[],[],"");
            }
            var s=Decode<SignedSecurity>(ReadProtected(SignedStatePath(a),2*1024*1024+1024));
            if(s.Schema!=1||s.Authority!=a.Identity||s.Sequence<0||s.Keys is null||s.Keys.Count is <1 or >32||s.Families is null||s.Families.Count>64||s.ControlHighWater is null||s.ControlHighWater.Count>128||s.ControlHighWater.Any(p=>p.Value is <1 or >1000000000)||s.Audit is null||s.Audit.Length>128)throw new AdaptiveSignatureException("CorruptTrustState");
            if(!s.Keys.TryGetValue(a.Root.Id,out var root)||root.Id!=a.Root.Id||root.Spki!=a.Root.Spki||root.Fingerprint!=a.Root.Fingerprint)throw new AdaptiveSignatureException("RootPinChanged");
            foreach(var pair in s.Keys){if(pair.Value is null||pair.Key!=pair.Value.Id)throw new AdaptiveSignatureException("CorruptTrustState");AdaptiveSignedProtocol.CheckKey(pair.Value);}
            foreach(var pair in s.Families){var f=pair.Value;
                if(!ValidatedDevelopmentRules.Identifier(pair.Key)||!pair.Key.StartsWith("test.",StringComparison.Ordinal)||f is null||f.HighWater is <0 or >1000000000||f.Seen is null||f.Seen.Count>128||f.Seen.Any(p=>p.Key<1||p.Key>f.HighWater||!EvidencePolicy.Hash(p.Value))||f.History is not{Length:<=16}||f.History.Any(h=>!EvidencePolicy.Hash(h))||f.Revoked is not{Length:<=512}||f.Revoked.Any(r=>r is <1 or >1000000000)||f.Revoked.Distinct().Count()!=f.Revoked.Length||f.Active is not null&&!f.Seen.ContainsValue(f.Active)||f.History.Any(h=>!f.Seen.ContainsValue(h))||f.Staged is null&&(f.Source is not null||f.Evaluation is not null)||f.Staged is not null&&(!f.Seen.ContainsValue(f.Staged)||!EvidencePolicy.Hash(f.Source)||!EvidencePolicy.Hash(f.Evaluation)))throw new AdaptiveSignatureException("CorruptTrustState");
            }
            for(var i=0;i<s.Audit.Length;i++){var item=s.Audit[i];if(item is null||item.Identity!=AuditId(item)||item.Sequence<1||item.ObservedUtc.Offset!=TimeSpan.Zero||i>0&&(item.Previous!=s.Audit[i-1].Identity||item.Sequence!=s.Audit[i-1].Sequence+1))throw new AdaptiveSignatureException("CorruptAudit");}
            if(s.Sequence==0?(s.Audit.Length!=0||s.AuditHead!=""):(s.Audit.Length==0||s.Audit[^1].Identity!=s.AuditHead||s.Audit[^1].Sequence!=s.Sequence))throw new AdaptiveSignatureException("CorruptAudit");
            return s;
        }catch(AdaptiveSignatureException){throw;}
        catch(Exception e)when(e is IOException or CryptographicException or JsonException or InvalidDataException or ArgumentException){throw new AdaptiveSignatureException("CorruptTrustState");}
    }
    private void InitializeSigned(AdaptiveTestAuthority a,SignedSecurity state){if(!File.Exists(SignedStatePath(a)))WriteProtected(SignedStatePath(a),JsonSerializer.SerializeToUtf8Bytes(state,EvidencePolicy.Json),false);}
    private void CommitSigned(AdaptiveTestAuthority a,SignedSecurity s,string operation,string id,long revision,string digest){
        var item=new LocalRuleAudit(checked(s.Sequence+1),operation,id,revision,digest,s.AuditHead,"",DateTimeOffset.UtcNow);item=item with{Identity=AuditId(item)};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(s with{Sequence=item.Sequence,Audit=s.Audit.Append(item).TakeLast(128).ToArray(),AuditHead=item.Identity},EvidencePolicy.Json);
        if(bytes.Length>2*1024*1024)throw new AdaptiveSignatureException("SecurityStateBudget");WriteProtected(SignedStatePath(a),bytes,true);
    }
    private VerifiedAdaptiveRules ReadSignedObject(AdaptiveTestAuthority a,SignedSecurity s,string hash){
        try{var bytes=ReadProtected(SignedObjectPath(a,hash),AdaptiveSignedProtocol.MaxEnvelope+1024);if(EvidencePolicy.Id(bytes)!=hash)throw new AdaptiveSignatureException("CorruptObject");return VerifiedAdaptiveRules.Authenticate(bytes,a,s.Keys,true);}
        catch(AdaptiveSignatureException){throw;}catch(Exception e)when(e is IOException or CryptographicException or InvalidDataException){throw new AdaptiveSignatureException("CorruptObject");}
    }
    private void PutSignedObject(AdaptiveTestAuthority a,SignedSecurity s,VerifiedAdaptiveRules doc){var path=SignedObjectPath(a,doc.Identity);if(File.Exists(path))_ = ReadSignedObject(a,s,doc.Identity);else WriteProtected(path,doc.Bytes.ToArray(),false);}
    internal VerifiedAdaptiveRules VerifySignedTestRules(AdaptiveTestAuthority a,ReadOnlySpan<byte> envelope){using var lease=Lease();return VerifiedAdaptiveRules.Authenticate(envelope,a,SignedState(a).Keys);}
    internal SignedRuleStage StageSignedTestRules(AdaptiveTestAuthority a,PreparedSignedRules prepared){
        using var lease=Lease();var s=SignedState(a);var doc=VerifiedAdaptiveRules.Authenticate(prepared.Document.Bytes.AsSpan(),a,s.Keys);var p=doc.Payload;
        if(prepared.Document.AuthorityIdentity!=a.Identity||p.Purpose!=AdaptiveSignedProtocol.PackPurpose||prepared.Evaluation.PackIdentity!=doc.Identity)throw new AdaptiveSignatureException("WrongAuthorityOrEvaluation");
        var f=s.Families.GetValueOrDefault(p.Id)??NewSignedFamily();CheckSignedImport(f,doc);
        if(!s.Families.ContainsKey(p.Id)&&s.Families.Count>=64||!f.Seen.ContainsKey(p.Revision)&&f.Seen.Count>=128)throw new AdaptiveSignatureException("FamilyBudget");
        InitializeSigned(a,s);PutSignedObject(a,s,doc);
        var seen=new Dictionary<long,string>(f.Seen){[p.Revision]=doc.Identity};
        s.Families[p.Id]=f with{HighWater=Math.Max(f.HighWater,p.Revision),Seen=seen,Staged=doc.Identity,Source=prepared.Evaluation.SourceIdentity,Evaluation=prepared.EvaluationIdentity};
        CommitSigned(a,s,"SignedTestStage",p.Id,p.Revision,doc.Identity);return new(a.Identity,p.Id,doc.Identity,prepared.Evaluation.SourceIdentity,prepared.EvaluationIdentity,s.Sequence+1);
    }
    private static void CheckSignedImport(SignedFamily f,VerifiedAdaptiveRules doc){
        var p=doc.Payload;if(f.Revoked.Contains(p.Revision))throw new AdaptiveSignatureException("RevokedRule");
        if(p.Revision<f.HighWater)throw new AdaptiveSignatureException("Downgrade");
        if(f.Seen.TryGetValue(p.Revision,out var known)&&known!=doc.Identity)throw new AdaptiveSignatureException("SameRevisionSubstitution");
    }
    internal void ActivateSignedTestRules(AdaptiveTestAuthority a,SignedRuleStage stage,ReviewAnalysisSession session,CancellationToken cancellation=default){
        if(stage.Authority!=a.Identity)throw new AdaptiveSignatureException("WrongAuthority");VerifiedAdaptiveRules doc;
        using(var lease=Lease()){var s=SignedState(a);if(s.Sequence!=stage.Generation)throw new AdaptiveSignatureException("StaleEvaluation");doc=ReadSignedObject(a,s,stage.Digest);}
        // Heavy source work runs outside the store lease. Same session, no C++ reparse or UI-thread dispatch.
        var prepared=PreparedSignedRules.Evaluate(doc,session,cancellation);
        if(session.InputIdentity!=stage.Source||prepared.EvaluationIdentity!=stage.Evaluation)throw new AdaptiveSignatureException("StaleEvaluation");
        using var finalLease=Lease();var state=SignedState(a);cancellation.ThrowIfCancellationRequested();
        if(state.Sequence!=stage.Generation||!state.Families.TryGetValue(stage.Pack,out var f)||f.Staged!=stage.Digest||f.Source!=stage.Source||f.Evaluation!=stage.Evaluation)throw new AdaptiveSignatureException("StaleEvaluation");
        var current=ReadSignedObject(a,state,stage.Digest);
        if(current.Payload.Id!=stage.Pack||current.Payload.Purpose!=AdaptiveSignedProtocol.PackPurpose||current.Identity!=doc.Identity)throw new AdaptiveSignatureException("StaleEvaluation");
        // A retiring signer can preserve history, but cannot authorize a newly activated pack.
        _ = VerifiedAdaptiveRules.Authenticate(current.Bytes.AsSpan(),a,state.Keys);
        CheckSignedImport(f,current);var revoked=f.Revoked.Concat(current.Payload.Revocations.Select(r=>r.Revision)).Distinct().Order().ToArray();if(revoked.Length>512)throw new AdaptiveSignatureException("RevocationBudget");
        var history=(f.Active is null?f.History:new[]{f.Active}.Concat(f.History)).Distinct().Take(16).ToArray();
        state.Families[stage.Pack]=f with{Active=stage.Digest,Staged=null,Source=null,Evaluation=null,History=history,Revoked=revoked};
        CommitSigned(a,state,"SignedTestShadowActivate",stage.Pack,current.Payload.Revision,current.Identity);
    }
    private SignedRulesRead SelectSigned(AdaptiveTestAuthority a,SignedSecurity s,string id,bool historyOnly){
        if(!s.Families.TryGetValue(id,out var f))return new(LocalRulesStatus.Empty,null,s.Sequence,0,[],[]);
        var issues=new List<string>();var hashes=(historyOnly?f.History.Where(h=>h!=f.Active):f.Active is null?f.History:new[]{f.Active}.Concat(f.History)).Distinct();
        foreach(var hash in hashes){try{
            var doc=ReadSignedObject(a,s,hash);var p=doc.Payload;
            if(p.Purpose!=AdaptiveSignedProtocol.PackPurpose||p.Id!=id||!f.Seen.TryGetValue(p.Revision,out var seen)||seen!=hash)throw new AdaptiveSignatureException("ObjectBinding");
            if(f.Revoked.Contains(p.Revision))throw new AdaptiveSignatureException("RevokedRule");
            return new(hash==f.Active?LocalRulesStatus.OfflineKnown:LocalRulesStatus.RecoveredLastKnownGood,doc,s.Sequence,f.HighWater,f.Revoked.ToImmutableArray(),issues.ToImmutableArray());
        }catch(AdaptiveSignatureException e){issues.Add(e.Reason);}}
        return new(issues.Contains("RevokedRule")?LocalRulesStatus.Revoked:LocalRulesStatus.NoLastKnownGood,null,s.Sequence,f.HighWater,f.Revoked.ToImmutableArray(),issues.ToImmutableArray());
    }
    internal SignedRulesRead ReadSignedTestRules(AdaptiveTestAuthority a,string id){using var lease=Lease();var s=SignedState(a);return SelectSigned(a,s,id,false);}
    internal SignedRulesRead RecoverSignedTestRules(AdaptiveTestAuthority a,string id){
        using var lease=Lease();var s=SignedState(a);var result=SelectSigned(a,s,id,false);
        if(result.Document is null)throw new AdaptiveSignatureException("NoLastKnownGood");
        if(result.Status!=LocalRulesStatus.RecoveredLastKnownGood)return result;
        var f=s.Families[id];s.Families[id]=f with{Active=result.Document.Identity,Staged=null,Source=null,Evaluation=null,History=f.History.Where(h=>h!=result.Document.Identity).ToArray()};
        CommitSigned(a,s,"SignedTestRecover",id,result.Document.Payload.Revision,result.Document.Identity);
        return result with{Generation=s.Sequence+1};
    }
    internal void RollbackSignedTestRules(AdaptiveTestAuthority a,string id){
        using var lease=Lease();var s=SignedState(a);var result=SelectSigned(a,s,id,true);
        if(result.Document is null)throw new AdaptiveSignatureException("NoLastKnownGood");var f=s.Families[id];
        var history=(f.Active is null?f.History:new[]{f.Active}.Concat(f.History)).Where(h=>h!=result.Document.Identity).Distinct().Take(16).ToArray();
        s.Families[id]=f with{Active=result.Document.Identity,Staged=null,Source=null,Evaluation=null,History=history};
        CommitSigned(a,s,"SignedTestRollback",id,result.Document.Payload.Revision,result.Document.Identity);
    }
    internal void ApplySignedTestControl(AdaptiveTestAuthority a,ReadOnlySpan<byte> bytes){
        using var lease=Lease();var s=SignedState(a);var doc=VerifiedAdaptiveRules.Authenticate(bytes,a,s.Keys);var p=doc.Payload;
        if(p.Purpose==AdaptiveSignedProtocol.PackPurpose)throw new AdaptiveSignatureException("ControlPurposeRequired");
        if(p.Purpose==AdaptiveSignedProtocol.TransitionPurpose&&p.Id!="test.trust")throw new AdaptiveSignatureException("TrustStreamIdentity");
        var control=p.Purpose+"/"+p.Id;
        if(s.ControlHighWater.TryGetValue(control,out var high)&&p.Revision<=high)throw new AdaptiveSignatureException("ControlReplayOrDowngrade");
        if(!s.ControlHighWater.ContainsKey(control)&&s.ControlHighWater.Count>=128)throw new AdaptiveSignatureException("ControlBudget");
        if(p.Purpose==AdaptiveSignedProtocol.RevokePurpose){
            var f=s.Families.GetValueOrDefault(p.Id)??NewSignedFamily();if(!s.Families.ContainsKey(p.Id)&&s.Families.Count>=64)throw new AdaptiveSignatureException("FamilyBudget");
            var revoked=f.Revoked.Concat(p.Revocations.Select(r=>r.Revision)).Distinct().Order().ToArray();if(revoked.Length>512)throw new AdaptiveSignatureException("RevocationBudget");s.Families[p.Id]=f with{Revoked=revoked};
        }else{
            var t=p.Transition!;
            if(t.Retire.Concat(t.Revoke).Any(k=>!s.Keys.ContainsKey(k))||t.Retire.Any(k=>s.Keys[k].State!=AdaptiveKeyState.Active))throw new AdaptiveSignatureException("InvalidKeyStateTransition");
            if(t.AddKey is not null){if(s.Keys.ContainsKey(t.AddKey.Id)||s.Keys.Values.Any(k=>k.Fingerprint==t.AddKey.Fingerprint)||s.Keys.Count>=32)throw new AdaptiveSignatureException("KeyIdentityReuse");s.Keys.Add(t.AddKey.Id,t.AddKey);}
            foreach(var id in t.Retire)s.Keys[id]=s.Keys[id] with{State=AdaptiveKeyState.Retiring};
            foreach(var id in t.Revoke)s.Keys[id]=s.Keys[id] with{State=AdaptiveKeyState.Revoked};
        }
        InitializeSigned(a,SignedState(a)); // Persist the pinned initial trust before the first immutable object.
        PutSignedObject(a,SignedState(a),doc);s.ControlHighWater[control]=p.Revision;CommitSigned(a,s,p.Purpose,p.Id,p.Revision,doc.Identity);
    }
    internal long SignedTestRulesGeneration(AdaptiveTestAuthority a){using var lease=Lease();return SignedState(a).Sequence;}
    internal bool PublishAtSignedTestRulesGeneration(AdaptiveTestAuthority a,long generation,Func<bool> publish){using var lease=Lease();return SignedState(a).Sequence==generation&&publish();}
    internal ImmutableArray<LocalRuleAudit> SignedTestRulesAudit(AdaptiveTestAuthority a){using var lease=Lease();return SignedState(a).Audit.ToImmutableArray();}
}
