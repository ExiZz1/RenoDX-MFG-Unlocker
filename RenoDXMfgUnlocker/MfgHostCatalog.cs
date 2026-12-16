using System.IO;
using System.Security.Cryptography;

namespace RenoDXMfgUnlocker;

internal sealed record DownloadedHostCatalog(byte[] Json, byte[] Signature, MfgHostCatalog Catalog);
internal sealed record HostCatalogDocument(int Schema, string Purpose, string KeyId, long Revision, HostContract[] Contracts);
internal sealed record HostContract(string AssetName, long ReleaseId, long AssetId, string Tag,
    string Commit, string ArtifactSha256, string Api, string[] Groups, Dictionary<string,string> Sources,MfgCatalogEntry[]? Scalars=null);

internal sealed class MfgHostCatalog
{
    internal const string Purpose = "renodx-mfg-host-settings";
    internal static ReadOnlySpan<byte> Domain => "RenoDX MFG Host Settings Catalog v2\n"u8;
    private readonly HostCatalogDocument document;
    internal long Revision => document.Revision;
    internal string Identity { get; }
    internal bool OwnerAuthenticated { get; }

    private MfgHostCatalog(HostCatalogDocument document, string identity, bool ownerAuthenticated)
    {
        this.document = document;
        Identity = identity;
        OwnerAuthenticated = ownerAuthenticated;
    }

