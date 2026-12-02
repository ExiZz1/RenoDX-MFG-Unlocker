using System.Collections.Immutable;

namespace RenoDXMfgUnlocker;

internal static class PrelaunchPackageObservation
{
    private static PlanInput Input()=>new(AdaptivePreparationOperation.SdkPrepare,null,new(0,0,0,0,"NotRequired","NotRequired","PackageVerification","NoIntegrationAuthority"),
        new(SourceCompatibility.Unknown,ProvenanceState.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,RuntimeActivity.NotObserved),null,null,[],
        AdaptiveOperationRequirements.Profiles.Single(p=>p.Operation==AdaptivePreparationOperation.SdkPrepare).Required.Select(k=>new PlanRequirement(k,EvidenceSatisfaction.Satisfied,[new("ExistingPackageVerifier","RecheckedExactBytes",k.ToString())])).ToImmutableArray(),[]);
    internal static async Task<InstallationPlan> StreamlineAsync(string downloads,string staging,VerifiedStreamlineStage stage,CancellationToken token)
    {
        var checkedStage=await new StreamlineStagingEvidenceService().CaptureAsync(downloads,staging,stage.ArchivePath,stage.Asset,stage.StagingDirectory,token).ConfigureAwait(false);
        return await Task.Run(()=>AdaptiveInstallationPlanner.Compile(AdaptiveLegacyPlanBridge.WithStreamlinePackage(Input(),checkedStage),[],token:token),token).ConfigureAwait(false);
    }
    internal static async Task<InstallationPlan> IntelAsync(IntelSdkPackageService service,IntelSdkAsset asset,CancellationToken token)
    {
        var stage=await service.InspectPreparedAsync(asset,token).ConfigureAwait(false)??throw new System.IO.InvalidDataException("Adaptive6.Stale");
        var members=stage.Files.Select(f=>new PlanPackageMember(System.IO.Path.GetFileName(f.RelativePath),f.Path,f.Sha256,f.Size,f.Version,f.Architecture,!f.Path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))).ToImmutableArray();
        var input=Input() with {Packages=[new(asset.Sha256!,asset.DownloadUrl,members)]};
        return await Task.Run(()=>AdaptiveInstallationPlanner.Compile(input,[],token:token),token).ConfigureAwait(false);
    }
}
