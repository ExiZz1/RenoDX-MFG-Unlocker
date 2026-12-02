using System.IO;

namespace RenoDXMfgUnlocker;

/// <summary>Historical artifact/source bindings preserved from the accepted Stable fixtures.
/// These pins identify existing legacy authority, not semantic compatibility of future versions.
/// Unseen artifacts need the still-unapproved adaptive Hosted route; nine files cannot enroll them.</summary>
internal static class LegacyHostedApplicationScope
{
    private static readonly IReadOnlyDictionary<string,string> Historical=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
        ["B5B1F8293D3F5DBB17AD93939BA084E9E300F8D82A8A88655FA8509666EB39E8"]="c25358c1c3fc2486bdce2508d2f74f897897106f",
        ["7A6CAC051800F3F6B9830866183F049C5874D095B9153802CA8E6052C4C1BA8F"]="395ed3221ea5d644b4982a84b6c7f351bfebf523"};
    internal static void Validate(AddonTargetEvidence installed,FrameGenerationContract? contract)
    {
        if(!installed.IsCurrent()||contract is null||!Historical.TryGetValue(installed.Hash,out var commit)||commit!=contract.Commit||!contract.Matches(installed.Version))throw new InvalidDataException("Adaptive6.HostedBlocked");
    }
}
