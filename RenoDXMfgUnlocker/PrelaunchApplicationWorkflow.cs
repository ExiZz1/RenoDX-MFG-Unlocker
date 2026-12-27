using System.Collections.Immutable;
using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record SettingsPlanEdit(MfgUnlockSettingsService Writer,MfgUnlockSettingsSnapshot Snapshot,ImmutableDictionary<string,string> Changes);
// Additive trusted-code constraint: it can refuse an already-authorized operation, never authorize
// metadata or replace any existing catalog, writer, process, path, consent or transaction check.
internal interface IPrelaunchAdditionalConstraint
{
    string Identity {get;}
    void Validate(PrelaunchTicket ticket,ImmutableArray<SettingsPlanEdit> edits);
}
internal sealed class PrelaunchTicket(long generation,GameContext game,CancellationToken token)
{
    internal long Generation {get;}=generation;
    internal GameContext Game {get;}=game;
    internal CancellationToken Token {get;}=token;
}
internal sealed class PreparedSettingsSave
{
    private int submitted;
    internal void SubmitOnce(){if(Interlocked.Exchange(ref submitted,1)!=0)throw new InvalidDataException("Adaptive6.Stale");}
    internal PrelaunchTicket Ticket {get;}
    internal ImmutableArray<InstallationPlan> Plans {get;}
    internal ImmutableArray<SettingsPlanEdit> Edits {get;}
    internal string AuthorityIdentity {get;}
    internal string Digest {get;}
    internal string? ConsentedDigest {get;private set;}
    internal IPrelaunchAdditionalConstraint? AdditionalConstraint {get;}
    internal string? AdditionalConstraintIdentity {get;}
    internal PreparedSettingsSave(PrelaunchTicket ticket,ImmutableArray<InstallationPlan> plans,ImmutableArray<SettingsPlanEdit> edits,string authority,IPrelaunchAdditionalConstraint? constraint=null)
    {Ticket=ticket;Plans=plans;Edits=edits;AuthorityIdentity=authority;AdditionalConstraint=constraint;AdditionalConstraintIdentity=constraint?.Identity;
        Digest=constraint is null?EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(plans.Select(p=>p.Digest).ToArray())):
            EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new{Plans=plans.Select(p=>p.Digest).ToArray(),Constraint=AdditionalConstraintIdentity}));}
    internal void Confirm(string displayedDigest){if(displayedDigest!=Digest)throw new InvalidDataException("Adaptive6.Stale");ConsentedDigest=displayedDigest;}
    internal bool AdaptiveWriteAuthority=>false;
}

