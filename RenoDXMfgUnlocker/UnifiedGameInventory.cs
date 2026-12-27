using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace RenoDXMfgUnlocker;

internal sealed record GameContext(string Identity, string Root, string RuntimeExecutable, string? LauncherExecutable, string? LibraryIdentity)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal KitScope? HelperScope { get; init; }
    internal ReShadeGraphicsApi SelectedApi {get;init;}=ReShadeGraphicsApi.Unknown;
    internal string RuntimeDirectory => Path.GetDirectoryName(RuntimeExecutable)!;
    internal static GameContext Create(string root, string runtimeExe, string? launcherExe = null, string? libraryIdentity = null)
    {
        root=StreamlineStagingEvidenceService.Canonical(root); runtimeExe=Path.GetFullPath(runtimeExe);
        EvidencePolicy.SafePath(root); EvidencePolicy.SafePath(runtimeExe);
        if (!Directory.Exists(root) || !File.Exists(runtimeExe) || !StreamlineStagingEvidenceService.IsStrictChild(root,runtimeExe)
            || root.TrimEnd('\\','/')==Path.GetPathRoot(root)?.TrimEnd('\\','/')) throw new InvalidDataException("Invalid game inventory scope.");
        if(launcherExe is not null){launcherExe=Path.GetFullPath(launcherExe);EvidencePolicy.SafePath(launcherExe);
            if(!StreamlineStagingEvidenceService.IsStrictChild(root,launcherExe)||!File.Exists(launcherExe))throw new InvalidDataException("Invalid launcher scope.");}
        return new(EvidencePolicy.Id(Encoding.UTF8.GetBytes(root.ToUpperInvariant()+"|"+runtimeExe.ToUpperInvariant())),root,runtimeExe,launcherExe,libraryIdentity);
    }
}

[Flags] internal enum ObservedFileRole { Other=0, SelectedRuntimeExe=1, LauncherExe=2, Addon=4, Configuration=8, Log=16, RuntimeCandidate=32, HostedCandidate=64, BackupCandidate=128, ConfirmedBackup=256, GameComponentCandidate=512, OriginalGameComponent=1024, StandaloneCandidate=2048 }
internal enum LoaderPriority { Unknown, ContractReported }
internal sealed record FileObservation(string Path,string RelativePath,string Name,string Version,string Architecture,long? Size,string? Sha256,
    ProvenanceState Provenance,string PublisherEvidence,ObservedFileRole Role,RuntimeActivity LoadedState,LoaderPriority Priority,string? SessionIdentity,string ObservationStatus);
internal sealed record FileTargetProjection(FileObservation File,bool PresentAtTarget,bool SelectedForUpdate);
internal sealed record RuntimeModuleObservation(string Executable,int ProcessId,DateTimeOffset StartedUtc,string ModulePath,string? Sha256,bool SessionMatched,string EvidenceIdentity);

