using System.Collections.Immutable;
using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal enum PlanDestinationRole { RuntimeDirectory, ExistingIntelStorage, HostedDirectory, SettingsConfiguration, AuthenticatedRestore, StandaloneProxy }
internal enum PlanActionKind { NoOp, Create, Replace, IniPatch, RestoreOriginal, RemoveTransactionFile, Blocked }
internal enum PlanOwnership { Unknown, GameOwnedObserved, AuthenticatedTransaction, ExplicitLegacyMaintenance }
internal enum PlanReadiness { NeedsEvidence, NeedsReview, Conflict, ShadowPreviewReady }
internal enum PlanFlowState { Draft, Previewed, Consented, BackupPlanned, PrecommitValidated, WouldApply, WouldRestore, Stale, RolledBack, RecoveryRequired }
internal sealed record PlanEpoch(long Context,long Inventory,long Evidence,long Rules,string SourceIdentity,string BinaryBindingIdentity,string RulesIdentity,string RevocationsIdentity);
internal sealed record PlanDimensions(SourceCompatibility Source,ProvenanceState BinaryProvenance,EvidenceSatisfaction BuildVariant,
    EvidenceSatisfaction PackageIntegrity,EvidenceSatisfaction RuntimePrerequisites,EvidenceSatisfaction OperationSafety,RuntimeActivity Runtime);
internal sealed record PlanRequirement(PreparationEvidence Kind,EvidenceSatisfaction State,ImmutableArray<AdaptiveEvidenceReference> Evidence);
internal sealed record PlanPackageMember(string Name,string SourcePath,string Sha256,long Size,string Version,string Architecture,bool License);
internal sealed record PlanPackage(string Identity,string OfficialSource,ImmutableArray<PlanPackageMember> Members);
internal sealed record PlanCopy(FileObservation Observation,PlanOwnership Ownership,string OwnershipEvidence);
internal sealed record PlanAction(string TargetPath,PlanDestinationRole Role,PlanActionKind Kind,string? SourcePath,string? BeforeSha256,
    string? AfterSha256,bool Selected,PlanOwnership Ownership,string ReasonId);
internal sealed record PlanSetting(string File,string Section,string Key,string Type,string? Default,ImmutableArray<string> Values,
    decimal? Minimum,decimal? Maximum,ImmutableArray<string> Dependencies,string? ProposedValue,bool Editable,ImmutableArray<string> Reasons,bool Restart);
internal sealed record PlanBackup(string? TransactionId,string? RestorePreviewIdentity,ImmutableArray<string> OriginalTargets,ImmutableArray<string> CreatedTargets);
internal sealed record PlanConflict(string CopyPath,string? OtherCopyPath,string ReasonId,bool BlocksOperation);

// Everything retained here is immutable. No byte[] payload, mutable snapshot or executable delegate.
internal sealed record InstallationPlan(string Epoch,AdaptivePreparationOperation Operation,GameContext? Game,PlanEpoch Context,
    PlanDimensions Dimensions,ArtifactIdentity? Addon,ReleaseBinding? ReleaseBinding,ImmutableArray<AdaptiveEvidenceReference> Evidence,
    ImmutableArray<PlanRequirement> Requirements,ImmutableArray<PlanPackage> Packages,ImmutableArray<PlanCopy> Copies,
    ImmutableArray<PlanAction> Actions,ImmutableArray<PlanSetting> Settings,PlanBackup Backup,
    ImmutableArray<PlanFileStamp> WatchedFiles,ImmutableArray<PlanConflict> Conflicts,ImmutableArray<string> Reasons,string InventoryIdentity)
{
    internal string Digest=>EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new {Plan=this with { },GraphicsApi=Game?.SelectedApi}));
    internal bool AuthorizesWrite=>false;
    internal OperationPermission InstallationEligibility=>OperationPermission.NotEvaluated;
    internal PlanReadiness Readiness=>Conflicts.Any(c=>c.BlocksOperation)||Requirements.Any(r=>r.State==EvidenceSatisfaction.Unsatisfied)?PlanReadiness.Conflict:
        Reasons.Length>0||Actions.Any(a=>a.Kind==PlanActionKind.Blocked)?PlanReadiness.NeedsReview:
        Requirements.Any(r=>r.State!=EvidenceSatisfaction.Satisfied)?PlanReadiness.NeedsEvidence:PlanReadiness.ShadowPreviewReady;
}

