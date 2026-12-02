using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace RenoDXMfgUnlocker;

internal sealed class LibraryArtworkService(string customDirectory)
{
    internal string CustomPath(string gameRoot)
    {
        var identity = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot)).ToUpperInvariant();
        return Path.Combine(customDirectory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))) + ".image");
    }

    internal async Task<BitmapSource?> ResolveAsync(string gameRoot, Func<Task<BitmapSource?>> platform, CancellationToken token)
    {
        var custom = await Task.Run(() => ReadCustom(gameRoot), token);
        token.ThrowIfCancellationRequested();
        return custom ?? await platform();
    }

    internal BitmapSource? ReadCustom(string gameRoot)
    {
        try
        {
            var path = CustomPath(gameRoot);
            if (!File.Exists(path)) return null;
            EnsureSafe(path);
            return SteamLibraryArtwork.Decode(MfgSettingsCatalogStore.ReadBounded(path, SteamLibraryArtwork.MaximumImage), custom: true);
        }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { return null; }
    }

    internal void Import(string gameRoot, string source)
    {
        var extension = Path.GetExtension(source);
        if (!new[] { ".png", ".jpg", ".jpeg" }.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Select a PNG or JPEG image.");
        EnsureSafe(source);
        var bytes = MfgSettingsCatalogStore.ReadBounded(source, SteamLibraryArtwork.MaximumImage);
        if (SteamLibraryArtwork.Decode(bytes, custom: true) is null)
            throw new InvalidDataException("Invalid or unsupported cover.");
        var destination = CustomPath(gameRoot);
        EnsureSafe(destination);
        Directory.CreateDirectory(customDirectory);
        EnsureSafe(destination);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            File.Move(temp, destination, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal void Reset(string gameRoot)
    {
        var path = CustomPath(gameRoot);
        EnsureSafe(path);
        if (File.Exists(path)) File.Delete(path);
    }

    private static void EnsureSafe(string path) =>
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(path)!, path);
}
