using System.IO;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private readonly Dictionary<string,FrameGenerationContract> frameGenerationContracts=new(StringComparer.Ordinal);
    private FrameGenerationContract? ReviewedFrameGenerationContract(string? version)
    {
        if(!MfgSettingsCapabilityCatalog.TryStableVersion(version,out var parsed)||parsed.Revision!=0)return null;
        var tag=$"{parsed.Major}.{parsed.Minor}.{parsed.Build}";
        if(frameGenerationContracts.TryGetValue(tag,out var cached))return cached;
        var reviewed=approvedUpstreamAnalysis is {} analysis?FrameGenerationContract.Review(analysis,version):null;
        if(reviewed is not null)frameGenerationContracts[tag]=reviewed;
        return reviewed;
    }
    private async Task<FrameGenerationContract> VerifyFrameGenerationContractAsync(string version,CancellationToken token)
    {
        if(ReviewedFrameGenerationContract(version) is {} cached)return cached;
        using var client=new MfgUpstreamSettingsClient();
        var snapshot=await client.FetchAsync(version,token);
        var analysis=await Task.Run(()=>MfgUpstreamSettingsAnalyzer.Analyze(snapshot,token),token);
        var contract=FrameGenerationContract.Review(analysis,version)
            ??throw new InvalidDataException("The official addon source contract is unsupported. No file changes are authorized.");
        frameGenerationContracts[contract.Tag]=contract;
        return contract;
    }
}
