using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RenoDXMfgUnlocker;

internal enum LocalRuleAuthority { DevelopmentTest }
internal enum RuleTarget { NvidiaDlssG, XeMfg, HostedStreamline, Settings, SdkDependencies }
internal enum RuleRoute { SourceObservation, ExistingRuntime, D3D12Hosted }
internal enum LocalRuleKind { SemanticPredicate, BoundaryObservation, DependencyProfile }
internal enum RulePredicateKind { ReaderExists, ReaderDefaultEquals, SettingMetadataType, FeatureFact }
internal enum RuleConfigFile { MFGAdaUnlock, ReShade }
internal sealed record RulePredicate(RulePredicateKind Kind,RuleConfigFile File,string Section,string Key,string Expected);
internal sealed record RuleBoundary(BoundaryAdapter Adapter,ImmutableArray<BoundaryRoot> Roots,bool RequireComplete,string ReviewReference);
internal sealed record RuleSdkProfile(string InterfaceFamily,ImmutableArray<string> RequiredRoles);
internal sealed record RuleEvidenceReference(string Identity,string Scope);
internal sealed record LocalIntegrationRule(string Id,RuleTarget Target,RuleRoute Route,LocalRuleKind Kind,
    ImmutableArray<string> RequiredAdapters,ImmutableArray<RulePredicate> Predicates,RuleBoundary? Boundary,RuleSdkProfile? Sdk,
    ImmutableArray<string> Dependencies,ImmutableArray<string> BuildConditions,ImmutableArray<string> Exclusions,ImmutableArray<RuleEvidenceReference> Evidence);
internal sealed record RuleRevocation(long Revision,string Reason);
internal sealed record LocalIntegrationRulePack(int Schema,string Id,long Revision,string Purpose,string Namespace,LocalRuleAuthority Authority,
    string Engine,ImmutableArray<LocalIntegrationRule> Rules,ImmutableArray<RuleRevocation> Revocations,bool RequiresFreshSource,bool AllowUnknownCompatibility);

