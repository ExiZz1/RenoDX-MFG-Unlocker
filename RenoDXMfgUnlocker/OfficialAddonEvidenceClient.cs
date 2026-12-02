using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

/// <summary>Read-only official asset/source binding. Not build attestation or semantic permission.</summary>
internal sealed class OfficialAddonEvidenceClient : IDisposable
{
    private const string Api = "https://api.github.com/repos/" + EvidencePolicy.Repository + "/";
    private readonly HttpClient http;
    private readonly bool owns;
    private readonly AdaptiveEvidenceStore store;
    internal OfficialAddonEvidenceClient(AdaptiveEvidenceStore store, HttpClient? http = null)
    {
        this.store = store; owns = http is null;
        this.http = http ?? new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) };
    }
    private sealed record AssetMetadata(long ReleaseId, string Tag, long AssetId, string Name, string Url, long Size, string Updated, string Digest);
    private async Task<byte[]> Read(string url, int limit, CancellationToken token, bool asset = false)
    {
        for (var redirect = 0; redirect < 5; redirect++) {
            var uri = new Uri(url);
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0
                || !(url.StartsWith(Api, StringComparison.Ordinal)
                    || url.StartsWith("https://codeload.github.com/" + EvidencePolicy.Repository + "/zip/", StringComparison.Ordinal)
                    || asset && (uri.Host == "github.com" && uri.AbsolutePath.StartsWith("/" + EvidencePolicy.Repository + "/releases/download/", StringComparison.Ordinal)
                        || uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com")))
                throw new InvalidDataException("Unofficial evidence endpoint.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri); request.Headers.UserAgent.ParseAdd("RenoDX-MFG-Unlocker-Adaptive/1.6.0");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            // Even an injected client must not silently follow redirects outside the allowlist.
            if (response.RequestMessage?.RequestUri is {} final && final != uri) throw new InvalidDataException("Unexpected automatic evidence redirect.");
            if ((int)response.StatusCode is >= 300 and < 400) {
                if (!asset || response.Headers.Location is null) throw new InvalidDataException("Unexpected evidence redirect.");
                url = new Uri(uri, response.Headers.Location).AbsoluteUri; continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Evidence response exceeds limit.");
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var output = new MemoryStream(); var buffer = new byte[65536]; int n;
            while ((n = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0) {
                if (output.Length + n > limit) throw new InvalidDataException("Evidence response exceeds limit.");
                output.Write(buffer, 0, n);
            }
            return output.ToArray();
        }
        throw new InvalidDataException("Evidence redirect limit exceeded.");
    }
    private async Task<AssetMetadata> Metadata(string tag, string assetName, CancellationToken token)
    {
        if (!EvidencePolicy.Tag(tag) || assetName.Length is < 1 or > 180 || Path.GetFileName(assetName) != assetName
            || assetName.IndexOfAny(['/', '\\', ':']) >= 0) throw new InvalidDataException("Invalid release selection.");
        using var d = JsonDocument.Parse(await Read(Api + "releases/tags/" + Uri.EscapeDataString(tag), 1024 * 1024, token).ConfigureAwait(false));
        var r = d.RootElement;
        if (r.GetProperty("tag_name").GetString() != tag || r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()
            || !EvidencePolicy.ReleasePage(r.GetProperty("html_url").GetString(),tag))
            throw new InvalidDataException("Unofficial or unstable release metadata.");
        var assets = r.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == assetName).ToArray();
        if (assets.Length != 1) throw new HttpRequestException("Official asset is unavailable.", null, HttpStatusCode.NotFound);
        var a = assets[0]; var url = a.GetProperty("browser_download_url").GetString() ?? "";
        if (url != EvidencePolicy.AssetUrl(tag,assetName))
            throw new InvalidDataException("Unofficial addon asset URL.");
        var result = new AssetMetadata(r.GetProperty("id").GetInt64(), tag, a.GetProperty("id").GetInt64(), assetName, url,
            a.GetProperty("size").GetInt64(), a.GetProperty("updated_at").GetString() ?? "", a.TryGetProperty("digest", out var digest) ? digest.GetString() ?? "" : "");
        if (result.ReleaseId <= 0 || result.AssetId <= 0 || result.Size is < 4096 or > 100 * 1024 * 1024) throw new InvalidDataException("Invalid addon asset identity.");
        return result;
    }
    private async Task<(string Commit, string Tree)> Resolve(string tag, CancellationToken token)
    {
        using var d = JsonDocument.Parse(await Read(Api + "commits/" + Uri.EscapeDataString(tag), 1024 * 1024, token).ConfigureAwait(false));
        var c = d.RootElement.GetProperty("sha").GetString() ?? ""; var t = d.RootElement.GetProperty("commit").GetProperty("tree").GetProperty("sha").GetString() ?? "";
        if (!EvidencePolicy.Hash(c, 40) || !EvidencePolicy.Hash(t, 40)) throw new InvalidDataException("Unknown Git identity.");
        return (c, t);
    }
    internal async Task<EvidenceObservation> BindAsync(string installedPath, string tag, string assetName, bool offline = false, CancellationToken token = default)
    {
        var callerToken=token;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(TimeSpan.FromMinutes(3));token=budget.Token;
        var artifact = ArtifactIdentity.Read(installedPath); var version = EvidencePolicy.StableVersion(artifact.Version);
        EvidenceObservation cached;
        try { cached = store.Find(version); }
        catch (Exception e) when (e is IOException or System.Security.Cryptography.CryptographicException or JsonException) { cached = new(null, "CorruptCache", true); }
        bool MatchesCache() => cached.Snapshot?.Binding.Artifact == artifact && cached.Snapshot.Binding.Tag == tag;
        if (offline) return MatchesCache() ? cached : new(null, "UnknownOfflineBinary", true);
        try {
            var metadata = await Metadata(tag, assetName, token).ConfigureAwait(false);
            if(cached.Snapshot?.Binding is {} prior && prior.Tag==tag &&
                (prior.ReleaseId!=metadata.ReleaseId||prior.AssetId!=metadata.AssetId||prior.AssetName!=metadata.Name||prior.AssetUrl!=metadata.Url))
                return new(null,"ReleaseIdentityChanged",false,cached.HistoricalIdentity);
            if (metadata.Size != artifact.Size) return new(null, "BinaryMismatch", false);
            var bytes = await Read(metadata.Url, 100 * 1024 * 1024, token, true).ConfigureAwait(false);
            if (bytes.LongLength != metadata.Size || !EvidencePolicy.Id(bytes).Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase)) return new(null, "BinaryMismatch", false);
            if (metadata.Digest.Length != 0 && (!metadata.Digest.StartsWith("sha256:", StringComparison.Ordinal)
                || !metadata.Digest[7..].Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Official asset digest mismatch.");
            var identity = await Resolve(tag, token).ConfigureAwait(false);
            if(cached.Snapshot?.Binding is {} previous && previous.Tag==tag &&
                (previous.Commit!=identity.Commit||previous.Tree!=identity.Tree))
                return new(null,"ReleaseIdentityChanged",false,cached.HistoricalIdentity);
            using var tree = JsonDocument.Parse(await Read(Api + "git/trees/" + identity.Tree + "?recursive=1", 2 * 1024 * 1024, token).ConfigureAwait(false));
            if (tree.RootElement.GetProperty("sha").GetString() != identity.Tree || tree.RootElement.GetProperty("truncated").GetBoolean()) throw new InvalidDataException("Incomplete source tree.");
            var expected = new Dictionary<string, string>(StringComparer.Ordinal);
            var nodes = tree.RootElement.GetProperty("tree"); if (nodes.GetArrayLength() > 10000) throw new InvalidDataException("Oversized Git tree.");
            foreach (var node in nodes.EnumerateArray()) {
                var path = node.GetProperty("path").GetString() ?? "";
                if (!EvidencePolicy.SourcePath(path)) continue;
                var sha = node.GetProperty("sha").GetString() ?? "";
                if (node.GetProperty("type").GetString() != "blob" || node.GetProperty("mode").GetString() != "100644"
                    || node.GetProperty("size").GetInt64() > 512 * 1024 || !EvidencePolicy.Hash(sha, 40)
                    || !expected.TryAdd(path, sha) || expected.Count > MfgUpstreamSettingsAnalyzer.MaximumSourceFiles) throw new InvalidDataException("Invalid source tree member.");
            }
            var zip = await Read("https://codeload.github.com/" + EvidencePolicy.Repository + "/zip/" + identity.Commit, 16 * 1024 * 1024, token).ConfigureAwait(false);
            // The reader and expected-tree selection must use the same read-only provenance scope.
            // This does not extend the settings approval grammar or any installation destination.
            var source = MfgUpstreamSettingsClient.ReadArchive(zip, identity.Commit, expected, provenanceScope:true);
            if (await Resolve(tag, token).ConfigureAwait(false) != identity || await Metadata(tag, assetName, token).ConfigureAwait(false) != metadata)
                return new(null, "ReleaseChangedDuringVerification", false, cached.HistoricalIdentity);
            if (ArtifactIdentity.Read(installedPath) != artifact) return new(null, "BinaryChangedDuringVerification", false);
            var snapshot = new EvidenceSnapshot(1, new(EvidencePolicy.Repository, version, tag, metadata.ReleaseId, metadata.AssetId,
                assetName, metadata.Url, artifact, identity.Commit, identity.Tree, ProvenanceState.OfficialReleaseBound,
                BuildEvidenceState.Unknown, DateTimeOffset.UtcNow), source.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
                    new SourceBlobIdentity(p.Key, expected[p.Key], EvidencePolicy.Id(System.Text.Encoding.UTF8.GetBytes(p.Value)), p.Value)).ToArray());
            try { var id = store.Put(snapshot); return new(snapshot, "OfficialReleaseBoundNotBuildAttested", false, id); }
            catch (InvalidDataException) { return new(null, "ReleaseIdentityChanged", false, cached.HistoricalIdentity); }
        }
        catch (HttpRequestException e) {
            return MatchesCache() ? cached with { Status = e.StatusCode == HttpStatusCode.NotFound ? "HistoricalAssetUnavailable" : "CachedOfflineObservation" }
                : new(null, e.StatusCode == HttpStatusCode.NotFound ? "UnknownMissingAsset" : "UnknownNetworkFailure", e.StatusCode != HttpStatusCode.NotFound);
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested) { return MatchesCache() ? cached with { Status = "CachedOfflineObservation" } : new(null, "UnknownNetworkTimeout", true); }
    }
    public void Dispose() { if (owns) http.Dispose(); }
}
