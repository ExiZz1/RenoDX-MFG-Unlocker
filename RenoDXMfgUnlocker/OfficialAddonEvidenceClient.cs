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
                    || asset && (url == GameKit.DxvkUrl || uri.Host == "github.com" && uri.AbsolutePath.StartsWith("/" + EvidencePolicy.Repository + "/releases/download/", StringComparison.Ordinal)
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
    private async Task<AssetMetadata> Metadata(string tag, string assetName, CancellationToken token, bool allowPrerelease = false)
    {
        if (!EvidencePolicy.Tag(tag) || assetName.Length is < 1 or > 180 || Path.GetFileName(assetName) != assetName
            || assetName.IndexOfAny(['/', '\\', ':']) >= 0) throw new InvalidDataException("Invalid release selection.");
        using var d = JsonDocument.Parse(await Read(Api + "releases/tags/" + Uri.EscapeDataString(tag), 1024 * 1024, token).ConfigureAwait(false));
        var r = d.RootElement;
        if (r.GetProperty("tag_name").GetString() != tag || r.GetProperty("draft").GetBoolean() || !allowPrerelease && r.GetProperty("prerelease").GetBoolean()
            || !EvidencePolicy.ReleasePage(r.GetProperty("html_url").GetString(),tag))
            throw new InvalidDataException("Unofficial or unstable release metadata.");
        var assets = r.GetProperty("assets").EnumerateArray().Where(a => string.Equals(a.GetProperty("name").GetString(), assetName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (assets.Length != 1 || assets[0].GetProperty("name").GetString() != assetName) throw new HttpRequestException("Official asset is unavailable.", null, HttpStatusCode.NotFound);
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
    internal sealed record InstallAsset(byte[] Bytes,ReleaseBinding Binding,EvidenceSnapshot? Snapshot,string Identity,ReShadeGraphicsApi ConfirmedFront=ReShadeGraphicsApi.Unknown);
    internal async Task<(byte[] Bytes, EvidenceSnapshot Snapshot, string Identity)> DownloadStandaloneAsync(MfgReleaseAsset selected, CancellationToken token)
    {
        var result=await PrepareStandaloneAsync(selected,false,token);
        return (result.Bytes,result.Snapshot??throw new InvalidDataException(),result.Identity);
    }
    internal async Task<InstallAsset> PrepareStandaloneAsync(MfgReleaseAsset selected,bool permitBinaryOnly,CancellationToken token, ReShadeGraphicsApi requested=ReShadeGraphicsApi.Unknown)
    {
        var result=await FetchBinary(selected,token);
        var (metadata,bytes,artifact)=result;
        var prior=store.Find(artifact.Version,MfgAssetKind.Standalone);
        var git=await Resolve(selected.Tag,token).ConfigureAwait(false);
        var binding=new ReleaseBinding(EvidencePolicy.Repository,artifact.Version,selected.Tag,metadata.ReleaseId,metadata.AssetId,
            metadata.Name,metadata.Url,artifact,git.Commit,git.Tree,ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow);
        if(prior.Status=="CorruptCache"||prior.Snapshot is {} old&&!AdaptiveEvidenceStore.SameReleaseIdentity(old.Binding,binding))
            throw new InvalidDataException("Release identity changed");
        try{
            var bound=await BindCore(null,artifact,selected.Tag,selected.Name,false,token,metadata,bytes).ConfigureAwait(false);
            if(bound.Snapshot is {} snap && bound.HistoricalIdentity is {} id && AdaptiveEvidenceStore.SameReleaseIdentity(snap.Binding,binding) &&
                (!bound.Offline||bound.Status=="CachedOfflineObservation"))
                return new(bytes,binding,snap,id);
            if(!permitBinaryOnly||bound.Status is not ("UnknownNetworkFailure" or "UnknownNetworkTimeout" or "UnknownMissingAsset"))throw new InvalidDataException(bound.Status);
        }catch(SourceCapacityException)when(permitBinaryOnly){}
        // A missing full analysis archive cannot veto an independently confirmed
        // distribution. Only query the two API-specific blobs at the resolved commit.
        var front=ReShadeGraphicsApi.Unknown;
        if(requested is ReShadeGraphicsApi.Direct3D11 or ReShadeGraphicsApi.Vulkan){
            var files=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var name in new[]{"feed_host.cpp",requested==ReShadeGraphicsApi.Direct3D11?"vendor/scene_feed/live.cpp":"feed_vulkan.cpp"}){
                var path=StandaloneSettingsContract.Prefix+"scene_feed/"+name;
                using var doc=JsonDocument.Parse(await Read(Api+"contents/"+path+"?ref="+git.Commit,1500000,token).ConfigureAwait(false));
                var entry=doc.RootElement;
                if(entry.GetProperty("type").GetString()!="file"||entry.GetProperty("path").GetString()!=path||
                    entry.GetProperty("encoding").GetString()!="base64")throw new InvalidDataException("Invalid API source");
                var body=Convert.FromBase64String(entry.GetProperty("content").GetString()!);
                if(body.Length!=entry.GetProperty("size").GetInt32()||EvidencePolicy.GitBlob(body)!=entry.GetProperty("sha").GetString())
                    throw new InvalidDataException("API source mismatch");
                files.Add(name,new System.Text.UTF8Encoding(false,true).GetString(body));
            }
            if(!StandalonePlan.SupportsFront(requested,(path,marker)=>files[path].Contains(marker,StringComparison.Ordinal)))
                throw new InvalidDataException(StandaloneSettingsContract.Api);
            front=requested;
        }
        // Only the authenticated installation receipt is saved. No source or settings authority.
        await RevalidateStandaloneAsync(selected,binding,token).ConfigureAwait(false);
        return new(bytes,binding,null,EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new {Scope="BinaryOnly",binding,front})),front);
    }
    private sealed class SourceCapacityException():IOException("Source analysis capacity exceeded");
    private async Task<(AssetMetadata Metadata,byte[] Bytes,ArtifactIdentity Artifact)> FetchBinary(MfgReleaseAsset selected, CancellationToken token)
    {
        if (selected is not { Kind: MfgAssetKind.Standalone, Name: MfgReleaseAsset.StandaloneName, Prerelease: false })
            throw new InvalidDataException("Select an official stable Standalone release.");
        var metadata = await Metadata(selected.Tag, selected.Name, token).ConfigureAwait(false);
        if (!SameSelection(metadata, selected) || !metadata.Digest.StartsWith("sha256:", StringComparison.Ordinal) ||
            !EvidencePolicy.Hash(metadata.Digest[7..])) throw new InvalidDataException("The selected release asset identity changed or has no verified digest.");
        var bytes = await Read(metadata.Url, 100 * 1024 * 1024, token, true).ConfigureAwait(false);
        using var stream = new MemoryStream(bytes, writable: false);
        var artifact = StandaloneBinary.Read(stream) ?? throw new InvalidDataException("The downloaded file is not a native x64 Standalone DLL.");
        if (!MfgSettingsCapabilityCatalog.TryOfficialReleaseVersion(selected.Tag, out var version) || EvidencePolicy.StableVersion(version.ToString()) != artifact.Version)
            throw new InvalidDataException("Standalone binary version and official release differ.");
        if(metadata.Size!=bytes.Length||!metadata.Digest[7..].Equals(artifact.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Official asset digest mismatch.");
        return (metadata,bytes,artifact);
    }

    internal async Task<EvidenceSnapshot> SceneAddon(MfgReleaseAsset asset,byte[] bytes,CancellationToken token){
        var meta=await Metadata(asset.Tag,asset.Name,token).ConfigureAwait(false);
        if(!SameSelection(meta,asset)||asset.Kind!=MfgAssetKind.Addon||asset.Prerelease||
           !asset.Digest.Equals("sha256:"+EvidencePolicy.Id(bytes),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Adaptive6.Stale");
        using var pe=new System.Reflection.PortableExecutable.PEReader(new MemoryStream(bytes,false));
        var identity=new ArtifactIdentity(EvidencePolicy.Id(bytes),bytes.Length,StandaloneBinary.ReadAddonVersion(pe)+".0","Amd64","NotChecked");
        var result=await BindCore(null,identity,asset.Tag,asset.Name,false,token,meta,bytes).ConfigureAwait(false);
        return result.Snapshot??throw new InvalidDataException(result.Status);
    }
    internal Task<byte[]> DxvkAsync(CancellationToken token)=>Read(GameKit.DxvkUrl,64*1024*1024,token,true);
    internal async Task<byte[]> DownloadKitAsync(MfgReleaseAsset selected,CancellationToken token){
        if(selected.Kind!=MfgAssetKind.Helper||selected.Name!=MfgReleaseAsset.KitName||selected.Prerelease)throw new InvalidDataException();
        await CheckKitAsync(selected,token);
        var bytes=await Read(selected.Url,100*1024*1024,token,true).ConfigureAwait(false);
        if(bytes.LongLength!=selected.Size||!("sha256:"+EvidencePolicy.Id(bytes)).Equals(selected.Digest,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Helper64 SHA-256");
        return bytes;
    }
    internal async Task CheckKitAsync(MfgReleaseAsset selected,CancellationToken token){
        if(!SameSelection(await Metadata(selected.Tag,selected.Name,token).ConfigureAwait(false),selected))throw new InvalidDataException("Changed asset");
    }
    private static bool SameSelection(AssetMetadata metadata, MfgReleaseAsset selected) =>
        metadata.ReleaseId == selected.ReleaseId && metadata.AssetId == selected.AssetId && metadata.Size == selected.Size &&
        metadata.Url == selected.Url && metadata.Digest == selected.Digest && metadata.Updated == selected.Updated;

    internal async Task<(byte[] Bytes, Func<CancellationToken, Task> Revalidate)> DownloadAddonAsync(MfgReleaseAsset selected, CancellationToken token)
    {
        if (selected is not { Kind: MfgAssetKind.Addon, Name: MfgReleaseAsset.AddonName }) throw new InvalidDataException("Invalid release selection.");
        var metadata = await Metadata(selected.Tag, selected.Name, token, selected.Prerelease).ConfigureAwait(false);
        if (!SameSelection(metadata, selected)) throw new InvalidDataException("The selected release asset identity changed or has no verified digest.");
        var bytes = await Read(metadata.Url, 100 * 1024 * 1024, token, true).ConfigureAwait(false);
        if (bytes.LongLength != metadata.Size || metadata.Digest.Length != 0 &&
            (!metadata.Digest.StartsWith("sha256:", StringComparison.Ordinal) || !EvidencePolicy.Id(bytes).Equals(metadata.Digest[7..], StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The selected release asset identity changed or has no verified digest.");
        using var stream = new MemoryStream(bytes, writable: false);
        using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
        if (!StandaloneBinary.NativeX64(pe, dll: true)) throw new InvalidDataException("Invalid Windows Add-on binary.");
        return (bytes, async next =>
        {
            if (await Metadata(selected.Tag, selected.Name, next, selected.Prerelease).ConfigureAwait(false) != metadata)
                throw new InvalidDataException("The selected release asset identity changed or has no verified digest.");
        });
    }

    internal Task<EvidenceObservation> BindAsync(string installedPath, string tag, string assetName, bool offline = false, CancellationToken token = default) =>
        BindCore(installedPath, MfgReleaseAsset.KindOf(assetName) == MfgAssetKind.Standalone
            ? StandaloneBinary.Read(installedPath) ?? throw new InvalidDataException("Not a native x64 Standalone DLL.")
            : ArtifactIdentity.Read(installedPath), tag, assetName, offline, token);

    internal async Task RevalidateStandaloneAsync(MfgReleaseAsset selected, ReleaseBinding binding, CancellationToken token)
    {
        var metadata = await Metadata(selected.Tag, selected.Name, token).ConfigureAwait(false);
        var identity = await Resolve(selected.Tag, token).ConfigureAwait(false);
        if (!SameSelection(metadata, selected) || metadata.ReleaseId != binding.ReleaseId || metadata.AssetId != binding.AssetId || metadata.Url != binding.AssetUrl ||
            metadata.Size != binding.Artifact.Size || metadata.Digest != selected.Digest ||
            identity.Commit != binding.Commit || identity.Tree != binding.Tree)
            throw new InvalidDataException("The selected release asset identity changed or has no verified digest.");
    }

    private async Task<EvidenceObservation> BindCore(string? installedPath, ArtifactIdentity artifact, string tag, string assetName,
        bool offline, CancellationToken token, AssetMetadata? downloadedMetadata = null, byte[]? downloadedBytes = null)
    {
        var callerToken=token;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(TimeSpan.FromMinutes(3));token=budget.Token;
        var version = EvidencePolicy.StableVersion(artifact.Version);
        var kind = MfgReleaseAsset.KindOf(assetName);
        EvidenceObservation cached;
        try { cached = store.Find(version, kind); }
        catch (Exception e) when (e is IOException or System.Security.Cryptography.CryptographicException or JsonException) { cached = new(null, "CorruptCache", true); }
        bool MatchesCache() => cached.Snapshot?.Binding.Artifact == artifact && cached.Snapshot.Binding.Tag == tag && cached.Snapshot.Binding.AssetName == assetName;
        if (offline) return MatchesCache() ? cached : new(null, "UnknownOfflineBinary", true);
        try {
            var metadata = downloadedMetadata ?? await Metadata(tag, assetName, token).ConfigureAwait(false);
            if(cached.Snapshot?.Binding is {} prior && prior.Tag==tag &&
                (prior.ReleaseId!=metadata.ReleaseId||prior.AssetId!=metadata.AssetId||prior.AssetName!=metadata.Name||prior.AssetUrl!=metadata.Url))
                return new(null,"ReleaseIdentityChanged",false,cached.HistoricalIdentity);
            if (metadata.Size != artifact.Size) return new(null, "BinaryMismatch", false);
            var bytes = downloadedBytes ?? await Read(metadata.Url, 100 * 1024 * 1024, token, true).ConfigureAwait(false);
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
            long bytesInScope=0;
            var nodes = tree.RootElement.GetProperty("tree"); if (nodes.GetArrayLength() > 10000) throw new InvalidDataException("Oversized Git tree.");
            foreach (var node in nodes.EnumerateArray()) {
                var path = node.GetProperty("path").GetString() ?? "";
                if (!EvidencePolicy.SourcePath(path)) continue;
                var sha = node.GetProperty("sha").GetString() ?? "";
                if (node.GetProperty("type").GetString() != "blob" || node.GetProperty("mode").GetString() != "100644"
                    || node.GetProperty("size").GetInt64() < 0 || !EvidencePolicy.Hash(sha, 40)
                    || !expected.TryAdd(path, sha)) throw new InvalidDataException("Invalid source tree member.");
                var length=node.GetProperty("size").GetInt64();
                if(length>512*1024 || (bytesInScope+=length)>MfgUpstreamSettingsAnalyzer.MaximumSourceBytes || expected.Count>MfgUpstreamSettingsAnalyzer.MaximumSourceFiles)
                    throw new SourceCapacityException();
            }
            SourceBlobIdentity[]? sources = null;
            foreach (var sourceKind in new[] { kind, kind == MfgAssetKind.Addon ? MfgAssetKind.Standalone : MfgAssetKind.Addon })
            {
                try
                {
                    var sourceSnapshot = store.Find(version, sourceKind).Snapshot;
                    if (sourceSnapshot is not null && sourceSnapshot.Binding.Commit == identity.Commit && sourceSnapshot.Binding.Tree == identity.Tree &&
                        sourceSnapshot.Sources.Length == expected.Count && sourceSnapshot.Sources.All(s => expected.TryGetValue(s.Path, out var blob) && blob == s.GitSha1))
                    { sources = sourceSnapshot.Sources; break; }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException or JsonException) { }
            }
            if (sources is null)
            {
                var zip = await Read("https://codeload.github.com/" + EvidencePolicy.Repository + "/zip/" + identity.Commit, 16 * 1024 * 1024, token).ConfigureAwait(false);
                var source = MfgUpstreamSettingsClient.ReadArchive(zip, identity.Commit, expected, provenanceScope:true);
                sources = source.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
                    new SourceBlobIdentity(p.Key, expected[p.Key], EvidencePolicy.Id(System.Text.Encoding.UTF8.GetBytes(p.Value)), p.Value)).ToArray();
            }
            if (await Resolve(tag, token).ConfigureAwait(false) != identity || await Metadata(tag, assetName, token).ConfigureAwait(false) != metadata)
                return new(null, "ReleaseChangedDuringVerification", false, cached.HistoricalIdentity);
            if (installedPath is not null && (kind == MfgAssetKind.Standalone ? StandaloneBinary.Read(installedPath) : ArtifactIdentity.Read(installedPath)) != artifact)
                return new(null, "BinaryChangedDuringVerification", false);
            var snapshot = new EvidenceSnapshot(1, new(EvidencePolicy.Repository, version, tag, metadata.ReleaseId, metadata.AssetId,
                assetName, metadata.Url, artifact, identity.Commit, identity.Tree, ProvenanceState.OfficialReleaseBound,
                BuildEvidenceState.Unknown, DateTimeOffset.UtcNow), sources);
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
