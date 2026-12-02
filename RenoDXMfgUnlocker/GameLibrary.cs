using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

internal sealed record LibraryGame(string Root, string Name, string? SteamId = null,
    string? Executable = null, string? LaunchExecutable = null, ReShadeGraphicsApi Api = ReShadeGraphicsApi.Unknown,
    bool Hidden = false, GameHealthReport? Health = null, DateTimeOffset? ChangedUtc = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Favorite { get; init; }
}

internal sealed class GameLibrary
{
    private const int MaximumBytes = 8 * 1024 * 1024;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RenoDX.GameLibrary.v1");
    private readonly string file;
    private Dictionary<string, LibraryGame> entries = new(StringComparer.OrdinalIgnoreCase);
    internal IReadOnlyCollection<LibraryGame> Entries => entries.Values.Where(g => !IsSteamServiceId(g.SteamId)).ToArray();
    internal bool LoadFailed { get; private set; }

    internal GameLibrary(string dataRoot)
    {
        file = Path.Combine(dataRoot, "game-library.dat");
        try
        {
            if (!File.Exists(file)) return;
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(file)!, file);
            var encrypted = MfgSettingsCatalogStore.ReadBounded(file, MaximumBytes);
            var clear = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            var saved = JsonSerializer.Deserialize<LibraryGame[]>(clear) ?? throw new InvalidDataException();
            if (saved.Length > 2000) throw new InvalidDataException();
            foreach (var game in saved)
            {
                var root = SafeRoot(game.Root);
                entries.Add(root, game with { Root = root });
            }
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            entries.Clear();
            LoadFailed = true;
        }
    }

    internal LibraryGame? Find(string root) => entries.GetValueOrDefault(SafeRoot(root));

    internal void Upsert(LibraryGame game) => Change(next => next[SafeRoot(game.Root)] = game with { Root = SafeRoot(game.Root) });
    internal void MarkChanged(string root, DateTimeOffset changed)
    {
        if (Find(root) is not { } game || game.ChangedUtc >= changed) return;
        var updated = game with { ChangedUtc = changed };
        try { Upsert(updated); }
        catch (Exception ex) when (IsStorageError(ex))
        {
            entries[game.Root] = updated;
            throw;
        }
    }
    internal void Remove(LibraryGame game) => Change(next =>
    {
        if (game.SteamId is not null) next[game.Root] = game with { Hidden = true, Health = null, Favorite = false };
        else next.Remove(game.Root);
    });

    internal void SetFavorite(string root, bool favorite)
    {
        if (Find(root) is { Hidden: false } game && game.Favorite != favorite)
            Upsert(game with { Favorite = favorite });
    }

    internal static IEnumerable<T> FavoritesFirst<T>(IEnumerable<T> ordered, Func<T, LibraryGame> game) =>
        ordered.OrderByDescending(item => game(item).Favorite);

    internal void MergeSteam(IEnumerable<LibraryGame> detected)
    {
        var incoming = detected.Where(g => !IsSteamServiceId(g.SteamId)).GroupBy(g => SafeRoot(g.Root), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First()).ToArray();
        if (incoming.All(game => Find(game.Root) is { } previous &&
            previous.Name == game.Name && previous.SteamId == game.SteamId)) return;
        Change(next =>
        {
            var incomingRoots = incoming.Select(game => SafeRoot(game.Root)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var game in incoming)
            {
                var root = SafeRoot(game.Root);
                var previousFavorite = incoming.Count(candidate => candidate.SteamId == game.SteamId) == 1 &&
                    ValidAppId(game.SteamId) && !next.ContainsKey(root)
                    ? next.Values.Where(old => old.SteamId == game.SteamId && old.Favorite && !old.Hidden &&
                        !incomingRoots.Contains(old.Root) && !Directory.Exists(old.Root)).Take(2).ToArray()
                    : [];
                next[root] = next.TryGetValue(root, out var previous)
                    ? previous with { SteamId = game.SteamId, Name = game.Name }
                    : game with { Root = root, Favorite = previousFavorite.Length == 1 };
                if (previousFavorite.Length == 1)
                    next[previousFavorite[0].Root] = previousFavorite[0] with { Favorite = false };
            }
        });
    }

    private void Change(Action<Dictionary<string, LibraryGame>> change)
    {
        if (LoadFailed) throw new InvalidDataException("The saved game library could not be opened.");
        var next = new Dictionary<string, LibraryGame>(entries, StringComparer.OrdinalIgnoreCase);
        change(next);
        if (next.Count > 2000) throw new InvalidDataException("The game library limit was reached.");
        var payload = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(next.Values), Entropy, DataProtectionScope.CurrentUser);
        if (payload.Length > MaximumBytes) throw new InvalidDataException("The game library limit was reached.");
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(file)!, file);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(payload);
            File.Move(temp, file, overwrite: true);
            entries = next;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static bool IsStorageError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or JsonException or ArgumentException or NotSupportedException;

    internal static string SafeRoot(string root)
    {
        if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("A fully qualified local game folder is required.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (full.Length <= 3 || full.AsSpan(2).Contains(':'))
            throw new InvalidDataException("A fully qualified local game folder is required.");
        return full;
    }

    internal static bool ValidExecutable(string root, string? executable, bool verifyPe = false)
    {
        if (executable is null) return false;
        try
        {
            root = SafeRoot(root);
            if (!Path.IsPathFullyQualified(executable) || !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                return false;
            var full = Path.GetFullPath(executable);
            if (full.AsSpan(2).Contains(':') || !StreamlineStagingEvidenceService.IsStrictChild(root, full) || !File.Exists(full))
                return false;
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(full)!, full);
            if (!verifyPe) return true;
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var pe = new PEReader(stream);
            return pe.PEHeaders.PEHeader is not null &&
                (pe.PEHeaders.CoffHeader.Characteristics & (Characteristics.ExecutableImage | Characteristics.Dll)) == Characteristics.ExecutableImage;
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is BadImageFormatException or InvalidOperationException) { return false; }
    }

    internal static bool ValidAppId(string? appId) => appId is { Length: > 0 and <= 10 } &&
        appId.All(c => c is >= '0' and <= '9') &&
        uint.TryParse(appId, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
        value != 0 && value.ToString(CultureInfo.InvariantCulture) == appId;

    internal static bool IsSteamServiceId(string? appId) => appId == "228980";

    private static bool ExplicitNonGameType(string text)
    {
        var depth = 0;
        string? key = null;
        var appState = false;
        foreach (Match match in Regex.Matches(text, @"""(?:[^""\\]|\\.)*""|[{}]|//[^\r\n]*",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
        {
            var token = match.Value;
            if (token.StartsWith("//", StringComparison.Ordinal)) continue;
            if (token == "{") { depth++; key = null; continue; }
            if (token == "}") { depth--; key = null; if (depth == 0 && appState) break; continue; }
            if (depth == 0) { appState = token.Equals("\"AppState\"", StringComparison.OrdinalIgnoreCase); continue; }
            if (!appState || depth != 1) continue;
            var value = token[1..^1];
            if (key is null) { key = value; continue; }
            if (key.Equals("type", StringComparison.OrdinalIgnoreCase) &&
                value.ToLowerInvariant() is "tool" or "config" or "dlc" or "depotonly" or "driver" or "redistributable")
                return true;
            key = null;
        }
        return false;
    }

    internal static (LibraryGame Game, string? BuildId)? ReadSteamManifest(string manifest, Action<string>? excludeRoot = null)
    {
        try
        {
            var id = Regex.Match(Path.GetFileNameWithoutExtension(manifest), @"\Aappmanifest_([0-9]+)\z",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase).Groups[1].Value;
            if (!ValidAppId(id) || IsSteamServiceId(id) || !File.Exists(manifest)) return null;
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(manifest)!, manifest);
            var text = Encoding.UTF8.GetString(MfgSettingsCatalogStore.ReadBounded(manifest, 1024 * 1024));
            string Field(string name) => Regex.Match(text, "\"" + name + "\"\\s*\"([^\"]*)\"",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)).Groups[1].Value;
            var directory = Field("installdir");
            if (Field("appid") != id || string.IsNullOrWhiteSpace(directory) || directory is "." or ".." ||
                directory.EndsWith('.') || directory.EndsWith(' ') || directory.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var root = SafeRoot(Path.Combine(Path.GetDirectoryName(manifest)!, "common", directory));
            if (ExplicitNonGameType(text))
            {
                excludeRoot?.Invoke(root);
                return null;
            }
            return (new(root, GameExecutableSelection.DisplayName(id, Field("name")), id), Field("buildid"));
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is RegexMatchTimeoutException) { return null; }
    }

    internal static string? ConfirmSteamInstallation(string root, string? appId)
    {
        if (!ValidAppId(appId)) return null;
        var common = Path.GetDirectoryName(root);
        if (common is null || !Path.GetFileName(common).Equals("common", StringComparison.OrdinalIgnoreCase)) return null;
        var manifest = Path.Combine(Path.GetDirectoryName(common)!, $"appmanifest_{appId}.acf");
        return ReadSteamManifest(manifest) is { } evidence && evidence.Game.Root.Equals(root, StringComparison.OrdinalIgnoreCase) ? appId : null;
    }
}

internal enum LaunchChoice { Cancel, Save, WithoutSaving }
internal enum LaunchOutcome { Cancelled, Blocked, AlreadyRunning, InvalidTarget, SaveFailed, Requested }

internal static class LibraryLauncher
{
    internal static ProcessStartInfo? Resolve(LibraryGame game, string? confirmedSteamId)
    {
        if (game.SteamId is not null)
        {
            if (!GameLibrary.ValidAppId(confirmedSteamId) || game.SteamId != confirmedSteamId || !AvailableRoot(game.Root)) return null;
            return new ProcessStartInfo("steam://run/" + confirmedSteamId) { UseShellExecute = true };
        }
        if (!GameLibrary.ValidExecutable(game.Root, game.Executable, verifyPe: true)) return null;
        if (!GameLibrary.ValidExecutable(game.Root, game.LaunchExecutable, verifyPe: true)) return null;
        return new ProcessStartInfo(game.LaunchExecutable!)
        {
            WorkingDirectory = Path.GetDirectoryName(game.LaunchExecutable!)!,
            UseShellExecute = false
        };
    }

    internal static bool AvailableRoot(string root)
    {
        try
        {
            var full = GameLibrary.SafeRoot(root);
            if (!Directory.Exists(full)) return false;
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(full)!, full);
            return true;
        }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { return false; }
    }

    internal static async Task<LaunchOutcome> RequestAsync(Func<ProcessStartInfo?> target, Func<bool> blocked,
        Func<bool> running, Func<LaunchChoice> decide, Func<Task<bool>> save, Action<ProcessStartInfo> launch)
    {
        if (blocked()) return LaunchOutcome.Blocked;
        if (target() is null) return LaunchOutcome.InvalidTarget;
        if (running()) return LaunchOutcome.AlreadyRunning;
        var choice = decide();
        if (choice == LaunchChoice.Cancel) return LaunchOutcome.Cancelled;
        if (choice == LaunchChoice.Save && !await save()) return LaunchOutcome.SaveFailed;
        if (blocked()) return LaunchOutcome.Blocked;
        if (running()) return LaunchOutcome.AlreadyRunning;
        if (target() is not { } verified) return LaunchOutcome.InvalidTarget;
        launch(verified);
        return LaunchOutcome.Requested;
    }
}

