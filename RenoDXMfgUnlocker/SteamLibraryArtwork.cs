using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace RenoDXMfgUnlocker;

internal sealed class SteamLibraryArtwork(string cache, HttpClient? transport = null)
{
    internal const int MaximumImage = 4 * 1024 * 1024;
    private static readonly HttpClient Steam = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly SemaphoreSlim Slots = new(2);
    private static readonly string[] Names = ["library_header.jpg", "library_header.png", "header.jpg", "header.png",
        "capsule_616x353.jpg", "library_hero.jpg", "library_hero.png", "capsule_231x87.jpg"];
    private static readonly HashSet<string> SteamHosts = new(StringComparer.OrdinalIgnoreCase)
        { "shared.akamai.steamstatic.com", "shared.fastly.steamstatic.com", "cdn.akamai.steamstatic.com", "cdn.fastly.steamstatic.com", "cdn.cloudflare.steamstatic.com", "cdn.steamstatic.com" };

    internal async Task<BitmapSource?> GetAsync(string? confirmedId, IReadOnlyList<string> steamRoots, bool online, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!GameLibrary.ValidAppId(confirmedId) || GameLibrary.IsSteamServiceId(confirmedId)) return null;
        var id = confirmedId!;
        var local = ReadLocal(id, steamRoots, token);
        if (local is not null) return local;
        var destination = Path.Combine(cache, id + ".image");
        var saved = ReadFile(cache, destination);
        if (saved is not null || !online) return saved;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var bounded = deadline.Token;
        var entered = false;
        try
        {
            await Slots.WaitAsync(bounded).ConfigureAwait(false);
            entered = true;
            if (ReadFile(cache, destination) is { } cached) return cached;
            var metadata = await Download(new Uri("https://store.steampowered.com/api/appdetails?appids=" + id + "&filters=basic"),
                1024 * 1024, bounded).ConfigureAwait(false);
            using var json = JsonDocument.Parse(metadata);
            if (!json.RootElement.TryGetProperty(id, out var app) || !app.GetProperty("success").GetBoolean()) return null;
            var data = app.GetProperty("data");
            if (data.GetProperty("steam_appid").GetRawText() != id) return null;
            foreach (var field in new[] { "header_image", "capsule_image" })
            {
                if (!data.TryGetProperty(field, out var asset) || asset.ValueKind != JsonValueKind.String ||
                    !Uri.TryCreate(asset.GetString(), UriKind.Absolute, out var url) || !AllowedImageUrl(url, id)) continue;
                byte[] bytes;
                try { bytes = await Download(url, MaximumImage, bounded).ConfigureAwait(false); }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException) { continue; }
                if (Decode(bytes) is not { } image) continue;
                bounded.ThrowIfCancellationRequested();
                try { Store(destination, bytes); }
                catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { }
                return image;
            }
            return null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex) || ex is HttpRequestException or KeyNotFoundException or InvalidOperationException)
        { return null; }
        finally { if (entered) Slots.Release(); }
    }

    internal static bool AllowedImageUrl(Uri url, string id) => url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort &&
        url.UserInfo.Length == 0 && url.Fragment.Length == 0 && SteamHosts.Contains(url.IdnHost) &&
        (url.Query.Length == 0 || Regex.IsMatch(url.Query, @"\A\?t=[0-9]{1,14}\z", RegexOptions.CultureInvariant)) &&
        Regex.IsMatch(url.AbsolutePath, @"\A/(?:store_item_assets/steam/)?apps/" + Regex.Escape(id) +
            @"/(?:[a-fA-F0-9]{40,64}/)?(?:header|capsule_(?:231x87|616x353))\.(?:jpg|png)\z", RegexOptions.CultureInvariant);

    private static BitmapSource? ReadLocal(string id, IReadOnlyList<string> steamRoots, CancellationToken token)
    {
        foreach (var steam in steamRoots)
        {
            var root = Path.Combine(steam, "appcache", "librarycache");
            var folder = Path.Combine(root, id);
            try
            {
                StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(root)!, folder);
                var dirs = Directory.Exists(folder) ? Directory.EnumerateDirectories(folder)
                    .Take(48).Where(path => Path.GetFileName(path) is { Length: 40 or 64 } hash && hash.All(Uri.IsHexDigit)).ToArray() : [];
                foreach (var name in Names)
                {
                    token.ThrowIfCancellationRequested();
                    if (ReadFile(root, Path.Combine(root, id + "_" + name)) is { } separate) return separate;
                    if (ReadFile(root, Path.Combine(folder, name)) is { } direct) return direct;
                    foreach (var dir in dirs)
                    {
                        token.ThrowIfCancellationRequested();
                        if (ReadFile(root, Path.Combine(dir, name)) is { } nested) return nested;
                    }
                }
            }
            catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { }
        }
        return null;
    }

    private static BitmapSource? ReadFile(string root, string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(root)!, file);
            return Decode(MfgSettingsCatalogStore.ReadBounded(file, MaximumImage));
        }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { return null; }
    }

    internal static BitmapSource? Decode(byte[] bytes, bool custom = false)
    {
        if (bytes.Length < 16 || bytes.Length > MaximumImage) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            BitmapDecoder decoder;
            if (bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            else if (bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255)
                decoder = new JpegBitmapDecoder(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            else return null;
            if (decoder.Frames.Count != 1) return null;
            var frame = decoder.Frames[0];
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            if (width > 4096 || height > (custom ? 4096 : 2160) || (long)width * height > 6_000_000 ||
                (custom ? width < 87 || height < 87 : width < 230 || height < 87 || width < height))
                return null;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (width >= height) image.DecodePixelWidth = Math.Min(width, 920);
            else image.DecodePixelHeight = Math.Min(height, 920);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or IOException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or OverflowException)
        { return null; }
    }

    private async Task<byte[]> Download(Uri url, int limit, CancellationToken token)
    {
        using var response = await (transport ?? Steam).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Artwork response exceeded limit.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("Artwork response exceeded limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private void Store(string destination, byte[] bytes)
    {
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(cache)!, destination);
        Directory.CreateDirectory(cache);
        if (!File.Exists(destination) && Directory.EnumerateFiles(cache, "*.image", SearchOption.TopDirectoryOnly).Take(128).Count() == 128)
            return;
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) file.Write(bytes);
            File.Move(temp, destination, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