/// <summary>Application bridge for already-authorized settings. No arbitrary Satisfied/Official DTO input.
/// Writer/catalog/approval stores and filesystem observations form the authority; plans remain descriptive.</summary>
internal sealed class PrelaunchApplicationWorkflow(MfgSettingsCatalogStore catalogs,MfgUpstreamSettingsStore approvals,AdaptiveEvidenceStore evidence,Func<string,bool> running)
{
    private readonly object gate=new();private long generation;private CancellationTokenSource? pending;private PrelaunchTicket? current;
    private string? analyzedSourceIdentity;private UpstreamSettingsAnalysis? analyzedSource;
    internal int DeclarationAnalyses {get;private set;}
    internal void Invalidate(){lock(gate){generation++;pending?.Cancel();pending?.Dispose();pending=null;current=null;}}
    internal PrelaunchTicket Context(GameContext game)
    {
        lock(gate){if(current is {} c&&c.Game==game&&!c.Token.IsCancellationRequested)return c;
            pending?.Cancel();pending?.Dispose();pending=new();return current=new(++generation,game,pending.Token);}
    }
    internal bool IsCurrent(PrelaunchTicket ticket){lock(gate)return ReferenceEquals(ticket,current)&&!ticket.Token.IsCancellationRequested;}
    private void Require(PrelaunchTicket ticket){ticket.Token.ThrowIfCancellationRequested();if(!IsCurrent(ticket))throw new IOException("Adaptive6.Stale");}
    private MfgDynamicSettingsCatalog Baseline()
    {
        var loaded=catalogs.Load();var reviewed=MfgDynamicSettingsCatalog.ReviewedFallback();
        if(loaded.Revision<reviewed.Revision)return reviewed;
        if(loaded.Revision==reviewed.Revision&&loaded.Identity!=reviewed.Identity)throw new InvalidDataException("Adaptive6.AuthorityChanged");return loaded;
    }
    private (MfgDynamicSettingsCatalog Catalog,string Identity) SourceCatalog(string version,MfgDynamicSettingsCatalog baseline,CancellationToken token)
    {
        var source=approvals.LoadForVersion(version)??throw new InvalidDataException("Adaptive6.SourceApprovalMissing");
        if(!MfgSettingsCapabilityCatalog.TryStableVersion(source.Tag,out var tag)||!MfgSettingsCapabilityCatalog.TryStableVersion(version,out var installed)||tag!=installed
            ||source.ApprovalContract is <1 or >MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract)throw new InvalidDataException("Adaptive6.SourceApprovalMissing");
        var id=EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(source));
        lock(gate){if(analyzedSourceIdentity!=id){analyzedSource=MfgUpstreamSettingsAnalyzer.Analyze(source,token);analyzedSourceIdentity=id;DeclarationAnalyses++;}
            if(analyzedSource is not {CanApplyCachedApproval:true})throw new InvalidDataException("Adaptive6.SourceApprovalMissing");
            return (baseline.WithUpstream(analyzedSource),id);}
    }
    private string Authority(GameContext game,ImmutableArray<SettingsPlanEdit> edits,AddonTargetEvidence addon,CancellationToken token)
    {
        MfgUnlockSettingDefinition[]? extras=null;
        var baseline=Baseline();var identities=new List<string>{baseline.Identity};
        if (addon.StandalonePath is { } proxy)
        {
            var binding = evidence.ApplicationBinding(addon.Version, addon.Hash, MfgAssetKind.Standalone).Match?.Binding
                ?? throw new InvalidDataException(StandaloneSettingsContract.Unavailable);
            identities.Add(EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(new { Proxy = proxy, addon.HostCatalogId, binding.Tag, binding.ReleaseId, binding.AssetId, binding.Commit, addon.Hash })));
        }
        foreach(var edit in edits){
            if(!edit.Snapshot.IsSupportedAddonVersion||!edit.Writer.SupportsVersion(addon.Version)||!MfgSettingsCapabilityCatalog.TryStableVersion(edit.Snapshot.AddonVersion,out var saved)
                ||!MfgSettingsCapabilityCatalog.TryStableVersion(addon.Version,out var actual)||saved!=actual)throw new InvalidDataException("Adaptive6.SourceMismatch");
            foreach(var key in edit.Changes.Keys){token.ThrowIfCancellationRequested();var declared=edit.Snapshot.Settings.SingleOrDefault(s=>s.Definition.EditId.Equals(key,StringComparison.OrdinalIgnoreCase))?.Definition
                    ??throw new InvalidDataException("Adaptive6.ReadOnly");
                var catalog=baseline;
                if (addon.StandalonePath is not null && (!edit.Writer.IsStandaloneWriter || declared.IsUpstreamSource))
                    throw new InvalidDataException("Adaptive6.ReadOnly");
                if(declared.IsUpstreamSource){var source=SourceCatalog(addon.Version,baseline,token);catalog=source.Catalog;identities.Add(source.Identity);
                    var bound=evidence.ApplicationBinding(addon.Version,addon.Hash);
                    if(bound.KnownVersion&&(bound.Match is null||bound.Match.Binding.Commit!=analyzedSource?.Snapshot.Commit))throw new InvalidDataException("Adaptive6.SourceMismatch");
                }
                var canonicalWriter = addon.StandalonePath is null ? new MfgUnlockSettingsService(edit.Writer.ConfigFileName=="MFGAdaUnlock.ini",catalog)
                    : MfgUnlockSettingsService.ForStandalone(baseline, StandaloneEditors.All);
                if (declared.AdaptiveIdentity is not null)
                {
                    if (edit.Writer.ConfigFileName!="MFGAdaUnlock.ini") throw new InvalidDataException("Adaptive6.ReadOnly");
                    if (extras is null) {
                    var kind = addon.StandalonePath is null ? MfgAssetKind.Addon : MfgAssetKind.Standalone;
                    var bound = evidence.ApplicationBinding(addon.Version,addon.Hash,kind).Match
                        ?? throw new InvalidDataException("Adaptive6.SourceMismatch");
                    if(!StandalonePlan.Supports(game.SelectedApi,bound))throw new InvalidDataException("Adaptive6.ReadOnly");
                    extras=AdaptiveHostSettings.Additional(bound,catalogs.HostCatalog);
                    identities.Add(EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(bound.Binding)));
                    }
                    canonicalWriter.SetAdaptive(extras);
                }
                var expected=canonicalWriter.DefinitionsFor(addon.Version)
                    .SingleOrDefault(d=>d.EditId.Equals(key,StringComparison.OrdinalIgnoreCase));
                if(expected?.ReviewIdentity!=declared.ReviewIdentity)throw new InvalidDataException("Adaptive6.AuthorityChanged");
                if(declared.ReviewIdentity!=null)identities.Add(declared.ReviewIdentity);
                if(expected is null||JsonSerializer.Serialize(expected)!=JsonSerializer.Serialize(declared))throw new InvalidDataException("Adaptive6.AuthorityChanged");
            }
        }
        return EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(identities.Distinct().Order(StringComparer.Ordinal).ToArray()));
    }
    private PlanInput Input(PrelaunchTicket ticket,AdaptivePreparationOperation operation,GameFileInventory inventory,AddonTargetEvidence addon,string authority)
    {
        var artifact=addon.StandalonePath is {} proxy ? StandaloneBinary.Read(proxy) :
            addon.Exists?ArtifactIdentity.Read(AddonTargetEvidence.AddonPath(ticket.Game.RuntimeExecutable)):null;
        EvidenceSnapshot? stored=null;try{stored=evidence.ApplicationBinding(addon.Version,addon.Hash,addon.StandalonePath is null ? MfgAssetKind.Addon : MfgAssetKind.Standalone).Match;}catch(Exception e)when(e is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException or JsonException){}
        var binding=stored?.Binding;var provenance=artifact is not null&&binding is not null&&binding.Artifact.Sha256.Equals(artifact.Sha256,StringComparison.OrdinalIgnoreCase)&&binding.Artifact.Size==artifact.Size&&binding.Artifact.Architecture==artifact.Architecture?ProvenanceState.OfficialReleaseBound:ProvenanceState.Unknown;
        var refs=ImmutableArray.Create(new AdaptiveEvidenceReference("ExistingLegacySettingsAuthority",authority,"StandaloneSettingsOnly"));
        var capability=AdaptiveCapabilityEngine.Evaluate([new("Settings.Prelaunch",SourceCompatibility.Unknown,[],refs)],
            new(authority,"LegacySettingsSave",ticket.Game.Identity,artifact,binding,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,RuntimeActivity.NotObserved,null)).Single();
        var requirements=AdaptiveOperationRequirements.Profiles.Single(p=>p.Operation==operation).Required.Select(kind=>new PlanRequirement(kind,kind switch{
            PreparationEvidence.ObservedTarget or PreparationEvidence.SafePaths or PreparationEvidence.ApplicableTypedDescriptors or PreparationEvidence.LegacyWriterValidation or PreparationEvidence.NoConflicts=>EvidenceSatisfaction.Satisfied,
            PreparationEvidence.ProcessStopped=>running(ticket.Game.RuntimeExecutable)?EvidenceSatisfaction.Unsatisfied:EvidenceSatisfaction.Satisfied,
            _=>EvidenceSatisfaction.Unknown},refs)).ToImmutableArray();
        return new(operation,inventory,new(ticket.Generation,0,0,0,authority,artifact?.Sha256??"Unknown",authority,"ExistingSettingsAuthority"),
            new(capability.Source,capability.Provenance,capability.BuildVariant,EvidenceSatisfaction.Unknown,capability.RuntimePrerequisites,capability.OperationSafety,capability.Runtime),artifact,binding,refs,requirements,[]);
    }

    private AddonTargetEvidence SettingsHost(GameContext game, ImmutableArray<SettingsPlanEdit> edits)
    {
        
        if (!edits.Any(e => e.Writer.IsStandaloneWriter))
        {
            if (StandalonePlan.FoundBeside(game.RuntimeExecutable).Any()) throw new InvalidDataException(StandaloneSettingsContract.Ambiguous);
            return AddonTargetEvidence.Read(game.Root, game.RuntimeExecutable);
        }
        if (edits.Length != 1 || !edits[0].Writer.IsStandaloneWriter ||
            !edits[0].Snapshot.ConfigPath.Equals(Path.Combine(game.RuntimeDirectory, "MFGAdaUnlock.ini"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Adaptive6.ReadOnly");
        var file = StandaloneSettingsContract.Observe(game);
        var verified=StandaloneSettingsContract.Bind(evidence,file);
        if (!StandalonePlan.Supports(game.SelectedApi,verified)) throw new InvalidDataException(StandaloneSettingsContract.Api);
        var contracts=KitScope.Editors(game,verified,StandaloneSettingsContract.Review(verified));
        string? catalogId=null;
        if(game.HelperScope is null && contracts!=StandaloneEditors.All)
        {
            var fallback=catalogs.HostCatalog.Applicable(verified);
            if((fallback.Groups & ~contracts)!=0) catalogId=fallback.Identity;
            contracts |= fallback.Groups;
        }
        var edit = edits[0];
        StandaloneSettingsContract.RequireMethodPair(edit.Changes);
        if (edit.Changes.Keys.Any(key => !edit.Snapshot.Settings.Any(setting =>
                setting.Definition.EditId.Equals(key, StringComparison.OrdinalIgnoreCase) &&
                StandaloneSettingsContract.Supports(contracts, setting.Definition, edit.Writer.SectionFor(setting.Definition)))))
            throw new InvalidDataException("Adaptive6.ReadOnly");
        return new(game.Root, game.RuntimeExecutable, true, file.Artifact.Version, file.Artifact.Sha256) { StandalonePath = file.Path, HostCatalogId=catalogId };
    }
    internal Task<PreparedSettingsSave> PreviewSettingsAsync(PrelaunchTicket ticket,IEnumerable<SettingsPlanEdit> requests,CancellationToken token=default,IPrelaunchAdditionalConstraint? constraint=null)
    {
        var edits=requests.Select(e=>e with {Changes=e.Changes.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase),Snapshot=e.Snapshot with {OriginalBytes=(byte[])e.Snapshot.OriginalBytes.Clone(),Settings=Array.AsReadOnly(e.Snapshot.Settings.ToArray()),UnknownSettings=Array.AsReadOnly(e.Snapshot.UnknownSettings.ToArray())}}).ToImmutableArray();
        return Task.Run(()=>{
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,ticket.Token);var ct=linked.Token;Require(ticket);
            if(edits.Length is <1 or >2||edits.Any(e=>e.Changes.Count is <1 or >256))throw new InvalidDataException("Adaptive6.ReadOnly");
            constraint?.Validate(ticket,edits);
            var addon=SettingsHost(ticket.Game,edits);var authority=Authority(ticket.Game,edits,addon,ct);
            foreach(var edit in edits){var actual=edit.Writer.Load(edit.Snapshot.ConfigPath,ticket.Game.Root,addon.Version);
                if(actual.ContentSha256!=edit.Snapshot.ContentSha256||actual.IsSupportedAddonVersion!=edit.Snapshot.IsSupportedAddonVersion||JsonSerializer.Serialize(actual.Settings)!=JsonSerializer.Serialize(edit.Snapshot.Settings))throw new InvalidDataException("Adaptive6.AuthorityChanged");}
            var inventory=UnifiedGameInventory.Capture(ticket.Game,edits.Select(e=>e.Snapshot.ConfigPath).Append(addon.StandalonePath ?? AddonTargetEvidence.AddonPath(ticket.Game.RuntimeExecutable)),ct);
            var input=Input(ticket,AdaptivePreparationOperation.SettingsSave,inventory,addon,authority);
            var plans=edits.Select(e=>AdaptiveLegacyPlanBridge.Settings(input,e.Writer,e.Snapshot,e.Changes,ct)).ToImmutableArray();
            if(plans.Any(p=>p.Reasons.Length>0||p.Conflicts.Any(c=>c.BlocksOperation)||p.Actions.Any(a=>a.Kind==PlanActionKind.Blocked)||p.Settings.Any(s=>!s.Editable)))throw new InvalidDataException("Adaptive6.ReadOnly");
            if(!addon.IsCurrent()||running(ticket.Game.RuntimeExecutable))throw new IOException("Adaptive6.Process");Require(ticket);constraint?.Validate(ticket,edits);return new PreparedSettingsSave(ticket,plans,edits,authority,constraint);
        },token);
    }
    internal async Task<BackupTransactionResult> SaveAsync(PreparedSettingsSave prepared,BackupRestoreService transactions,CancellationToken token=default)
    {
        if(prepared.ConsentedDigest!=prepared.Digest)throw new InvalidDataException("Adaptive6.Consent");
        prepared.SubmitOnce();
        var ticket=prepared.Ticket;Require(ticket);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,ticket.Token);token=linked.Token;
        void Guard(){Require(ticket);
            if(prepared.AdditionalConstraintIdentity!=prepared.AdditionalConstraint?.Identity)throw new IOException("Adaptive6.AuthorityChanged");
            prepared.AdditionalConstraint?.Validate(ticket,prepared.Edits);
            if(prepared.AdditionalConstraintIdentity!=prepared.AdditionalConstraint?.Identity)throw new IOException("Adaptive6.AuthorityChanged");
            if(running(ticket.Game.RuntimeExecutable))throw new IOException("Adaptive6.Process");
            long budget=512L*1024*1024;var exe=PlanFileStamp.Capture(ticket.Game.RuntimeExecutable,ref budget,ticket.Token);
            if(prepared.Plans.Any(p=>p.WatchedFiles.Single(f=>f.Path.Equals(ticket.Game.RuntimeExecutable,StringComparison.OrdinalIgnoreCase))!=exe))throw new IOException("Adaptive6.Stale");
            var addon=SettingsHost(ticket.Game,prepared.Edits);
            if(Authority(ticket.Game,prepared.Edits,addon,ticket.Token)!=prepared.AuthorityIdentity)throw new IOException("Adaptive6.AuthorityChanged");
            if(prepared.Plans.Any(p=>p.Addon is null||!p.Addon.Sha256.Equals(addon.Hash,StringComparison.OrdinalIgnoreCase)))throw new IOException("Adaptive6.Stale");}
        var files=await Task.Run(()=>{
            Guard();var fresh=AdaptiveInstallationPlanner.InventoryIdentity(UnifiedGameInventory.Capture(ticket.Game,prepared.Plans[0].Copies.Select(c=>c.Observation.Path),ticket.Token).Files.Select(f=>new PlanCopy(f,PlanOwnership.Unknown,"NoOwnershipProof")));
            var result=new List<BackupTransactionFile>();
            for(var i=0;i<prepared.Edits.Length;i++){
                var edit=prepared.Edits[i];var plan=prepared.Plans[i];
                if(!AdaptiveLegacyPlanBridge.RevalidateSettings(plan,edit.Writer,edit.Snapshot,edit.Changes).Valid)throw new IOException("Adaptive6.Stale");
                var validation=AdaptivePlanValidator.Fresh(plan,new(plan.Context,fresh,true,true,true,true,true,GraphicsApi:ticket.Game.SelectedApi),ticket.Token);
                if(!validation.Valid)throw new IOException("Adaptive6.Stale");
                var file=edit.Writer.PrepareTransaction(edit.Snapshot,edit.Changes,()=>{Guard();return true;});
                if(!AdaptiveInstallationPlanner.HashEquals(MfgUnlockSettingsService.GetSha256(file.InstalledBytes),plan.Actions.Single().AfterSha256))throw new IOException("Adaptive6.Stale");result.Add(file);
            }return result;
        },token).ConfigureAwait(false);
        // Existing transaction primitive owns the operation lease, backups, journal, per-file checks,
        // atomic publication and rollback. Do not revalidate other files' original hashes after our own first write.
        var result=await transactions.ExecuteGuardedAsync(ticket.Game.Root,files,_=>Guard(),null,token,index=>{
            if(index!=files.Count-1)return;foreach(var plan in prepared.Plans){var action=plan.Actions.Single();if(!AdaptiveInstallationPlanner.HashEquals(MfgUnlockSettingsService.GetSha256(File.ReadAllBytes(action.TargetPath)),action.AfterSha256))throw new IOException("Adaptive6.Stale");}
        }).ConfigureAwait(false);
        return result;
    }
    internal Task<InstallationPlan> PreviewRestoreAsync(PrelaunchTicket ticket,BackupRestoreService service,string transactionId)=>Task.Run(()=>{
        Require(ticket);var preview=service.PreviewRestore(ticket.Game.Root,transactionId,ticket.Token);
        var inventory=UnifiedGameInventory.Capture(ticket.Game,preview.Files.Select(f=>Path.Combine(ticket.Game.Root,f.RelativeTargetPath)),ticket.Token);
        var refs=ImmutableArray.Create(new AdaptiveEvidenceReference("AuthenticatedLegacyManifest",transactionId,"RestoreOnly"));
        var requirements=AdaptiveOperationRequirements.Profiles.Single(p=>p.Operation==AdaptivePreparationOperation.Restore).Required.Select(k=>new PlanRequirement(k,k switch {
            PreparationEvidence.ObservedTarget or PreparationEvidence.SafePaths=>EvidenceSatisfaction.Satisfied,
            PreparationEvidence.AuthenticatedManifest=>preview.ManifestVerified?EvidenceSatisfaction.Satisfied:EvidenceSatisfaction.Unsatisfied,
            PreparationEvidence.BackupIntegrity=>preview.ManifestVerified&&!preview.Files.Any(f=>f.Action=="Blocked")?EvidenceSatisfaction.Satisfied:EvidenceSatisfaction.Unknown,
            PreparationEvidence.ProcessStopped=>running(ticket.Game.RuntimeExecutable)?EvidenceSatisfaction.Unsatisfied:EvidenceSatisfaction.Satisfied,
            _=>EvidenceSatisfaction.Unknown},refs)).ToImmutableArray();
        var input=new PlanInput(AdaptivePreparationOperation.Restore,inventory,new(ticket.Generation,0,0,0,"NotRequired","NotRequired","NotRequired","NotRequired"),
            new(SourceCompatibility.Unknown,ProvenanceState.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,RuntimeActivity.NotObserved),null,null,refs,requirements,[]);
        var plan=AdaptiveLegacyPlanBridge.Restore(input,service,transactionId,ticket.Token);Require(ticket);return plan;
    },ticket.Token);
}
