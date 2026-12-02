using System.Collections.Immutable;
using System.IO;

namespace RenoDXMfgUnlocker;

internal enum BoundaryAdapter { PureConfigReader, FiniteCallEffects, ResearchSource, DependencyCatalog, BackendPreferenceReader, HostedActivationWanted }
internal enum ReviewApproval { PendingOwnerApproval, Approved }
internal enum ReviewApplicability { PendingOwnerApproval, Replayed, NeedsReview, Unknown, Contradictory }
internal sealed record BoundaryRoot(string Symbol,string? Member=null);
internal sealed record BoundaryRequest(string Island,BoundaryAdapter Adapter,ImmutableArray<BoundaryRoot> Roots);
internal sealed record BoundaryFact(string Category,string Identity,string Detail,ImmutableArray<SemanticSourceWitness> Sources);
internal sealed class ReviewedBoundaryClosure
{
    internal string Identity {get;}
    internal bool Complete {get;}
    internal ImmutableArray<BoundaryFact> Inventory {get;}
    internal ImmutableArray<string> OpenCriticalLinks {get;}
    internal ImmutableArray<ImmutableArray<string>> SourceComponents {get;}
    private ReviewedBoundaryClosure(string identity,bool complete,ImmutableArray<BoundaryFact> inventory,ImmutableArray<string> open,ImmutableArray<ImmutableArray<string>> components)
    {Identity=identity;Complete=complete;Inventory=inventory;OpenCriticalLinks=open;SourceComponents=components;}
    // Only a fresh trusted adapter run creates closure objects; certificates/JSON carry no closure flag.
    internal static ReviewedBoundaryClosure FromSession(ReviewAnalysisSession session,BoundaryRequest request)=>ReviewBoundaryValidator.Analyze<ReviewedBoundaryClosure>(session,request,
        (identity,inventory,open,components)=>new(identity,open.Length==0,inventory,open,components));
}
internal sealed class IslandObservation
{
    internal string Island=>Request.Island;
    internal string InputIdentity {get;}
    internal BoundaryRequest Request {get;}
    internal ReviewedBoundaryClosure Closure {get;}
    private IslandObservation(string input,BoundaryRequest request,ReviewedBoundaryClosure closure){InputIdentity=input;Request=request;Closure=closure;}
    internal static IslandObservation FromSource(IReadOnlyDictionary<string,string> source,BoundaryRequest request){
        return new ReviewAnalysisSession(source).Observe(request);
    }
    internal static IslandObservation FromSession(ReviewAnalysisSession session,BoundaryRequest request)=>new(session.InputIdentity,request,ReviewedBoundaryClosure.FromSession(session,request));
}
internal sealed record OwnerReviewCertificate(string Id,string Island,string AdapterEpoch,string ReviewedIdentity,ReviewApproval Approval,
    ImmutableArray<string> AllowedEffects,ImmutableArray<string> Assumptions,ImmutableArray<string> Exclusions,ImmutableArray<string> Dependencies);