    internal static MfgHostCatalog Verify(byte[] json, byte[] signature, IReadOnlyDictionary<string,string>? verificationKeys = null)
    {
        if (signature.Length is < 256 or > 1024) throw Invalid();
        var data = MfgDynamicSettingsCatalog.Parse<HostCatalogDocument>(json);
        MfgDynamicSettingsCatalog.Authenticate(json, signature, data.KeyId, Domain, verificationKeys);
        if (data.Schema != 2 || data.Purpose != Purpose || data.Revision is < 1 or > 1_000_000_000 ||
            data.Contracts is not { Length: <= 256 }) throw Invalid();

        var assets = new HashSet<long>();
        foreach (var contract in data.Contracts)
        {
            if (contract is null || contract.AssetName is not (MfgReleaseAsset.StandaloneName or MfgReleaseAsset.AddonName) ||
                contract.ReleaseId <= 0 || contract.AssetId <= 0 || !assets.Add(contract.AssetId) ||
                string.IsNullOrEmpty(contract.Tag) || !EvidencePolicy.Tag(contract.Tag) ||
                !EvidencePolicy.Hash(contract.Commit, 40) || !EvidencePolicy.Hash(contract.ArtifactSha256) ||
                contract.Api != "D3D12" || contract.Sources is not { Count: > 0 and <= 128 } ||
                contract.Groups is not { Length: <= 64 } || contract.Scalars is {Length: >64} ||
                (contract.Groups.Length==0 && !(contract.Scalars?.Length>0)) ||
                (contract.AssetName==MfgReleaseAsset.AddonName && contract.Groups.Length!=0)) throw Invalid();
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var scalar in contract.Scalars??[])
            {
                if(scalar is not {File:"MFGAdaUnlock.ini",Section:"FrameWarp" or "Panel",Type:"Boolean" or "Integer",RequiresRestart:true} ||
                    scalar.Requires is {Length:>0} || !ids.Add(scalar.Section+"|"+scalar.Key) ||
                    new[]{"Enabled","RuntimePath","TraceCsv","Window","WindowModifier","WindowKey"}.Contains(scalar.Key,StringComparer.OrdinalIgnoreCase))
                    throw Invalid();
                _=MfgDynamicSettingsCatalog.ValidateHostScalar(scalar);
                var consumer=scalar.Section=="FrameWarp"?"addon_framewarp.inl":"panel_window.inl";
                if(!scalar.Evidence.StartsWith("https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/"+contract.Commit+"/"+StandaloneSettingsContract.Prefix,StringComparison.Ordinal) ||
                    new[]{"addon.cpp","advanced_settings.hpp","backend_selection.hpp","config_store.hpp",consumer}
                    .Any(p=>!contract.Sources.ContainsKey(StandaloneSettingsContract.Prefix+p)) ||
                    (contract.AssetName==MfgReleaseAsset.StandaloneName && !contract.Sources.ContainsKey(StandaloneSettingsContract.Prefix+"standalone/standalone_main.cpp")))throw Invalid();
            }
            foreach (var (path, hash) in contract.Sources)
                if (!EvidencePolicy.SourcePath(path) || !EvidencePolicy.Hash(hash)) throw Invalid();

            var available = StandaloneSettingsContract.EvaluateGroups((path, _) =>
                contract.Sources.ContainsKey(StandaloneSettingsContract.Prefix + path));
            var requested = StandaloneEditors.None;
            foreach (var name in contract.Groups)
            {
                if (!Enum.TryParse<StandaloneEditors>(name, out var group) || Enum.GetName(group) != name ||
                    group is StandaloneEditors.All or StandaloneEditors.None || requested.HasFlag(group) ||
                    !available.HasFlag(group)) throw Invalid();
                requested |= group;
            }
        }
        return new(data, EvidencePolicy.Id(json), verificationKeys is null);
    }

    // Returns source applicability only. The caller must bind the live file and recheck operation safety.
    internal StandaloneEditors Observe(EvidenceSnapshot snapshot, ReShadeGraphicsApi api)
    {
        EvidencePolicy.Validate(snapshot);
        var binding = snapshot.Binding;
        if (api != ReShadeGraphicsApi.Direct3D12 || binding.AssetName != MfgReleaseAsset.StandaloneName)
            return StandaloneEditors.None;
        var contract = document.Contracts.SingleOrDefault(c => c.AssetId == binding.AssetId &&
            c.AssetName == binding.AssetName && c.ReleaseId == binding.ReleaseId && c.Tag == binding.Tag &&
            c.Commit.Equals(binding.Commit, StringComparison.OrdinalIgnoreCase) &&
            c.ArtifactSha256.Equals(binding.Artifact.Sha256, StringComparison.OrdinalIgnoreCase));
        if (contract is null) return StandaloneEditors.None;
        var actual = snapshot.Sources.ToDictionary(s => s.Path, s => s.Sha256, StringComparer.Ordinal);
        var matches = StandaloneSettingsContract.EvaluateGroups((path, _) =>
        {
            var member = StandaloneSettingsContract.Prefix + path;
            return contract.Sources.TryGetValue(member, out var expected) && actual.TryGetValue(member, out var digest) &&
                   expected.Equals(digest, StringComparison.OrdinalIgnoreCase);
        });
        var requested = StandaloneEditors.None;
        foreach (var group in contract.Groups) requested |= Enum.Parse<StandaloneEditors>(group);
        return requested & matches;
    }

    internal MfgUnlockSettingDefinition[] Scalars(EvidenceSnapshot snapshot)
    {
        EvidencePolicy.Validate(snapshot);
        var b=snapshot.Binding;
        var contract=document.Contracts.SingleOrDefault(c=>c.AssetId==b.AssetId && c.ReleaseId==b.ReleaseId &&
            c.Tag==b.Tag && c.AssetName==b.AssetName && c.Commit.Equals(b.Commit,StringComparison.OrdinalIgnoreCase) &&
            c.ArtifactSha256.Equals(b.Artifact.Sha256,StringComparison.OrdinalIgnoreCase));
        if(contract?.Scalars is not {Length:>0}) return [];
        var hashes=snapshot.Sources.ToDictionary(s=>s.Path,s=>s.Sha256,StringComparer.Ordinal);
        bool Matches(string name) => contract.Sources.TryGetValue(StandaloneSettingsContract.Prefix+name,out var value) &&
            value.Equals(hashes.GetValueOrDefault(StandaloneSettingsContract.Prefix+name),StringComparison.OrdinalIgnoreCase);
        if(new[]{"addon.cpp","advanced_settings.hpp","backend_selection.hpp","config_store.hpp"}.Any(name=>!Matches(name)) ||
           (b.AssetName==MfgReleaseAsset.StandaloneName && !Matches("standalone/standalone_main.cpp")))return [];
        var result=new List<MfgUnlockSettingDefinition>();
        foreach(var e in contract.Scalars)
        {
            if(!Matches(e.Section=="FrameWarp"?"addon_framewarp.inl":"panel_window.inl") ||
                contract.Sources.Any(p=>!p.Value.Equals(hashes.GetValueOrDefault(p.Key),StringComparison.OrdinalIgnoreCase)))continue;
            var id=e.File+"|"+e.Section+"|"+e.Key;
            var def=MfgDynamicSettingsCatalog.ValidateHostScalar(e).Definitions(e.File,b.Artifact.Version).SingleOrDefault();
            if(def!=null)result.Add(def with {AdaptiveIdentity=id,MetadataTrust="Owner-signed catalog metadata"});
        }
        return result.ToArray();
    }

    private static InvalidDataException Invalid() => new("Invalid signed host settings catalog.");
}

