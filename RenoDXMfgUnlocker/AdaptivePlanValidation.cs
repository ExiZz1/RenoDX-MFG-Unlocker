using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace RenoDXMfgUnlocker;

internal sealed record PlanFileStamp(string Path,bool Exists,string? Sha256,long Size,string FileIdentity,uint Links,bool Reparse)
{
    internal static PlanFileStamp Capture(string path,ref long budget,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();path=System.IO.Path.GetFullPath(path);
        if(System.IO.Path.GetFileName(path).Contains(':')||path.StartsWith(@"\\.\",StringComparison.Ordinal)||path.StartsWith(@"\\?\",StringComparison.Ordinal))throw new InvalidDataException("Device or alternate-stream resource is unsupported.");
        EvidencePolicy.SafePath(path);
        if(Directory.Exists(path))throw new InvalidDataException("A file slot is occupied by a directory.");
        if(!File.Exists(path))return new(path,false,null,0,"Absent",0,false);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length>budget)throw new InvalidDataException("Plan resource hashing budget exceeded.");budget-=file.Length;
        var identity="Unknown";uint links=0;var reparse=false;
        if(OperatingSystem.IsWindows()){
            if(!GetFileInformationByHandle(file.SafeFileHandle,out var info))throw new Win32Exception(Marshal.GetLastWin32Error());
            identity=$"{info.Volume:X8}:{info.IndexHigh:X8}{info.IndexLow:X8}";links=info.Links;reparse=(info.Attributes&(uint)FileAttributes.ReparsePoint)!=0;
        }
        var hash=Convert.ToHexString(SHA256.HashData(file));token.ThrowIfCancellationRequested();return new(path,true,hash,file.Length,identity,links,reparse);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Info
    {
        public uint Attributes;public System.Runtime.InteropServices.ComTypes.FILETIME Creation,Access,Write;
        public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file,out Info info);
}

internal sealed record PlanFreshState(PlanEpoch Epoch,string InventoryIdentity,bool ProcessStopped,bool SafetyLeaseAvailable,
    bool EvidenceValid,bool PackageValid,bool BackupValid,bool KnownRevoked=false,ReShadeGraphicsApi GraphicsApi=ReShadeGraphicsApi.Unknown);
internal sealed record PlanValidation(bool Valid,ImmutableArray<string> Reasons)
{
    internal bool AuthorizesWrite=>false;
}
internal static class AdaptivePlanValidator
{
    internal static GameFileInventory CaptureInventory(GameContext game,IEnumerable<string> additional,CancellationToken token=default)
    {
        var scan=new NvidiaComponentScanner(reportSkippedLinks:true).Scan(game.RuntimeExecutable,game.Root,token);
        var inventory=UnifiedGameInventory.Capture(game,scan.Entries.Where(e=>e.Status=="Found").Select(e=>e.Path).Concat(additional),token);
        return inventory with {Complete=inventory.Complete&&scan.Error is null&&scan.Warnings.Count==0};
    }
    internal static string FreshInventoryIdentity(InstallationPlan plan,CancellationToken token=default)
    {
        if(plan.Game is null)return AdaptiveInstallationPlanner.InventoryIdentity([]);
        var current=CaptureInventory(plan.Game,plan.Copies.Select(c=>c.Observation.Path),token);
        if(!current.Complete)return "IncompleteInventory";
        var copies=current.Files.Select(f=>{
            var prior=plan.Copies.SingleOrDefault(c=>c.Observation.Path.Equals(f.Path,StringComparison.OrdinalIgnoreCase));
            // Preserve only descriptive ownership evidence on exact matching bytes. Loaded-session and
            // publisher evidence is not silently re-created by this filesystem observation.
            return prior is not null&&AdaptiveInstallationPlanner.HashEquals(prior.Observation.Sha256,f.Sha256)
                ?new PlanCopy(f with {Provenance=prior.Observation.Provenance,PublisherEvidence=prior.Observation.PublisherEvidence,LoadedState=prior.Observation.LoadedState,Priority=prior.Observation.Priority,SessionIdentity=prior.Observation.SessionIdentity},prior.Ownership,prior.OwnershipEvidence)
                :new PlanCopy(f,PlanOwnership.Unknown,"NoOwnershipProof");
        });
        return AdaptiveInstallationPlanner.InventoryIdentity(copies);
    }
    internal static PlanValidation Fresh(InstallationPlan plan,PlanFreshState fresh,CancellationToken token=default)
    {
        var reasons=new List<string>();token.ThrowIfCancellationRequested();
        if(plan.Epoch!=AdaptiveInstallationPlanner.Epoch)reasons.Add("Adaptive.Plan.UnsupportedEpoch");
        var context=plan.Context;var supplied=fresh.Epoch;
        if(context.Context!=supplied.Context||context.Inventory!=supplied.Inventory)reasons.Add("Adaptive.Plan.ContextGenerationChanged");
        if(plan.Game is {} game&&game.SelectedApi!=fresh.GraphicsApi)reasons.Add("Adaptive.Plan.ApiChanged");
        var restore=plan.Operation==AdaptivePreparationOperation.Restore;
        if(!restore&&(context.Evidence!=supplied.Evidence||context.Rules!=supplied.Rules||context.SourceIdentity!=supplied.SourceIdentity||context.BinaryBindingIdentity!=supplied.BinaryBindingIdentity
            ||context.RulesIdentity!=supplied.RulesIdentity||context.RevocationsIdentity!=supplied.RevocationsIdentity||!fresh.EvidenceValid||fresh.KnownRevoked))reasons.Add("Adaptive.Plan.EvidenceOrRulesChanged");
        if(!restore&&!fresh.PackageValid)reasons.Add("Adaptive.Plan.PackageInvalid");
        if(!fresh.BackupValid)reasons.Add("Adaptive.Plan.BackupInvalid");
        var mutates=plan.Actions.Any(a=>a.Selected&&a.Kind!=PlanActionKind.NoOp);
        if(mutates&&(!fresh.ProcessStopped||!fresh.SafetyLeaseAvailable))reasons.Add("Adaptive.Plan.ProcessOrConcurrentOperation");
        if(fresh.InventoryIdentity!=plan.InventoryIdentity)reasons.Add("Adaptive.Plan.InventoryChanged");
        long budget=512L*1024*1024;
        foreach(var expected in plan.WatchedFiles){
            token.ThrowIfCancellationRequested();try{
                var current=PlanFileStamp.Capture(expected.Path,ref budget,token);
                if(current!=expected||current.Reparse||current.Links>1||current.Exists&&current.FileIdentity=="Unknown")reasons.Add("Adaptive.Plan.FileChanged:"+expected.Path);
            }catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception){reasons.Add("Adaptive.Plan.PathUnsafe:"+expected.Path);}
        }
        // Source identity and evidence generation are read from the existing store/session by the
        // future trusted caller. This is NOT a cryptographic reauthentication of caller DTO flags.
        return new(reasons.Count==0,reasons.Distinct().ToImmutableArray());
    }
}

internal sealed record PlanConsent(string PlanDigest,string ContextIdentity,long Generation);
internal sealed record ShadowBackupPreparation(string PlanDigest,ImmutableArray<string> Originals,ImmutableArray<string> CreatedFiles)
{
    internal bool ActualBackupCreated=>false;
}
/// <summary>In-memory operational simulation, with no Apply/Restore delegate or filesystem writer.</summary>
internal sealed class AdaptivePlanFlow(InstallationPlan plan)
{
    internal InstallationPlan Plan {get;}=plan;
    internal PlanFlowState State {get;private set;}=PlanFlowState.Draft;
    internal PlanConsent? Consent {get;private set;}
    internal bool AuthorizesWrite=>false;
    internal string Preview(){Require(PlanFlowState.Draft);if(Plan.Readiness!=PlanReadiness.ShadowPreviewReady)throw new InvalidOperationException("Plan has unresolved requirements.");State=PlanFlowState.Previewed;return Plan.Digest;}
    internal void Confirm(string displayedDigest){Require(PlanFlowState.Previewed);if(displayedDigest!=Plan.Digest)throw new InvalidDataException("Consent is bound to another Preview.");Consent=new(Plan.Digest,Plan.Game?.Identity??"SdkStaging",Plan.Context.Context);State=PlanFlowState.Consented;}
    internal ShadowBackupPreparation PrepareBackup(){Require(PlanFlowState.Consented);State=PlanFlowState.BackupPlanned;return new(Plan.Digest,Plan.Backup.OriginalTargets,Plan.Backup.CreatedTargets);}
    internal PlanValidation Precommit(PlanFreshState fresh,CancellationToken token=default){Require(PlanFlowState.BackupPlanned);
        if(Consent?.PlanDigest!=Plan.Digest)throw new InvalidDataException("Missing bound consent.");
        var result=AdaptivePlanValidator.Fresh(Plan,fresh,token);State=result.Valid?PlanFlowState.PrecommitValidated:PlanFlowState.Stale;return result;}
    internal void SimulateExecution(){Require(PlanFlowState.PrecommitValidated);State=Plan.Operation==AdaptivePreparationOperation.Restore?PlanFlowState.WouldRestore:PlanFlowState.WouldApply;}
    internal void ObserveLegacyRecovery(BackupRestorePreview result){
        if(State is not(PlanFlowState.WouldApply or PlanFlowState.WouldRestore))throw new InvalidOperationException("No simulated dispatch.");
        // External result is an observation only, not authority. Never manufacture a successful rollback.
        if(Plan.Game is null)throw new InvalidOperationException("Staging cannot observe a game transaction.");
        var expected=Plan.Actions.Where(a=>a.Selected&&a.Kind!=PlanActionKind.NoOp).Select(a=>System.IO.Path.GetFullPath(a.TargetPath)).Order(StringComparer.OrdinalIgnoreCase);
        var actual=result.Files.Select(f=>System.IO.Path.GetFullPath(System.IO.Path.Combine(Plan.Game.Root,f.RelativeTargetPath))).Order(StringComparer.OrdinalIgnoreCase);
        if(!result.ManifestVerified||!expected.SequenceEqual(actual,StringComparer.OrdinalIgnoreCase)||result.Files.Any(f=>f.Action=="Blocked"))State=PlanFlowState.RecoveryRequired;
        else State=result.Status=="RolledBack"?PlanFlowState.RolledBack:PlanFlowState.RecoveryRequired;
    }
    private void Require(PlanFlowState state){if(State!=state)throw new InvalidOperationException("Invalid shadow plan transition.");}
}

internal sealed class PlanContextCoordinator
{
    private readonly object gate=new();private long revision;
    internal long Advance(){lock(gate)return ++revision;}
    internal bool TryPublish(long ticket,InstallationPlan plan,Action<InstallationPlan> publish){lock(gate){if(ticket!=revision||plan.Context.Context!=ticket)return false;publish(plan);return true;}}
}
