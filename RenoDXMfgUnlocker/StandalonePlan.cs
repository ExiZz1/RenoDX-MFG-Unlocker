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

    internal ReleaseBinding? ManualSource { get; init; }
    internal sealed record ProxyScan(string? Blocker, string Names, string Hashes);
    internal ProxyScan OtherProxies { get; private init; } = new(null,"","");
    internal const string Warning = "Other proxy DLLs will remain unchanged. In-game compatibility is unconfirmed. Continue?";
    internal string? ConfirmProxies(Func<string,bool> confirm) =>
        OtherProxies.Names.Length == 0 || confirm(OtherProxies.Names) ? OtherProxies.Hashes : null;
    // Only observed distribution identities from ThirteenAG v10.1.3. Never grants
    // ownership, write permission to winmm.dll, or a claim that both modules ran.
    private static string? IndependentLoader(GameContext g,string target,string path)
    {
        if(!Path.GetFileName(target).Equals("dxgi.dll",StringComparison.OrdinalIgnoreCase)||
           !path.Equals(Path.Combine(g.RuntimeDirectory,"winmm.dll"),StringComparison.OrdinalIgnoreCase)||
           !File.Exists(path))return null;
        EvidencePolicy.SafePath(path);
        if(new FileInfo(path).Length is not (7907112 or 2568416))return null;
        foreach(var name in new[]{"winmmHooked.dll","winmm_original.dll","dxgiHooked.dll"}){
            var other=Path.Combine(g.RuntimeDirectory,name);EvidencePolicy.SafePath(other);
            if(File.Exists(other)||Directory.Exists(other))return null;
        }
        var sha=SelfUpdateVerifier.Sha(path).ToUpperInvariant();
        return sha is "DC3AB60EFF4486DA8E5BCCA72D0303BD8F204A1E960AF61FEF6130401FBD17C5"
            or "500EF6A6FAAC49B79FFD116045720452ADC8A40E4EE641A25E7CD1B4D1F07269" ? sha:null;
    }
    // Only the installer can accept a separate proxy. Host attribution remains strict.
    internal static ProxyScan InspectInstall(GameContext game,string target)
    {
        var names=new List<string>();
        var hashes=new List<string>();
        var blocker=Conflicts(game,target,names,hashes).FirstOrDefault();
        return new(blocker,string.Join(", ",names),string.Join(";",hashes));
    }

    internal static bool Supports(ReShadeGraphicsApi api, EvidenceSnapshot snapshot)
    {
        if (api == ReShadeGraphicsApi.Direct3D12) return true;
        var prefix = StandaloneSettingsContract.Prefix + "scene_feed/";
        bool Has(string path, string marker) => snapshot.Sources.Any(s => s.Path == prefix + path && s.Text.Contains(marker,StringComparison.Ordinal));
        return SupportsFront(api, Has);
    }
    internal static bool SupportsFront(ReShadeGraphicsApi api, Func<string,string,bool> Has)
    {
        return api switch
        {
            ReShadeGraphicsApi.Direct3D11 => Has("feed_host.cpp","live::CreateD3D11(") && Has("vendor/scene_feed/live.cpp","bool CreateD3D11("),
            ReShadeGraphicsApi.Vulkan => Has("feed_vulkan.cpp","scene_feed::vulkan_front") && Has("feed_host.cpp","status.vulkan"),
            _ => false
        };
    }

    internal static StandalonePlan Preview(GameContext game, string slot, string snapshotIdentity, EvidenceSnapshot snapshot,
        BackupRestoreService backups, Func<string, bool> running, string? writingTransaction = null)
    {
        if (!Supports(game.SelectedApi,snapshot)) throw new InvalidDataException("The selected graphics API is not verified for this Standalone release.");
        if (!IsSlot(slot) || !EvidencePolicy.Hash(snapshotIdentity) || snapshot.Binding.AssetName != MfgReleaseAsset.StandaloneName)
            throw new InvalidDataException("Select an official Standalone release and a supported proxy.");
        EvidencePolicy.Validate(snapshot);
        return FilePreview(game,slot,snapshotIdentity,snapshot.Binding.Artifact,backups,running,writingTransaction);
    }
    internal static StandalonePlan InstallPreview(GameContext game,string slot,OfficialAddonEvidenceClient.InstallAsset asset,BackupRestoreService backups,Func<string,bool> running,string? writing=null,ReleaseBinding? manual=null)
    {
        if(asset.Snapshot is {} snapshot){
            if(manual==null)return Preview(game,slot,asset.Identity,snapshot,backups,running,writing);
            EvidencePolicy.Validate(snapshot);
            if(!Supports(game.SelectedApi,snapshot)||!IsSlot(slot)||snapshot.Binding.AssetName!=MfgReleaseAsset.StandaloneName||!EvidencePolicy.Hash(asset.Identity))throw new InvalidDataException(StandaloneSettingsContract.Api);
            return FilePreview(game,slot,asset.Identity,snapshot.Binding.Artifact,backups,running,writing,manual);
        }
        if((game.SelectedApi!=ReShadeGraphicsApi.Direct3D12 && (game.SelectedApi is not (ReShadeGraphicsApi.Direct3D11 or ReShadeGraphicsApi.Vulkan)||asset.ConfirmedFront!=game.SelectedApi))||!IsSlot(slot)||!EvidencePolicy.Hash(asset.Identity)||asset.Binding.AssetName!=MfgReleaseAsset.StandaloneName)
            throw new InvalidDataException(StandaloneSettingsContract.Api);
        return FilePreview(game,slot,asset.Identity,asset.Binding.Artifact,backups,running,writing,manual);
    }
    private static StandalonePlan FilePreview(GameContext game,string slot,string snapshotIdentity,ArtifactIdentity artifact,BackupRestoreService backups,Func<string,bool> running,string? writingTransaction, ReleaseBinding? manual=null)
    {
        RuntimeTargetPolicy.Validate(game.Root, game.RuntimeExecutable, game.RuntimeDirectory, false);
        using (var stream = File.OpenRead(game.RuntimeExecutable))
        using (var pe = new PEReader(stream))
            if (!StandaloneBinary.NativeX64(pe, dll: false)) throw new InvalidDataException("Standalone requires a native x64 game executable.");
        if (running(game.RuntimeExecutable)) throw new IOException("Close the selected game before installing Standalone.");
        var target = Path.Combine(game.RuntimeDirectory, slot);
        var relative = Path.GetRelativePath(game.Root, target).Replace('\\', '/');
        var scan = InspectInstall(game,target);
        if (scan.Blocker is {} path)
            throw new IOException("Another proxy or MFG Add-on occupies a host location: " + Path.GetRelativePath(game.Root, path));
        EvidencePolicy.SafePath(target);
        var current = File.Exists(target) ? backups.FindManagedStandalone(game, relative, StandaloneBinary.Read(target)?.Sha256, writingTransaction) : null;
        if(manual!=null && (current!=null||manual.Repository!=EvidencePolicy.Repository||manual.AssetName!=MfgReleaseAsset.StandaloneName||
           manual.AssetUrl!=EvidencePolicy.AssetUrl(manual.Tag,manual.AssetName)||manual.ReleaseId<=0||manual.AssetId<=0||
           !File.Exists(target)||StandaloneBinary.Read(target)!=manual.Artifact))throw new IOException("Adaptive6.Stale");
        if (Directory.Exists(target) || File.Exists(target) && current is null && manual==null)
            throw new IOException("This proxy slot is occupied by a file RenoDX cannot safely replace.");
        AdaptiveInstallationPlanner.ValidateDestination(game, AdaptivePreparationOperation.StandaloneInstall,
            new(target, PlanDestinationRole.StandaloneProxy, current is null && manual==null ? PlanActionKind.Create : PlanActionKind.Replace, null,
                current?.Sha256??manual?.Artifact.Sha256, artifact.Sha256, true,
                manual!=null?PlanOwnership.ExplicitLegacyMaintenance:current is null ? PlanOwnership.Unknown : PlanOwnership.AuthenticatedTransaction, "StandaloneProxy"));
        var exe = new FileInfo(game.RuntimeExecutable);
        return new(game, slot, target, relative, snapshotIdentity, artifact.Sha256, current, exe.Length, exe.LastWriteTimeUtc){ManualSource=manual,OtherProxies=scan};
    }

    internal static IEnumerable<string> Conflicts(GameContext game, string target) => Conflicts(game,target,null,null);

    private static IEnumerable<string> Conflicts(GameContext game,string target,List<string>? names,List<string>? hashes)
    {
        foreach (var folder in new[] { game.RuntimeDirectory, game.Root, Path.GetDirectoryName(game.LauncherExecutable) }
                     .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            EvidencePolicy.SafePath(folder);
            var helper=Path.Combine(folder,GameKit.Helper,"MFGUnlockHelper64.exe");
            EvidencePolicy.SafePath(helper);
            if(File.Exists(helper))yield return helper;
            foreach (var path in HostSlots.Select(name => Path.Combine(folder, name)))
            {
                EvidencePolicy.SafePath(path);
                if (path.Equals(target,StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(path)) { yield return path; continue; }
                if (!File.Exists(path)) continue;
                if (names == null || hashes == null)
                {
                    if (IndependentLoader(game,target,path)==null) yield return path;
                    continue;
                }
                var file=ReShadeDetectionService.ReadEvidence(path);
                if (!file.IsNativeX64Dll || file.StandaloneMarker || file.IsReShade ||
                    Path.GetFileName(path).Equals(MfgReleaseAsset.StandaloneName,StringComparison.OrdinalIgnoreCase))
                {
                    yield return path;
                    continue;
                }
                names.Add(Path.GetRelativePath(game.Root,path));
                hashes.Add(file.Sha256);
            }
            foreach (var path in Directory.EnumerateFiles(folder, "*mfgunlock*.addon64", SearchOption.TopDirectoryOnly).Take(1)) yield return path;
        }
    }

    internal Task<BackupTransactionResult> CommitAsync(byte[] bytes, AdaptiveEvidenceStore evidence, BackupRestoreService backups,
        Func<bool> currentContext, Func<string, bool> running, CancellationToken token = default, Action<int>? afterApply = null)
    {
        var snapshot = evidence.Load(SnapshotIdentity);
        return CommitAssetAsync(new(bytes,snapshot.Binding,snapshot,SnapshotIdentity),backups,currentContext,running,token,afterApply);
    }
    internal Task<BackupTransactionResult> CommitAssetAsync(OfficialAddonEvidenceClient.InstallAsset asset, BackupRestoreService backups,Func<bool> currentContext,Func<string,bool> running,CancellationToken token,Action<int>? afterApply=null,BackupTransactionFile[]? dependencies=null,string proxyConsent="")
    {
        if (proxyConsent!=OtherProxies.Hashes) throw new IOException("The selected game, proxy, or file changed. Open a fresh Preview.");
        var bytes=asset.Bytes;
        using var stream = new MemoryStream(bytes, writable: false);
        if (StandaloneBinary.Read(stream) != asset.Binding.Artifact || asset.Binding.Artifact.Sha256 != AssetSha256)
            throw new InvalidDataException("Standalone bytes changed after verification.");
        void Revalidate(string? writingTransaction)
        {
            token.ThrowIfCancellationRequested();
            if (!currentContext() || InstallPreview(Game, Slot, asset, backups, running, writingTransaction,ManualSource) != this || !currentContext())
                throw new IOException("The selected game, proxy, or file changed. Open a fresh Preview.");
        }
        Revalidate(null);
        return backups.ExecuteStandaloneAsync(Game.Root, new(RelativeTarget, bytes, Current is not null||ManualSource!=null, (Current?.Sha256??ManualSource?.Artifact.Sha256)?.ToLowerInvariant()),
            new(RelativeExe(Game), SnapshotIdentity), Revalidate, token, afterApply,dependencies);
    }
}