// One atomic record per revision keeps JSON and detached signature inseparable.
// Test trust uses a separate directory and cannot replace the production head.
internal sealed class MfgHostCatalogStore(string root, IReadOnlyDictionary<string,string>? verificationKeys = null)
{
    private readonly string directory = Path.GetFullPath(Path.Combine(root, verificationKeys is null ? "host-v2" : "test-host-v2"));
    private static void Safe(string path) =>
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(path)!, path);

    internal (StandaloneEditors Groups,string? Identity) Applicable(EvidenceSnapshot snapshot)
    {
        try
        {
            if (Load() is {OwnerAuthenticated:true} verified)
                return (verified.Observe(snapshot,ReShadeGraphicsApi.Direct3D12),verified.Identity);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or
            CryptographicException or System.Text.Json.JsonException or ArgumentException) { }
        return (StandaloneEditors.None,null);
    }

    internal MfgHostCatalog? Load()
    {
        Safe(directory);
        if (!Directory.Exists(directory)) return null;
        var latest = Directory.EnumerateFiles(directory, "*.catalog")
            .MaxBy(path => Path.GetFileName(path), StringComparer.Ordinal);
        if (latest is null) return null;
        Safe(latest);
        var record = MfgSettingsCatalogStore.ReadBounded(latest, MfgDynamicSettingsCatalog.MaximumBytes + 1028);
        if (record.Length < 4) throw new InvalidDataException("Truncated host catalog.");
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(record);
        if (length is < 256 or > 1024 || record.Length <= 4 + length) throw new InvalidDataException("Invalid signature length.");
        var catalog = MfgHostCatalog.Verify(record[(4 + length)..], record[4..(4 + length)], verificationKeys);
        if (Path.GetFileName(latest) != FileName(catalog)) throw new InvalidDataException("Host catalog identity mismatch.");
        return catalog;
    }

    private static string FileName(MfgHostCatalog catalog) =>
        FormattableString.Invariant($"{catalog.Revision:D10}-{catalog.Identity}.catalog");

    internal MfgHostCatalog Import(byte[] json, byte[] signature)
    {
        if (json.Length > MfgDynamicSettingsCatalog.MaximumBytes || signature.Length > 1024)
            throw new InvalidDataException("Host catalog exceeds size limit.");
        json = json.ToArray();
        signature = signature.ToArray();
        var candidate = MfgHostCatalog.Verify(json, signature, verificationKeys);
        Safe(directory);
        Directory.CreateDirectory(directory);
        Safe(directory);
        using var operation = RootOperation.Enter(directory);
        if (candidate.Revision <= (Load()?.Revision ?? 0)) throw new InvalidDataException("Host catalog revision must increase.");
        var staging = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var destination = Path.Combine(directory, FileName(candidate));
        Safe(staging);
        Safe(destination);
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new BinaryWriter(stream);
                writer.Write(signature.Length);
                writer.Write(signature);
                writer.Write(json);
                stream.Flush(true);
            }
            Safe(staging);
            Safe(destination);
            File.Move(staging, destination);
            return candidate;
        }
        finally
        {
            if (File.Exists(staging)) { Safe(staging); File.Delete(staging); }
        }
    }
}
