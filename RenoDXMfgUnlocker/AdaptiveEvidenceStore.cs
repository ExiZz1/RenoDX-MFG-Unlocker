using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

// DPAPI authenticates the local observation, not the upstream author or the build process.
// The plaintext SHA-256 is the immutable content address. No pointers are trusted unauthenticated.
internal sealed partial class AdaptiveEvidenceStore(string root)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RenoDX Adaptive Evidence local store v1");
    private sealed record Pointer(int Schema, string Version, string[] Identities);
    private sealed record Approval(int Schema, string Snapshot, string Scope, string Target, DateTimeOffset Time);
    private sealed record LegacyApprovalRecord(int Schema,string Snapshot,string Tag,string Commit,int OriginalApprovalContract,string Scope);
    internal string Root => Path.GetFullPath(root);
    private string PathFor(string folder, string name) { var path = Path.Combine(Root, folder, name); EvidencePolicy.SafePath(path); return path; }
    private FileStream Lease()
    {
        EvidencePolicy.SafePath(Root); Directory.CreateDirectory(Root);
        return new FileStream(PathFor("", "store.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    private static byte[] ReadProtected(string path, int limit = 12 * 1024 * 1024)
    {
        EvidencePolicy.SafePath(path);
        var bytes = MfgSettingsCatalogStore.ReadBounded(path, limit);
        return ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
    }
    private static void WriteProtected(string path, byte[] bytes, bool overwrite)
    {
        EvidencePolicy.SafePath(path); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { f.Write(encrypted); f.Flush(true); }
            EvidencePolicy.SafePath(path); File.Move(temp, path, overwrite);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static T Decode<T>(byte[] bytes) => JsonSerializer.Deserialize<T>(bytes, EvidencePolicy.Json) ?? throw new InvalidDataException("Invalid local evidence.");
    private string ObjectPath(string id)
    {
        if (!EvidencePolicy.Hash(id)) throw new InvalidDataException("Invalid evidence address.");
        return PathFor("objects", id.ToUpperInvariant() + ".dat");
    }
    internal EvidenceSnapshot Load(string id)
    {
        var clear = ReadProtected(ObjectPath(id));
        if (!EvidencePolicy.Id(clear).Equals(id, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Evidence address does not match its content.");
        var value = Decode<EvidenceSnapshot>(clear); EvidencePolicy.Validate(value); return value;
    }
    private static string VersionFolder(MfgAssetKind kind) => kind == MfgAssetKind.Standalone ? "standalone-versions" : "versions";
    private Pointer? ReadPointer(string version, MfgAssetKind kind = MfgAssetKind.Addon)
    {
        version = EvidencePolicy.StableVersion(version);
        var path = PathFor(VersionFolder(kind), version + ".dat"); if (!File.Exists(path)) return null;
        var p = Decode<Pointer>(ReadProtected(path, 65536));
        if (p.Schema != 1 || p.Version != version || p.Identities is not { Length: > 0 and <= 16 }
            || p.Identities.Any(id => !EvidencePolicy.Hash(id)) || p.Identities.Distinct(StringComparer.Ordinal).Count() != p.Identities.Length)
            throw new InvalidDataException("Invalid evidence pointer.");
        return p;
    }
    internal EvidenceObservation Find(string version, MfgAssetKind kind = MfgAssetKind.Addon)
    {
        var pointer = ReadPointer(version, kind); if (pointer is null) return new(null, "Unknown", true);
        foreach (var id in pointer.Identities)
        {
            try {
                var snapshot = Load(id);
                if (snapshot.Binding.Version != pointer.Version || MfgReleaseAsset.KindOf(snapshot.Binding.AssetName) != kind)
                    throw new InvalidDataException("Evidence version or artifact kind mismatch.");
                return new(snapshot, id == pointer.Identities[0] ? "CachedVerifiedObservation" : "PreviousVerifiedObservation", true, id);
            } catch (Exception e) when (e is IOException or InvalidDataException or CryptographicException or JsonException or ArgumentException) { }
        }
        return new(null, "CorruptCache", true);
    }
    internal string Put(EvidenceSnapshot snapshot)
    {
        EvidencePolicy.Validate(snapshot);
        var kind = MfgReleaseAsset.KindOf(snapshot.Binding.AssetName);
        using var lease = Lease();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, EvidencePolicy.Json); var id = EvidencePolicy.Id(bytes);
        var path = ObjectPath(id);
        if (File.Exists(path)) {
            try { _ = Load(id); }
            catch (Exception e) when (e is IOException or InvalidDataException or CryptographicException or JsonException or ArgumentException) {
                // Recovery requires the newly verified identical observation, never unverified cache bytes.
                var quarantine = path + ".corrupt"; EvidencePolicy.SafePath(quarantine); File.Move(path, quarantine, true);
                WriteProtected(path, bytes, false);
            }
        } else WriteProtected(path, bytes, false);
        Pointer? previous;
        try { previous = ReadPointer(snapshot.Binding.Version, kind); }
        catch (Exception e) when (e is IOException or InvalidDataException or CryptographicException or JsonException) {
            // A new fully verified observation may reconstruct a damaged pointer. Immutable objects survive.
            var pointer=PathFor(VersionFolder(kind),snapshot.Binding.Version+".dat");
            var quarantine=pointer+".corrupt";EvidencePolicy.SafePath(quarantine);
            if(File.Exists(pointer))File.Move(pointer,quarantine,true);
            previous=null;
        }
        if (previous is not null) {
            var old = Find(snapshot.Binding.Version, kind).Snapshot;
            if (old is not null && !SameReleaseIdentity(old.Binding, snapshot.Binding))
                throw new InvalidDataException("Release asset or tag identity changed; previous evidence was retained. New observation requires separate review.");
        }
        var ids = new[] { id }.Concat(previous?.Identities ?? []).Distinct(StringComparer.Ordinal).Take(16).ToArray();
        WriteProtected(PathFor(VersionFolder(kind), snapshot.Binding.Version + ".dat"), JsonSerializer.SerializeToUtf8Bytes(new Pointer(1, snapshot.Binding.Version, ids)), true);
        return id;
    }
    internal static bool SameReleaseIdentity(ReleaseBinding a, ReleaseBinding b) => a.Repository == b.Repository && a.Tag == b.Tag
        && a.Version == b.Version && a.ReleaseId == b.ReleaseId && a.AssetId == b.AssetId && a.AssetUrl == b.AssetUrl
        && a.Artifact == b.Artifact && a.Commit == b.Commit && a.Tree == b.Tree;
    internal void SaveConsent(UserConsent consent)
    {
        _ = Load(consent.SnapshotIdentity);
        if (consent.Operation is not ("SourceSettingsReview" or "ReadOnlyObservation") || consent.TargetIdentity.Length > 512)
            throw new InvalidDataException("Evidence consent cannot grant installation permissions.");
        using var lease = Lease();
        var id = EvidencePolicy.Id(Encoding.UTF8.GetBytes(consent.SnapshotIdentity + "|" + consent.Operation + "|" + consent.TargetIdentity));
        WriteProtected(PathFor("approvals", id + ".dat"), JsonSerializer.SerializeToUtf8Bytes(new Approval(1, consent.SnapshotIdentity, consent.Operation, consent.TargetIdentity, consent.ConfirmedUtc)), true);
    }
    // Migration is source-only. It never fabricates binary provenance, an owner signature or new permissions.
    internal string PreserveLegacyApproval(UpstreamSourceSnapshot source)
    {
        MfgUpstreamSettingsAnalyzer.ValidateSnapshot(source);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(source); var id = EvidencePolicy.Id(bytes);
        using var lease = Lease(); var path = PathFor("legacy-source", id + ".dat");
        var old = LegacyApproval(source.Tag);
        if (old is not null && old.Commit != source.Commit) throw new InvalidDataException("An approved source tag changed commit; previous approval retained.");
        if (!File.Exists(path)) WriteProtected(path, bytes, false);
        else if (!EvidencePolicy.Id(ReadProtected(path)).Equals(id, StringComparison.Ordinal)) throw new InvalidDataException("Corrupt migrated approval.");
        var approval=new LegacyApprovalRecord(1,id,source.Tag,source.Commit,source.ApprovalContract,"LegacySourceSettingsOnly");
        var approvalPath=PathFor("approvals","legacy-"+id+".dat");
        if(!File.Exists(approvalPath))WriteProtected(approvalPath,JsonSerializer.SerializeToUtf8Bytes(approval),false);
        WriteProtected(PathFor("legacy-versions", EvidencePolicy.StableVersion(source.Tag) + ".dat"), Encoding.ASCII.GetBytes(id), true);
        return id;
    }
    internal UpstreamSourceSnapshot? LegacyApproval(string version)
    {
        var pointer = PathFor("legacy-versions", EvidencePolicy.StableVersion(version) + ".dat");
        if (!File.Exists(pointer)) return null;
        var id = Encoding.ASCII.GetString(ReadProtected(pointer, 65536));
        if (!EvidencePolicy.Hash(id)) throw new InvalidDataException("Invalid legacy approval address.");
        var bytes = ReadProtected(PathFor("legacy-source", id + ".dat"));
        if (EvidencePolicy.Id(bytes) != id) throw new InvalidDataException("Corrupt legacy approval.");
        var source = Decode<UpstreamSourceSnapshot>(bytes); MfgUpstreamSettingsAnalyzer.ValidateSnapshot(source);
        if (EvidencePolicy.StableVersion(source.Tag) != EvidencePolicy.StableVersion(version)) throw new InvalidDataException("Wrong legacy approval version.");
        var approval=Decode<LegacyApprovalRecord>(ReadProtected(PathFor("approvals","legacy-"+id+".dat"),65536));
        if(approval.Schema!=1||approval.Snapshot!=id||approval.Tag!=source.Tag||approval.Commit!=source.Commit
            ||approval.OriginalApprovalContract!=source.ApprovalContract||approval.Scope!="LegacySourceSettingsOnly")
            throw new InvalidDataException("Migrated approval scope does not match its original snapshot.");
        return source;
    }
    private string ProofPath(string snapshot, string analyzer, string rules)
    {
        if (!EvidencePolicy.Hash(snapshot) || analyzer.Length is < 1 or > 160 || rules.Length is < 1 or > 160)
            throw new InvalidDataException("Invalid proof cache key.");
        return PathFor("proofs", EvidencePolicy.Id(Encoding.UTF8.GetBytes(snapshot+"|"+analyzer+"|"+rules))+".dat");
    }
    internal void SaveProof(SemanticProof proof)
    {
        SaveProofs([proof]);
    }
    internal void SaveProofs(IReadOnlyList<SemanticProof> proofs)
    {
        if(proofs.Count>256)throw new InvalidDataException("Proof batch limit.");
        foreach(var input in proofs.Select(p=>p.InputIdentity).Distinct(StringComparer.Ordinal))_ = Load(input);
        foreach(var proof in proofs)if (!Enum.IsDefined(proof.State) || proof.Evidence is not { Length: <= 128 } || proof.UnresolvedRequirements is not { Length: <= 128 }
            || proof.Evidence.Concat(proof.UnresolvedRequirements).Any(s => s is null || s.Length > 2048)) throw new InvalidDataException("Invalid proof metadata.");
        using var lease = Lease();
        foreach(var proof in proofs)WriteProtected(ProofPath(proof.InputIdentity,proof.Analyzer,proof.RulesIdentity),JsonSerializer.SerializeToUtf8Bytes(proof),true);
    }
    internal SemanticProof? LoadProof(string snapshot, string analyzer, string rules)
    {
        _ = Load(snapshot); var path=ProofPath(snapshot,analyzer,rules); if(!File.Exists(path))return null;
        var proof=Decode<SemanticProof>(ReadProtected(path,1024*1024));
        if(proof.InputIdentity!=snapshot||proof.Analyzer!=analyzer||proof.RulesIdentity!=rules)throw new InvalidDataException("Stale proof metadata.");
        return proof;
    }
    internal void InvalidateProof(string snapshot,string analyzer,string rules)
    {
        using var lease=Lease();var path=ProofPath(snapshot,analyzer,rules);if(File.Exists(path))File.Delete(path);
    }
}