internal sealed record PlanInput(AdaptivePreparationOperation Operation,GameFileInventory? Inventory,PlanEpoch Context,PlanDimensions Dimensions,
    ArtifactIdentity? Addon,ReleaseBinding? Binding,ImmutableArray<AdaptiveEvidenceReference> Evidence,ImmutableArray<PlanRequirement> Requirements,
    ImmutableArray<PlanPackage> Packages)
{
    internal string? WatchedHostPath { get; init; }
}

/// <summary>Immutable intent compiler. Not an installer and never a filesystem capability.</summary>
internal static class AdaptiveInstallationPlanner
{
    internal const string Epoch="shadow-installation-plan-v1";
    internal const int MaximumActions=128,MaximumSettings=256;
    internal static string InventoryIdentity(IEnumerable<PlanCopy> copies)=>EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(copies.OrderBy(c=>c.Observation.Path,StringComparer.OrdinalIgnoreCase).ToArray()));
    internal static InstallationPlan Compile(PlanInput input,IEnumerable<PlanAction> proposed,IEnumerable<PlanSetting>? settings=null,
        IReadOnlyDictionary<string,(PlanOwnership State,string Evidence)>? owners=null,PlanBackup? backup=null,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(!Enum.IsDefined(input.Operation)||!Enum.IsDefined(input.Dimensions.Source)||!Enum.IsDefined(input.Dimensions.BinaryProvenance)||!Enum.IsDefined(input.Dimensions.BuildVariant)
            ||!Enum.IsDefined(input.Dimensions.PackageIntegrity)||!Enum.IsDefined(input.Dimensions.RuntimePrerequisites)||!Enum.IsDefined(input.Dimensions.OperationSafety)||!Enum.IsDefined(input.Dimensions.Runtime)
            ||input.Requirements.IsDefault||input.Requirements.Length>64||input.Evidence.IsDefault||input.Evidence.Length>128||input.Packages.IsDefault||input.Packages.Length>16
            ||input.Requirements.Any(r=>!Enum.IsDefined(r.Kind)||!Enum.IsDefined(r.State)||r.Evidence.IsDefault||r.Evidence.Length>128)
            ||input.Packages.Any(p=>!EvidencePolicy.Hash(p.Identity)||p.Members.IsDefault||p.Members.Length is <1 or >128||p.Members.Any(m=>!EvidencePolicy.Hash(m.Sha256)||m.Size<0)))throw new InvalidDataException("Invalid plan evidence/package schema.");
        if(input.Operation==AdaptivePreparationOperation.SdkPrepare&&input.Inventory is null)return CompileSdk(input,proposed,token);
        if(input.Inventory is null)throw new InvalidDataException("A game operation requires an observed GameContext.");
        if(!Enum.IsDefined(input.Operation)||input.Requirements.IsDefault||input.Evidence.IsDefault||input.Packages.IsDefault
            ||input.Requirements.Length>64||input.Evidence.Length>128||input.Packages.Length>16||input.Inventory.Files.Count>UnifiedGameInventory.MaximumFiles
            ||new[]{input.Context.Context,input.Context.Inventory,input.Context.Evidence,input.Context.Rules}.Any(n=>n<0))throw new InvalidDataException("Invalid plan limits.");
        var game=input.Inventory.Game;var actions=proposed.Take(MaximumActions+1).Select(a=>a with {TargetPath=Path.GetFullPath(a.TargetPath),SourcePath=a.SourcePath is null?null:Path.GetFullPath(a.SourcePath)}).OrderBy(a=>a.TargetPath,StringComparer.OrdinalIgnoreCase).ToImmutableArray();
        var entries=(settings??[]).Take(MaximumSettings+1).OrderBy(s=>s.File+"|"+s.Section+"|"+s.Key,StringComparer.Ordinal).ToImmutableArray();
        if(actions.Length>MaximumActions||entries.Length>MaximumSettings||actions.Select(a=>Path.GetFullPath(a.TargetPath)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=actions.Length
            ||input.Requirements.Select(r=>r.Kind).Distinct().Count()!=input.Requirements.Length)throw new InvalidDataException("Duplicate or excessive plan entries.");
        if(input.Requirements.Any(r=>!Enum.IsDefined(r.Kind)||!Enum.IsDefined(r.State)||r.Evidence.IsDefault||r.Evidence.Length>128))throw new InvalidDataException("Invalid requirement.");
        var required=AdaptiveOperationRequirements.Profiles.Single(p=>p.Operation==input.Operation).Required;
        var requirements=required.Select(kind=>input.Requirements.SingleOrDefault(r=>r.Kind==kind)??new(kind,EvidenceSatisfaction.Unknown,[]))
            .Concat(input.Requirements.Where(r=>!required.Contains(r.Kind))).OrderBy(r=>r.Kind).ToImmutableArray();
        requirements=requirements.Select(r=>r.State==EvidenceSatisfaction.Satisfied&&r.Evidence.Length==0?r with {State=EvidenceSatisfaction.Unknown}:r).ToImmutableArray();
        if(input.Operation==AdaptivePreparationOperation.HostedInstall){
            requirements=requirements.Select(r=>r.Kind switch {
                PreparationEvidence.HostedSourceContract when input.Dimensions.Source is not(SourceCompatibility.AutomaticallySupported or SourceCompatibility.ReviewedSupported)=>r with {State=EvidenceSatisfaction.Unknown},
                PreparationEvidence.SupportedBuildVariant when input.Dimensions.BuildVariant!=EvidenceSatisfaction.Satisfied=>r with {State=input.Dimensions.BuildVariant},
                PreparationEvidence.RuntimePrerequisites when input.Dimensions.RuntimePrerequisites!=EvidenceSatisfaction.Satisfied=>r with {State=input.Dimensions.RuntimePrerequisites},
                _=>r}).ToImmutableArray();
        }
        requirements=requirements.Select(r=>r.Kind==PreparationEvidence.PackageIntegrity&&input.Dimensions.PackageIntegrity!=EvidenceSatisfaction.Satisfied?r with {State=input.Dimensions.PackageIntegrity}:r).ToImmutableArray();
        requirements=requirements.Select(r=>r.Kind==PreparationEvidence.BinaryProvenance&&input.Dimensions.BinaryProvenance!=ProvenanceState.OfficialReleaseBound?r with {State=EvidenceSatisfaction.Unknown}:r).ToImmutableArray();
        // Restore retains its own manifest/target gates, not new source/rule/package authority.
        var context=input.Operation==AdaptivePreparationOperation.Restore?input.Context with {Evidence=0,Rules=0,SourceIdentity="NotRequiredForRestore",BinaryBindingIdentity="NotRequiredForRestore",RulesIdentity="NotRequiredForRestore",RevocationsIdentity="NotRequiredForRestore"}:input.Context;
        var copies=input.Inventory.Files.Select(f=>{
            if(owners is not null&&owners.TryGetValue(f.Path,out var o))return new PlanCopy(f,o.State,o.Evidence);
            return new PlanCopy(f,PlanOwnership.Unknown,"NoOwnershipProof");
        }).OrderBy(c=>c.Observation.Path,StringComparer.OrdinalIgnoreCase).ToImmutableArray();
        var reasons=new List<string>();var conflicts=new List<PlanConflict>();
        if(!input.Inventory.Complete)reasons.Add("Adaptive.Plan.InventoryIncomplete");
        if(actions.Any(a=>a.Selected&&a.Kind!=PlanActionKind.NoOp)&&input.Dimensions.OperationSafety!=EvidenceSatisfaction.Satisfied)reasons.Add("Adaptive.Plan.OperationSafetyUnknown");
        foreach(var a in actions){
            token.ThrowIfCancellationRequested();ValidateDestination(game,input.Operation,a);
            if(a.BeforeSha256 is not null&&!EvidencePolicy.Hash(a.BeforeSha256)||a.AfterSha256 is not null&&!EvidencePolicy.Hash(a.AfterSha256))throw new InvalidDataException("Invalid action hash.");
            if(!a.Selected&&a.Kind is not(PlanActionKind.NoOp or PlanActionKind.Blocked))throw new InvalidDataException("An unselected row cannot become a write.");
            if(a.Kind==PlanActionKind.NoOp&&!HashEquals(a.BeforeSha256,a.AfterSha256))throw new InvalidDataException("NoOp hashes differ.");
            if(a.Selected&&a.Kind is PlanActionKind.Replace&&a.Ownership==PlanOwnership.Unknown)conflicts.Add(new(a.TargetPath,null,"Adaptive.Plan.UnknownOwnership",true));
            if(a.Kind==PlanActionKind.Create&&a.BeforeSha256 is not null||a.Kind is PlanActionKind.Replace or PlanActionKind.IniPatch&&a.AfterSha256 is null)throw new InvalidDataException("Incomplete action identity.");
        }
        var streamCopies=copies.Where(c=>c.Observation.Name.StartsWith("sl.",StringComparison.OrdinalIgnoreCase)&&c.Observation.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)
            &&(c.Observation.Role&ObservedFileRole.BackupCandidate)==0).ToArray();
        foreach(var group in streamCopies.GroupBy(c=>c.Observation.Name,StringComparer.OrdinalIgnoreCase)){
            var values=group.ToArray();for(var i=1;i<values.Length;i++)conflicts.Add(new(values[0].Observation.Path,values[i].Observation.Path,
                "Adaptive.Plan.DuplicateIsNotInterchangeable",input.Operation==AdaptivePreparationOperation.HostedInstall));
        }
        if(input.Operation==AdaptivePreparationOperation.HostedInstall)foreach(var c in streamCopies.Where(c=>(c.Observation.Role&ObservedFileRole.HostedCandidate)==0))
            conflicts.Add(new(c.Observation.Path,null,"Adaptive.Plan.GameOwnedOrUnknownStreamline",true));
        foreach(var s in entries.Where(s=>s.ProposedValue is not null&&!s.Editable))reasons.Add("Adaptive.Plan.SettingReadOnly:"+s.Key);
        var watch=actions.Select(a=>a.TargetPath).Append(game.RuntimeExecutable)
            .Concat(input.WatchedHostPath is { } host ? [host] : [])
            .Concat(input.Operation==AdaptivePreparationOperation.Restore?[]:copies.Where(c=>(c.Observation.Role&ObservedFileRole.Addon)!=0).Select(c=>c.Observation.Path))
            .Concat(actions.Where(a=>a.SourcePath is not null&&a.Kind!=PlanActionKind.NoOp).Select(a=>a.SourcePath!))
            .Concat(input.Operation==AdaptivePreparationOperation.Restore?[]:input.Packages.SelectMany(p=>p.Members).Select(m=>m.SourcePath)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if(watch.Length>512)throw new InvalidDataException("Too many watched resources.");long budget=512L*1024*1024;
        var stamps=watch.Select(path=>PlanFileStamp.Capture(path,ref budget,token)).ToImmutableArray();
        foreach(var stamp in stamps)if(stamp.Reparse||stamp.Links>1||stamp.Exists&&stamp.FileIdentity=="Unknown")reasons.Add("Adaptive.Plan.UnsafeFileIdentity:"+stamp.Path);
        foreach(var a in actions){var current=stamps.Single(s=>s.Path.Equals(a.TargetPath,StringComparison.OrdinalIgnoreCase));if(!HashEquals(current.Sha256,a.BeforeSha256))reasons.Add("Adaptive.Plan.TargetChanged:"+a.TargetPath);
            if(a.SourcePath is not null&&a.Kind!=PlanActionKind.NoOp&&!HashEquals(stamps.Single(s=>s.Path.Equals(a.SourcePath,StringComparison.OrdinalIgnoreCase)).Sha256,a.AfterSha256))reasons.Add("Adaptive.Plan.SourceChanged:"+a.TargetPath);}
        foreach(var p in input.Packages){if(!EvidencePolicy.Hash(p.Identity)||p.Members.IsDefault||p.Members.Length>128)throw new InvalidDataException("Invalid package description.");
            foreach(var m in p.Members){var s=stamps.Single(x=>x.Path.Equals(m.SourcePath,StringComparison.OrdinalIgnoreCase));if(!HashEquals(s.Sha256,m.Sha256)||s.Size!=m.Size)reasons.Add("Adaptive.Plan.PackageChanged:"+m.Name);}}
        var planBackup=backup??new(null,null,actions.Where(a=>a.Selected&&a.BeforeSha256 is not null&&a.Kind!=PlanActionKind.NoOp).Select(a=>a.TargetPath).ToImmutableArray(),actions.Where(a=>a.Selected&&a.Kind==PlanActionKind.Create).Select(a=>a.TargetPath).ToImmutableArray());
        return new(Epoch,input.Operation,game,context,input.Dimensions,input.Addon,input.Binding,input.Evidence.OrderBy(e=>e.Kind+e.Scope+e.Identity,StringComparer.Ordinal).ToImmutableArray(),requirements,
            input.Packages.OrderBy(p=>p.Identity,StringComparer.Ordinal).Select(p=>p with {Members=p.Members.OrderBy(m=>m.SourcePath,StringComparer.OrdinalIgnoreCase).ToImmutableArray()}).ToImmutableArray(),copies,actions,entries,planBackup,stamps,
            conflicts.ToImmutableArray(),reasons.Distinct().Order(StringComparer.Ordinal).ToImmutableArray(),InventoryIdentity(copies));
    }
    private static InstallationPlan CompileSdk(PlanInput input,IEnumerable<PlanAction> actions,CancellationToken token)
    {
        if(actions.Any()||input.Packages.IsDefault||input.Packages.Length is <1 or >16||input.Requirements.IsDefault||input.Evidence.IsDefault)throw new InvalidDataException("Staging cannot describe game writes.");
        var required=AdaptiveOperationRequirements.Profiles.Single(p=>p.Operation==input.Operation).Required;
        if(input.Requirements.Select(r=>r.Kind).Distinct().Count()!=input.Requirements.Length)throw new InvalidDataException("Duplicate staging requirements.");
        var requirements=required.Select(k=>input.Requirements.SingleOrDefault(r=>r.Kind==k)??new(k,EvidenceSatisfaction.Unknown,[])).Select(r=>r.State==EvidenceSatisfaction.Satisfied&&r.Evidence.Length==0?r with {State=EvidenceSatisfaction.Unknown}:r).ToImmutableArray();
        var members=input.Packages.SelectMany(p=>p.Members).ToArray();if(members.Length>128)throw new InvalidDataException("Staging limit.");long budget=512L*1024*1024;
        var stamps=members.Select(m=>m.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(p=>PlanFileStamp.Capture(p,ref budget,token)).ToImmutableArray();
        var reasons=new List<string>();foreach(var m in members){var f=stamps.Single(f=>f.Path.Equals(Path.GetFullPath(m.SourcePath),StringComparison.OrdinalIgnoreCase));if(!HashEquals(f.Sha256,m.Sha256)||f.Size!=m.Size||f.Reparse||f.Links>1||f.FileIdentity=="Unknown")reasons.Add("Adaptive.Plan.PackageChanged:"+m.Name);}
        return new(Epoch,input.Operation,null,input.Context,input.Dimensions,null,null,input.Evidence,requirements,input.Packages.OrderBy(p=>p.Identity,StringComparer.Ordinal).Select(p=>p with {Members=p.Members.OrderBy(m=>m.SourcePath,StringComparer.OrdinalIgnoreCase).ToImmutableArray()}).ToImmutableArray(),[],[],[],new(null,null,[],[]),stamps,[],reasons.ToImmutableArray(),InventoryIdentity([]));
    }
    internal static bool HashEquals(string? a,string? b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    internal static void ValidateDestination(GameContext game,AdaptivePreparationOperation operation,PlanAction action)
    {
        if(!Enum.IsDefined(action.Role)||!Enum.IsDefined(action.Kind)||!Enum.IsDefined(action.Ownership))throw new InvalidDataException("Unknown destination/action role.");
        var path=Path.GetFullPath(action.TargetPath);EvidencePolicy.SafePath(path);
        if(!StreamlineStagingEvidenceService.IsStrictChild(game.Root,path))throw new InvalidDataException("Plan target escaped root.");
        var parent=Path.GetDirectoryName(path)!;var name=Path.GetFileName(path);
        bool Same(string a,string b)=>a.Equals(b,StringComparison.OrdinalIgnoreCase);
        var valid=action.Role switch {
            PlanDestinationRole.RuntimeDirectory=>operation is AdaptivePreparationOperation.NvidiaExistingUpdate or AdaptivePreparationOperation.IntelRuntimeUpdate&&Same(parent,game.RuntimeDirectory),
            PlanDestinationRole.ExistingIntelStorage=>operation==AdaptivePreparationOperation.IntelRuntimeUpdate&&Same(parent,Path.Combine(game.RuntimeDirectory,"_storage_"))&&IntelRuntimeService.Assets.Take(2).All(a=>File.Exists(Path.Combine(parent,a.Name))),
            PlanDestinationRole.HostedDirectory=>operation==AdaptivePreparationOperation.HostedInstall&&Same(parent,Path.Combine(game.RuntimeDirectory,HostedStreamlineInstaller.Folder)),
            PlanDestinationRole.SettingsConfiguration=>operation is AdaptivePreparationOperation.SettingsSave or AdaptivePreparationOperation.SettingsPreview&&Same(parent,game.RuntimeDirectory)&&name is "ReShade.ini" or "MFGAdaUnlock.ini",
            PlanDestinationRole.AuthenticatedRestore=>operation==AdaptivePreparationOperation.Restore,
            PlanDestinationRole.StandaloneProxy=>operation==AdaptivePreparationOperation.StandaloneInstall&&Same(parent,game.RuntimeDirectory)&&StandalonePlan.IsSlot(name)&&action.Kind is PlanActionKind.Create or PlanActionKind.Replace,
            _=>false};
        if(!valid)throw new InvalidDataException("Destination role is outside the compiled route.");
        if(action.Kind==PlanActionKind.RemoveTransactionFile&&action.Role!=PlanDestinationRole.AuthenticatedRestore)throw new InvalidDataException("Only authenticated Restore can describe removal.");
    }
}
