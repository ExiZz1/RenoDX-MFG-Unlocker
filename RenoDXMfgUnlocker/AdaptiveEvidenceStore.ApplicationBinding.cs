namespace RenoDXMfgUnlocker;

internal sealed partial class AdaptiveEvidenceStore
{
    // Reuse the bounded multi-version pointers/objects. A replacement asset must not hide an older
    // still-authenticated artifact; no new store, cache, receipt or expanded approval scope.
    internal (EvidenceSnapshot? Match,bool KnownVersion) ApplicationBinding(string version,string hash,MfgAssetKind kind = MfgAssetKind.Addon)
    {
        var pointer=ReadPointer(version,kind);if(pointer is null)return (null,false);
        foreach(var id in pointer.Identities){
            try{var snapshot=Load(id);if(snapshot.Binding.Version==pointer.Version && MfgReleaseAsset.KindOf(snapshot.Binding.AssetName)==kind && snapshot.Binding.Artifact.Sha256.Equals(hash,StringComparison.OrdinalIgnoreCase))return (snapshot,true);}
            catch(Exception e)when(e is System.IO.IOException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or ArgumentException){}
        }
        return (null,true);
    }
}
