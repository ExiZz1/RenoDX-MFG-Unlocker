using System.IO;
using System.Reflection.PortableExecutable;

namespace RenoDXMfgUnlocker;

internal sealed record AddonRemovalPreview(string TransactionId, string Root, string Executable, string RelativeTarget, string Sha256)
{
    internal string Target => Path.Combine(Root, RelativeTarget);
}

public sealed partial class BackupRestoreService
{
    internal AddonRemovalPreview? PreviewAddonRemoval(string root, string executable, Func<string, bool> running)
    {
        var game = GameContext.Create(root, executable);
        var target = AddonTargetEvidence.AddonPath(game.RuntimeExecutable);
        EvidencePolicy.SafePath(target);
        if (running(game.RuntimeExecutable)) throw new IOException("Close the selected game before removing the Add-on.");
        if (!File.Exists(target) || !Directory.Exists(transactionStoreRoot)) return null;
        try
        {
            using var stream = File.OpenRead(target);
            using var pe = new PEReader(stream);
            if (!StandaloneBinary.NativeX64(pe, dll: true) || StandaloneBinary.ExportedVersion(pe) is not null) return null;
        }
        catch (BadImageFormatException) { return null; }
        var relative = NormalizeRelative(Path.GetRelativePath(game.Root, target));
        foreach (var transaction in ListTransactions(game.Root))
        {
            if (!IsAddonRemoval(transaction.Status, transaction.ManifestVerified, transaction.CanRestore, transaction.Files, relative)) continue;
            if (HasNewerOverlappingTransaction(game.Root, transaction.TransactionId) ||
                !string.Equals(ReadRecoveryTarget(game.Root, transaction.TransactionId)?.RelativeExecutable, StandalonePlan.RelativeExe(game), StringComparison.OrdinalIgnoreCase))
                return null;
            var (_, manifest) = ReadBoundManifest(game.Root, transaction.TransactionId);
            return new(transaction.TransactionId, game.Root, game.RuntimeExecutable, relative, manifest.Entries.Single().InstalledSha256);
        }
        return null;
    }

    private static bool IsAddonRemoval(string status, bool verified, bool canRestore, IReadOnlyList<BackupRestoreFilePreview> files, string relative) =>
        status == "Completed" && verified && canRestore && files.Count == 1 && files[0].Action == "Remove transaction file" &&
        files[0].RelativeTargetPath.Equals(relative, StringComparison.OrdinalIgnoreCase);

    internal Task<BackupTransactionResult> RemoveAddonAsync(AddonRemovalPreview preview, Func<bool> current, Func<string, bool> running) =>
        Task.Run(() => Restore(preview.Root, preview.TransactionId, CancellationToken.None, guardHistory: true,
            addonRemoval: preview, addonContext: () => current() && !running(preview.Executable)));
}
