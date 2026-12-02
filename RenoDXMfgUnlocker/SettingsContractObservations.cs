using System.Collections.Immutable;

namespace RenoDXMfgUnlocker;

internal enum SettingsProofState { ProvenUnderAssumptions, Incomplete, Unknown, Changed }
internal sealed record SettingsMechanismObservation(string Id,SettingsProofState State,string? SemanticIdentity,
    ImmutableSortedDictionary<string,string> Properties,ImmutableArray<string> Dependencies,
    ImmutableArray<SemanticSourceWitness> References,ImmutableArray<string> Open,ImmutableArray<string> Assumptions)
{
    internal bool AuthorizesWrite=>false;
    internal bool Complete=>State==SettingsProofState.ProvenUnderAssumptions;
}
internal sealed record SettingsDeclarationObservation(string File,string Section,string Key,string Type,string? Default,
    decimal? Minimum,decimal? Maximum,ImmutableArray<string> Values,bool MetadataComplete,string Identity,
    ImmutableArray<ContractSpan> References,ImmutableArray<string> Open);
internal sealed record SettingsPresentationFlow(string Kind,string Mapping,SettingsProofState State,
    ImmutableArray<string> Dependencies,ImmutableArray<string> Open);
internal sealed record SettingsContractObservations(string Epoch,string InputIdentity,
    ImmutableArray<SettingsDeclarationObservation> Declarations,ImmutableArray<SettingsMechanismObservation> Mechanisms,
    ImmutableArray<SettingsPresentationFlow> Flows,int ParseCount)
{
    internal bool AuthorizesWrite=>false;
    internal SettingsMechanismObservation Mechanism(string id)=>Mechanisms.Single(m=>m.Id==id);
    internal static SettingsProofState Compare(SettingsMechanismObservation previous,SettingsMechanismObservation current)=>
        !previous.Complete||!current.Complete?SettingsProofState.Unknown:
        previous.SemanticIdentity==current.SemanticIdentity?SettingsProofState.ProvenUnderAssumptions:SettingsProofState.Changed;
}
