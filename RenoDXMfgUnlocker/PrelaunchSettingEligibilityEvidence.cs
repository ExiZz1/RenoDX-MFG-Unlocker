using System.Collections.Immutable;

namespace RenoDXMfgUnlocker;

internal sealed record PrelaunchSettingEligibilityEvidence(string InputIdentity,string File,string Section,string Key,
    string WriterType,string? Default,ImmutableArray<string> Values,decimal? Minimum,decimal? Maximum,
    string DomainIdentity,string? SourceContractIdentity,SettingsProofState State,
    ImmutableArray<string> Properties,ImmutableArray<string> Open,ImmutableArray<SemanticSourceWitness> References)
{
    internal bool SufficientSourceEvidence=>State==SettingsProofState.ProvenUnderAssumptions;
    internal bool AuthorizesWrite=>false;
    internal bool ActuallyEditable=>false;
    internal string Approval=>"NotAssessed;ExistingAuthenticApprovalRequired";
    internal string BinaryBuild=>"NotAssessed;SeparateReleaseBindingAndBuildEvidence";
    internal string OperationSafety=>"NotAssessed;ExistingPreviewProcessPathTransactionGatesRequired";
}
internal sealed record PrelaunchEligibilityEvidence(string Epoch,string InputIdentity,
    ImmutableArray<SettingsMechanismObservation> ConsumerBoundaries,
    ImmutableArray<PrelaunchSettingEligibilityEvidence> Settings,int ParseCount)
{
    internal bool AuthorizesWrite=>false;
}