/// <summary>Immutable validated development document. No production verifier, signing or executable rule fields.</summary>
internal sealed class ValidatedDevelopmentRules
{
    internal const string Purpose="RenoDX.AdaptiveIntegrationRules.Development/v1";
    internal const string Namespace="local-development-shadow-v1";
    internal const int MaxBytes=128*1024;
    internal LocalIntegrationRulePack Pack {get;}
    internal ImmutableArray<byte> Bytes {get;}
    internal string Identity {get;}
    internal bool ProductionAuthority=>false;
    private ValidatedDevelopmentRules(LocalIntegrationRulePack pack,byte[] bytes){Pack=pack;Bytes=bytes.ToImmutableArray();Identity=EvidencePolicy.Id(bytes);}
    private static readonly JsonSerializerOptions Json=Options();
    internal static JsonSerializerOptions Options(){
        var resolver=new DefaultJsonTypeInfoResolver();
        var types=new HashSet<Type>{typeof(LocalIntegrationRulePack),typeof(LocalIntegrationRule),typeof(RulePredicate),typeof(RuleBoundary),typeof(BoundaryRoot),typeof(RuleSdkProfile),typeof(RuleEvidenceReference),typeof(RuleRevocation)};
#if !OWNER_DEVELOPMENT_BUILD
        types.UnionWith([typeof(SignedAdaptivePayload),typeof(AdaptiveTrustTransition),typeof(AdaptivePublicKey)]);
#endif
        resolver.Modifiers.Add(info=>{if(types.Contains(info.Type))foreach(var property in info.Properties)property.IsRequired=true;});
        return new(){MaxDepth=16,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,TypeInfoResolver=resolver,Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    }
    internal static bool Identifier(string? text,int max=120)=>text is{Length:>0}&&text.Length<=max&&text.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '_' or '-');
    private static bool Text(string? text,int max=256)=>text is not null&&text.Length<=max&&!text.Any(char.IsControl);
    private static void Unique(ImmutableArray<string> values,int max){if(values.IsDefault||values.Length>max||values.Any(v=>!Identifier(v))||values.Distinct(StringComparer.Ordinal).Count()!=values.Length)throw new InvalidDataException("InvalidRuleList");}
    internal static ValidatedDevelopmentRules Parse(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <2 or >MaxBytes)throw new InvalidDataException("RuleDocumentSizeLimit");
        var frozen=bytes.ToArray();using(var d=JsonDocument.Parse(frozen,new JsonDocumentOptions{MaxDepth=16}))CheckProperties(d.RootElement);
        var p=JsonSerializer.Deserialize<LocalIntegrationRulePack>(frozen,Json)??throw new InvalidDataException("EmptyRules");
        if(p.Schema!=1)throw new InvalidDataException("UnsupportedRuleSchema");
        if(!Identifier(p.Id)||!p.Id.StartsWith("dev.",StringComparison.Ordinal)||p.Revision is <1 or >1000000000||p.Purpose!=Purpose||p.Namespace!=Namespace||p.Authority!=LocalRuleAuthority.DevelopmentTest||p.Engine!="adaptive-shadow-v1"||!p.RequiresFreshSource||p.AllowUnknownCompatibility)throw new InvalidDataException("RuleAuthorityOrScopeMismatch");
        ValidateContent(p.Rules,p.Revocations,p.Revision);
        return new(p,frozen);
    }
    internal static void ValidateContent(ImmutableArray<LocalIntegrationRule> rules,ImmutableArray<RuleRevocation> revocations,long revision)
    {
        if(rules.IsDefaultOrEmpty||rules.Length>64||rules.Any(r=>r is null)||rules.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=rules.Length||revocations.IsDefault||revocations.Length>128)throw new InvalidDataException("RuleCountOrIdentityLimit");
        foreach(var rule in rules){
            if(!Identifier(rule.Id)||!Enum.IsDefined(rule.Target)||!Enum.IsDefined(rule.Route)||!Enum.IsDefined(rule.Kind))throw new InvalidDataException("UnknownRuleType");
            if(rule.Route==RuleRoute.D3D12Hosted&&rule.Target!=RuleTarget.HostedStreamline)throw new InvalidDataException("RuleRouteScopeMismatch");
            if(rule.Route==RuleRoute.D3D12Hosted&&rule.Kind!=LocalRuleKind.BoundaryObservation||rule.Kind==LocalRuleKind.DependencyProfile&&rule.Target!=RuleTarget.SdkDependencies)throw new InvalidDataException("RuleCapabilityScopeMismatch");
            Unique(rule.RequiredAdapters,4);if(rule.RequiredAdapters.Length==0||rule.RequiredAdapters.Any(a=>a is not("predicate-v1" or "boundary-v1" or "catalog-v1")))throw new InvalidDataException("UnsupportedRuleAdapter");
            Unique(rule.Dependencies,16);Unique(rule.BuildConditions,16);Unique(rule.Exclusions,16);
            if(!new[]{"ShadowOnly","NoProductionPermissions","NoBinaryOrRuntimeAttestation"}.All(rule.Exclusions.Contains))throw new InvalidDataException("MissingRuleExclusions");
            if(rule.Evidence.IsDefault||rule.Evidence.Length>16||rule.Evidence.Any(e=>e is null||!EvidencePolicy.Hash(e.Identity)||!Text(e.Scope)))throw new InvalidDataException("InvalidRuleEvidence");
            if(rule.Predicates.IsDefault||rule.Predicates.Length>16)throw new InvalidDataException("PredicateLimit");
            foreach(var pred in rule.Predicates)if(pred is null||!Enum.IsDefined(pred.Kind)||!Enum.IsDefined(pred.File)||!Identifier(pred.Section,64)||!Identifier(pred.Key,80)||!Text(pred.Expected,80))throw new InvalidDataException("InvalidTypedPredicate");
            if(rule.Kind==LocalRuleKind.SemanticPredicate){if(rule.Predicates.Length==0||rule.Boundary is not null||rule.Sdk is not null||!rule.RequiredAdapters.Contains("predicate-v1"))throw new InvalidDataException("RuleShapeMismatch");}
            else if(rule.Kind==LocalRuleKind.BoundaryObservation){
                var b=rule.Boundary;
                if(rule.Predicates.Length!=0||rule.Sdk is not null||b is null||!Enum.IsDefined(b.Adapter)||!b.RequireComplete||b.Roots.IsDefaultOrEmpty||b.Roots.Length>16||!Identifier(b.ReviewReference)||!rule.RequiredAdapters.Contains("boundary-v1"))throw new InvalidDataException("BoundaryRuleShapeMismatch");
                foreach(var root in b.Roots)if(root is null||root.Symbol is not{Length:>0 and <=180}||root.Symbol.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not('_' or ':'))||root.Member is not null&&!EvidencePolicy.SourcePath(root.Member))throw new InvalidDataException("InvalidLogicalSourceLocator");
            }else{
                var sdk=rule.Sdk;
                if(rule.Predicates.Length!=0||rule.Boundary is not null||sdk is null||sdk.InterfaceFamily is not("Streamline2" or "IntelXeSS")||sdk.RequiredRoles.IsDefaultOrEmpty||sdk.RequiredRoles.Length>16||sdk.RequiredRoles.Any(r=>!Text(r,80)||!r.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||r.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not('_' or '.' or '-')))||!rule.RequiredAdapters.Contains("catalog-v1"))throw new InvalidDataException("SdkRuleShapeMismatch");
            }
        }
        if(revocations.Any(r=>r is null||r.Revision<1||r.Revision>=revision||!Identifier(r.Reason))||revocations.Select(r=>r.Revision).Distinct().Count()!=revocations.Length)throw new InvalidDataException("InvalidRuleRevocation");
        var map=rules.ToDictionary(r=>r.Id,StringComparer.Ordinal);var visited=new HashSet<string>();var active=new HashSet<string>();
        void Visit(string id,int depth){if(depth>32||active.Contains(id))throw new InvalidDataException("RuleDependencyCycleOrDepth");if(!map.TryGetValue(id,out var r))throw new InvalidDataException("UnknownRuleDependency");if(!visited.Add(id))return;active.Add(id);foreach(var child in r.Dependencies)Visit(child,depth+1);active.Remove(id);}
        foreach(var r in rules)Visit(r.Id,0);
    }
    internal static void CheckProperties(JsonElement value){
        if(value.ValueKind==JsonValueKind.Object){var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in value.EnumerateObject()){if(!seen.Add(p.Name))throw new InvalidDataException("DuplicateRuleProperty");CheckProperties(p.Value);}}
        else if(value.ValueKind==JsonValueKind.Array)foreach(var v in value.EnumerateArray())CheckProperties(v);
    }
    internal static byte[] SerializeForDevelopment(LocalIntegrationRulePack pack)=>JsonSerializer.SerializeToUtf8Bytes(pack,Json);
}

