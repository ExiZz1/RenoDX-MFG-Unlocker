using System.IO;
using System.Windows;
using System.Reflection.PortableExecutable;
namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private static string KitError(Exception error,UiLocalization language)
    {
        for(Exception? e=error;e!=null;e=e.InnerException){
            const string conflict="Helper64 conflict: ";
            if(e.Message.StartsWith(conflict,StringComparison.Ordinal))
                return language.Lookup("Helper64 conflict. Close the game and check the file. Nothing will be overwritten.")+"\n"+e.Message[conflict.Length..];
            var code=e is System.ComponentModel.Win32Exception win?win.NativeErrorCode:e.HResult&65535;
            if(code is 225 or 226)
                return language.Lookup("Windows blocked a component. Check Protection history. Do not disable protection or restore quarantined files.")+"\n"+error.Message;
        }
        return language.Lookup(error.Message)+"\n"+language.Lookup("Only for games without anti-cheat. Antivirus may block files. Do not disable protection.");
    }
    private string? kitTransaction;
    private string? architecture;
    private async Task InstallKit(MfgReleaseAsset asset){
        if(!HasCurrentExecutable()||AnyFileOperationBusy||homeAssetKind!=MfgAssetKind.Helper)return;
        var l=LocalizedPresentation.Language;
        addonInstallBusy=true;
        try{
            var game=StandaloneGame();var backup=CreateBackupService(game.Root);
            var api=KitApi.SelectedItem as string??throw new InvalidDataException("DX9 / DX11");
            var rev=homeAssetSelectionRevision;var selection=executableSelectionRevision;var options=Options;RenderStandaloneControls();
            bool Current()=>Dispatcher.Invoke(()=>selection==executableSelectionRevision&&options==Options&&rev==homeAssetSelectionRevision&&homeAssetKind==MfgAssetKind.Helper&&
                ReleasesList.SelectedItem is Release row && row.Asset==asset && KitApi.SelectedItem as string==api &&
                SamePath(selectedGameRoot,game.Root)&&SamePath(selectedExe,game.RuntimeExecutable));
            GameKit.Closed(game);
            if(!ShowThemeConfirmation("Helper64 · DXVK",l.Lookup("Only for games without anti-cheat. Antivirus may block files. Do not disable protection.")+"\n"+api+" · "+game.RuntimeExecutable))return;
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var client=new OfficialAddonEvidenceClient(AdaptiveStore);
            SetStatus(l.Lookup("Checking files…"));
            var pack=await client.DownloadKitAsync(asset,timeout.Token);
            var dx=await client.DxvkAsync(timeout.Token);
            var exeHash=await Task.Run(()=>SelfUpdateVerifier.Sha(game.RuntimeExecutable));
            var files=await Task.Run(()=>GameKit.Read(pack,asset.Digest,dx,api));
            var rows=await Task.Run(()=>backup.KitPreview(game,files,api));
            if(!Current())throw new IOException("Adaptive6.Stale");
            using var retained=new SceneRuntime.ExistingFiles();
            BackupTransactionFile[] extras=[];
            MfgReleaseAsset? paired=null;
            EvidenceSnapshot? snapshot=null;
            if(options.Scene){
                var linkedHash=EvidencePolicy.Id(files[GameKit.Helper+"/winmm.dll"]);
                paired=allReleases.Single(r=>r.Asset.Kind==MfgAssetKind.Standalone&&r.Asset.ReleaseId==asset.ReleaseId&&
                    r.Asset.Digest.Equals("sha256:"+linkedHash,StringComparison.OrdinalIgnoreCase)).Asset;
                snapshot=(await client.DownloadStandaloneAsync(paired,timeout.Token)).Snapshot;
                extras=await PrepareRuntime(game,snapshot,true,options.Dlss,retained,timeout.Token);
                if(!Current())throw new IOException("Adaptive6.Stale");
            }
            if(extras.Length==0&&rows.All(r=>string.Equals(r.ExpectedOriginalSha256,EvidencePolicy.Id(r.InstalledBytes),StringComparison.OrdinalIgnoreCase))){
                SetStatus("Helper64 · DXVK · SHA-256 ✓");return;
            }
            if(!await ConfirmBundle(game,asset,[..rows,..extras],api+" · "+game.RuntimeExecutable+"\n"+l.Lookup("Only for games without anti-cheat. Antivirus may block files. Do not disable protection.")))return;
            await client.CheckKitAsync(asset,timeout.Token);
            if(paired!=null)await client.RevalidateStandaloneAsync(paired,snapshot!.Binding,timeout.Token);
            var receipt=new KitReceipt(StandalonePlan.RelativeExe(game),asset.Tag,asset.Digest,api);
            var tx=await Task.Run(()=>backup.CommitKit(game,rows,receipt,()=>Current()&&SelfUpdateVerifier.Sha(game.RuntimeExecutable)==exeHash,extras));
            SetStatus("Helper64 · DXVK ✓ "+tx.TransactionId);
        }catch(Exception e){ShowThemeDialog("Helper64 · DXVK",KitError(e,l),true);}
        finally{addonInstallBusy=false;RefreshStandaloneObservation();}
    }
    private void KitRestore_Click(object sender,RoutedEventArgs args){
        if(!AnyFileOperationBusy&&kitTransaction!=null)OpenRecoveryPage(focusTransaction:kitTransaction);
    }
    private async Task InspectArchitecture(int revision,GameContext game,BackupRestoreService backup){
        try{
            var detail=await Task.Run(()=>{
                EvidencePolicy.SafePath(game.RuntimeExecutable);
                using var input=File.OpenRead(game.RuntimeExecutable);
                using var pe=new PEReader(input,PEStreamOptions.LeaveOpen);
                if(StandaloneBinary.NativeX64(pe,false))return ("x64",null as string,"");
                if(!GameKit.X86(game.RuntimeExecutable))return ("?",null,"");
                var owned=backup.KitOwner(game);
                var state=owned is {} kit ? kit.Receipt.Tag+" · "+kit.Receipt.Api+" · "+(kit.Hashes.All(p=>{
                    var file=Path.Combine(game.Root,p.Key);EvidencePolicy.SafePath(file);
                    return File.Exists(file)&&SelfUpdateVerifier.Sha(file)==p.Value;
                })?"SHA-256 ✓":"⚠ SHA-256") : File.Exists(Path.Combine(game.RuntimeDirectory,"vulkan-1.dll"))?"⚠ vulkan-1.dll":File.Exists(Path.Combine(game.RuntimeDirectory,GameKit.Helper,"MFGUnlockHelper64.exe"))?"⚠ Helper64":"";
                return ("x86",owned?.Id,state);
            });
            if(revision!=standaloneRevision)return;
            (architecture,kitTransaction,kitStatus)=detail;
            selectedHostTag=kitTransaction==null?null:kitStatus.Split(' ')[0];
            kitInstalledApi=kitTransaction==null?null:kitStatus.Split(' ')[2];
            if(kitTransaction!=null)kitStatus+=" · x86"+(kitStatus.Contains("⚠")?"":" · DXVK 3.2.1");
            var folder=Path.Combine(game.RuntimeDirectory,architecture=="x86"?GameKit.Helper:"",HostedStreamlineInstaller.Folder);
            var summary=await Task.Run(()=>{
                EvidencePolicy.SafePath(folder);
                var count=HostedStreamlineInstaller.Files.Count(n=>File.Exists(Path.Combine(folder,n)));
                var dlss=File.Exists(Path.Combine(folder,"sl.dlss.dll"))&&File.Exists(Path.Combine(folder,"nvngx_dlss.dll"));
                return count>0?"Streamline · "+count+"/"+HostedStreamlineInstaller.Files.Count+(dlss?"  ·  DLSS / DLAA":"")+"  ·  "+LocalizedPresentation.Language.Lookup("On disk"):null;
            });
            if(revision!=standaloneRevision)return;
            sceneSummary=summary;
            CompleteRoute();
            RenderShellGameContextCore(false);
        }catch(Exception){if(revision==standaloneRevision){architecture="?";RenderStandaloneControls();SetStatus(LocalizedPresentation.Language.Lookup("Not inspected"));}}
    }
    private string kitStatus="";
}