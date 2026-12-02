using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record ReviewReceiptEvaluation(ApplicabilityReceipt Receipt,bool RevalidatedReceiptHit,bool RecoveredCorruptReceipt)
{internal bool SkippedSourceAnalysis=>false;}
internal static class AdaptiveReviewEvidence
{
    internal static ReviewReceiptEvaluation Evaluate(AdaptiveEvidenceStore store,string snapshot,BoundaryRequest request,OwnerReviewCertificate certificate,IReviewCertificateVerifier? verifier=null)
    {
        var bound=store.Load(snapshot);var source=bound.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal);
        var observation=ReviewBoundaryValidator.Observe(source,request);
        var fresh=new ReviewApplicabilityService(verifier??new PendingOwnerReviewVerifier()).Evaluate(observation,certificate);
        var rules=AdaptiveSemanticAnalyzer.RulePrefix+"4a:"+EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(certificate));
        bool hit=false,corrupt=false;
        try{
            var old=store.LoadProof(snapshot,"phase4a-review",rules);
            if(old is not null){var cached=JsonSerializer.Deserialize<ApplicabilityReceipt>(string.Concat(old.Evidence),EvidencePolicy.Json)??throw new InvalidDataException("Empty receipt.");
                // Cached assertions never replace fresh closure, approval, context or dependency validation.
                hit=JsonSerializer.Serialize(cached)==JsonSerializer.Serialize(fresh);}
        }catch(Exception e)when(e is IOException or InvalidDataException or CryptographicException or JsonException){corrupt=true;}
        var json=JsonSerializer.Serialize(fresh);if(json.Length>32768)throw new InvalidDataException("Receipt size limit.");
        var chunks=Enumerable.Range(0,(json.Length+1799)/1800).Select(i=>json.Substring(i*1800,Math.Min(1800,json.Length-i*1800))).ToArray();
        store.SaveProof(new("phase4a-review",rules,snapshot,fresh.State==ReviewApplicability.Replayed?DeclarationState.Recognized:DeclarationState.Partial,chunks,["ShadowOnly","FreshBoundaryRevalidationRequired","NoOperationPermission"]));
        return new(fresh,hit,corrupt);
    }
}