internal sealed record ShadowRuleEvaluation(string PackIdentity,string SourceIdentity,ImmutableArray<AdaptiveCapabilityDecision> Decisions,
    ImmutableArray<ApplicabilityReceipt> Reviews)
{internal bool AuthorizesWrite=>false;}
internal static class ShadowRuleEngine
{
    internal static ShadowRuleEvaluation Evaluate(ValidatedDevelopmentRules document,ReviewAnalysisSession session,CancellationToken cancellation=default)
        => EvaluateCore(document.Pack.Rules,document.Identity,"DevelopmentRule",session,cancellation);
#if !OWNER_DEVELOPMENT_BUILD
    internal static ShadowRuleEvaluation Evaluate(VerifiedAdaptiveRules document,ReviewAnalysisSession session,CancellationToken cancellation=default)
        => EvaluateCore(document.Payload.Rules,document.Identity,"SignedTestRule",session,cancellation);
#endif
    private static ShadowRuleEvaluation EvaluateCore(ImmutableArray<LocalIntegrationRule> rules,string identity,string evidenceKind,ReviewAnalysisSession session,CancellationToken cancellation)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromSeconds(20));cancellation=deadline.Token;
        var sources=new List<CapabilitySource>();var reviews=new List<ApplicabilityReceipt>();SemanticAnalysis? semantics=null;
        foreach(var rule in rules){
            cancellation.ThrowIfCancellationRequested();SourceCompatibility state;string scope;
            if(rule.Kind==LocalRuleKind.BoundaryObservation){
                var b=rule.Boundary!;var o=session.Observe(new(rule.Id,b.Adapter,b.Roots),cancellation);
                var certificate=new OwnerReviewCertificate(b.ReviewReference,rule.Id,ReviewBoundaryValidator.Epoch,o.Closure.Identity,ReviewApproval.PendingOwnerApproval,[],[],["NoBinaryOrRuntimeAttestation"],[]);
                reviews.Add(new ReviewApplicabilityService(new PendingOwnerReviewVerifier()).Evaluate(o,certificate));state=SourceCompatibility.NeedsReview;scope="Pending reviewed boundary; development rule has no owner authority";
            }else if(rule.Kind==LocalRuleKind.DependencyProfile){
                // A matching vendor/member description is only metadata, never ABI/runtime compatibility.
                var expected=rule.Sdk!;var kind=expected.InterfaceFamily=="Streamline2"?"NvidiaStreamline":"IntelXeSS";
                var matching=session.Dependencies(cancellation).Any(c=>c.Kind==kind&&c.Valid&&expected.RequiredRoles.All(role=>c.Files.Any(f=>f.Name==role)));
                state=matching?SourceCompatibility.Incomplete:SourceCompatibility.Unknown;scope=matching?"SDK metadata roles match; ABI, package and build requirements remain open":"SDK metadata or required role missing; no compatible-runtime claim";
            }else{
                semantics??=session.Semantics(cancellation);bool satisfied=!semantics.BudgetExceeded;
                foreach(var predicate in rule.Predicates){
                    var file=predicate.File==RuleConfigFile.MFGAdaUnlock?"MFGAdaUnlock.ini":"ReShade.ini";
                    var readers=semantics.Readers.Where(r=>r.File==file&&r.Section==predicate.Section&&r.Key==predicate.Key).ToArray();
                    satisfied&=predicate.Kind switch{
                        RulePredicateKind.ReaderExists=>readers.Length>0&&readers.All(r=>r.Unresolved.Length==0),
                        RulePredicateKind.ReaderDefaultEquals=>readers.Length>0&&readers.All(r=>r.Default==predicate.Expected&&r.Unresolved.Length==0),
                        RulePredicateKind.SettingMetadataType=>semantics.Settings.Any(s=>s.File==file&&s.Section==predicate.Section&&s.Key==predicate.Key&&s.Type==predicate.Expected&&s.MetadataComplete),
                        RulePredicateKind.FeatureFact=>semantics.Features.Any(f=>f.Id==predicate.Key&&f.CompleteWithinScope&&f.Scope==predicate.Expected),_=>false};
                }
                state=satisfied?SourceCompatibility.AutomaticallySupported:SourceCompatibility.Unknown;scope="Declared source observation only; no whole backend/runtime claim";
            }
            if(rule.BuildConditions.Length>0)state=SourceCompatibility.Incomplete;
            sources.Add(new("ShadowRule."+rule.Id,state,rule.Dependencies.Select(d=>new CapabilityRequirement("ShadowRule."+d)).ToImmutableArray(),[new(evidenceKind,identity,scope),new("SourceSnapshot",session.InputIdentity,rule.Target+"/"+rule.Route)]));
        }
        var context=new CapabilityContext(session.InputIdentity,"ShadowRules","NoOperationTarget",null,null,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,RuntimeActivity.NotObserved,null);
        return new(identity,session.InputIdentity,AdaptiveCapabilityEngine.Evaluate(sources,context),reviews.ToImmutableArray());
    }
}
