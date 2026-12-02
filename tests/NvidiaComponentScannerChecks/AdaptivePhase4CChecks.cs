using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase4CChecks
{
    private static readonly List<object> Metrics=[];
    private const string Code="bool Gate(){return GetPrivateProfileIntW(L\"DLSSG\",L\"FutureSetting\",0,L\"MFGAdaUnlock.ini\")!=0;}";
    private static ReviewAnalysisSession Session(string code=Code)=>new(new Dictionary<string,string>{{"src/addons/mfgunlock/capsule.hpp",code}});
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase4c purpose bound RSA exact bytes reject cross protocol signatures and malformed envelopes",Cryptography);
        yield return("phase4c authenticated unsafe schema adapters paths and dependencies are rejected",Schema);
        yield return("phase4c signed shadow lifecycle keeps source binary permissions and review independent",Lifecycle);
        yield return("phase4c signed revocations rollback and offline recovery never restore revoked rules",Revocation);
        yield return("phase4c trust transitions bind public pins and reject revoked retiring unknown keys",Rotation);
        yield return("phase4c protected trust staging and LKG corruption fail closed",Corruption);
        yield return("phase4c signed rules changes cancellation and A B A prevent stale publication",Concurrency);
        yield return("phase4c signed future metadata remains declarative with measured shared session overhead",Performance);
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly RSA Key=RSA.Create(3072);
        internal readonly string Path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"RenoDX-Phase4C",Guid.NewGuid().ToString("N"));
        internal AdaptiveTestAuthority Authority {get;}
        internal AdaptiveEvidenceStore Store {get;}
        internal Fixture(){Authority=AdaptiveTestAuthority.Pin("test.owner",Public(Key,"root"));Store=new(Path);}
        internal byte[] Sign(SignedAdaptivePayload p,RSA? key=null,string? domain=null,byte[]? raw=null){var bytes=raw??AdaptiveSignedProtocol.Serialize(p);return AdaptiveSignedProtocol.Envelope(bytes,(key??Key).SignData(AdaptiveSignedProtocol.SigningBytes(domain??p.Purpose,bytes),HashAlgorithmName.SHA256,RSASignaturePadding.Pss));}
        internal VerifiedAdaptiveRules Verify(byte[] bytes)=>Store.VerifySignedTestRules(Authority,bytes);
        internal SignedRuleStage Stage(byte[] bytes,ReviewAnalysisSession session)=>Store.StageSignedTestRules(Authority,PreparedSignedRules.Evaluate(Verify(bytes),session));
        internal void Activate(byte[] bytes,ReviewAnalysisSession session){var stage=Stage(bytes,session);Store.ActivateSignedTestRules(Authority,stage,session);}
        internal SignedRulesRead Read()=>Store.ReadSignedTestRules(Authority,"test.settings");
        internal string Object(string digest)=>System.IO.Path.Combine(Path,"signed-test-rules-v1",Authority.Identity,"objects",digest+".dat");
        internal void Control(SignedAdaptivePayload p,RSA? key=null)=>Store.ApplySignedTestControl(Authority,Sign(p,key));
        public void Dispose(){Key.Dispose();var resolved=System.IO.Path.GetFullPath(Path);var expected=System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"RenoDX-Phase4C"))+System.IO.Path.DirectorySeparatorChar;if(!resolved.StartsWith(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unsafe test cleanup");if(Directory.Exists(resolved))Directory.Delete(resolved,true);}
    }
    private static AdaptivePublicKey Public(RSA rsa,string id){var bytes=rsa.ExportSubjectPublicKeyInfo();return new(id,Convert.ToBase64String(bytes),Convert.ToHexString(SHA256.HashData(bytes)),AdaptiveKeyState.Active);}
    private static LocalIntegrationRule Predicate(string id="setting",string key="FutureSetting")=>new(id,RuleTarget.Settings,RuleRoute.SourceObservation,LocalRuleKind.SemanticPredicate,["predicate-v1"],[new(RulePredicateKind.ReaderDefaultEquals,RuleConfigFile.MFGAdaUnlock,"DLSSG",key,"0")],null,null,[],[],["ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"],[]);
    private static SignedAdaptivePayload Pack(long rev=1)=>new(AdaptiveSignedProtocol.Protocol,1,AdaptiveSignedProtocol.PackPurpose,"IsolatedTestAuthority","test.owner","root","test.settings",rev,"adaptive-shadow-v1",["predicate-v1","boundary-v1","catalog-v1"],
        [Predicate(),new("hosted",RuleTarget.HostedStreamline,RuleRoute.D3D12Hosted,LocalRuleKind.BoundaryObservation,["boundary-v1"],[],new(BoundaryAdapter.PureConfigReader,[new("Gate")],true,"pending-real-review"),null,[],[],["ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"],[]),
         new("sdk",RuleTarget.SdkDependencies,RuleRoute.SourceObservation,LocalRuleKind.DependencyProfile,["catalog-v1"],[],null,new("Streamline2",["future.dll"]),[],[],["ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"],[])],[],null);
    private static SignedAdaptivePayload Revoke(long messageRev,params long[] revisions)=>Pack(messageRev) with{Purpose=AdaptiveSignedProtocol.RevokePurpose,Adapters=[],Rules=[],Revocations=revisions.Select(r=>new RuleRevocation(r,"owner-test-revocation")).ToImmutableArray()};
    private static SignedAdaptivePayload Transition(long rev,AdaptivePublicKey? add=null,ImmutableArray<string> retire=default,ImmutableArray<string> revoke=default)=>Pack(rev) with{Id="test.trust",Purpose=AdaptiveSignedProtocol.TransitionPurpose,Adapters=[],Rules=[],Transition=new(add,retire.IsDefault?[]:retire,revoke.IsDefault?[]:revoke)};
    private static void Check(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}
    private static void Reject(string label,Action action,string? reason=null){try{action();}catch(AdaptiveSignatureException e){Check(reason is null||e.Reason==reason,$"{label}: expected {reason}, got {e.Reason}");Metrics.Add(new{Kind="Negative",Case=label,Rejected=true,Reason=e.Reason});return;}throw new InvalidOperationException("Wrongly accepted: "+label);}
    private static void Save(){if(Environment.GetEnvironmentVariable("RENODX_PHASE4C_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Metrics,new JsonSerializerOptions{WriteIndented=true}));}
    private static void Cryptography(){using var f=new Fixture();var p=Pack();var good=f.Sign(p);Check(!f.Verify(good).ProductionAuthority,"Test signature became production authority");
        var changed=good.ToArray();changed[20]^=1;Reject("tampered-payload",()=>f.Verify(changed));changed=good.ToArray();changed[^1]^=1;Reject("invalid-signature",()=>f.Verify(changed));
        using var wrong=RSA.Create(3072);Reject("wrong-key",()=>f.Verify(f.Sign(p,wrong)),"InvalidSignature");Reject("unknown-key-id",()=>f.Verify(f.Sign(p with{KeyId="not-pinned"})),"UnknownKey");Reject("wrong-issuer",()=>f.Verify(f.Sign(p with{Issuer="test.other"})),"UnsupportedIssuer");
        Reject("cross-purpose-replay",()=>f.Verify(f.Sign(p,domain:AdaptiveSignedProtocol.RevokePurpose)),"InvalidSignature");
        var bytes=AdaptiveSignedProtocol.Serialize(p);
        var literalDomain=Encoding.UTF8.GetBytes("RenoDX\0AdaptiveIntegrationRules\0RSA-PSS-SHA256\0v1\0integration-rules\0");
        var length=new byte[4];BinaryPrimitives.WriteUInt32BigEndian(length,(uint)bytes.Length);var normative=literalDomain.Concat(length).Concat(bytes).ToArray();
        Check(normative.SequenceEqual(AdaptiveSignedProtocol.SigningBytes(p.Purpose,bytes)),"Normative domain framing mismatch");
        var extracted=AdaptiveSignedProtocol.Extract(good,out var detached);Check(f.Key.VerifyData(normative,detached,HashAlgorithmName.SHA256,RSASignaturePadding.Pss)&&extracted.SequenceEqual(bytes),"Independent BCL verification failed");
        if(Environment.GetEnvironmentVariable("RENODX_PHASE4C_VECTOR") is {} vector)File.WriteAllText(vector,JsonSerializer.Serialize(new{Purpose="Public test vector only; no private material; no owner approval",f.Authority.Issuer,PublicKey=f.Authority.Root,PayloadBase64=Convert.ToBase64String(bytes),SignedBytesBase64=Convert.ToBase64String(normative),EnvelopeBase64=Convert.ToBase64String(good),Sha256=Convert.ToHexString(SHA256.HashData(good))},new JsonSerializerOptions{WriteIndented=true}));
        Reject("pkcs1-padding",()=>f.Verify(AdaptiveSignedProtocol.Envelope(bytes,f.Key.SignData(AdaptiveSignedProtocol.SigningBytes(p.Purpose,bytes),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))),"InvalidSignature");
        using(var small=RSA.Create(2048))Reject("undersized-root-key",()=>AdaptiveTestAuthority.Pin("test.owner",Public(small,"small")),"InvalidPublicKey");
        Reject("production-issuer-not-enrolled",()=>AdaptiveTestAuthority.Pin("owner.production",Public(f.Key,"owner-release-2026")),"TestAuthorityRequired");
        foreach(var pair in new[]{("updater-raw",bytes),("settings-catalog",Encoding.UTF8.GetBytes("RenoDX MFG Settings Catalog v1\n").Concat(bytes).ToArray()),("development-domain",Encoding.UTF8.GetBytes(ValidatedDevelopmentRules.Purpose).Concat(bytes).ToArray())}){
            var replay=AdaptiveSignedProtocol.Envelope(bytes,f.Key.SignData(pair.Item2,HashAlgorithmName.SHA256,RSASignaturePadding.Pss));Reject(pair.Item1,()=>f.Verify(replay),"InvalidSignature");}
        var prettified=Encoding.UTF8.GetBytes(JsonNode.Parse(bytes)!.ToJsonString(new(){WriteIndented=true}));var pretty=f.Sign(p,raw:prettified);Check(f.Verify(pretty).Payload.Revision==1,"Exact alternate JSON bytes could not be authenticated");
        var rawSig=f.Key.SignData(AdaptiveSignedProtocol.SigningBytes(p.Purpose,bytes),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);Reject("serialization-byte-change",()=>f.Verify(AdaptiveSignedProtocol.Envelope(prettified,rawSig)),"InvalidSignature");
        Reject("trailing-envelope-data",()=>f.Verify(good.Concat(new byte[]{0}).ToArray()));Reject("truncated-envelope",()=>f.Verify(good[..^1]));changed=good.ToArray();changed[8]=255;Reject("oversized-frame",()=>f.Verify(changed));changed=good.ToArray();changed[0]^=1;Reject("wrong-protocol-magic",()=>f.Verify(changed));
        var duplicate=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\"Schema\":1","\"Schema\":1,\"Schema\":1"));Reject("duplicate-property",()=>f.Verify(f.Sign(p,raw:duplicate)));
        duplicate=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\"Key\":\"FutureSetting\"","\"Key\":\"FutureSetting\",\"Key\":\"FutureSetting\""));Reject("nested-duplicate-property",()=>f.Verify(f.Sign(p,raw:duplicate)));
        var missing=JsonNode.Parse(bytes)!.AsObject();missing.Remove("Engine");Reject("missing-required-property",()=>f.Verify(f.Sign(p,raw:Encoding.UTF8.GetBytes(missing.ToJsonString()))));
        Reject("unsigned-development-json",()=>f.Verify(bytes));Save();
    }
    private static void Schema(){using var f=new Fixture();var baseline=Pack();var mutations=new Dictionary<string,Func<SignedAdaptivePayload,SignedAdaptivePayload>>{
        ["unsupported-schema"]=p=>p with{Schema=2},["wrong-protocol"]=p=>p with{Protocol="AppUpdate"},["production-self-assertion"]=p=>p with{Authority="Production"},["unsupported-engine"]=p=>p with{Engine="exec-v9"},["wrong-namespace"]=p=>p with{Id="dev.settings"},
        ["unknown-adapter"]=p=>p with{Adapters=["native-plugin"]},["unsafe-source-path"]=p=>p with{Rules=p.Rules.SetItem(1,p.Rules[1] with{Boundary=p.Rules[1].Boundary! with{Roots=[new("Gate","../../evil.hpp")]}})},
        ["unknown-dependency"]=p=>p with{Rules=p.Rules.SetItem(0,p.Rules[0] with{Dependencies=["missing"]})},["dependency-cycle"]=p=>p with{Rules=p.Rules.SetItem(0,p.Rules[0] with{Dependencies=["setting"]})},
        ["boundary-opt-out"]=p=>p with{Rules=p.Rules.SetItem(1,p.Rules[1] with{Boundary=p.Rules[1].Boundary! with{RequireComplete=false}})},["missing-exclusions"]=p=>p with{Rules=p.Rules.SetItem(0,p.Rules[0] with{Exclusions=[]})},
        ["hosted-via-reader"]=p=>p with{Rules=p.Rules.SetItem(0,p.Rules[0] with{Target=RuleTarget.HostedStreamline,Route=RuleRoute.D3D12Hosted})},["filesystem-sdk-role"]=p=>p with{Rules=p.Rules.SetItem(2,p.Rules[2] with{Sdk=new("Streamline2",["C:/evil.dll"])})},["unknown-abi"]=p=>p with{Rules=p.Rules.SetItem(2,p.Rules[2] with{Sdk=new("CustomAbi",["a.dll"])})},
        ["wrong-message-shape"]=p=>p with{Transition=new(null,[],[])},["invalid-revision"]=p=>p with{Revision=0},["too-many-rules"]=p=>p with{Rules=Enumerable.Repeat(Predicate(),65).ToImmutableArray()}};
        foreach(var pair in mutations)Reject(pair.Key,()=>f.Verify(f.Sign(pair.Value(baseline))));
        foreach(var prop in new[]{"Execute","WriteRoot","TrustedOrigin","OwnerApproved","ReviewedBoundaryClosure"}){var node=JsonNode.Parse(AdaptiveSignedProtocol.Serialize(baseline))!.AsObject();node[prop]="untrusted";Reject("unknown-effect-"+prop,()=>f.Verify(f.Sign(baseline,raw:Encoding.UTF8.GetBytes(node.ToJsonString()))));}
        var dev=new LocalIntegrationRulePack(1,"dev.test",1,ValidatedDevelopmentRules.Purpose,ValidatedDevelopmentRules.Namespace,LocalRuleAuthority.DevelopmentTest,"adaptive-shadow-v1",[Predicate()],[],true,false);
        var prepared=PreparedDevelopmentRules.Prepare(ValidatedDevelopmentRules.SerializeForDevelopment(dev),Session());f.Store.ActivateDevelopmentRules(f.Store.StageDevelopmentRules(prepared),Session());Check(f.Read().Document is null,"Development approval migrated to signed authority");
        Reject("signed-development-body",()=>f.Verify(f.Sign(baseline,raw:ValidatedDevelopmentRules.SerializeForDevelopment(dev))));Save();
    }
    private static void Lifecycle(){using var f=new Fixture();var session=Session();var raw=f.Sign(Pack());var verified=f.Verify(raw);var prepared=PreparedSignedRules.Evaluate(verified,session);raw[0]=0;
        var stage=f.Store.StageSignedTestRules(f.Authority,prepared);Check(f.Read().Document is null,"Stage activated automatically");f.Store.ActivateSignedTestRules(f.Authority,stage,session);var read=f.Read();
        Check(read.Status==LocalRulesStatus.OfflineKnown&&read.Document!.Identity==verified.Identity&&!read.ProductionAuthority,"Signed activation failed");
        Check(prepared.Evaluation.Reviews.Single().State==ReviewApplicability.PendingOwnerApproval,"Signature approved a boundary");
        Check(prepared.Evaluation.Decisions.Single(d=>d.Capability=="ShadowRule.setting").Source==SourceCompatibility.AutomaticallySupported&&prepared.Evaluation.Decisions.Single(d=>d.Capability=="ShadowRule.sdk").Source==SourceCompatibility.Unknown,"Capability independence lost");
        Check(prepared.Evaluation.Decisions.All(d=>!d.AuthorizesWrite&&d.BuildVariant==EvidenceSatisfaction.Unknown&&d.Provenance==ProvenanceState.Unknown&&d.LegacyProjection().Permission==OperationPermission.NotEvaluated),"Signature promoted operational authority");
        var changed=Pack() with{Rules=Pack().Rules.SetItem(0,Predicate(key:"Other"))};Reject("same-revision-substitution",()=>f.Stage(f.Sign(changed),session),"SameRevisionSubstitution");
        var oldGeneration=read.Generation;Check(f.Read().Generation==oldGeneration,"Invalid import changed state");f.Activate(f.Sign(Pack(2)),session);Reject("downgrade",()=>f.Stage(verified.Bytes.ToArray(),session),"Downgrade");
        Check(f.Store.SignedTestRulesAudit(f.Authority).Count(a=>a.Operation=="SignedTestShadowActivate")==2,"Missing signed audit");Save();
    }
    private static void Revocation(){using var f=new Fixture();var session=Session();var one=f.Sign(Pack());f.Activate(one,session);f.Activate(f.Sign(Pack(2)),session);
        f.Store.RollbackSignedTestRules(f.Authority,"test.settings");Check(f.Read().Document!.Payload.Revision==1&&f.Read().HighWater==2,"Rollback lowered high water");
        f.Activate(f.Sign(Pack(3)),session);f.Control(Revoke(1,1));Reject("revoked-rule-stage",()=>f.Stage(one,session),"RevokedRule");
        f.Control(Revoke(2,3));Check(f.Read().Document!.Payload.Revision==2&&f.Read().Issues.Contains("RevokedRule"),"Revoked active not excluded from recovery");
        f.Control(Revoke(3,2));Check(f.Read().Document is null,"Revoked LKG restored");Reject("signed-control-replay",()=>f.Control(Revoke(3,4)),"ControlReplayOrDowngrade");
        Reject("revocation-wrong-purpose",()=>f.Store.ApplySignedTestControl(f.Authority,f.Sign(Pack(4))),"ControlPurposeRequired");
        var reopened=new AdaptiveEvidenceStore(f.Path).ReadSignedTestRules(f.Authority,"test.settings");Check(reopened.Document is null&&reopened.Revoked.SequenceEqual(new long[]{1,2,3}),"Offline forgot revocations");Save();
    }
    private static void Rotation(){using var f=new Fixture();var session=Session();f.Activate(f.Sign(Pack()),session);using var next=RSA.Create(3072);var nextPublic=Public(next,"next");
        Reject("self-advertised-new-key",()=>f.Verify(f.Sign(Pack(2) with{KeyId="next"},next)),"UnknownKey");
        Reject("new-key-wrong-fingerprint",()=>f.Control(Transition(1,nextPublic with{Fingerprint=new string('A',64)})));
        f.Control(Transition(1,nextPublic,["root"]));Check(f.Read().Document!.Payload.Revision==1,"Retiring key destroyed history");
        Reject("retiring-key-new-pack",()=>f.Verify(f.Sign(Pack(2))),"SignerNotActive");
        f.Activate(f.Sign(Pack(2) with{KeyId="next"},next),session);
        Reject("rotation-replay",()=>f.Control(Transition(1) with{KeyId="next"},next),"ControlReplayOrDowngrade");
        Reject("key-id-substitution",()=>f.Control(Transition(2,Public(next,"root")) with{KeyId="next"},next),"KeyIdentityReuse");
        Reject("unknown-retirement",()=>f.Control(Transition(2,retire:["missing"]) with{KeyId="next"},next),"InvalidKeyStateTransition");
        f.Control(Transition(2,revoke:["root"]) with{KeyId="next"},next);Reject("revoked-signer",()=>f.Verify(f.Sign(Pack(3))),"SignerNotActive");
        File.WriteAllBytes(f.Object(f.Read().Document!.Identity),[1,2,3]);Check(f.Read().Document is null&&f.Read().Issues.Contains("SignerNotActive"),"Revoked signer LKG restored");
        f.Control(Transition(3,revoke:["next"]) with{KeyId="next"},next);Reject("all-keys-revoked-no-bypass",()=>f.Verify(f.Sign(Pack(4) with{KeyId="next"},next)),"SignerNotActive");Save();
    }
    private static void Corruption(){using(var f=new Fixture()){var s=Session();f.Activate(f.Sign(Pack()),s);var prior=f.Read().Document!;var stage=f.Stage(f.Sign(Pack(2)),s);
            File.Copy(f.Object(prior.Identity),f.Object(stage.Digest),true);Reject("substituted-staging",()=>f.Store.ActivateSignedTestRules(f.Authority,stage,s),"CorruptObject");Check(f.Read().Document!.Identity==prior.Identity,"Bad staging replaced active");
            f.Activate(f.Sign(Pack(3)),s);File.WriteAllBytes(f.Object(f.Read().Document!.Identity),[0]);Check(f.Read().Status==LocalRulesStatus.RecoveredLastKnownGood,"Offline LKG did not recover");
            var recovered=f.Store.RecoverSignedTestRules(f.Authority,"test.settings");Check(recovered.HighWater==3&&recovered.Document!.Payload.Revision==1&&f.Store.SignedTestRulesAudit(f.Authority).Last().Operation=="SignedTestRecover","Recovery not audited or high water lost");
            File.WriteAllBytes(f.Object(prior.Identity),[0]);Check(f.Read().Document is null,"Corrupt LKG accepted");
            var path=System.IO.Path.Combine(f.Path,"signed-test-rules-v1",f.Authority.Identity,"security.dat");File.WriteAllBytes(path,[0,1]);Reject("corrupt-trust-state",()=>f.Read(),"CorruptTrustState");}
        using(var f=new Fixture()){f.Activate(f.Sign(Pack()),Session());File.Delete(System.IO.Path.Combine(f.Path,"signed-test-rules-v1",f.Authority.Identity,"security.dat"));Reject("missing-trust-state-with-objects",()=>f.Read(),"CorruptTrustState");}
        using(var f=new Fixture()){f.Activate(f.Sign(Pack()),Session());using var other=RSA.Create(3072);var different=AdaptiveTestAuthority.Pin("test.owner",Public(other,"root"));Check(f.Store.ReadSignedTestRules(different,"test.settings").Document is null,"Different trust pin inherited objects");}Save();
    }
    private static void Concurrency(){using var f=new Fixture();var s=Session();f.Activate(f.Sign(Pack()),s);var stage=f.Stage(f.Sign(Pack(2)),s);f.Control(Revoke(1,1));Reject("rules-changed-during-evaluation",()=>f.Store.ActivateSignedTestRules(f.Authority,stage,s),"StaleEvaluation");
        stage=f.Stage(f.Sign(Pack(3)),s);Reject("source-changed-during-evaluation",()=>f.Store.ActivateSignedTestRules(f.Authority,stage,Session(Code.Replace(",0,L",",1,L"))),"StaleEvaluation");
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();try{f.Store.ActivateSignedTestRules(f.Authority,stage,s,cancellation.Token);throw new InvalidOperationException("Cancellation ignored");}catch(OperationCanceledException){}
        var c=new ShadowAnalysisCoordinator();var old=c.Begin("A");_ = c.Begin("B");var current=c.Begin("A");var count=0;var gen=f.Store.SignedTestRulesGeneration(f.Authority);
        Check(!f.Store.PublishAtSignedTestRulesGeneration(f.Authority,gen,()=>c.TryPublish(old,gen,gen,()=>count++)),"Old A published");
        f.Control(Revoke(2,2));Check(!f.Store.PublishAtSignedTestRulesGeneration(f.Authority,gen,()=>c.TryPublish(current,gen,gen,()=>count++)),"Stale signed rules published");
        gen=f.Store.SignedTestRulesGeneration(f.Authority);Check(f.Store.PublishAtSignedTestRulesGeneration(f.Authority,gen,()=>c.TryPublish(current,gen,gen,()=>count++))&&count==1,"Fresh publication failed");Save();
    }
    private static void Performance(){using var f=new Fixture();var session=Session();var p=Pack();var bytes=f.Sign(p);var measured=new Dictionary<string,double>();
        double Measure(Action action,int iterations=1){var watch=Stopwatch.StartNew();for(var i=0;i<iterations;i++)action();return watch.Elapsed.TotalMilliseconds/iterations;}
        measured["AuthenticateAndSchemaMs"]=Measure(()=>f.Verify(bytes),30);
        measured["StrictSchemaOnlyMs"]=Measure(()=>{var parsed=JsonSerializer.Deserialize<SignedAdaptivePayload>(AdaptiveSignedProtocol.Serialize(p),ValidatedDevelopmentRules.Options())!;AdaptiveSignedProtocol.Validate(parsed);},30);
        measured["CryptoOnlyMs"]=Measure(()=>{var payload=AdaptiveSignedProtocol.Extract(bytes,out var signature);Check(f.Key.VerifyData(AdaptiveSignedProtocol.SigningBytes(p.Purpose,payload),signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss),"Crypto benchmark failed");},30);
        var prepared=PreparedSignedRules.Evaluate(f.Verify(bytes),session);SignedRuleStage stage=null!;
        measured["StageMs"]=Measure(()=>stage=f.Store.StageSignedTestRules(f.Authority,prepared));measured["ShadowActivationMs"]=Measure(()=>f.Store.ActivateSignedTestRules(f.Authority,stage,session));
        var second=f.Sign(Pack(2));f.Activate(second,session);measured["RollbackMs"]=Measure(()=>f.Store.RollbackSignedTestRules(f.Authority,"test.settings"));measured["SignedRevocationMs"]=Measure(()=>f.Control(Revoke(1,1)));
        measured["OfflineReadMs"]=Measure(()=>f.Read(),10);
        f.Activate(f.Sign(Pack(4)),session);File.WriteAllBytes(f.Object(f.Read().Document!.Identity),[0]);
        measured["RecoveryMs"]=Measure(()=>f.Store.RecoverSignedTestRules(f.Authority,"test.settings"));
        var future=Pack(3) with{Rules=Pack().Rules.SetItem(0,Predicate(key:"IndependentFutureKey"))};var futureSource=Session(Code.Replace("FutureSetting","IndependentFutureKey"));var result=PreparedSignedRules.Evaluate(f.Verify(f.Sign(future)),futureSource);
        Check(result.Evaluation.Decisions.Single(d=>d.Capability=="ShadowRule.setting").Source==SourceCompatibility.AutomaticallySupported,"Future declaration needs hardcode");
        Check(session.ParseCount==1&&session.ObservationHits>=1,"Signature lifecycle reparsed source");
        Metrics.Add(new{Kind="Performance",Measurements=measured,session.ParseCount,session.ObservationHits,NewProductionPermissions=0,ApprovedHostedCertificates=0});Save();
    }
    internal static void Benchmark(string input,string output){
        var source=JsonDocument.Parse(File.ReadAllText(input)).RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
        using var f=new Fixture();var watch=Stopwatch.StartNew();var session=new ReviewAnalysisSession(source);var parsed=watch.Elapsed.TotalMilliseconds;
        var observations=HostedCapabilityObservations.Read(session);var eight=watch.Elapsed.TotalMilliseconds;
        var p=Pack() with{Rules=Pack().Rules.SetItem(1,Pack().Rules[1] with{Boundary=new(BoundaryAdapter.ResearchSource,[new("Interposer","src/addons/mfgunlock/sl_module.hpp")],true,"real-pending-only")})};
        var bytes=f.Sign(p);var before=GC.GetAllocatedBytesForCurrentThread();watch.Restart();var prepared=PreparedSignedRules.Evaluate(f.Verify(bytes),session);var elapsed=watch.Elapsed.TotalMilliseconds;var allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        var stage=f.Store.StageSignedTestRules(f.Authority,prepared);f.Store.ActivateSignedTestRules(f.Authority,stage,session);
        Check(session.ParseCount==1&&observations.All(o=>o.Applicability.State==ReviewApplicability.PendingOwnerApproval),"Real source session or pending review changed");
        File.WriteAllText(output,JsonSerializer.Serialize(new{ParseMs=parsed,ColdEightMs=eight,SignedVerifyAndEvaluationMs=elapsed,SignedEvaluationAllocatedBytes=allocated,session.ParseCount,session.ObservationHits,PendingRealIslands=observations.Length,ApprovedRealCertificates=0,NewWritePermissions=0},new JsonSerializerOptions{WriteIndented=true}));
    }
}