internal interface IReviewCertificateVerifier { bool IsAuthenticOwnerReview(OwnerReviewCertificate certificate); }
internal sealed class PendingOwnerReviewVerifier : IReviewCertificateVerifier
{public bool IsAuthenticOwnerReview(OwnerReviewCertificate certificate)=>false;}
internal sealed record ApplicabilityReceipt(string Island,string InputIdentity,string ReviewId,string AdapterEpoch,string ClosureIdentity,
    ReviewApplicability State,ImmutableArray<AdaptiveReason> Reasons)
{internal bool AuthorizesWrite=>false;}
internal sealed class ReviewApplicabilityService(IReviewCertificateVerifier verifier)
{
    internal ApplicabilityReceipt Evaluate(IslandObservation observation,OwnerReviewCertificate certificate)
    {
        var result=EvaluateCore(observation,certificate);
        return certificate.Dependencies.Length>0&&result.State==ReviewApplicability.Replayed?result with{State=ReviewApplicability.Unknown,Reasons=[AdaptiveReason.DependencyBlocked]}:result;
    }
    private ApplicabilityReceipt EvaluateCore(IslandObservation observation,OwnerReviewCertificate certificate)
    {
        var reasons=new List<AdaptiveReason>();ReviewApplicability state;
        if(certificate.Id is not{Length:>0 and <=120}||certificate.Dependencies.IsDefault||certificate.AllowedEffects.IsDefault||certificate.Assumptions.IsDefault||certificate.Exclusions.IsDefault
            ||new[]{certificate.Dependencies,certificate.AllowedEffects,certificate.Assumptions,certificate.Exclusions}.Any(a=>a.Length>64||a.Any(s=>s is null||s.Length>2048||s.Any(char.IsControl)))
            ||!Enum.IsDefined(certificate.Approval)||!EvidencePolicy.Hash(certificate.ReviewedIdentity))throw new InvalidDataException("Invalid review certificate.");
        if(certificate.Island!=observation.Island||certificate.AdapterEpoch!=ReviewBoundaryValidator.Epoch){state=ReviewApplicability.Unknown;reasons.Add(AdaptiveReason.EvidenceInvalid);}
        else if(certificate.Approval!=ReviewApproval.Approved||!verifier.IsAuthenticOwnerReview(certificate)){state=ReviewApplicability.PendingOwnerApproval;reasons.Add(AdaptiveReason.PendingOwnerApproval);}
        else if(!observation.Closure.Complete){state=ReviewApplicability.Unknown;reasons.Add(AdaptiveReason.BoundaryOpen);}
        else if(certificate.ReviewedIdentity!=observation.Closure.Identity){state=ReviewApplicability.NeedsReview;reasons.Add(AdaptiveReason.CriticalChange);}
        else{
            var effects=observation.Closure.Inventory.Where(f=>f.Category=="Effect").Select(f=>f.Detail);
            var assumptions=observation.Closure.Inventory.Where(f=>f.Category=="Assumption").Select(f=>f.Detail);
            if(!effects.All(certificate.AllowedEffects.Contains)||!assumptions.All(certificate.Assumptions.Contains)||!certificate.Exclusions.Contains("NoBinaryOrRuntimeAttestation")){
                state=ReviewApplicability.NeedsReview;reasons.Add(AdaptiveReason.EvidenceInvalid);
            }else state=ReviewApplicability.Replayed;
        }
        if(!observation.Closure.Complete&&!reasons.Contains(AdaptiveReason.BoundaryOpen))reasons.Add(AdaptiveReason.BoundaryOpen);
        return new(observation.Island,observation.InputIdentity,certificate.Id,ReviewBoundaryValidator.Epoch,observation.Closure.Identity,state,reasons.ToImmutableArray());
    }
    internal ImmutableArray<ApplicabilityReceipt> EvaluateAll(IReadOnlyDictionary<string,IslandObservation> observations,IReadOnlyDictionary<string,OwnerReviewCertificate> certificates)
    {
        if(observations.Count>128||certificates.Count>128)throw new InvalidDataException("Review graph budget.");
        var done=new Dictionary<string,ApplicabilityReceipt>();
        ApplicabilityReceipt Visit(string id,HashSet<string> active){
            if(done.TryGetValue(id,out var found))return found;
            if(!observations.TryGetValue(id,out var o)||!certificates.TryGetValue(id,out var c))return new(id,"","",ReviewBoundaryValidator.Epoch,"",ReviewApplicability.Unknown,[AdaptiveReason.DependencyBlocked]);
            if(!active.Add(id))return new(id,o.InputIdentity,c.Id,ReviewBoundaryValidator.Epoch,o.Closure.Identity,ReviewApplicability.Contradictory,[AdaptiveReason.DependencyBlocked]);
            var result=EvaluateCore(o,c);
            foreach(var dependency in c.Dependencies){var child=Visit(dependency,active);if(child.State!=ReviewApplicability.Replayed)result=result with{State=child.State==ReviewApplicability.Contradictory?child.State:ReviewApplicability.Unknown,Reasons=[AdaptiveReason.DependencyBlocked]};}
            active.Remove(id);done[id]=result;return result;
        }
        return observations.Keys.Order(StringComparer.Ordinal).Select(id=>Visit(id,new(StringComparer.Ordinal))).ToImmutableArray();
    }
    internal static ImmutableArray<string> Invalidated(IReadOnlyDictionary<string,ImmutableArray<string>> dependencies,IEnumerable<string> changed)
    {
        if(dependencies.Count>128)throw new InvalidDataException("Dependency budget.");
        var affected=changed.ToHashSet(StringComparer.Ordinal);bool added;
        do{added=false;foreach(var pair in dependencies)if(pair.Value.Any(affected.Contains)&&affected.Add(pair.Key))added=true;}while(added);
        return affected.Order(StringComparer.Ordinal).ToImmutableArray();
    }
}
