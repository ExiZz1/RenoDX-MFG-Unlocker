using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using static RenoDXMfgUnlocker.HostedStreamlineInstaller;

namespace RenoDXMfgUnlocker;

internal static class SceneRuntime
{
    // Identical SDK files belong to their original owner. Keep them read-locked
    // through consent and commit without adding them to our undo manifest.
    internal sealed class ExistingFiles : IDisposable
    {
        private readonly List<FileStream> held=[];
        internal string Digest(string path)
        {
            var stream=SelfUpdatePaths.ReadFile(path);
            held.Add(stream);
            return SelfUpdateVerifier.Sha(stream);
        }
        public void Dispose(){foreach(var stream in held)stream.Dispose();}
    }
    internal static bool ValidCompanionPath(string exe,string relative)
    {
        var name=Path.GetFileName(relative);
        return (Files.Contains(name)||name is "sl.dlss.dll" or "nvngx_dlss.dll" or "NVIDIA-Streamline-license.txt")
            && Path.Combine(Path.GetDirectoryName(exe)??"",Folder,name).Replace('\\','/')==relative;
    }
    internal static StreamlineSdkAsset Asset=>new(SdkName,SdkUrl,SdkSize,SdkSha256,Tag,Tag,null,SdkUrl);
    internal static BackupTransactionFile[] Prepare(GameContext g,string folder,EvidenceSnapshot snapshot,string archive,bool dlss,ExistingFiles? retained=null)
    {
        EvidencePolicy.Validate(snapshot);
        var helper=Path.Combine(g.RuntimeDirectory,GameKit.Helper);
        if(folder!=g.RuntimeDirectory && folder!=helper)throw new InvalidDataException("Unsafe target");
        var home=Path.Combine(folder,Folder);
        EvidencePolicy.SafePath(home);
        var src=snapshot.Sources.Single(x=>x.Path==StandaloneSettingsContract.Prefix+"xemfg/streamline_catalog.json");
        var loader=snapshot.Sources.Single(x=>x.Path==StandaloneSettingsContract.Prefix+"scene_feed/vendor/scene_feed/seat_dlssg.cpp");
        using var doc=JsonDocument.Parse(src.Text);
        var root=doc.RootElement;
        if(root.GetProperty("schema").GetInt32()!=1||root.GetProperty("url").GetString()!=SdkUrl||
           root.GetProperty("zip_size").GetInt64()!=SdkSize||root.GetProperty("folder").GetString()!=Folder||
           !loader.Text.Contains("L\""+Folder+"\"")||!loader.Text.Contains("LoadLibraryExW(path, nullptr, LOAD_WITH_ALTERED_SEARCH_PATH)"))
            throw new InvalidDataException("Unverified Scene Feed loader");
        var entries=root.GetProperty("files").EnumerateArray().ToArray();
        if(entries.Any(x=>x.GetProperty("required").GetBoolean()&&!Files.Contains(x.GetProperty("name").GetString())))throw new InvalidDataException("Unknown SDK dependency");
        EvidencePolicy.SafePath(archive);
        using var stream=SelfUpdatePaths.ReadFile(archive);
        if(stream.Length!=SdkSize||SelfUpdateVerifier.Sha(stream)!=SdkSha256)throw new InvalidDataException("SDK SHA-256");
        using var z=new ZipArchive(stream,ZipArchiveMode.Read);
        var rows=new List<BackupTransactionFile>();
        var members=Files.Concat(dlss?new[]{"sl.dlss.dll","nvngx_dlss.dll"}:Array.Empty<string>()).Append("NVIDIA-Streamline-license.txt");
        foreach(var name in members){
            bool dll=name.EndsWith(".dll");
            var item=entries.Single(x=>x.GetProperty("name").GetString()==name);
            var path=dll?"bin/x64/"+name:"license.txt";
            if(item.GetProperty("source").GetString()!=path||dll&&!loader.Text.Contains("L\""+name+"\""))throw new InvalidDataException(name);
            var member=z.Entries.Single(x=>x.FullName==path);
            if(member.Length is <1 or >134217728)throw new InvalidDataException(name);
            using var input=member.Open();
            var data=new byte[(int)member.Length];input.ReadExactly(data);
            if(input.ReadByte()!=-1||!EvidencePolicy.Id(data).Equals(item.GetProperty("sha256").GetString(),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException(name+" SHA-256");
            var dest=Path.Combine(home,name);EvidencePolicy.SafePath(dest);
            if(File.Exists(dest)){
                if((retained?.Digest(dest)??SelfUpdateVerifier.Sha(dest))!=item.GetProperty("sha256").GetString())throw new IOException("Conflict: "+dest);
                continue;
            }
            if(Directory.Exists(dest))throw new IOException(dest);
            rows.Add(new(Path.GetRelativePath(g.Root,dest).Replace('\\','/'),data,false));
        }
        return rows.ToArray();
    }
}

public partial class MainWindow
{
    private async void Scene_Click(object sender,RoutedEventArgs args){
        if(!HasCurrentExecutable()||AnyFileOperationBusy)return;
        var mode=homeAssetKind;var rev=executableSelectionRevision;
        using var retained=new SceneRuntime.ExistingFiles();
        var includeDlss=SceneDlss.IsChecked==true;
        var l=LocalizedPresentation.Language;
        addonInstallBusy=true;
        try{
            var g=StandaloneGame();var store=AdaptiveStore;var backup=CreateBackupService(g.Root);
            var kit=mode==MfgAssetKind.Helper;
            var folder=kit?Path.Combine(g.RuntimeDirectory,GameKit.Helper):g.RuntimeDirectory;
            var helperContext=kit?await Task.Run(()=>KitScope.Settings(g,backup)):null;
            if(kit&&helperContext?.HelperScope==null)throw new InvalidDataException("Helper64");
            var host=mode switch{
                MfgAssetKind.Helper=>Path.Combine(folder,"winmm.dll"),
                MfgAssetKind.Standalone=>StandaloneSettingsContract.Observe(g).Path,
                _=>AddonTargetEvidence.AddonPath(g.RuntimeExecutable)};
            var kind=mode==MfgAssetKind.Addon?mode:MfgAssetKind.Standalone;
            EvidencePolicy.SafePath(host);
            var artifact=kind==MfgAssetKind.Addon?ArtifactIdentity.Read(host):StandaloneBinary.Read(host)??throw new InvalidDataException(host);
            var snapshot=await Task.Run(()=>store.ApplicationBinding(artifact.Version,artifact.Sha256,kind).Match);
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
            if(snapshot==null){
                var release=allReleases.Single(x=>x.Asset.Kind==kind&&!x.Asset.Prerelease&&x.Asset.Digest.Equals("sha256:"+artifact.Sha256,StringComparison.OrdinalIgnoreCase));
                using var client=new OfficialAddonEvidenceClient(store);
                snapshot=(await client.BindAsync(host,release.Tag,release.AssetName,token:timeout.Token)).Snapshot;
            }
            if(snapshot==null||snapshot.Binding.Artifact!=artifact||!kit&&!StandalonePlan.Supports(g.SelectedApi,snapshot))throw new InvalidDataException(StandaloneSettingsContract.Provenance);
            var exeHash=await Task.Run(()=>SelfUpdateVerifier.Sha(g.RuntimeExecutable));
            void Guard(){
                if(!Dispatcher.Invoke(()=>rev==executableSelectionRevision&&homeAssetKind==mode&&StandaloneGame()==g&&includeDlss==(SceneDlss.IsChecked==true)))throw new IOException("Adaptive6.Stale");
                RuntimeTargetPolicy.Validate(g.Root,g.RuntimeExecutable,g.RuntimeDirectory,false);
                if(kit){
                    if(helperContext!.HelperScope!.Tag!=snapshot.Binding.Tag)throw new InvalidDataException("Adaptive6.Stale");
                    helperContext.HelperScope.Validate(helperContext);
                }
                else if(mode==MfgAssetKind.Standalone)StandaloneSettingsContract.Observe(g);
                else if(StandalonePlan.FoundBeside(g.RuntimeExecutable).Any())throw new IOException(StandaloneSettingsContract.Ambiguous);
                EvidencePolicy.SafePath(host);
                if(RuntimeTargetPolicy.ProcessIsRunning(g.RuntimeExecutable,out _)||SelfUpdateVerifier.Sha(g.RuntimeExecutable)!=exeHash||
                    !artifact.Sha256.Equals(SelfUpdateVerifier.Sha(host),StringComparison.OrdinalIgnoreCase))throw new IOException("Adaptive6.Stale");
            }
            await Task.Run(Guard);
            if(!ShowThemeConfirmation("Scene Feed · Streamline",SdkUrl+"\n"+SdkSha256))return;
            var sdk=await streamlineDownloads.DownloadAsync(SceneRuntime.Asset,null,timeout.Token);
            var rows=await Task.Run(()=>SceneRuntime.Prepare(g,folder,snapshot,sdk.FilePath,includeDlss,retained));
            await Task.Run(Guard);
            if(rows.Length==0){SetStatus("Streamline · SHA-256 ✓");return;}
            if(!ShowThemeConfirmation("Preview · Scene Feed",string.Join("\n",rows.Select(r=>Path.Combine(g.Root,r.RelativeTargetPath)))))return;
            var tx=await backup.ExecuteGuardedAsync(g.Root,rows,_=>Guard(),null,timeout.Token);
            SetStatus("Streamline · SHA-256 ✓ "+tx.TransactionId);
        }catch(Exception e){ShowThemeDialog("Scene Feed",l.Lookup(e.Message),true);}
        finally{addonInstallBusy=false;RefreshStandaloneObservation();}
    }
}