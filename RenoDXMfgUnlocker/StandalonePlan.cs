using System.IO;
using System.Reflection.PortableExecutable;

namespace RenoDXMfgUnlocker;

internal sealed record StandaloneReceipt(string RelativeExecutable, string SnapshotIdentity);
internal sealed record ManagedStandalone(string TransactionId, string Sha256, StandaloneReceipt Receipt);
internal sealed record StandaloneFile(string Path, ArtifactIdentity Artifact);
internal sealed record StandalonePlan(GameContext Game, string Slot, string Target, string RelativeTarget,
    string SnapshotIdentity, string AssetSha256, ManagedStandalone? Current, long ExecutableLength, DateTime ExecutableModifiedUtc)
{
    internal static IReadOnlyList<string> Slots { get; } = Array.AsReadOnly(new[] { "dxgi.dll", "winmm.dll", "dinput8.dll", "version.dll" });
    private static readonly string[] OtherSlots = ["d3d12.dll", "d3d11.dll", "d3d10.dll", "d3d9.dll", "opengl32.dll", "ReShade64.dll", "mfgunlock-standalone.dll"];
    internal static bool IsSlot(string name) => Slots.Contains(name, StringComparer.OrdinalIgnoreCase);
    internal static IEnumerable<string> HostSlots => Slots.Concat(OtherSlots);

    internal static string RelativeExe(GameContext game) => Path.GetRelativePath(game.Root, game.RuntimeExecutable).Replace('\\', '/');

    internal static IEnumerable<StandaloneFile> FoundBeside(string executable)
    {
        foreach (var name in HostSlots)
        {
            var path = Path.Combine(Path.GetDirectoryName(executable)!, name);
            if (File.Exists(path) && StandaloneBinary.Read(path) is { } artifact) yield return new(path, artifact);
        }
    }

    internal static StandalonePlan Preview(GameContext game, string slot, string snapshotIdentity, EvidenceSnapshot snapshot,
        BackupRestoreService backups, Func<string, bool> running, string? writingTransaction = null)
    {
        if (game.SelectedApi != ReShadeGraphicsApi.Direct3D12) throw new InvalidDataException("Standalone installation requires the selected D3D12 route.");
        if (!IsSlot(slot) || !EvidencePolicy.Hash(snapshotIdentity) || snapshot.Binding.AssetName != MfgReleaseAsset.StandaloneName)
            throw new InvalidDataException("Select an official Standalone release and a supported proxy.");
        EvidencePolicy.Validate(snapshot);
        RuntimeTargetPolicy.Validate(game.Root, game.RuntimeExecutable, game.RuntimeDirectory, false);
        using (var stream = File.OpenRead(game.RuntimeExecutable))
        using (var pe = new PEReader(stream))
            if (!StandaloneBinary.NativeX64(pe, dll: false)) throw new InvalidDataException("Standalone requires a native x64 game executable.");
        if (running(game.RuntimeExecutable)) throw new IOException("Close the selected game before installing Standalone.");
        var target = Path.Combine(game.RuntimeDirectory, slot);
        var relative = Path.GetRelativePath(game.Root, target).Replace('\\', '/');
        foreach (var path in Conflicts(game, target))
            throw new IOException("Another proxy or MFG Add-on occupies a host location: " + Path.GetRelativePath(game.Root, path));
        EvidencePolicy.SafePath(target);
        var current = File.Exists(target) ? backups.FindManagedStandalone(game, relative, StandaloneBinary.Read(target)?.Sha256, writingTransaction) : null;
        if (Directory.Exists(target) || File.Exists(target) && current is null)
            throw new IOException("This proxy slot is occupied by a file RenoDX cannot safely replace.");
        AdaptiveInstallationPlanner.ValidateDestination(game, AdaptivePreparationOperation.StandaloneInstall,
            new(target, PlanDestinationRole.StandaloneProxy, current is null ? PlanActionKind.Create : PlanActionKind.Replace, null,
                current?.Sha256, snapshot.Binding.Artifact.Sha256, true,
                current is null ? PlanOwnership.Unknown : PlanOwnership.AuthenticatedTransaction, "StandaloneProxy"));
        var exe = new FileInfo(game.RuntimeExecutable);
        return new(game, slot, target, relative, snapshotIdentity, snapshot.Binding.Artifact.Sha256, current, exe.Length, exe.LastWriteTimeUtc);
    }

    internal static IEnumerable<string> Conflicts(GameContext game, string target)
    {
        foreach (var folder in new[] { game.RuntimeDirectory, game.Root, Path.GetDirectoryName(game.LauncherExecutable) }
                     .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            EvidencePolicy.SafePath(folder);
            foreach (var path in HostSlots.Select(name => Path.Combine(folder, name)))
            {
                EvidencePolicy.SafePath(path);
                if (!path.Equals(target, StringComparison.OrdinalIgnoreCase) && (File.Exists(path) || Directory.Exists(path))) yield return path;
            }
            foreach (var path in Directory.EnumerateFiles(folder, "*mfgunlock*.addon64", SearchOption.TopDirectoryOnly).Take(1)) yield return path;
        }
    }

    internal Task<BackupTransactionResult> CommitAsync(byte[] bytes, AdaptiveEvidenceStore evidence, BackupRestoreService backups,
        Func<bool> currentContext, Func<string, bool> running, CancellationToken token = default, Action<int>? afterApply = null)
    {
        var snapshot = evidence.Load(SnapshotIdentity);
        using var stream = new MemoryStream(bytes, writable: false);
        if (StandaloneBinary.Read(stream) != snapshot.Binding.Artifact || snapshot.Binding.Artifact.Sha256 != AssetSha256)
            throw new InvalidDataException("Standalone bytes changed after verification.");
        void Revalidate(string? writingTransaction)
        {
            token.ThrowIfCancellationRequested();
            if (!currentContext() || Preview(Game, Slot, SnapshotIdentity, snapshot, backups, running, writingTransaction) != this || !currentContext())
                throw new IOException("The selected game, proxy, or file changed. Open a fresh Preview.");
        }
        Revalidate(null);
        return backups.ExecuteStandaloneAsync(Game.Root, new(RelativeTarget, bytes, Current is not null, Current?.Sha256.ToLowerInvariant()),
            new(RelativeExe(Game), SnapshotIdentity), Revalidate, token, afterApply);
    }
}
