using System.Collections.Immutable;
using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal enum SourceCompatibility { Unknown, AutomaticallySupported, ReviewedSupported, NeedsReview, Incomplete, Contradictory }
internal enum EvidenceSatisfaction { Unknown, Satisfied, Unsatisfied }
internal enum ShadowEligibility { NeedsEvidence, NeedsConsent, Blocked, ShadowRequirementsMet }
internal enum AdaptiveReason { ShadowOnly, SourceUnknown, SourceIncomplete, NeedsReview, PendingOwnerApproval, BoundaryOpen, CriticalChange, DependencyBlocked, MissingProvenance, BuildUnknown, PrerequisiteMissing, ConsentMissing, SafetyUnknown, EvidenceInvalid }
internal sealed record AdaptiveEvidenceReference(string Kind,string Identity,string Scope);
internal sealed record CapabilityRequirement(string Capability,bool Critical=true);
internal sealed record CapabilitySource(string Capability,SourceCompatibility State,ImmutableArray<CapabilityRequirement> Dependencies,ImmutableArray<AdaptiveEvidenceReference> Evidence);
internal sealed record CapabilityContext(string Snapshot,string Operation,string Target,ArtifactIdentity? Artifact,ReleaseBinding? Binding,
    EvidenceSatisfaction BuildVariant,EvidenceSatisfaction RuntimePrerequisites,EvidenceSatisfaction OperationSafety,
    RuntimeActivity Activity,UserConsent? Consent);
internal sealed record AdaptiveCapabilityDecision(string Capability,SourceCompatibility Source,ProvenanceState Provenance,
    EvidenceSatisfaction BuildVariant,EvidenceSatisfaction RuntimePrerequisites,ShadowEligibility Eligibility,RuntimeActivity Runtime,
    EvidenceSatisfaction Consent,EvidenceSatisfaction OperationSafety,ImmutableArray<AdaptiveReason> Reasons,
    ImmutableArray<AdaptiveEvidenceReference> Evidence)
{
    internal bool AuthorizesWrite=>false;
    internal CapabilityDecision LegacyProjection()=>new(Capability,Source==SourceCompatibility.Unknown?DeclarationState.Unknown:DeclarationState.Partial,
        Provenance,Source is SourceCompatibility.AutomaticallySupported or SourceCompatibility.ReviewedSupported?CapabilityState.Available:CapabilityState.Unknown,
        OperationPermission.NotEvaluated,InstallationState.NotPlanned,Runtime,Reasons.Select(AdaptiveCapabilityEngine.ReasonKey).ToArray(),Evidence.Select(e=>e.Identity).ToArray());
}

