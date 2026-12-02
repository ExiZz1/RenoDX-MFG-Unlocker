using System.Diagnostics;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace RenoDXMfgUnlocker;

internal sealed class HostedStreamlineInstaller(
    string downloads, string staging, BackupRestoreService backup, Func<string,bool> gameRunning,
    Func<string,string?>? fileVersion = null,FrameGenerationContract? contract = null)
{
    internal const string Folder = "MFGUnlock-Streamline";
    internal const string Tag = "v2.14.16";
    internal const string SdkName = "streamline-sdk-v2.14.16.zip";
    internal const long SdkSize = 276016170;
    internal const string SdkSha256 = "32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b";
    internal const string SdkUrl = "https://github.com/NVIDIA-RTX/Streamline/releases/download/" + Tag + "/" + SdkName;
    internal const string AddonName = "renodx-mfgunlock.addon64";
    internal static IReadOnlyList<string> Files { get; } = Array.AsReadOnly(new[]
        {"sl.interposer.dll","sl.common.dll","sl.dlss_g.dll","sl.reflex.dll","sl.pcl.dll","nvngx_dlssg.dll"});
    private readonly Func<string,string?> version = fileVersion ?? (p=>FileVersionInfo.GetVersionInfo(p).FileVersion);

    internal static bool ReviewedAddon(string? value,FrameGenerationContract? evidence=null) =>
        evidence?.Matches(value)==true;

    internal static bool TargetsVerified(StreamlineComponentPlan? plan) =>
        plan?.Entries.Count==Files.Count && Files.All(name=>plan.Entries.Count(row=>
            row.FileName==name && TargetStatus(row)=="Verified SHA-256")==1);

    internal static string TargetStatus(StreamlineComponentPlanEntry? row) => row switch {
        {Action:"No change",ExistingSha256:{Length:64} existing,Sha256:{Length:64} expected}
            when existing.Equals(expected,StringComparison.OrdinalIgnoreCase)=>"Verified SHA-256",
        {Action:"New file"}=>"Missing on disk · planned install",
        {Action:"Replace existing"}=>"Different on disk · planned replacement",
        {Action:"Blocked",ExistingSha256:{Length:64}}=>"Different on disk · blocked",
        {Action:"Blocked"}=>"Blocked",
        _=>"Not checked"
    };

    private static string Digest(string path)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
    }

    private static void GuardPath(string root,string path) =>
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,path);

    internal static void CheckNativeDll(Stream stream)
    {
        using var pe=new PEReader(stream,PEStreamOptions.LeaveOpen);
        if(pe.PEHeaders.CoffHeader.Machine!=Machine.Amd64 || pe.PEHeaders.PEHeader?.Magic!=PEMagic.PE32Plus
            || pe.PEHeaders.CorHeader is not null || (pe.PEHeaders.CoffHeader.Characteristics & Characteristics.Dll)==0)
            throw new InvalidDataException("The hosted SDK requires native x64 DLLs.");
    }

    private string CheckTarget(string root,string exe,IntelIntegration api,bool confirmed,bool inspectGame,CancellationToken token)
    {
        if(!confirmed || api is not (IntelIntegration.D3D12 or IntelIntegration.VulkanExperimental))
            throw new InvalidDataException("Confirm the graphics API and the hosted DLSS Super Resolution requirements.");
        var parent=Path.GetDirectoryName(Path.GetFullPath(exe))!;
        RuntimeTargetPolicy.Validate(root,exe,parent,false);
        if(gameRunning(exe))throw new IOException("Close the selected game before runtime maintenance.");
        var addon=Path.Combine(parent,AddonName);
        var target=Path.Combine(parent,Folder);
        GuardPath(root,addon);
        GuardPath(root,target);
        if(!File.Exists(addon) || !ReviewedAddon(version(addon),contract) ||
           Directory.EnumerateFiles(parent,"*mfgunlock*.addon64").Count()!=1)
            throw new InvalidDataException("Verify the official addon source contract for this installed version before continuing.");
        if(File.Exists(target))throw new InvalidDataException("The hosted SDK destination is occupied by a file.");
        var interposer=Path.Combine(parent,"sl.interposer.dll");
        GuardPath(root,interposer);
        if(File.Exists(interposer))throw new InvalidDataException("Game-owned Streamline detected; hosted setup is blocked.");
        if(inspectGame) {
            var scan=new NvidiaComponentScanner(reportSkippedLinks:true).Scan(exe,root,token);
            if(scan.Error is not null||scan.Warnings.Count>0)throw new InvalidDataException("The game component scan is incomplete; hosted setup is blocked.");
            var gameFiles=scan.Entries.Where(e=>e.Status=="Found"&&!e.IsBackup
                && !StreamlineStagingEvidenceService.IsSameOrChild(target,e.Path)).ToArray();
            if(gameFiles.Any(e=>e.Name.StartsWith("sl.",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Game-owned Streamline detected; hosted setup is blocked.");
            if(!gameFiles.Any(e=>e.Name.Equals("nvngx_dlss.dll",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("A game DLSS Super Resolution DLL is required for hosted setup.");
        }
        return Digest(addon);
    }

    internal async Task<StreamlineComponentPlan> PreviewAsync(VerifiedStreamlineStage stage,VerifiedDlssGProvider? provider,string root,string exe,
        IntelIntegration api,bool confirmed,CancellationToken token=default)
    {
        var addonHash=await Task.Run(()=>CheckTarget(root,exe,api,confirmed,true,token),token).ConfigureAwait(false);
        if(!IsReviewedSdk(stage.Asset))throw new InvalidDataException("Hosted setup requires official Streamline SDK 2.14.16.");
        var verified=await new StreamlineStagingEvidenceService().CaptureAsync(downloads,staging,stage.ArchivePath,
            stage.Asset,stage.StagingDirectory,token).ConfigureAwait(false);
        var target=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe))!,Folder);
        var rows=new List<StreamlineComponentPlanEntry>();
        var replacements=new List<string>();
        foreach(var name in Files) {
            token.ThrowIfCancellationRequested();
            var destination=Path.Combine(target,name);
            GuardPath(root,destination);
            var isProvider=name=="nvngx_dlssg.dll";
            var staged=isProvider
                ? (provider is null ? null : new StagedStreamlineFile(name,"bin/x64/nvngx_dlssg.dll",provider.Sha256,provider.Version))
                : verified.Files.SingleOrDefault(f=>f.FileName.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(staged is null || Directory.Exists(destination)) {
                rows.Add(new(name,"",destination,"","", "","", "Blocked",false,false,
                    "A required SDK member is missing or its destination is not a file."));
                continue;
            }
            var source=isProvider ? provider!.Path : Path.Combine(verified.StagingDirectory,staged.RelativePath.Replace('/',Path.DirectorySeparatorChar));
            var sourceVersion=BuiltInGameCompatibilityProfileCatalog.NormalizeVersion(staged.Version);
            if(sourceVersion!=(isProvider?"310.9.16.0":"2.14.16.0"))
                throw new InvalidDataException("A hosted DLL has an unexpected version.");
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))CheckNativeDll(input);
            if(isProvider) {
                new DlssGProviderVerifier().Revalidate(provider!);
                await StreamlineStagingEvidenceService.ValidateArchiveMembersAsync(verified.ArchivePath,[staged],token).ConfigureAwait(false);
            }
            var original=File.Exists(destination)?Digest(destination):null;
            var action=original==staged.Sha256?"No change":original is null?"New file":"Replace existing";
            if(action=="Replace existing")replacements.Add(destination);
            rows.Add(new(name,source,destination,sourceVersion,staged.Sha256,
                original is null?"Missing":version(destination)??"Unknown version",original,action,action!="No change",false,
                "Verified official SDK member. Runtime activity is unconfirmed."));
        }
        if(replacements.Count>0) {
            var protectedPaths=backup.ListTransactions(root,token).Where(t=>t.ManifestVerified&&t.Status=="Completed")
                .SelectMany(t=>t.Files).Where(f=>f.CurrentStatus=="Matches installed SHA-256")
                .Select(f=>Path.GetFullPath(Path.Combine(root,f.RelativeTargetPath))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for(var i=0;i<rows.Count;i++)
                if(rows[i].Action=="Replace existing"&&!protectedPaths.Contains(rows[i].TargetPath))
                    rows[i]=rows[i] with { Action="Blocked",IsSelected=false,Message="A differing unowned hosted file will be left untouched." };
        }
        var added=rows.Count(r=>r.Action=="New file");
        var replaced=rows.Count(r=>r.Action=="Replace existing");
        var blocked=rows.Count(r=>r.Action=="Blocked");
        return new("Review the six hosted SDK files. The game integration and addon settings are unchanged.",
            rows,added,replaced,0,blocked,blocked==0&&added+replaced>0,addonHash+"|"+Digest(exe)+"|"+api);
    }

    internal static bool IsReviewedSdk(StreamlineSdkAsset asset) =>
        asset.ReleaseTag==Tag && asset.Name==SdkName && asset.Size==SdkSize && asset.DownloadUrl==SdkUrl &&
        string.Equals(asset.Sha256,SdkSha256,StringComparison.OrdinalIgnoreCase);

    internal async Task<BackupTransactionResult> InstallAsync(VerifiedStreamlineStage stage,VerifiedDlssGProvider? provider,string root,string exe,
        IntelIntegration api,bool confirmed,StreamlineComponentPlan displayed,IProgress<int>? progress,CancellationToken token)
    {
        var fresh=await PreviewAsync(stage,provider,root,exe,api,confirmed,token).ConfigureAwait(false);
        if(!fresh.CanInstall||fresh.ContextFingerprint!=displayed.ContextFingerprint || !fresh.Entries.SequenceEqual(displayed.Entries))
            throw new InvalidDataException("Hosted setup changed after Preview. Review a fresh plan.");
        var files=new List<BackupTransactionFile>();
        foreach(var row in fresh.Entries.Where(r=>r.IsSelected)) {
            GuardPath(Path.GetPathRoot(row.SourcePath)!,row.SourcePath);
            if(new FileInfo(row.SourcePath).Length>32*1024*1024)throw new InvalidDataException("A hosted DLL changed after Preview.");
            var bytes=await File.ReadAllBytesAsync(row.SourcePath,token).ConfigureAwait(false);
            if(MfgUnlockSettingsService.GetSha256(bytes)!=row.Sha256)throw new InvalidDataException("A hosted DLL changed after Preview.");
            files.Add(new(Path.GetRelativePath(root,row.TargetPath),bytes,row.ExistingSha256 is not null,row.ExistingSha256));
        }
        return await backup.ExecuteGuardedAsync(root,files,_=>{
            var addonHash=CheckTarget(root,exe,api,confirmed,false,token);
            if(fresh.ContextFingerprint!=addonHash+"|"+Digest(exe)+"|"+api)
                throw new InvalidDataException("The selected target changed during hosted setup.");
        },progress,token,index=>{
            if(index!=files.Count-1)return;
            foreach(var row in fresh.Entries){
                token.ThrowIfCancellationRequested();
                GuardPath(root,row.TargetPath);
                if(Digest(row.TargetPath)!=row.Sha256)
                    throw new InvalidDataException("Verify the hosted package in Preview before enabling frame generation.");
            }
        }).ConfigureAwait(false);
    }
}
