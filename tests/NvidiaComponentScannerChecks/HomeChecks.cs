using RenoDXMfgUnlocker;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;

internal static class HomeChecks
{
    internal static void Discovery(){
        using var f=new StandalonePhase1Checks.Fixture();
        var game=new LibraryGame(f.Game.Root,"Test",Executable:Path.Combine(f.Game.Root,"reinstall.exe"));
        if(MainWindow.Locate(game,false)!=MainWindow.Availability.Missing)throw new Exception("Stale game");
        File.WriteAllText(game.Executable!,"fixture");
        if(MainWindow.Locate(game,false)!=MainWindow.Availability.Present)throw new Exception("Reinstall");
        if(MainWindow.Locate(game with{SteamId="123",Root=Path.Combine(game.Root,"offline","Game")},false)!=MainWindow.Availability.Offline)
            throw new Exception("Unavailable library");
        var a=new MfgReleaseAsset(MfgAssetKind.Addon,"2.2.0",MfgReleaseAsset.AddonName,1,1,"",1,"sha256:"+new string('a',64),false);
        var h=a with{Tag="2.1.0",Kind=MfgAssetKind.Helper,Name=MfgReleaseAsset.KitName};
        MfgReleaseAsset[] assets=[a,h,h with{Tag="3.0",Prerelease=true},a with{Tag="4.0",Digest=""}];
        if(MainWindow.LatestAsset(assets,h.Kind,"x86")!=h||MainWindow.LatestAsset(assets,a.Kind,"x64")!=a||
           MainWindow.LatestAsset(assets,h.Kind,"x64")!=null||MainWindow.LatestAsset(assets,MfgAssetKind.Standalone,"x64")!=null)
            throw new Exception("Distribution mix");
        if(new[]{"Assembly-CSharp.dll","lang.dll","Mono.Security.dll","Boo.Lang.dll"}.Any(LibraryComponentSummary.Relevant)||
           !new[]{"sl.common.dll","d3d9.dll","winmm.dll","libxell.dll"}.All(LibraryComponentSummary.Relevant))throw new Exception("Display filter");
    }
    internal static void Merge(){
        using var f=new StandalonePhase1Checks.Fixture();
        var g=f.Game;var exe=g.RuntimeExecutable;
        var service=new BackupRestoreService(Path.Combine(Path.GetDirectoryName(g.Root)!,"merge"),new("Game",StandalonePlan.RelativeExe(g)));
        var file=Path.Combine(g.RuntimeDirectory,"MFGAdaUnlock.ini");
        var relative=Path.GetRelativePath(g.Root,file).Replace('\\','/');
        var dir=Environment.GetEnvironmentVariable("MERGE_INPUT");
        byte[] Read(string part,string language,int scale)=>string.IsNullOrEmpty(dir)?
            Encoding.UTF8.GetBytes($"[Panel]\r\nLanguage={language}\r\nWindowScale={scale}\r\n"):
            File.ReadAllBytes(part==""?Environment.GetEnvironmentVariable("MERGE_CURRENT")!:Path.Combine(dir,part,"0000.bin"));
        var before=Read("originals","ru",150);var saved=Read("installed","ru",140);var live=Read("","uk",140);
        File.WriteAllBytes(file,before);
        var tx=service.ExecuteAsync(g.Root,[new(relative,saved)]).Result;
        ConfigMerge? Preview()=>service.PreviewMerge(g.Root,tx.TransactionId,exe);
        if(Preview()!=null||!service.PreviewRestore(g.Root,tx.TransactionId).CanRestore)throw new Exception("Whole");
        File.WriteAllBytes(file,live);
        var plan=Preview()??throw new Exception("Missing merge");
        if(plan.Conflict||!plan.Summary.Contains("WindowScale"))throw new Exception(plan.Summary);
        File.WriteAllText(file,Encoding.UTF8.GetString(live).Replace("WindowScale=140","WindowScale=170"));
        if(Preview() is not {Conflict:true})throw new Exception("Expected conflict");
        try{service.CommitMerge(g.Root,exe,plan,()=>true);throw new Exception("Stale");}catch(IOException){}
        File.WriteAllBytes(file,live);
        var merged=service.CommitMerge(g.Root,exe,plan,()=>true);
        if(!File.ReadAllBytes(file).SequenceEqual(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(live).Replace("WindowScale=140","WindowScale=150"))))throw new Exception("Unrelated edits lost");
        service.RestoreAsync(g.Root,merged.TransactionId).GetAwaiter().GetResult();
        if(!File.ReadAllBytes(file).SequenceEqual(live))throw new Exception("Undo merge");
        File.AppendAllText(Path.Combine(tx.TransactionDirectory,"installed","0000.bin"),"!");
        if(Preview()!=null)throw new Exception("Tampered snapshot");
        Console.WriteLine(plan.Summary+" · "+(string.IsNullOrEmpty(dir)?"fixture":"local snapshots"));
    }
    internal static void ProxyUpdate()
    {
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        var fixture=Environment.GetEnvironmentVariable("RENODX_PROXY_FIXTURE")??throw new SkipCheckException("External x64 proxy fixture required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        using var f=new StandalonePhase1Checks.Fixture();
        OfficialAddonEvidenceClient.InstallAsset Package(string tag)
        {
            var r=list.RootElement.EnumerateArray().Single(x=>x.GetProperty("tag_name").GetString()==tag);
            var asset=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Standalone);
            using var http=new HttpClient(new MultiChecks(Path.Combine(dir,tag),r,true));
            using var c=new OfficialAddonEvidenceClient(f.Store,http);
            return c.PrepareStandaloneAsync(asset,true,default).GetAwaiter().GetResult();
        }
        var old=Package("2.0.0");
        var next=Package("2.1.1");
        var g=f.Game;
        var foreign=Path.Combine(g.RuntimeDirectory,"winmm.dll");
        var target=Path.Combine(g.RuntimeDirectory,"dxgi.dll");
        File.Copy(fixture,foreign);
        var sha=SelfUpdateVerifier.Sha(fixture);
        void Verify(string? expected)
        {
            if(SelfUpdateVerifier.Sha(foreign)!=sha || (expected==null?File.Exists(target):
                !string.Equals(SelfUpdateVerifier.Sha(target),expected,StringComparison.OrdinalIgnoreCase)))throw new Exception("Unexpected proxy state");
        }
        void Block(Action call){try{call();}catch(IOException){return;}throw new Exception("Missing protection");}
        StandalonePlan Preview(ReleaseBinding? previous=null)=>StandalonePlan.InstallPreview(g,"dxgi.dll",next,f.Backup,_=>false,manual:previous);
        BackupTransactionResult Commit(StandalonePlan p,string consent)=>p.CommitAssetAsync(next,f.Backup,()=>true,_=>false,default,proxyConsent:consent).GetAwaiter().GetResult();
        var clean=Preview();
        if(clean.ConfirmProxies(_=>false)!=null)throw new Exception("Cancellation");
        Block(()=>Commit(clean,""));
        Verify(null);
        var accepted=clean.ConfirmProxies(names=>names.Contains("winmm.dll"))??throw new Exception("Warning");
        File.AppendAllText(foreign,"!");
        Block(()=>Commit(clean,accepted));
        File.Copy(fixture,foreign,true);
        var tx=Commit(Preview(),accepted);
        Verify(next.Binding.Artifact.Sha256);
        f.Backup.RestoreAsync(g.Root,tx.TransactionId).GetAwaiter().GetResult();
        Verify(null);
        File.Copy(foreign,target);
        Block(()=>Preview());
        Verify(sha);
        File.WriteAllBytes(target,old.Bytes);
        var duplicate=Path.Combine(g.RuntimeDirectory,"version.dll");
        File.WriteAllBytes(duplicate,next.Bytes);
        Block(()=>Preview(old.Binding));
        File.Delete(duplicate);
        var update=Preview(old.Binding);
        if(update.ConfirmProxies(_=>false)!=null)throw new Exception("Update cancellation");
        Verify(old.Binding.Artifact.Sha256);
        var upgraded=Commit(update,update.ConfirmProxies(_=>true)!);
        Verify(next.Binding.Artifact.Sha256);
        f.Backup.RestoreAsync(g.Root,upgraded.TransactionId).GetAwaiter().GetResult();
        Verify(old.Binding.Artifact.Sha256);
        Console.WriteLine("Clean install + manual 2.0.0 -> 2.1.1 + both restores, cancel, stale, target, duplicate OK. Companion "+sha);
    }

    internal static void Bundle(){
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        var r=list.RootElement[0];var assets=MfgReleaseAsset.Classify(r);
        var a=assets.Single(x=>x.Kind==MfgAssetKind.Standalone);
        using var f=new StandalonePhase1Checks.Fixture();
        using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r));
        using var c=new OfficialAddonEvidenceClient(f.Store,http);
        var addon=assets.Single(x=>x.Kind==MfgAssetKind.Addon);
        var data=c.DownloadAddonAsync(addon,default).Result;
        if(c.SceneAddon(addon,data.Bytes,default).Result.Binding.Artifact!=ArtifactIdentity.Read(Path.Combine(dir,a.Tag,addon.Name)))throw new Exception("Scene addon");
        var p=c.PrepareStandaloneAsync(a,false,default).Result;
        var g=f.Game;
        var sdk=SceneRuntime.Prepare(g,g.RuntimeDirectory,p.Snapshot!,Environment.GetEnvironmentVariable("RENODX_TEST_STREAMLINE_ARCHIVE")!,true);
        var existing=Path.Combine(g.Root,sdk[0].RelativeTargetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);File.WriteAllBytes(existing,sdk[0].InstalledBytes);
        using var retained=new SceneRuntime.ExistingFiles();
        var rows=SceneRuntime.Prepare(g,g.RuntimeDirectory,p.Snapshot!,Environment.GetEnvironmentVariable("RENODX_TEST_STREAMLINE_ARCHIVE")!,true,retained);
        try{using var write=File.OpenWrite(existing);throw new Exception("SDK changed during preview");}catch(IOException){}
        var addonPath=AddonTargetEvidence.AddonPath(g.RuntimeExecutable);
        var addonStore=new BackupRestoreService(Path.Combine(Path.GetDirectoryName(g.Root)!,"combined"),new("Game",StandalonePlan.RelativeExe(g)));
        var addonTx=addonStore.ExecuteGuardedAsync(g.Root,[..rows,new BackupTransactionFile(Path.GetRelativePath(g.Root,addonPath),data.Bytes,false)],i=>{},null,default).Result;
        if(!StandalonePlan.Conflicts(g,Path.Combine(g.RuntimeDirectory,"dxgi.dll")).Any())throw new Exception("Dual host");
        addonStore.RestoreWithContextAsync(g.Root,addonTx.TransactionId,()=>true).GetAwaiter().GetResult();
        if(File.Exists(addonPath)||rows.Any(row=>File.Exists(Path.Combine(g.Root,row.RelativeTargetPath))))throw new Exception("Addon bundle restore");
        Console.WriteLine("Add-on + Scene Feed restore and existing component lease OK");
        var winmm=Path.Combine(g.RuntimeDirectory,"winmm.dll");
        using(var z=ZipFile.OpenRead(Path.Combine(dir,"..","dev2","Ultimate-ASI-Loader_x64.zip")))
            z.Entries.Single(e=>e.Name=="dinput8.dll").ExtractToFile(winmm);
        var plan=StandalonePlan.InstallPreview(g,"dxgi.dll",p,f.Backup,_=>false);
        var consent=plan.ConfirmProxies(names=>names.Contains("winmm.dll"))??throw new Exception("ASI");
        if(consent.Length!=64)throw new Exception("ASI hash");
        try{plan.CommitAssetAsync(p,f.Backup,()=>true,_=>false,default,i=>{if(i==2)throw new IOException("injected");},rows,consent).GetAwaiter().GetResult();throw new Exception("Missing failure");}
        catch(Exception e)when(e.ToString().Contains("injected")){}
        void Clean(){
            if(rows.Any(x=>File.Exists(Path.Combine(g.Root,x.RelativeTargetPath)))||!File.ReadAllBytes(existing).SequenceEqual(sdk[0].InstalledBytes)||
               SelfUpdateVerifier.Sha(winmm).ToUpperInvariant()!=consent)throw new Exception("Partial or unrelated change");
        }
        Clean();
        var tx=plan.CommitAssetAsync(p,f.Backup,()=>true,_=>false,default,dependencies:rows,proxyConsent:consent).Result;
        if(f.Backup.FindManagedStandalone(g,plan.RelativeTarget,plan.AssetSha256)==null)throw new Exception("Owner");
        f.Backup.RestoreAsync(g.Root,tx.TransactionId).GetAwaiter().GetResult();
        Clean();
        if(File.Exists(plan.Target))throw new Exception("Proxy retained");
        File.WriteAllBytes(plan.Target,p.Bytes);
        var manual=StandalonePlan.InstallPreview(g,"dxgi.dll",p,f.Backup,_=>false,manual:p.Binding);
        var adopted=manual.CommitAssetAsync(p,f.Backup,()=>true,_=>false,default,dependencies:rows,proxyConsent:consent).Result;
        f.Backup.RestoreAsync(g.Root,adopted.TransactionId).GetAwaiter().GetResult();
        Clean();
        if(!File.ReadAllBytes(plan.Target).SequenceEqual(p.Bytes))throw new Exception("Manual proxy lost");
        File.AppendAllText(winmm,"!");
        if(!StandalonePlan.Conflicts(g,plan.Target).Any())throw new Exception("Unknown loader");
        using var x86=new StandalonePhase1Checks.Fixture();
        var game=x86.Game;
        var exe=File.ReadAllBytes(game.RuntimeExecutable);
        exe[132]=0x4c;exe[133]=1;exe[152]=11;exe[153]=1;
        File.WriteAllBytes(game.RuntimeExecutable,exe);
        var kit=assets.Single(x=>x.Kind==MfgAssetKind.Helper);
        var files=GameKit.Read(c.DownloadKitAsync(kit,default).Result,kit.Digest,File.ReadAllBytes(Path.Combine(dir,"dxvk-3.2.1.tar.gz")),"DX9");
        if(!files[GameKit.Helper+"/winmm.dll"].SequenceEqual(p.Bytes))throw new Exception("Kit host mismatch");
        var helperFolder=Path.Combine(game.RuntimeDirectory,GameKit.Helper);
        var extra=SceneRuntime.Prepare(game,helperFolder,p.Snapshot!,Environment.GetEnvironmentVariable("RENODX_TEST_STREAMLINE_ARCHIVE")!,true);
        var alternate=Path.Combine(game.RuntimeDirectory,"old-mfgunlock.addon64");
        File.WriteAllBytes(alternate,data.Bytes);
        try{x86.Backup.KitPreview(game,files,"DX9");throw new Exception("Competing Add-on");}catch(IOException){}
        File.Delete(alternate);
        var kitTx=x86.Backup.CommitKit(game,x86.Backup.KitPreview(game,files,"DX9"),new(StandalonePlan.RelativeExe(game),kit.Tag,kit.Digest,"DX9"),()=>true,extra);
        var scope=KitScope.Settings(game,x86.Backup);(scope.HelperScope??throw new Exception("Helper owner")).Validate(scope);
        if(!StandalonePlan.Conflicts(game,Path.Combine(game.RuntimeDirectory,"winmm.dll")).Any())throw new Exception("Helper not detected");

        const string closed="2147483647 0 1 134427932645887692";
        var source=Environment.GetEnvironmentVariable("RENODX_HELPER_ARTIFACTS");
        string[] names=["MFGAdaUnlock.ini","MFGUnlock-Core.ini","ReShade.ini","MFGAdaUnlock.session","MFGUnlock-Core.log","MFGUnlock-Core.log.prev"];
        byte[] Bytes(string n)=>string.IsNullOrEmpty(source)?Encoding.UTF8.GetBytes(n.EndsWith(".session")?closed:n.EndsWith(".ini")?"[Panel]\r\nLanguage=uk":"runtime "+n):File.ReadAllBytes(Path.Combine(source,n));
        var preserved=names.ToDictionary(n=>n,Bytes);
        var log=Path.Combine(helperFolder,"MFGUnlock-Core.log");
        foreach(var n in names.Take(4))File.WriteAllBytes(Path.Combine(helperFolder,n),preserved[n]);
        File.WriteAllBytes(log,preserved["MFGUnlock-Core.log.prev"]);
        File.Move(log,log+".prev",true);
        File.WriteAllBytes(log,preserved["MFGUnlock-Core.log"]);
        void VerifyPreserved(){
            foreach(var pair in preserved)if(!File.ReadAllBytes(Path.Combine(helperFolder,pair.Key)).SequenceEqual(pair.Value))throw new Exception("Changed "+pair.Key);
        }
        Console.WriteLine($"Helper64 cycle: {kitTx.TransactionId.Length>0}, {files.Count+extra.Length} files, {names.Length} runtime artifacts, local snapshot={source!=null}");
        x86.Backup.RestoreAsync(game.Root,kitTx.TransactionId).GetAwaiter().GetResult();
        if(files.Keys.Any(n=>File.Exists(Path.Combine(game.RuntimeDirectory,n)))||extra.Any(row=>File.Exists(Path.Combine(game.Root,row.RelativeTargetPath))))throw new Exception("Helper residue");
        VerifyPreserved();
        foreach(var n in new[]{"MFGAdaUnlock.profiles.json","sl.log","MFGUnlock-Core-crash.log","MFGAdaUnlock-crash-456.dmp","MFGAdaUnlock-vramtrace.txt","MFGAdaUnlock.safe-mode"}){
            var bytes=Encoding.ASCII.GetBytes("0");preserved[n]=bytes;File.WriteAllBytes(Path.Combine(helperFolder,n),bytes);
        }
        var again=x86.Backup.KitPreview(game,files,"DX9");
        var reinstall=x86.Backup.CommitKit(game,again,new(StandalonePlan.RelativeExe(game),kit.Tag,kit.Digest,"DX9"),()=>true,extra);
        x86.Backup.RestoreAsync(game.Root,reinstall.TransactionId).GetAwaiter().GetResult();
        VerifyPreserved();
        if(files.Keys.Any(n=>File.Exists(Path.Combine(game.RuntimeDirectory,n)))||extra.Any(row=>File.Exists(Path.Combine(game.Root,row.RelativeTargetPath))))throw new Exception("Reinstall restore");
        void Block(string name,string content){
            var file=Path.Combine(helperFolder,name);
            File.WriteAllText(file,content);
            try{x86.Backup.KitPreview(game,files,"DX9");throw new Exception("Foreign or active file accepted");}
            catch(IOException e)when(e.Message.Contains("Helper64 conflict")){}
            if(File.ReadAllText(file)!=content)throw new Exception("Foreign file changed");
            File.Delete(file);
        }
        Block("other.log.prev","unknown");Block("MFGUnlock-Core.log.prev.exe","other");
        Block("MFGUnlock-Core.log.prev.prev","unknown");Block("custom.ini","unknown");Block("other.log","other");
        Block("MFGAdaUnlock.safe-mode",Environment.ProcessId.ToString());
        Block("other.session",closed);Block("other.dll","foreign");Block("MFGAdaUnlock.session","bad");
        Block("MFGAdaUnlock.session",$"{Environment.ProcessId} 0 1 {DateTime.UtcNow.ToFileTimeUtc()}");
        Console.WriteLine("Helper64 + DXVK + Streamline + DLSS: restore, reinstall, restore, foreign files and active session OK");
    }
}