/// <summary>Descriptive shadow composition only. Does not call installers or grant an operation lease.</summary>
internal static class AdaptiveCapabilityEngine
{
    internal static string ReasonKey(AdaptiveReason reason)=>"Adaptive."+reason;
    internal const string ScopedFactsEpoch="scoped-source-facts-v1";
    internal static ImmutableArray<CapabilitySource> ProjectFacts(IReadOnlyList<SemanticFeature> facts)
    {
        if(facts.Count>128)throw new InvalidDataException("Semantic fact budget exceeded.");
        // Identity describes the observed claim's owner/predicate boundary, not an implementation
        // fingerprint used to authorize future releases. Source locations are evidence references only.
        string Group(SemanticFeature f)=>EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{
            Epoch=ScopedFactsEpoch,Logical=f.Id,f.Scope,f.Owner,f.PredicateScope,
            Files=(f.Sources??[]).Where(s=>s is not null).Select(s=>s.File).Distinct().Order(StringComparer.Ordinal).ToArray()}));
        string Claim(SemanticFeature f)=>JsonSerializer.Serialize(new{f.DescriptorIdentity,Properties=f.Properties?.Order(StringComparer.Ordinal).ToArray()});
        return facts.GroupBy(Group).Select(group=>{
            var all=group.ToArray();
            var valid=all.All(f=>!string.IsNullOrWhiteSpace(f.Id)&&!string.IsNullOrWhiteSpace(f.Scope)&&f.Properties is not null&&f.Unresolved is not null&&f.Owner is not null&&f.PredicateScope is not null&&f.Sources is not null&&f.Sources.All(s=>s is not null)&&Enum.IsDefined(f.Declaration));
            var contradictory=valid&&all.Select(Claim).Distinct(StringComparer.Ordinal).Skip(1).Any();
            var state=!valid?SourceCompatibility.Unknown:contradictory||all.Any(f=>f.Declaration==DeclarationState.Contradictory)?SourceCompatibility.Contradictory:
                all.All(f=>f.CompleteWithinScope&&f.Declaration==DeclarationState.Recognized)?SourceCompatibility.AutomaticallySupported:SourceCompatibility.Unknown;
            var refs=all.Select(f=>new AdaptiveEvidenceReference("SemanticProof",f.DescriptorIdentity,f.Scope))
                .Concat(all.SelectMany(f=>(f.Sources??[]).Where(s=>s is not null).Select(s=>new AdaptiveEvidenceReference("SourceRegion",s.File+":"+s.Line+":"+s.Column,f.Owner))))
                .Distinct().Take(129).ToImmutableArray();
            if(refs.Length>128){state=SourceCompatibility.Unknown;refs=refs.Take(128).ToImmutableArray();}
            return new CapabilitySource("SourceFact."+group.Key,state,[],refs);
        }).ToImmutableArray();
    }
    internal static ImmutableArray<AdaptiveCapabilityDecision> FromBoundAnalysis(EvidenceSnapshot snapshot,SemanticAnalysis analysis)
    {
        EvidencePolicy.Validate(snapshot);
        if(AdaptiveSemanticAnalyzer.InputIdentity(snapshot.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal))!=analysis.InputIdentity)throw new InvalidDataException("Source analysis binding differs.");
        var sourceFacts=ProjectFacts(analysis.Features);
        var hosted=HostedCapabilityObservations.Dependencies.Select(pair=>new CapabilitySource(pair.Key,SourceCompatibility.Incomplete,pair.Value.Select(id=>new CapabilityRequirement(id)).ToImmutableArray(),[new("SourceSnapshot",analysis.InputIdentity,"Pending reviewed boundary")]));
        // A cached release binding alone is not a new observation of the selected target binary.
        return Evaluate(sourceFacts.Concat(hosted).ToArray(),new(analysis.InputIdentity,"ShadowAnalysis","NoOperationTarget",null,snapshot.Binding,
            EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,RuntimeActivity.NotObserved,null));
    }
    internal static ImmutableArray<AdaptiveCapabilityDecision> Evaluate(IReadOnlyList<CapabilitySource> sources,CapabilityContext context)
    {
        if(sources.Count>128||sources.Any(s=>s is null||string.IsNullOrWhiteSpace(s.Capability)||s.Capability.Length>120||!Enum.IsDefined(s.State)||s.Dependencies.IsDefault||s.Dependencies.Length>64||s.Evidence.IsDefault||s.Evidence.Length>128)
            ||sources.Select(s=>s.Capability).Distinct(StringComparer.Ordinal).Count()!=sources.Count)throw new InvalidDataException("Invalid capability requirements.");
        if(!Enum.IsDefined(context.BuildVariant)||!Enum.IsDefined(context.RuntimePrerequisites)||!Enum.IsDefined(context.OperationSafety)||!Enum.IsDefined(context.Activity))throw new InvalidDataException("Invalid capability context.");
        var map=sources.ToDictionary(s=>s.Capability,StringComparer.Ordinal);var resolved=new Dictionary<string,SourceCompatibility>(StringComparer.Ordinal);
        SourceCompatibility Visit(string id,HashSet<string> active){
            if(active.Contains(id))return SourceCompatibility.Contradictory;
            if(resolved.TryGetValue(id,out var cached))return cached;
            if(!map.TryGetValue(id,out var current))return SourceCompatibility.Unknown;
            active.Add(id);var state=current.State;
            foreach(var dependency in current.Dependencies){if(dependency is null||string.IsNullOrWhiteSpace(dependency.Capability))throw new InvalidDataException("Invalid dependency.");
                var child=Visit(dependency.Capability,active);
                if(dependency.Critical&&child is not(SourceCompatibility.AutomaticallySupported or SourceCompatibility.ReviewedSupported))state=child==SourceCompatibility.Contradictory?child:SourceCompatibility.NeedsReview;
                else if(dependency.Critical&&child==SourceCompatibility.ReviewedSupported&&state==SourceCompatibility.AutomaticallySupported)state=SourceCompatibility.ReviewedSupported;
            }
            active.Remove(id);resolved[id]=state;return state;
        }
        var provenance=ProvenanceState.Unknown;
        // Origin alone is not a match to the locally observed binary. Hash, architecture and size must agree.
        if(context.Binding is {} binding&&binding.Artifact is {} origin&&context.Artifact is {} artifact&&binding.Repository==EvidencePolicy.Repository
            &&binding.Provenance==ProvenanceState.OfficialReleaseBound&&EvidencePolicy.Hash(origin.Sha256)
            &&origin.Sha256.Equals(artifact.Sha256,StringComparison.OrdinalIgnoreCase)&&origin.Size==artifact.Size&&origin.Architecture==artifact.Architecture)provenance=ProvenanceState.OfficialReleaseBound;
        var consent=context.Consent is {} c&&c.SnapshotIdentity==context.Snapshot&&c.Operation==context.Operation&&c.TargetIdentity==context.Target&&c.ConfirmedUtc<=DateTimeOffset.UtcNow?EvidenceSatisfaction.Satisfied:EvidenceSatisfaction.Unknown;
        return sources.Select(s=>{
            var state=Visit(s.Capability,new(StringComparer.Ordinal));var reasons=new List<AdaptiveReason>{AdaptiveReason.ShadowOnly};
            if(state is not(SourceCompatibility.AutomaticallySupported or SourceCompatibility.ReviewedSupported))reasons.Add(state==SourceCompatibility.Unknown?AdaptiveReason.SourceUnknown:AdaptiveReason.NeedsReview);
            if(provenance!=ProvenanceState.OfficialReleaseBound)reasons.Add(AdaptiveReason.MissingProvenance);
            if(context.BuildVariant!=EvidenceSatisfaction.Satisfied)reasons.Add(AdaptiveReason.BuildUnknown);
            if(context.RuntimePrerequisites!=EvidenceSatisfaction.Satisfied)reasons.Add(AdaptiveReason.PrerequisiteMissing);
            if(context.OperationSafety!=EvidenceSatisfaction.Satisfied)reasons.Add(AdaptiveReason.SafetyUnknown);
            if(consent!=EvidenceSatisfaction.Satisfied)reasons.Add(AdaptiveReason.ConsentMissing);
            var eligible=context.OperationSafety==EvidenceSatisfaction.Unsatisfied||context.BuildVariant==EvidenceSatisfaction.Unsatisfied||context.RuntimePrerequisites==EvidenceSatisfaction.Unsatisfied||state==SourceCompatibility.Contradictory?ShadowEligibility.Blocked
                :reasons.Any(r=>r is not(AdaptiveReason.ShadowOnly or AdaptiveReason.ConsentMissing))?ShadowEligibility.NeedsEvidence:consent!=EvidenceSatisfaction.Satisfied?ShadowEligibility.NeedsConsent:ShadowEligibility.ShadowRequirementsMet;
            return new AdaptiveCapabilityDecision(s.Capability,state,provenance,context.BuildVariant,context.RuntimePrerequisites,eligible,context.Activity,consent,context.OperationSafety,reasons.Distinct().ToImmutableArray(),s.Evidence);
        }).ToImmutableArray();
    }
}
