using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private sealed record InstalledHost(MfgAssetKind Kind,string Version,string Label,string Sdk,bool Complete);
    private readonly Dictionary<string,InstalledHost> diskHosts=new(StringComparer.OrdinalIgnoreCase);
    private string? kitInstalledApi;
    private static Version? BuildNumber(string? raw)=>Version.TryParse(raw?.TrimStart('v','V'),out var v)
        ?new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision)):null;
    internal static MfgReleaseAsset? LatestAsset(IEnumerable<MfgReleaseAsset> list,MfgAssetKind kind,string? arch)
        =>arch!=(kind==MfgAssetKind.Helper?"x86":"x64")?null:list.Where(x=>x.Kind==kind&&!x.Prerelease&&
            x.Size>0&&x.AssetId>0&&x.ReleaseId>0&&x.Digest.StartsWith("sha256:")&&EvidencePolicy.Hash(x.Digest[7..])&&
            BuildNumber(x.Tag)!=null).GroupBy(x=>BuildNumber(x.Tag)).Where(g=>g.Count()==1)
            .OrderByDescending(g=>g.Key).FirstOrDefault()?.Single();
    private MfgReleaseAsset? Latest(MfgAssetKind kind,string? arch)=>LatestAsset(allReleases.Select(r=>r.Asset),kind,arch);
    // Persist only display data. Cached versions are never download or installation inputs.
    private Dictionary<MfgAssetKind,string> remembered=new();
    private async Task RememberPackages(bool read){
        var file=Path.Combine(localDataRoot,"last-packages.json");
        try{
            if(read){
                if(allReleases.Count==0)
                    remembered=await Task.Run(()=>{
                        EvidencePolicy.SafePath(file);
                        return File.Exists(file)?System.Text.Json.JsonSerializer.Deserialize<Dictionary<MfgAssetKind,string>>(MfgSettingsCatalogStore.ReadBounded(file,1024))??new():new Dictionary<MfgAssetKind,string>();
                    });
            }else{
                remembered=Enum.GetValues<MfgAssetKind>().Select(kind=>Latest(kind,kind==MfgAssetKind.Helper?"x86":"x64"))
                    .OfType<MfgReleaseAsset>().ToDictionary(x=>x.Kind,x=>x.Tag);
                await Task.Run(()=>{
                    EvidencePolicy.SafePath(file);
                    Directory.CreateDirectory(localDataRoot);
                    var temp=file+"."+Guid.NewGuid().ToString("N");
                    File.WriteAllText(temp,System.Text.Json.JsonSerializer.Serialize(remembered));
                    File.Move(temp,file,true);
                });
            }
        }catch(Exception e)when(GameLibrary.IsStorageError(e)||e is InvalidOperationException){Log(e.Message);}
    }
    private string? PackageTag(MfgAssetKind kind,string? arch){
        if(arch!=(kind==MfgAssetKind.Helper?"x86":"x64"))return null;
        return Latest(kind,arch)?.Tag??(releaseOffline&&remembered.TryGetValue(kind,out var tag)&&BuildNumber(tag)!=null?tag:null);
    }
    private string? LibraryUpdate(LibraryGame game){
        if(game.Executable==null||!diskHosts.TryGetValue(game.Executable,out var host)||!host.Complete)return null;
        var latest=PackageTag(host.Kind,host.Kind==MfgAssetKind.Helper?"x86":"x64");
        return latest!=null&&BuildNumber(host.Version) is {} v&&v<BuildNumber(latest)?host.Version+" → "+latest+(releaseOffline?" · "+LT("Last known"):""):null;
    }
    private void SelectLatest(object sender,RoutedEventArgs e){
        var latest=Latest(homeAssetKind,architecture);
        if(latest==null||AnyFileOperationBusy)return;
        SearchBox.Clear();
        ReleasesList.SelectedItem=visibleReleases.FirstOrDefault(r=>r.Asset==latest);
    }
    private void CompleteRoute(){
        if(homeInspection!=null||architecture==null||selectedExe==null)return;
        if(autoRoutePending){
            autoRoutePending=false;
            if(architecture=="x86"){
                KitApi.SelectedItem=kitInstalledApi;
                HomeKitMode.IsChecked=true;
            }else if(architecture=="x64"){
                if(standaloneHome?.Files.Length==1){
                    var slot=Path.GetFileName(standaloneHome.Files[0].Path);
                    HomeStandaloneMode.IsChecked=true;
                    if(slot!=null&&StandalonePlan.IsSlot(slot))HomeProxySlot.SelectedItem=slot;
                }else if(homeAssetKind==MfgAssetKind.Helper||File.Exists(AddonTargetEvidence.AddonPath(selectedExe)))HomeAddonMode.IsChecked=true;
            }
        }
        if(homeInspection!=null)return;
        diskRevision++;
        if(kitTransaction!=null)diskHosts[selectedExe]=new(MfgAssetKind.Helper,selectedHostTag??"","Helper64 · "+kitStatus,sceneSummary??"",!kitStatus.Contains("⚠"));
        else if(architecture=="x86"&&kitStatus.Length>0)diskHosts[selectedExe]=new(MfgAssetKind.Helper,"","x86 · "+kitStatus,sceneSummary??"",false);
        else if(standaloneHome?.Files is [var one])diskHosts[selectedExe]=new(MfgAssetKind.Standalone,one.Artifact.Version,"Standalone "+one.Artifact.Version+" · "+Path.GetFileName(one.Path),sceneSummary??"",true);
        else if(selectedAddonEvidence is {Exists:true} proof&&proof.MatchesTarget(selectedGameRoot,selectedExe))
            diskHosts[selectedExe]=new(MfgAssetKind.Addon,proof.Version,"ReShade Add-on "+proof.Version,sceneSummary??"",true);
        else diskHosts.Remove(selectedExe);
        if(GameLibraryPage.IsVisible)RefreshLibrary();
    }
    private InstalledHost? InspectDisk(LibraryGame g){
        if(g.Executable==null)return null;
        try{
            var game=GameContext.Create(g.Root,g.Executable);
            if(GameKit.X86(g.Executable)){
                var owner=ReadLibraryRecovery(g.Root)?.KitOwner(game);
                var dir=Path.Combine(game.RuntimeDirectory,GameKit.Helper);
                if(owner==null)return File.Exists(Path.Combine(dir,"MFGUnlockHelper64.exe"))?new(MfgAssetKind.Helper,"","x86 · Helper64 ⚠",SdkOnDisk(dir),false):null;
                var k=owner.Value;
                var ok=k.Hashes.All(p=>{var path=Path.Combine(g.Root,p.Key);EvidencePolicy.SafePath(path);return File.Exists(path)&&SelfUpdateVerifier.Sha(path)==p.Value;});
                return new(MfgAssetKind.Helper,k.Receipt.Tag,"Helper64 "+k.Receipt.Tag+" · x86 · "+k.Receipt.Api+(ok?" · DXVK 3.2.1":" ⚠ SHA-256"),SdkOnDisk(dir),ok);
            }
            var found=StandalonePlan.FoundBeside(g.Executable).ToArray();
            var addon=AddonTargetEvidence.Read(g.Root,g.Executable);
            if(found.Length==1&&!addon.Exists)return new(MfgAssetKind.Standalone,found[0].Artifact.Version,"Standalone "+found[0].Artifact.Version+" · "+Path.GetFileName(found[0].Path),SdkOnDisk(game.RuntimeDirectory),true);
            if(found.Length==0&&addon.Exists)return new(MfgAssetKind.Addon,addon.Version,"ReShade Add-on "+addon.Version,SdkOnDisk(game.RuntimeDirectory),true);
        }catch(Exception e)when(e is not OutOfMemoryException){return null;}
        return null;
    }
    private static string SdkOnDisk(string dir){
        var folder=Path.Combine(dir,HostedStreamlineInstaller.Folder);
        EvidencePolicy.SafePath(folder);
        var count=HostedStreamlineInstaller.Files.Count(n=>File.Exists(Path.Combine(folder,n)));
        var dlss=File.Exists(Path.Combine(folder,"sl.dlss.dll"))&&File.Exists(Path.Combine(folder,"nvngx_dlss.dll"));
        return count>0||dlss?"Streamline · "+count+"/"+HostedStreamlineInstaller.Files.Count+(dlss?" · DLSS / DLAA":""):"";
    }
}
