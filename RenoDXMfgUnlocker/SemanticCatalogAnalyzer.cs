using System.IO;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal sealed record SemanticDependencyFile(string Name,string Source,string Sha256,string? Version,bool Required,bool License,string[] AcceptedOlder,ContractSpan[] LoaderReferences);
internal sealed record SemanticDependency(string Kind,string Identity,string PackageSource,string? SdkTag,string? Destination,long? ArchiveSize,
    SemanticDependencyFile[] Files,bool Valid,string[] Unresolved,ContractSpan Source);

internal static class SemanticCatalogAnalyzer
{
    private static bool Relative(string s)=>s.Length is >0 and <=240&&!s.Contains('\\')&&!s.Contains(':')&&!s.StartsWith('/')
        &&s.Split('/').All(p=>p.Length>0&&p is not("." or "..")&&!p.EndsWith('.')&&!p.EndsWith(' ')&&!p.Any(c=>char.IsControl(c)||"<>\"|?*".Contains(c))
            &&!new[]{"CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9"}.Contains(p.Split('.')[0],StringComparer.OrdinalIgnoreCase))
        &&Uri.UnescapeDataString(s)==s;
    private static bool Url(string text,out Uri uri)=>Uri.TryCreate(text,UriKind.Absolute,out uri!)&&uri.Scheme=="https"&&uri.IsDefaultPort&&uri.UserInfo.Length==0&&uri.Query.Length==0&&uri.Fragment.Length==0;
    internal static SemanticDependency[] Read(IReadOnlyDictionary<string,string> source,CppContractIndex index)
    {
        var result=new List<SemanticDependency>();
        foreach(var (path,text) in source.Where(s=>s.Key.EndsWith(".json",StringComparison.OrdinalIgnoreCase))){
            index.Budget.Check();var errors=new List<string>();var members=new List<SemanticDependencyFile>();var kind="Unknown";var url="";string? folder=null,tag=null;long? size=null;
            var span=new ContractSpan(path,1,1,text.Length);
            try{
                using var d=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=16});var r=d.RootElement;
                if(r.ValueKind!=JsonValueKind.Object||!r.TryGetProperty("files",out var files)||files.ValueKind!=JsonValueKind.Array)continue;
                var props=r.EnumerateObject().ToArray();if(props.Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=props.Length)throw new InvalidDataException("DuplicateCatalogProperty");
                if(!r.TryGetProperty("schema",out var schema)||schema.GetInt32()!=1)throw new InvalidDataException("UnknownCatalogSchema");
                if(files.GetArrayLength() is <1 or >64)throw new InvalidDataException("CatalogFileLimit");
                if(r.TryGetProperty("base_url",out var b)){
                    kind="IntelXeSS";url=b.GetString()??"";var commit=r.GetProperty("commit").GetString()??"";
                    if(!EvidencePolicy.Hash(commit,40)||url!="https://raw.githubusercontent.com/intel/xess/"+commit+"/")throw new InvalidDataException("UnofficialIntelOrigin");
                    if(props.Any(p=>!new[]{"schema","catalog","commit","base_url","files"}.Contains(p.Name)))errors.Add("UnknownCatalogField");
                }else if(r.TryGetProperty("url",out var u)){
                    kind="NvidiaStreamline";url=u.GetString()??"";
                    if(!Url(url,out var uri)||uri.Host!="github.com"||!uri.AbsolutePath.StartsWith("/NVIDIA-RTX/Streamline/releases/download/",StringComparison.Ordinal))throw new InvalidDataException("UnofficialStreamlineOrigin");
                    var segments=uri.AbsolutePath.Split('/');if(segments.Length!=7||!Relative(segments[^1])||!segments[^1].EndsWith(".zip",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("UnsafePackageSource");
                    tag=Uri.UnescapeDataString(segments[^2]);if(!EvidencePolicy.Tag(tag))throw new InvalidDataException("UnknownSdkTag");
                    size=r.GetProperty("zip_size").GetInt64();if(size is <1 or >1024L*1024*1024)throw new InvalidDataException("PackageSizeLimit");
                    folder=r.GetProperty("folder").GetString();if(folder is null||!Relative(folder))throw new InvalidDataException("UnsafeDestinationDescription");
                    if(props.Any(p=>!new[]{"schema","catalog","url","zip_size","folder","files"}.Contains(p.Name)))errors.Add("UnknownCatalogField");
                }else throw new InvalidDataException("UnknownCatalogOrigin");
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var item in files.EnumerateArray()){
                    var fields=item.EnumerateObject().ToArray();if(fields.Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=fields.Length)throw new InvalidDataException("DuplicateFileProperty");
                    if(fields.Any(p=>!new[]{"name","source","sha256","version","required","accepted_older"}.Contains(p.Name)))errors.Add("UnknownFileField");
                    var name=item.GetProperty("name").GetString()??"";var relative=item.GetProperty("source").GetString()??"";var hash=item.GetProperty("sha256").GetString()??"";
                    if(!Relative(name)||name.Contains('/')||!Relative(relative)||!EvidencePolicy.Hash(hash)||!names.Add(name)||!paths.Add(relative))throw new InvalidDataException("UnsafeOrDuplicateCatalogMember");
                    var required=item.GetProperty("required").GetBoolean();var license=Path.GetExtension(name).ToLowerInvariant() is ".txt" or ".md";
                    if(!license&&!name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("UnsupportedExecutableMember");
                    var older=item.TryGetProperty("accepted_older",out var old)?old.EnumerateArray().Select(o=>o.GetString()??"").ToArray():[];
                    if(older.Length>16||older.Any(o=>!EvidencePolicy.Hash(o))||older.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=older.Length)throw new InvalidDataException("InvalidOlderHashes");
                    var version=item.TryGetProperty("version",out var v)?v.GetString():null;if(version?.Length>80)throw new InvalidDataException("VersionMetadataLimit");
                    var references=index.Documents.Values.SelectMany(t=>t).Where(t=>t.Literal==name).Select(t=>t.Source).Take(32).ToArray();
                    members.Add(new(name,relative,hash.ToUpperInvariant(),version,required,license,older,references));
                }
            }catch(Exception e)when(e is JsonException or InvalidOperationException or InvalidDataException or KeyNotFoundException or FormatException or OverflowException){errors.Add(e is InvalidDataException?e.Message:"MalformedCatalog");}
            var canonical=JsonSerializer.Serialize(new{Kind=kind,Source=url,Tag=tag,Destination=folder,Size=size,
                Files=members.OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).Select(f=>new{f.Name,f.Source,f.Sha256,f.Version,f.Required,f.License,f.AcceptedOlder})});
            result.Add(new(kind,EvidencePolicy.Id(Encoding.UTF8.GetBytes(canonical)),url,tag,folder,size,members.ToArray(),errors.Count==0,
                [..errors,"LoaderControlFlowNotFullyProven","BuildVariantUnknown","NoInstallationDestinationPermission"],span));
        }
        return result.ToArray();
    }
}
