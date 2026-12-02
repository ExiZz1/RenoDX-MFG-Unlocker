using System.Collections.Immutable;

namespace RenoDXMfgUnlocker;

internal sealed record HostedIslandAssessment(string Mechanism,IslandObservation Observation,OwnerReviewCertificate Certificate,ApplicabilityReceipt Applicability);
internal static class HostedCapabilityObservations
{
    internal static readonly ImmutableDictionary<string,ImmutableArray<string>> Dependencies=new Dictionary<string,ImmutableArray<string>>{
        ["Hosted.Backend"]=[],["Hosted.Activation"]=["Hosted.Backend"],["Hosted.Migration"]=[],["Hosted.ModuleOwnership"]=[],
        ["Hosted.SDK"]=[],["Hosted.Build"]=[],["Hosted.Loader"]=["Hosted.Activation","Hosted.ModuleOwnership","Hosted.SDK","Hosted.Build"],
        ["Hosted.HooksInputs"]=["Hosted.Loader","Hosted.Build"]}.ToImmutableDictionary(StringComparer.Ordinal);
    // Research locators bind candidate regions; they are not version/fingerprint compatibility gates.
    internal static ImmutableArray<HostedIslandAssessment> Read(IReadOnlyDictionary<string,string> source)
        =>Read(new ReviewAnalysisSession(source));
    internal static ImmutableArray<HostedIslandAssessment> Read(ReviewAnalysisSession session,CancellationToken cancellation=default)
    {
        var prefix=MfgUpstreamSettingsAnalyzer.Prefix;
        var requests=new[]{
            new BoundaryRequest("Hosted.Backend",BoundaryAdapter.ResearchSource,[new("ReadMode",prefix+"backend_selection.hpp"),new("SelectMode",prefix+"backend_selection.hpp"),new("Effective",prefix+"backend_selection.hpp")]),
            new BoundaryRequest("Hosted.Activation",BoundaryAdapter.ResearchSource,[new("Wanted",prefix+"sl_host.hpp")]),
            new BoundaryRequest("Hosted.Migration",BoundaryAdapter.ResearchSource,[new("DllMain",prefix+"addon.cpp")]),
            new BoundaryRequest("Hosted.ModuleOwnership",BoundaryAdapter.ResearchSource,[new("Interposer",prefix+"sl_module.hpp"),new("HostLoaded",prefix+"sl_module.hpp"),new("StartedByAnother",prefix+"sl_module.hpp")]),
            new BoundaryRequest("Hosted.Loader",BoundaryAdapter.ResearchSource,[new("OnDevice",prefix+"sl_host.hpp")]),
            new BoundaryRequest("Hosted.SDK",BoundaryAdapter.DependencyCatalog,[new("catalog",prefix+"xemfg/streamline_catalog.json")]),
            new BoundaryRequest("Hosted.HooksInputs",BoundaryAdapter.ResearchSource,[new("HookFactory",prefix+"sl_host.hpp"),new("AfterEvaluate",prefix+"sl_host.hpp")]),
            new BoundaryRequest("Hosted.Build",BoundaryAdapter.ResearchSource,[new("OnDevice",prefix+"sl_host.hpp")])};
        var service=new ReviewApplicabilityService(new PendingOwnerReviewVerifier());
        return requests.Select(request=>{
            var observation=session.Observe(request,cancellation);
            var certificate=new OwnerReviewCertificate("candidate-"+request.Island,request.Island,ReviewBoundaryValidator.Epoch,observation.Closure.Identity,ReviewApproval.PendingOwnerApproval,[],[],["NoBinaryOrRuntimeAttestation"],Dependencies[request.Island]);
            return new HostedIslandAssessment(request.Island,observation,certificate,service.Evaluate(observation,certificate));
        }).ToImmutableArray();
    }
}
