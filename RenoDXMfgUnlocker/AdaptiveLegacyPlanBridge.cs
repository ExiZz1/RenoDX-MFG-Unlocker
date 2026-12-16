using System.Collections.Immutable;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

/// <summary>Projects actual legacy Preview outputs; never calls Install/Save/Restore or grants authority.</summary>
internal static class AdaptiveLegacyPlanBridge
{
    internal static PlanInput WithStreamlinePackage(PlanInput input,VerifiedStreamlineStage stage)
    {
        var members=stage.Files.Select(f=>{var path=Path.GetFullPath(Path.Combine(stage.StagingDirectory,f.RelativePath.Replace('/',Path.DirectorySeparatorChar)));
            EvidencePolicy.SafePath(path);if(!StreamlineStagingEvidenceService.IsStrictChild(stage.StagingDirectory,path))throw new InvalidDataException("Package member escaped verified stage.");
            var architecture="Unknown";
            try{using var file=File.OpenRead(path);using var pe=new PEReader(file);architecture=pe.PEHeaders.CoffHeader.Machine.ToString();}catch(BadImageFormatException){}
            return new PlanPackageMember(f.FileName,path,f.Sha256,new FileInfo(path).Length,f.Version??"Unknown",architecture,f.FileName.Contains("license",StringComparison.OrdinalIgnoreCase));}).ToImmutableArray();
        return input with {Packages=[new(stage.Asset.Sha256??throw new InvalidDataException("Missing archive digest"),stage.Asset.DownloadUrl,
            members.Add(new("$archive",stage.ArchivePath,stage.Asset.Sha256,stage.Asset.Size,stage.Asset.ReleaseTag,"ArchiveNotExecutable",false)))]};
    }
    internal static PlanInput WithIntelPackage(PlanInput input,VerifiedIntelRuntime package)=>input with {
        Packages=[new(EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(IntelRuntimeService.Assets)),"Official pinned Intel catalog",
            IntelRuntimeService.Assets.Select(a=>new PlanPackageMember(a.Name,Path.GetFullPath(Path.Combine(package.DirectoryPath,a.Name)),a.Sha256,a.Size,a.Version,a.Version.Length==0?"Notice":"x64",a.Version.Length==0)).ToImmutableArray())]};
    internal static InstallationPlan Nvidia(PlanInput input,StreamlineComponentPlan legacy,IReadOnlyDictionary<string,(PlanOwnership State,string Evidence)>? owners=null,CancellationToken token=default)
    {
        if(input.Operation is not(AdaptivePreparationOperation.NvidiaExistingUpdate or AdaptivePreparationOperation.HostedInstall))throw new InvalidDataException("Wrong legacy route.");
        input=input with {Evidence=input.Evidence.Add(new("LegacyPreviewContext",EvidencePolicy.Id(Encoding.UTF8.GetBytes(legacy.ContextFingerprint??"Unspecified")),input.Operation.ToString()))};
        return Rows(input,legacy.Entries,legacy.SelectedBlocked==0&&legacy.SelectedNeedsReview==0&&(legacy.CanInstall||!legacy.Entries.Any(e=>e.IsSelected&&e.Action!="No change")),owners,token);
    }
    internal static InstallationPlan Intel(PlanInput input,IntelInstallPlan legacy,IReadOnlyDictionary<string,(PlanOwnership State,string Evidence)>? owners=null,CancellationToken token=default)
    {
        if(input.Operation!=AdaptivePreparationOperation.IntelRuntimeUpdate||!Same(RequireGame(input).Root,legacy.Root)||!Same(RequireGame(input).RuntimeExecutable,legacy.Executable))throw new InvalidDataException("Intel target differs.");
        input=input with {Inventory=input.Inventory! with {Game=RequireGame(input) with {SelectedApi=legacy.Integration==IntelIntegration.D3D12?ReShadeGraphicsApi.Direct3D12:ReShadeGraphicsApi.Vulkan}}};
        if(legacy.StandaloneBinding is { } binding)
            input=input with {WatchedHostPath=legacy.HostPath, Binding=binding, Addon=binding.Artifact,
                Dimensions=input.Dimensions with {BinaryProvenance=ProvenanceState.OfficialReleaseBound}};
        return Rows(input with {Evidence=input.Evidence.Add(new("LegacyPreviewContext",EvidencePolicy.Id(Encoding.UTF8.GetBytes(legacy.ContextHash)),"IntelRuntime"))},legacy.Entries,true,owners,token);
    }
    private static InstallationPlan Rows(PlanInput input,IReadOnlyList<StreamlineComponentPlanEntry> rows,bool legacyReady,IReadOnlyDictionary<string,(PlanOwnership State,string Evidence)>? owners,CancellationToken token)
    {
        if(rows.Count>AdaptiveInstallationPlanner.MaximumActions)throw new InvalidDataException("Legacy row limit.");
        var actions=rows.Select(row=>{
            var owner=owners?.GetValueOrDefault(row.TargetPath).State??PlanOwnership.Unknown;
            var kind=row.Action switch {"No change"=>PlanActionKind.NoOp,"New file"=>PlanActionKind.Create,"Replace existing"=>PlanActionKind.Replace,_=>PlanActionKind.Blocked};
            if(!row.IsSelected)kind=PlanActionKind.NoOp;
            var after=kind==PlanActionKind.NoOp?row.ExistingSha256:string.IsNullOrEmpty(row.Sha256)?null:row.Sha256;
            var role=input.Operation==AdaptivePreparationOperation.HostedInstall?PlanDestinationRole.HostedDirectory:
                Same(Path.GetDirectoryName(row.TargetPath)!,Path.Combine(RequireGame(input).RuntimeDirectory,"_storage_"))?PlanDestinationRole.ExistingIntelStorage:PlanDestinationRole.RuntimeDirectory;
            return new PlanAction(Path.GetFullPath(row.TargetPath),role,kind,kind is PlanActionKind.NoOp or PlanActionKind.Blocked?null:row.SourcePath,row.ExistingSha256,after,
                row.IsSelected&&kind!=PlanActionKind.NoOp,owner,kind==PlanActionKind.Blocked?"Adaptive.Plan.LegacyRowBlocked":"Adaptive.Plan.LegacyProjection");
        }).ToArray();
        var plan=AdaptiveInstallationPlanner.Compile(input,actions,owners:owners,token:token);
        return legacyReady?plan:plan with {Reasons=plan.Reasons.Add("Adaptive.Plan.LegacyPreviewNotReady")};
    }
    internal static InstallationPlan Settings(PlanInput input,MfgUnlockSettingsService writer,MfgUnlockSettingsSnapshot snapshot,IReadOnlyDictionary<string,string> changes,CancellationToken token=default)
    {
        if(input.Operation!=AdaptivePreparationOperation.SettingsSave||!Same(snapshot.AllowedRoot,RequireGame(input).Root)||changes.Count>256)throw new InvalidDataException("Wrong settings scope.");
        input=input with {Evidence=input.Evidence.Add(new("SettingsCatalog",snapshot.CatalogIdentity,snapshot.ConfigPath))};
        var descriptors=changes.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(pair=>{
            var state=snapshot.Settings.SingleOrDefault(s=>s.Definition.EditId.Equals(pair.Key,StringComparison.OrdinalIgnoreCase));
            if(state is null)return new PlanSetting(Path.GetFileName(snapshot.ConfigPath),"Unknown",pair.Key,"Unknown",null,[],null,null,[],pair.Value,false,["Adaptive.Plan.UnknownSetting"],false);
            var d=state.Definition;var e=d.CatalogEntry;var valid=state.IsValid&&writer.CanEdit(d,snapshot.Settings,changes);
            return new PlanSetting(Path.GetFileName(snapshot.ConfigPath),writer.SectionFor(d),d.Key,e?.Type??"Enum",d.DefaultValue,d.Choices.Select(c=>c.Value).ToImmutableArray(),
                e?.Minimum,e?.Maximum,(e?.Requires??[]).Select(r=>r.Key+"="+r.Value).ToImmutableArray(),pair.Value,valid,valid?[]:["Adaptive.Plan.SettingDependencyOrTypeUnknown"],d.RequiresRestart);
        }).ToImmutableArray();
        if(descriptors.Any(d=>!d.Editable))return AdaptiveInstallationPlanner.Compile(input,[],descriptors,token:token);
        // The existing writer alone constructs bytes and validates ranges, catalog identity, comments,
        // encoding, duplicated keys, dependencies and current-file conflict. No alternate INI writer.
        var bytes=writer.CreateUpdatedBytes(snapshot,changes);var after=MfgUnlockSettingsService.GetSha256(bytes);
        var before=snapshot.ConfigExists?snapshot.ContentSha256:null;
        var action=new PlanAction(snapshot.ConfigPath,PlanDestinationRole.SettingsConfiguration,AdaptiveInstallationPlanner.HashEquals(before,after)?PlanActionKind.NoOp:PlanActionKind.IniPatch,
            null,before,after,true,PlanOwnership.ExplicitLegacyMaintenance,"Adaptive.Plan.ExistingIniWriter");
        return AdaptiveInstallationPlanner.Compile(input,[action],descriptors,token:token);
    }
    internal static InstallationPlan Restore(PlanInput input,BackupRestoreService service,string transactionId,CancellationToken token=default)
    {
        if(input.Operation!=AdaptivePreparationOperation.Restore)throw new InvalidDataException("Wrong restore route.");
        var preview=service.PreviewRestore(RequireGame(input).Root,transactionId,token);var identity=RestoreIdentity(preview);
        var actions=preview.Files.Select(row=>{
            var path=Path.GetFullPath(Path.Combine(RequireGame(input).Root,row.RelativeTargetPath));long budget=512L*1024*1024;var before=PlanFileStamp.Capture(path,ref budget,token);
            var kind=row.Action switch {"Restore original"=>PlanActionKind.RestoreOriginal,"Remove transaction file"=>PlanActionKind.RemoveTransactionFile,"Already restored" or "Already absent"=>PlanActionKind.NoOp,_=>PlanActionKind.Blocked};
            return new PlanAction(path,PlanDestinationRole.AuthenticatedRestore,kind,null,before.Sha256,kind==PlanActionKind.NoOp?before.Sha256:null,kind is PlanActionKind.RestoreOriginal or PlanActionKind.RemoveTransactionFile,
                PlanOwnership.AuthenticatedTransaction,"Adaptive.Plan.ExistingHmacRestore");
        }).ToArray();
        var plan=AdaptiveInstallationPlanner.Compile(input,actions,backup:new(transactionId,identity,[],[]),token:token);
        return preview.ManifestVerified&&preview.Files.All(f=>f.Action!="Blocked")?plan:plan with {Reasons=plan.Reasons.Add("Adaptive.Plan.RestoreManifestOrConflictInvalid")};
    }
    internal static PlanValidation RevalidateRestore(InstallationPlan plan,BackupRestoreService service,CancellationToken token=default)
    {
        if(plan.Operation!=AdaptivePreparationOperation.Restore||plan.Backup.TransactionId is null)throw new InvalidDataException("Missing bound restore identity.");
        try{var fresh=service.PreviewRestore((plan.Game??throw new InvalidDataException("Missing game context")).Root,plan.Backup.TransactionId,token);return new(fresh.ManifestVerified&&RestoreIdentity(fresh)==plan.Backup.RestorePreviewIdentity,[]);}
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or JsonException){return new(false,["Adaptive.Plan.RestoreEvidenceChanged"]);}
    }
    internal static string RestoreIdentity(BackupRestorePreview p)=>EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{p.TransactionId,p.Status,p.ManifestVerified,p.CanRestore,Files=p.Files.OrderBy(f=>f.RelativeTargetPath,StringComparer.OrdinalIgnoreCase)}));
    internal static PlanValidation RevalidateSettings(InstallationPlan plan,MfgUnlockSettingsService writer,MfgUnlockSettingsSnapshot snapshot,IReadOnlyDictionary<string,string> edits)
    {
        if(plan.Operation!=AdaptivePreparationOperation.SettingsSave)throw new InvalidDataException("Wrong writer route.");
        try{
            var bytes=writer.CreateUpdatedBytes(snapshot,edits);
            var matches=plan.Actions.Length==1&&Same(snapshot.ConfigPath,plan.Actions[0].TargetPath)&&AdaptiveInstallationPlanner.HashEquals(MfgUnlockSettingsService.GetSha256(bytes),plan.Actions[0].AfterSha256)
                &&plan.Evidence.Any(e=>e.Kind=="SettingsCatalog"&&e.Identity==writer.Catalog.Identity&&Same(e.Scope,snapshot.ConfigPath));
            return new(matches,matches?[]:["Adaptive.Plan.SettingsIntentChanged"]);
        }catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException){return new(false,["Adaptive.Plan.SettingsValidationChanged"]);}
    }
    internal static ImmutableArray<string> CompareRows(InstallationPlan plan,IReadOnlyList<StreamlineComponentPlanEntry> legacy)
    {
        var differences=new List<string>();
        foreach(var row in legacy.Where(r=>r.IsSelected||r.Action=="No change")){
            var a=plan.Actions.SingleOrDefault(a=>Same(a.TargetPath,row.TargetPath));
            var expected=row.Action switch {"No change"=>PlanActionKind.NoOp,"New file"=>PlanActionKind.Create,"Replace existing"=>PlanActionKind.Replace,_=>PlanActionKind.Blocked};
            if(a is null||a.Kind!=expected||!AdaptiveInstallationPlanner.HashEquals(a.BeforeSha256,row.ExistingSha256)||!AdaptiveInstallationPlanner.HashEquals(a.AfterSha256,row.Sha256))differences.Add("Adaptive.Plan.LegacyActionDifference:"+row.FileName);
        }
        if(plan.Conflicts.Any(c=>c.BlocksOperation))differences.Add("Adaptive.Plan.AdditionalOwnershipOrConflictGate");
        if(plan.Requirements.Any(r=>r.State!=EvidenceSatisfaction.Satisfied))differences.Add("Adaptive.Plan.AdditionalEvidenceGate");
        return differences.ToImmutableArray();
    }
    private static GameContext RequireGame(PlanInput input)=>input.Inventory?.Game??throw new InvalidDataException("A legacy game route requires GameContext.");
    private static bool Same(string a,string b)=>Path.GetFullPath(a).Equals(Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
}
