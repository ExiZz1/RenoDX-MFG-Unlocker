using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record StandaloneRestoreChoice(string TransactionId, string RelativeTarget, string Label)
{
    internal static StandaloneRestoreChoice? Read(BackupRestorePreview preview, string relativeTarget)
    {
        if (preview is not { Status: "Completed", ManifestVerified: true, CanRestore: true, Files.Count: >0 } ||
            !preview.Files[0].RelativeTargetPath.Equals(relativeTarget, StringComparison.OrdinalIgnoreCase)) return null;
        var label = preview.Files.Count>1?"Restore":preview.Files[0].Action switch
        {
            "Remove transaction file" => "Remove Standalone",
            "Restore original" when preview.Files[0].OriginalBackupVerified => "Restore previous file",
            _ => null
        };
        return label is null ? null : new(preview.TransactionId, relativeTarget, label);
    }
}

public sealed partial class BackupRestoreService
{
    internal Task<BackupTransactionResult> ExecuteStandaloneAsync(string root, BackupTransactionFile file, StandaloneReceipt receipt,
        Action<string> revalidate, CancellationToken token, Action<int>? afterApply = null,BackupTransactionFile[]? dependencies=null) =>
        Task.Run(() => Execute(root, [.. dependencies??[],file], token, null, null, afterApply, receipt, revalidate), token);

    internal ManagedStandalone? FindManagedStandalone(GameContext game, string relative, string? hash, string? writingTransaction = null)
    {
        if (hash is null || !Directory.Exists(transactionStoreRoot)) return null;
        EnsureSafeStoreRoot(create: false);
        var rootHash = Hash(Encoding.UTF8.GetBytes(ValidateRoot(game.Root).ToUpperInvariant()));
        TransactionManifest? latest = null;
        foreach (var folder in Directory.EnumerateDirectories(transactionStoreRoot))
        {
            var id = Path.GetFileName(folder);
            if (id == writingTransaction || !Guid.TryParseExact(id, "N", out _)) continue;
            TransactionManifest manifest;
            try
            {
                EnsureNoReparsePoints(transactionStoreRoot, Path.Combine(folder, "manifest.json"), includeLeaf: true);
                manifest = ReadAndValidateManifest(folder, id);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or JsonException) { continue; }
            if (manifest.AllowedRootSha256 != rootHash || manifest.Status is not ("Completed" or "InProgress" or "RollbackNeedsReview") ||
                !manifest.Entries.Any(e => e.RelativeTargetPath.Equals(relative, StringComparison.OrdinalIgnoreCase))) continue;
            if (latest is null || latest.CreatedUtc < manifest.CreatedUtc) latest = manifest;
        }
        return latest is { Status: "Completed", Standalone: { } receipt } &&
            string.Equals(receipt.RelativeExecutable, StandalonePlan.RelativeExe(game), StringComparison.OrdinalIgnoreCase) &&
            latest.Entries[^1].RelativeTargetPath.Equals(relative,StringComparison.OrdinalIgnoreCase) && latest.Entries[^1].InstalledSha256.Equals(hash, StringComparison.OrdinalIgnoreCase)
            ? new(latest.TransactionId, hash, receipt) : null;
    }
}
