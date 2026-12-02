using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record IntegrationCacheResult(VerifiedIntegrationReport Report,bool ExactSnapshotHit,bool SkippedSourceAnalysis,long ElapsedMilliseconds);
internal static class IntegrationProofCache
{
    private static string Rules=>AdaptiveSemanticAnalyzer.RulePrefix+"integration-composition-v1";
    internal static IntegrationCacheResult Evaluate(AdaptiveEvidenceStore store,string snapshotId,CancellationToken cancellation=default)
    {
        var watch=Stopwatch.StartNew();var snapshot=store.Load(snapshotId);cancellation.ThrowIfCancellationRequested();
        var existing=store.LoadProof(snapshotId,VerifiedIntegrationContracts.Analyzer,Rules);
        if(existing is not null){
            if(!existing.UnresolvedRequirements.Contains("NoOperationPermission"))throw new InvalidDataException("Invalid integration receipt scope.");
            var text=string.Concat(existing.Evidence);if(text.Length>128*1024)throw new InvalidDataException("Integration receipt size limit.");
            var cached=JsonSerializer.Deserialize<VerifiedIntegrationReport>(text,EvidencePolicy.Json)??throw new InvalidDataException("Invalid cached integration result.");
            if(cached.Analyzer!=VerifiedIntegrationContracts.Analyzer||cached.InputIdentity!=AdaptiveSemanticAnalyzer.InputIdentity(snapshot.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal))
                ||cached.Nodes is not{Length:<=128}||cached.Routes is not{Length:>0 and <=4}||cached.Routes.Any(r=>r.AuthorizesWrite))throw new InvalidDataException("Invalid integration receipt.");
            return new(cached,true,true,watch.ElapsedMilliseconds);
        }
        var analysis=AdaptiveSemanticAnalyzer.AnalyzeBound(snapshot,cancellation);var report=VerifiedIntegrationContracts.FromAnalysis(analysis);
        var json=JsonSerializer.Serialize(report);if(json.Length>128*1024)throw new InvalidDataException("Integration result size limit.");
        var parts=Enumerable.Range(0,(json.Length+1799)/1800).Select(i=>json.Substring(i*1800,Math.Min(1800,json.Length-i*1800))).ToArray();
        store.SaveProof(new(VerifiedIntegrationContracts.Analyzer,Rules,snapshotId,DeclarationState.Partial,parts,["NoOperationPermission","ExactSnapshotAndAnalyzerEpochOnly","BinaryBuildAndRuntimeNotInferred"]));
        return new(report,false,false,watch.ElapsedMilliseconds);
    }
}
