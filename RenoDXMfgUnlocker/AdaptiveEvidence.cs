using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

// Independent dimensions. None of these descriptive records grants a filesystem permission.
internal enum DeclarationState { Unknown, Recognized, Partial, Contradictory }
internal enum ProvenanceState { Unknown, LocallyObserved, OfficialReleaseBound }
internal enum BuildEvidenceState { Unknown, Attested, Reproduced }
internal enum CapabilityState { Unknown, Available, Unavailable }
internal enum OperationPermission { NotEvaluated, Blocked, NeedsEvidence, NeedsConsent, Eligible }
internal enum InstallationState { NotPlanned, Planned, AppliedAndHashVerified, RolledBack, RecoveryNeeded }
internal enum RuntimeActivity { NotObserved, Reported, CurrentSessionMatched, ActiveReported, Failed }

internal sealed record ArtifactIdentity(string Sha256, long Size, string Version, string Architecture, string PublisherEvidence)
{
    internal static ArtifactIdentity Read(string path)
    {
        EvidencePolicy.SafePath(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is < 1 or > 512L * 1024 * 1024) throw new InvalidDataException("Artifact size exceeds the inspection limit.");
        var hash = Convert.ToHexString(SHA256.HashData(file));
        file.Position = 0;
        var architecture = "Unknown";
        try { using var pe = new PEReader(file, PEStreamOptions.LeaveOpen); architecture = pe.PEHeaders.CoffHeader.Machine.ToString(); }
        catch (BadImageFormatException) { }
        var version = TechnicalVersionDisplay.Format(System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion);
        return new(hash, file.Length, version, architecture, "NotChecked");
    }
}

internal sealed record SourceBlobIdentity(string Path, string GitSha1, string Sha256, string Text);
internal sealed record ReleaseBinding(string Repository, string Version, string Tag, long ReleaseId, long AssetId,
    string AssetName, string AssetUrl, ArtifactIdentity Artifact, string Commit, string Tree,
    ProvenanceState Provenance, BuildEvidenceState BuildEvidence, DateTimeOffset ObservedUtc);
internal sealed record SemanticProof(string Analyzer, string RulesIdentity, string InputIdentity, DeclarationState State,
    string[] Evidence, string[] UnresolvedRequirements);
internal sealed record UserConsent(string SnapshotIdentity, string Operation, string TargetIdentity, DateTimeOffset ConfirmedUtc);
internal sealed record CapabilityDecision(string Feature, DeclarationState Declaration, ProvenanceState Provenance,
    CapabilityState Capability, OperationPermission Permission, InstallationState Installation, RuntimeActivity Runtime,
    string[] Reasons, string[] Evidence)
{
    internal static CapabilityDecision Shadow(string feature, ReleaseBinding? binding = null) => new(feature,
        DeclarationState.Unknown, binding?.Provenance ?? ProvenanceState.Unknown, CapabilityState.Unknown,
        OperationPermission.NotEvaluated, InstallationState.NotPlanned, RuntimeActivity.NotObserved,
        ["Phase2ShadowDoesNotGrantWrite"], []);
}

internal sealed record EvidenceSnapshot(int Schema, ReleaseBinding Binding, SourceBlobIdentity[] Sources);
internal sealed record EvidenceObservation(EvidenceSnapshot? Snapshot, string Status, bool Offline, string? HistoricalIdentity = null);

