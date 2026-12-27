using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal enum MfgAssetKind { Addon, Standalone, Helper }

internal sealed class MfgReleaseViewState(MfgAssetKind kind)
{
    internal string Query { get; set; } = "";
    internal long? SelectedAssetIdentity { get; set; }
    internal bool Includes(MfgReleaseAsset asset, string title) => asset.Kind == kind &&
        (title.Contains(Query, StringComparison.OrdinalIgnoreCase) || asset.Tag.Contains(Query, StringComparison.OrdinalIgnoreCase));
}

internal sealed record MfgReleaseAsset(MfgAssetKind Kind, string Tag, string Name, long ReleaseId, long AssetId,
    string Url, long Size, string Digest, bool Prerelease, string Updated = "")
{
    internal const string KitName = "mfgunlock-32bit.zip";
    internal const string AddonName = "renodx-mfgunlock.addon64";
    internal const string StandaloneName = "mfgunlock-standalone.dll";
    internal static MfgAssetKind KindOf(string name) => name == KitName ? MfgAssetKind.Helper : name == StandaloneName ? MfgAssetKind.Standalone : MfgAssetKind.Addon;

    internal static IEnumerable<MfgReleaseAsset> Classify(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        var releaseId = release.GetProperty("id").GetInt64();
        if (release.GetProperty("draft").GetBoolean() || releaseId <= 0 || !EvidencePolicy.Tag(tag) ||
            !EvidencePolicy.ReleasePage(release.GetProperty("html_url").GetString(), tag)) yield break;
        var prerelease = release.GetProperty("prerelease").GetBoolean();
        var assets = release.GetProperty("assets").EnumerateArray().ToArray();
        foreach (var name in new[] { AddonName, StandaloneName, KitName })
        {
            var matches = assets.Where(a => string.Equals(a.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) continue;
            var asset = matches[0];
            var id = asset.GetProperty("id").GetInt64();
            var size = asset.GetProperty("size").GetInt64();
            var url = asset.GetProperty("browser_download_url").GetString();
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
            if (asset.GetProperty("name").GetString() != name || id <= 0 || size is < 4096 or > 100 * 1024 * 1024 ||
                url != EvidencePolicy.AssetUrl(tag, name)) continue;
            yield return new(KindOf(name), tag, name, releaseId, id, url, size, digest, prerelease,
                asset.TryGetProperty("updated_at", out var updated) ? updated.GetString() ?? "" : "");
        }
    }
}
