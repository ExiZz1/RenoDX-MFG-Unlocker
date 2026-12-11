using System.Collections.Immutable;

namespace RenoDXMfgUnlocker;

// Descriptive, compiled requirement profiles for the future plan bridge. No permissions or paths.
internal enum AdaptivePreparationOperation { Inventory, BackendRead, SettingsPreview, SettingsSave, SdkPrepare, NvidiaExistingUpdate, IntelRuntimeUpdate, HostedInstall, Diagnostics, Restore, StandaloneInstall }
internal enum PreparationEvidence { ObservedTarget, SafePaths, AddonSourceBinding, ReaderContract, ApplicableTypedDescriptors, LegacyWriterValidation,
    ProcessStopped, NoConflicts, BackupVerified, UserConsent, FreshPrecommit, OfficialPackageOrigin, PackageIntegrity, SafeArchiveAndStaging, LicensePolicy,
    ExistingIntegrationRoute, ComponentOwnership, VerifiedRuntimePair, BinaryProvenance, SupportedBuildVariant, HostedSourceContract, LoaderAbi,
    RequiredComponentInventory, RuntimePrerequisites, AuthenticatedManifest, BackupIntegrity }
internal sealed record OperationRequirementProfile(AdaptivePreparationOperation Operation,ImmutableArray<PreparationEvidence> Required);
internal sealed record PreparationAssessment(AdaptivePreparationOperation Operation,ImmutableArray<PreparationEvidence> Missing,ImmutableArray<PreparationEvidence> Contradicted)
{
    internal bool RequirementsObserved=>Missing.Length==0&&Contradicted.Length==0;
    internal bool AuthorizesWrite=>false;
    internal string Status=>Contradicted.Length>0?"Blocked":Missing.Length>0?"NeedsEvidence":"ShadowRequirementsObserved";
}
internal static class AdaptiveOperationRequirements
{
    internal static readonly ImmutableArray<OperationRequirementProfile> Profiles=[
        new(AdaptivePreparationOperation.Inventory,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths]),
        new(AdaptivePreparationOperation.BackendRead,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.AddonSourceBinding,PreparationEvidence.ReaderContract]),
        new(AdaptivePreparationOperation.SettingsPreview,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.ApplicableTypedDescriptors]),
        new(AdaptivePreparationOperation.SettingsSave,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.ApplicableTypedDescriptors,PreparationEvidence.LegacyWriterValidation,PreparationEvidence.ProcessStopped,PreparationEvidence.NoConflicts,PreparationEvidence.BackupVerified,PreparationEvidence.UserConsent,PreparationEvidence.FreshPrecommit]),
        new(AdaptivePreparationOperation.SdkPrepare,[PreparationEvidence.OfficialPackageOrigin,PreparationEvidence.PackageIntegrity,PreparationEvidence.SafeArchiveAndStaging,PreparationEvidence.LicensePolicy]),
        new(AdaptivePreparationOperation.NvidiaExistingUpdate,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.ExistingIntegrationRoute,PreparationEvidence.ComponentOwnership,PreparationEvidence.VerifiedRuntimePair,PreparationEvidence.PackageIntegrity,PreparationEvidence.BinaryProvenance,PreparationEvidence.ProcessStopped,PreparationEvidence.NoConflicts,PreparationEvidence.BackupVerified,PreparationEvidence.UserConsent,PreparationEvidence.FreshPrecommit]),
        new(AdaptivePreparationOperation.IntelRuntimeUpdate,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.ExistingIntegrationRoute,PreparationEvidence.ComponentOwnership,PreparationEvidence.VerifiedRuntimePair,PreparationEvidence.PackageIntegrity,PreparationEvidence.BinaryProvenance,PreparationEvidence.ProcessStopped,PreparationEvidence.NoConflicts,PreparationEvidence.BackupVerified,PreparationEvidence.UserConsent,PreparationEvidence.FreshPrecommit]),
        new(AdaptivePreparationOperation.HostedInstall,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.BinaryProvenance,PreparationEvidence.SupportedBuildVariant,PreparationEvidence.HostedSourceContract,PreparationEvidence.LoaderAbi,PreparationEvidence.RequiredComponentInventory,PreparationEvidence.OfficialPackageOrigin,PreparationEvidence.PackageIntegrity,PreparationEvidence.ExistingIntegrationRoute,PreparationEvidence.ComponentOwnership,PreparationEvidence.RuntimePrerequisites,PreparationEvidence.ProcessStopped,PreparationEvidence.NoConflicts,PreparationEvidence.BackupVerified,PreparationEvidence.UserConsent,PreparationEvidence.FreshPrecommit]),
        new(AdaptivePreparationOperation.Diagnostics,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths]),
        new(AdaptivePreparationOperation.Restore,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.AuthenticatedManifest,PreparationEvidence.BackupIntegrity,PreparationEvidence.ProcessStopped,PreparationEvidence.NoConflicts,PreparationEvidence.UserConsent,PreparationEvidence.FreshPrecommit]),
        new(AdaptivePreparationOperation.StandaloneInstall,[PreparationEvidence.ObservedTarget,PreparationEvidence.SafePaths,PreparationEvidence.BinaryProvenance,PreparationEvidence.PackageIntegrity,PreparationEvidence.ComponentOwnership,PreparationEvidence.ProcessStopped,PreparationEvidence.NoConflicts,PreparationEvidence.BackupVerified,PreparationEvidence.UserConsent,PreparationEvidence.FreshPrecommit])
    ];
    internal static PreparationAssessment DescribeMissing(AdaptivePreparationOperation operation,IReadOnlyDictionary<PreparationEvidence,EvidenceSatisfaction> observations)
    {
        if(!Enum.IsDefined(operation)||observations.Count>64||observations.Any(p=>!Enum.IsDefined(p.Key)||!Enum.IsDefined(p.Value)))throw new ArgumentException("Invalid shadow preparation evidence.");
        var required=Profiles.Single(p=>p.Operation==operation).Required;
        return new(operation,required.Where(r=>observations.GetValueOrDefault(r)==EvidenceSatisfaction.Unknown).ToImmutableArray(),required.Where(r=>observations.GetValueOrDefault(r)==EvidenceSatisfaction.Unsatisfied).ToImmutableArray());
    }
}