internal static class EvidencePolicy
{
    internal const string Repository = "mavismmg/MFGAdaUnlock-RenoDx";
    internal static readonly JsonSerializerOptions Json = new() { MaxDepth = 24,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    internal static bool Hash(string? value, int length = 64) => value?.Length == length && value.All(Uri.IsHexDigit);
    internal static string Id(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));
    internal static string StableVersion(string version) => MfgSettingsCapabilityCatalog.TryStableVersion(version, out var v)
        && v.Revision == 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : throw new InvalidDataException("Unknown stable addon version.");
    internal static bool Tag(string tag) => tag.Length is > 0 and <= 128 && tag!="@"
        && !tag.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||"~^:?*[\\".Contains(c))
        && !tag.Contains("..",StringComparison.Ordinal)&&!tag.Contains("@{",StringComparison.Ordinal)
        && tag.Split('/').All(part=>part.Length>0&&!part.StartsWith('.')&&!part.EndsWith('.')&&!part.EndsWith(".lock",StringComparison.OrdinalIgnoreCase));
    internal static string AssetUrl(string tag,string name)=>"https://github.com/"+Repository+"/releases/download/"+Uri.EscapeDataString(tag)+"/"+Uri.EscapeDataString(name);
    internal static bool ReleasePage(string? url,string tag)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host=="github.com"
        &&u.IsDefaultPort&&u.UserInfo.Length==0&&u.Query.Length==0&&u.Fragment.Length==0
        &&Uri.UnescapeDataString(u.AbsolutePath)=="/"+Repository+"/releases/tag/"+tag;
    internal static void SafePath(string path) => StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(Path.GetFullPath(path))!, Path.GetFullPath(path));
    internal static string GitBlob(byte[] bytes) => Convert.ToHexString(SHA1.HashData([..Encoding.ASCII.GetBytes("blob " + bytes.Length + "\0"), ..bytes])).ToLowerInvariant();
    // Read-only provenance scope. This does not extend legacy approval or installation write boundaries.
    internal static bool SourcePath(string path)=>path.StartsWith(MfgUpstreamSettingsAnalyzer.Prefix,StringComparison.Ordinal)&&path.Length<=240
        &&!path.Contains('\\')&&path.Split('/').All(p=>p.Length>0&&p is not("." or ".."))
        &&Regex.IsMatch(path,@"\A[A-Za-z0-9_./-]+\.(?:hpp|cpp|inl|h|cxx|cc|hxx|hh|json)\z",RegexOptions.CultureInvariant);
    internal static void Validate(EvidenceSnapshot snapshot)
    {
        var b = snapshot.Binding;
        if (snapshot.Schema != 1 || b is null || b.Repository != Repository || StableVersion(b.Version) != b.Version
            || !Tag(b.Tag) || b.ReleaseId <= 0 || b.AssetId <= 0 || !Hash(b.Commit, 40) || !Hash(b.Tree, 40)
            || b.Artifact is null || !Hash(b.Artifact.Sha256) || b.Artifact.Size is < 4096 or > 100 * 1024 * 1024
            || StableVersion(b.Artifact.Version) != b.Version || b.Artifact.Architecture != "Amd64"
            || b.Provenance != ProvenanceState.OfficialReleaseBound || b.BuildEvidence != BuildEvidenceState.Unknown
            || b.AssetName.Length is < 1 or > 180 || Path.GetFileName(b.AssetName) != b.AssetName || b.AssetName.IndexOfAny(['/', '\\', ':']) >= 0
            || b.AssetUrl != AssetUrl(b.Tag,b.AssetName)
            || snapshot.Sources is not { Length: > 0 and <= MfgUpstreamSettingsAnalyzer.MaximumSourceFiles })
            throw new InvalidDataException("Invalid release binding.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long total = 0;
        foreach (var source in snapshot.Sources)
        {
            if (source is null || !SourcePath(source.Path) || !seen.Add(source.Path)
                || !Hash(source.GitSha1, 40) || !Hash(source.Sha256) || source.Text is null)
                throw new InvalidDataException("Invalid source evidence.");
            var bytes = new UTF8Encoding(false, true).GetBytes(source.Text);
            if (bytes.Length > 512 * 1024 || (total += bytes.Length) > MfgUpstreamSettingsAnalyzer.MaximumSourceBytes
                || !GitBlob(bytes).Equals(source.GitSha1, StringComparison.OrdinalIgnoreCase)
                || !Id(bytes).Equals(source.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Source evidence integrity failed.");
        }
    }
}