internal sealed record GameFileInventory(GameContext Game,DateTimeOffset ObservedUtc,IReadOnlyList<FileObservation> Files,IReadOnlyList<string> Warnings,bool Complete)
{
    internal GameFileInventory WithLibraryContext(LibraryGame game,CancellationToken token=default)
    {
        if(!string.Equals(StreamlineStagingEvidenceService.Canonical(game.Root),Game.Root,StringComparison.OrdinalIgnoreCase)||!string.Equals(game.Executable,Game.RuntimeExecutable,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Library and inventory scopes differ.");
        var launcher=GameLibrary.ValidExecutable(game.Root,game.LaunchExecutable)?game.LaunchExecutable:null;
        var context=GameContext.Create(Game.Root,Game.RuntimeExecutable,launcher,game.SteamId) with {SelectedApi=game.Api};
        var files=Files.ToList();
        if(launcher is not null&&!files.Any(f=>f.Path.Equals(launcher,StringComparison.OrdinalIgnoreCase)))
            files.AddRange(UnifiedGameInventory.Capture(context,[launcher],token).Files.Where(f=>!files.Any(old=>old.Path.Equals(f.Path,StringComparison.OrdinalIgnoreCase))));
        return this with {Game=context,Files=Array.AsReadOnly(files.Select(f=>f.Path.Equals(launcher,StringComparison.OrdinalIgnoreCase)
            ?f with {Role=f.Role|ObservedFileRole.LauncherExe}:f).ToArray())};
    }
    internal IReadOnlyList<FileObservation> Named(string name)=>Files.Where(f=>f.Name.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
    internal IReadOnlyList<FileTargetProjection> Project(string target,IReadOnlySet<string>? selected=null)
    {
        target=Path.GetFullPath(target); // Projection describes a target, and never grants a target capability.
        if(!StreamlineStagingEvidenceService.IsSameOrChild(Game.Root,target))throw new InvalidDataException("Target projection escaped the game.");
        EvidencePolicy.SafePath(target);
        return Files.Select(f=>new FileTargetProjection(f,string.Equals(Path.GetDirectoryName(f.Path),target,StringComparison.OrdinalIgnoreCase),
            selected?.Contains(f.Name)==true&&string.Equals(Path.GetDirectoryName(f.Path),target,StringComparison.OrdinalIgnoreCase))).ToArray();
    }
    internal GameFileInventory WithReportedModules(IEnumerable<RuntimeModuleObservation> modules)
    {
        var reports=modules.Take(1025).ToArray();if(reports.Length>1024)throw new InvalidDataException("Module evidence limit exceeded.");
        var files=Files.Select(file=>{
            var report=reports.LastOrDefault(r=>r.Executable.Equals(Game.RuntimeExecutable,StringComparison.OrdinalIgnoreCase)
                &&r.ModulePath.Equals(file.Path,StringComparison.OrdinalIgnoreCase));
            if(report is null)return file;
            var matched=report.SessionMatched&&report.ProcessId>0&&report.StartedUtc<=ObservedUtc&&report.StartedUtc>ObservedUtc.AddDays(-7)
                &&!string.IsNullOrEmpty(report.EvidenceIdentity)&&EvidencePolicy.Hash(file.Sha256)&&file.Sha256!.Equals(report.Sha256,StringComparison.OrdinalIgnoreCase);
            return file with {LoadedState=matched?RuntimeActivity.CurrentSessionMatched:RuntimeActivity.Reported,
                SessionIdentity=report.EvidenceIdentity};
        }).ToArray();
        return this with {Files=Array.AsReadOnly(files)};
    }
    internal GameFileInventory WithVerifiedBinding(ReleaseBinding binding)
    {
        // Exact byte binding only. This does not infer SDK compatibility or loaded state.
        return this with {Files=Array.AsReadOnly(Files.Select(f=>f.Sha256?.Equals(binding.Artifact.Sha256,StringComparison.OrdinalIgnoreCase)==true
            &&f.Size==binding.Artifact.Size&&binding.Provenance==ProvenanceState.OfficialReleaseBound
            ?f with {Provenance=ProvenanceState.OfficialReleaseBound}:f).ToArray())};
    }
}

internal static class UnifiedGameInventory
{
    internal const int MaximumFiles=10000;
    internal const long HashBudget=512L*1024*1024;
    internal static GameFileInventory Capture(GameContext context,IEnumerable<string> candidates,CancellationToken token=default)
    {
        var observations=new List<FileObservation>();var warnings=new List<string>();long hashed=0;var complete=true;
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var candidate in candidates.Prepend(context.RuntimeExecutable).Concat(context.LauncherExecutable is {} launcher?[launcher]:[])){
            token.ThrowIfCancellationRequested();
            if(paths.Count>=MaximumFiles){warnings.Add("InventoryFileLimit");complete=false;break;}
            string path;
            try{path=Path.GetFullPath(candidate);if(!paths.Add(path))continue;
                if(!StreamlineStagingEvidenceService.IsStrictChild(context.Root,path))throw new InvalidDataException("OutsideInventoryScope");
                EvidencePolicy.SafePath(path);
                if(!File.Exists(path))continue;
                var name=Path.GetFileName(path);var role=Role(context,path);var version="Unknown";var arch="Unknown";
                long? size=null;string? hash=null;var status="Observed";
                var before=new FileInfo(path);var stamp=before.LastWriteTimeUtc;var length=before.Length;
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    size=input.Length;
                    if(input.Length<=HashBudget-hashed){hash=Convert.ToHexString(SHA256.HashData(input));hashed+=input.Length;}
                    else{complete=false;status="HashBudgetExceeded";}
                    if(Path.GetExtension(path).Equals(".dll",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase)
                        ||Path.GetExtension(path).Equals(".addon64",StringComparison.OrdinalIgnoreCase)){
                        input.Position=0;
                        version=TechnicalVersionDisplay.Format(System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion);if(string.IsNullOrWhiteSpace(version))version="Unknown";
                        try
                        {
                            using var pe = new PEReader(input, PEStreamOptions.LeaveOpen);
                            arch = pe.PEHeaders.CoffHeader.Machine.ToString();
                            if (StandalonePlan.HostSlots.Contains(name, StringComparer.OrdinalIgnoreCase) && StandaloneBinary.NativeX64(pe, dll: true) && StandaloneBinary.ExportedVersion(pe) is { } coreVersion)
                            { role |= ObservedFileRole.StandaloneCandidate; version = coreVersion; }
                        }
                        catch (Exception ex) when (ex is BadImageFormatException or ArgumentOutOfRangeException or OverflowException) { }
                    }
                    before.Refresh();if(!before.Exists||before.Length!=length||before.LastWriteTimeUtc!=stamp){hash=null;status="ChangedDuringObservation";complete=false;}
                }
                observations.Add(new(path,Path.GetRelativePath(context.Root,path),name,version,arch,size,hash,ProvenanceState.LocallyObserved,"NotChecked",role,
                    RuntimeActivity.NotObserved,LoaderPriority.Unknown,null,status));
            }catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception){
                complete=false;warnings.Add("InventoryObservationUnavailable: "+e.GetType().Name);
            }
        }
        return new(context,DateTimeOffset.UtcNow,Array.AsReadOnly(observations.OrderBy(f=>f.RelativePath,StringComparer.OrdinalIgnoreCase).ToArray()),warnings.AsReadOnly(),complete);
    }
    private static ObservedFileRole Role(GameContext c,string path)
    {
        var ext=Path.GetExtension(path);var role=ObservedFileRole.Other;
        if(path.Equals(c.RuntimeExecutable,StringComparison.OrdinalIgnoreCase))role|=ObservedFileRole.SelectedRuntimeExe;
        if(path.Equals(c.LauncherExecutable,StringComparison.OrdinalIgnoreCase))role|=ObservedFileRole.LauncherExe;
        if(ext.Equals(".addon64",StringComparison.OrdinalIgnoreCase))role|=ObservedFileRole.Addon;
        if(ext.Equals(".ini",StringComparison.OrdinalIgnoreCase))role|=ObservedFileRole.Configuration;
        if(ext.Equals(".log",StringComparison.OrdinalIgnoreCase))role|=ObservedFileRole.Log;
        if(ext.Equals(".dll",StringComparison.OrdinalIgnoreCase))role|=ObservedFileRole.RuntimeCandidate;
        if(StreamlineStagingEvidenceService.IsStrictChild(Path.Combine(c.RuntimeDirectory,HostedStreamlineInstaller.Folder),path))role|=ObservedFileRole.HostedCandidate;
        if(NvidiaComponentScanner.IsBackupPath(path))role|=ObservedFileRole.BackupCandidate; // A name is never authenticated backup proof.
        if((role&ObservedFileRole.RuntimeCandidate)!=0&&(role&(ObservedFileRole.HostedCandidate|ObservedFileRole.BackupCandidate))==0)role|=ObservedFileRole.GameComponentCandidate;
        return role;
    }
    internal static bool ShadowMatchesLegacy(GameFileInventory inventory,NvidiaComponentScanResult legacy)=>legacy.Entries.Where(e=>e.Status=="Found"&&File.Exists(e.Path))
        .All(e=>inventory.Files.Any(f=>f.Path.Equals(e.Path,StringComparison.OrdinalIgnoreCase)&&
            (e.Sha256 is null||f.Sha256?.Equals(e.Sha256,StringComparison.OrdinalIgnoreCase)==true)));
}

internal sealed class InventoryCoordinator
{
    internal sealed record Request(long Revision,GameContext Context,CancellationToken Token);
    private readonly object gate=new();private long revision;private CancellationTokenSource? pending;
    internal GameFileInventory? Current {get;private set;}
    internal Request Begin(GameContext context)
    {
        lock(gate){pending?.Cancel();pending?.Dispose();pending=new();Current=null;return new(++revision,context,pending.Token);}
    }
    internal void Invalidate(){lock(gate){revision++;pending?.Cancel();pending?.Dispose();pending=null;Current=null;}}
    internal bool TryPublish(Request request,GameFileInventory result)
    {
        lock(gate){if(request.Revision!=revision||request.Token.IsCancellationRequested||request.Context.Identity!=result.Game.Identity)return false;Current=result;return true;}
    }
}
