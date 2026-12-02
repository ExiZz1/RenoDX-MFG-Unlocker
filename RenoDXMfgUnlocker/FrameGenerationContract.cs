using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

/// <summary>Finite source recognition, scoped to the exact release/commit fetched by the official source client.
/// Matching a release number alone never grants write authority.</summary>
internal sealed class FrameGenerationContract
{
    internal static readonly string[] SourcePaths = [
        "addon.cpp","backend_selection.hpp","force_fg.hpp","sl_host.hpp",
        "xemfg/backend.cpp","xemfg/sl_vulkan.cpp","xmx_generator.hpp",
        "xemfg/dependency_catalog.json","xemfg/streamline_catalog.json"
    ];
    private static readonly HashSet<string> ReviewedImplementations = new(StringComparer.Ordinal) {
        "99D39B1830E014687E8E07DF109A9B85D7D7A3D8E64368CA14D8BE9DA828EF0C",
        "53CEC316C2704812E705121C34CDAD638A61D8C8430B6F81EFF6D14454BEEA6C"
    };
    internal string Tag { get; }
    internal string Commit { get; }
    internal string Identity { get; }
    private FrameGenerationContract(string tag,string commit,string identity)=>(Tag,Commit,Identity)=(tag,commit,identity);
    internal bool Matches(string? installedVersion)=>MfgSettingsCapabilityCatalog.TryStableVersion(installedVersion,out var version)
        && version.Revision==0 && version==new Version(Tag+".0");

    internal static FrameGenerationContract? Review(UpstreamSettingsAnalysis analysis,string? installedVersion)
    {
        if(!analysis.CanReview)return null;
        MfgUpstreamSettingsAnalyzer.ValidateSnapshot(analysis.Snapshot);
        var candidate=new FrameGenerationContract(analysis.Snapshot.Tag,analysis.Snapshot.Commit,"");
        if(!candidate.Matches(installedVersion))return null;
        var parts=new StringBuilder();
        foreach(var relative in SourcePaths) {
            var path=MfgUpstreamSettingsAnalyzer.Prefix+relative;
            if(!analysis.Snapshot.Files.TryGetValue(path,out var text)){
                if(relative!="xemfg/streamline_catalog.json")return null;
                text="<absent>";
            }
            // Only the exported human-readable release label is metadata. No version literals in
            // configuration readers, requirements or runtime preferences are normalized away.
            if(relative=="addon.cpp")
                text=Regex.Replace(text,@"(?m)^(    ""MFG Unlock )[0-9]+\.[0-9]+\.[0-9]+( - DLSS-G and XeMFG backends"";)$",
                    "$1<release>$2",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
            parts.Append(path).Append('\n').Append(text.Replace("\r\n","\n").Replace('\r','\n')).Append('\0');
        }
        var identity=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(parts.ToString())));
        return ReviewedImplementations.Contains(identity)
            ?new(analysis.Snapshot.Tag,analysis.Snapshot.Commit,identity):null;
    }
}
