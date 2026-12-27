using System.Net.Http;
using System.IO;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal sealed class MultiChecks(string root, JsonElement release,bool offlineSource=false) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
    {
        var url=req.RequestUri!.AbsolutePath;
        if(offlineSource&&url.Contains("/git/trees/"))throw new HttpRequestException("Missing source");
        if(url.Contains("/contents/")){
            var path=url.Split("/contents/")[1].Split('?')[0];
            using var zip=System.IO.Compression.ZipFile.OpenRead(Path.Combine(root,"source.zip"));
            var item=zip.Entries.Single(e=>e.FullName.EndsWith("/"+path,StringComparison.Ordinal));
            using var s=item.Open();var b=new byte[item.Length];s.ReadExactly(b);
            using var tree=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"verified-tree.json")));
            var sha=tree.RootElement.GetProperty("tree").EnumerateArray().Single(n=>n.GetProperty("path").GetString()==path).GetProperty("sha").GetString();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(
                JsonSerializer.SerializeToUtf8Bytes(new{type="file",path,encoding="base64",content=Convert.ToBase64String(b),size=b.Length,sha}))});
        }
        var name=url.Contains("/git/trees/")?"verified-tree.json":url.Contains("/commits/")?"commit.json":url.Contains("/zip/")?"source.zip":Path.GetFileName(url);
        var bytes=url.Contains("/releases/tags/")?JsonSerializer.SerializeToUtf8Bytes(release):File.ReadAllBytes(Path.Combine(root,name));
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
    }
    internal static void BinaryOnly(){
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        var r=list.RootElement[0];var a=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Standalone);
        using var f=new StandalonePhase1Checks.Fixture();
        using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r,true));
        using var client=new OfficialAddonEvidenceClient(f.Store,http);
        var asset=client.PrepareStandaloneAsync(a,true,default).GetAwaiter().GetResult();
        if(asset.Snapshot!=null||f.Store.Find(a.Tag,a.Kind).Snapshot!=null)throw new Exception("Invented source evidence");
        var plan=StandalonePlan.InstallPreview(f.Game,"dxgi.dll",asset,f.Backup,_=>false);
        var tx=plan.CommitAssetAsync(asset,f.Backup,()=>true,_=>false,default).GetAwaiter().GetResult();
        f.Backup.RestoreAsync(f.Game.Root,tx.TransactionId).GetAwaiter().GetResult();
        try{StandalonePlan.InstallPreview(f.Game with {SelectedApi=ReShadeGraphicsApi.Direct3D11},"dxgi.dll",asset,f.Backup,_=>false);throw new Exception("Unverified DX11");}catch(InvalidDataException){}
    }
    internal static void CleanDx11(){
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        var r=list.RootElement.EnumerateArray().Single(x=>x.GetProperty("tag_name").GetString()=="2.0.0");
        var a=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Standalone);
        using var f=new StandalonePhase1Checks.Fixture();
        var game=f.Game with {SelectedApi=ReShadeGraphicsApi.Direct3D11};
        using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r,true));
        using var client=new OfficialAddonEvidenceClient(f.Store,http);
        var asset=client.PrepareStandaloneAsync(a,true,default,game.SelectedApi).GetAwaiter().GetResult();
        var plan=StandalonePlan.InstallPreview(game,"dxgi.dll",asset,f.Backup,_=>false);
        var tx=plan.CommitAssetAsync(asset,f.Backup,()=>true,_=>false,default).GetAwaiter().GetResult();
        if(asset.Snapshot!=null||!File.ReadAllBytes(plan.Target).SequenceEqual(asset.Bytes)||!SelfUpdateVerifier.Sha(plan.Target).Equals(asset.Binding.Artifact.Sha256,StringComparison.OrdinalIgnoreCase))throw new Exception("Clean install");
        f.Backup.RestoreAsync(game.Root,tx.TransactionId).GetAwaiter().GetResult();
        if(File.Exists(plan.Target))throw new Exception("Restore");
    }
    internal static void HostCycles(){
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        using var f=new StandalonePhase1Checks.Fixture();
        var game=f.Game with {SelectedApi=ReShadeGraphicsApi.Direct3D11};
        var ini=Path.Combine(game.RuntimeDirectory,"MFGAdaUnlock.ini");
        var reshade=Path.Combine(game.RuntimeDirectory,"ReShade.ini");
        File.WriteAllText(ini,"[SceneFeed]\r\nJitter=1\r\n[User]\r\nCustom=45\r\n");
        var before=File.ReadAllBytes(ini);
        File.WriteAllText(reshade,"[GENERAL]\r\nUserValue=1\r\n");
        var other=File.ReadAllBytes(reshade);
        var target=AddonTargetEvidence.AddonPath(game.RuntimeExecutable);
        var versions=new Stack<(string Id,byte[]? Original)>();
        foreach(var r in list.RootElement.EnumerateArray().Take(5).Reverse()){
            var a=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Addon);
            using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r));
            using var client=new OfficialAddonEvidenceClient(f.Store,http);
            var pack=client.DownloadAddonAsync(a,default).GetAwaiter().GetResult();
            pack.Revalidate(default).GetAwaiter().GetResult();
            var old=File.Exists(target)?File.ReadAllBytes(target):null;
            var tx=f.Backup.ExecuteAsync(game.Root,[new BackupTransactionFile(Path.GetRelativePath(game.Root,target),pack.Bytes,old!=null,old==null?null:SelfUpdateVerifier.Sha(target))]).GetAwaiter().GetResult();
            versions.Push((tx.TransactionId,old));
            var evidence=client.BindAsync(target,a.Tag,a.Name).GetAwaiter().GetResult().Snapshot!;
            var writer=new MfgUnlockSettingsService(true,MfgDynamicSettingsCatalog.ReviewedFallback());
            writer.SetAdaptive(AdaptiveHostSettings.Additional(evidence));
            var loaded=writer.Load(ini,game.Root,evidence.Binding.Artifact.Version);
            var feed=loaded.Settings.Where(s=>s.Definition.AdaptiveIdentity?.StartsWith("MFGAdaUnlock.ini|SceneFeed|")==true).ToArray();
            if(feed.Length==0){Console.WriteLine(a.Tag+" addon installation verified");continue;}
            var changes=System.Collections.Immutable.ImmutableDictionary.CreateRange(feed.ToDictionary(s=>s.Definition.EditId,s=>"0"));
            var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(game.Root,"..","catalog")),new(Path.Combine(game.Root,"..","approvals")),f.Store,_=>false);
            var plan=flow.PreviewSettingsAsync(flow.Context(game),[new(writer,loaded,changes)]).GetAwaiter().GetResult();
            if(!before.SequenceEqual(File.ReadAllBytes(ini)))throw new Exception("Preview wrote data");
            plan.Confirm(plan.Digest);
            var saved=flow.SaveAsync(plan,f.Backup).GetAwaiter().GetResult();
            var next=writer.Load(ini,game.Root,evidence.Binding.Artifact.Version);
            if(changes.Any(c=>next.Settings.Single(s=>s.Definition.EditId==c.Key).EffectiveValue!=c.Value)||!other.SequenceEqual(File.ReadAllBytes(reshade)))throw new Exception("Add-on settings");
            f.Backup.RestoreSettingsHistoryAsync(game.Root,saved.TransactionId).GetAwaiter().GetResult();
            if(!before.SequenceEqual(File.ReadAllBytes(ini)))throw new Exception("Config restore");
            Console.WriteLine(a.Tag+" addon transaction + "+feed.Length+" SceneFeed controls verified");
        }
        foreach(var (id,original) in versions){
            f.Backup.RestoreAsync(game.Root,id).GetAwaiter().GetResult();
            if(original==null?File.Exists(target):!File.ReadAllBytes(target).SequenceEqual(original))throw new Exception("Add-on restore");
        }
    }
    internal static void HelperAndFront(){
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        var r=list.RootElement.EnumerateArray().Single(x=>x.GetProperty("tag_name").GetString()=="2.1.0");
        var a=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Helper);
        var standalone=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Standalone);
        using var f=new StandalonePhase1Checks.Fixture();
        var g=f.Game;var exe=File.ReadAllBytes(g.RuntimeExecutable);
        exe[132]=0x4c;exe[133]=1;exe[152]=11;exe[153]=1;
        File.WriteAllBytes(g.RuntimeExecutable,exe);
        var files=GameKit.Read(File.ReadAllBytes(Path.Combine(dir,a.Tag,a.Name)),a.Digest,File.ReadAllBytes(Path.Combine(dir,"dxvk-3.2.1.tar.gz")),"DX9");
        var tx=f.Backup.CommitKit(g,f.Backup.KitPreview(g,files,"DX9"),new(StandalonePlan.RelativeExe(g),a.Tag,a.Digest,"DX9"),()=>true);
        using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r));
        using var client=new OfficialAddonEvidenceClient(f.Store,http);
        var helper=KitScope.Settings(g,f.Backup);
        var file=StandaloneSettingsContract.Observe(helper);
        var snapshot=client.BindAsync(file.Path,a.Tag,standalone.Name).GetAwaiter().GetResult().Snapshot!;
        if(!StandalonePlan.Supports(helper.SelectedApi,snapshot))throw new Exception("Vulkan front");
        var (writer,loaded)=StandaloneSettingsContract.ReadSettings(helper,file,MfgDynamicSettingsCatalog.ReviewedFallback(),
            KitScope.Editors(helper,snapshot,StandaloneSettingsContract.Review(snapshot)),AdaptiveHostSettings.Additional(snapshot));
        Console.WriteLine(a.Tag+" Helper64 "+string.Join(",",loaded.Settings.Select(s=>s.Definition.Key)));
        var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(g.Root,"..","catalog")),new(Path.Combine(g.Root,"..","approvals")),f.Store,_=>false);
        var edits=System.Collections.Immutable.ImmutableDictionary.CreateRange(loaded.Settings.ToDictionary(s=>s.Definition.EditId,s=>"0"));
        var ticket=flow.PreviewSettingsAsync(flow.Context(helper),[new(writer,loaded,edits)]).GetAwaiter().GetResult();
        ticket.Confirm(ticket.Digest);
        var proxy=Path.Combine(g.RuntimeDirectory,"vulkan-1.dll");
        File.WriteAllText(proxy,"different");
        try{flow.SaveAsync(ticket,f.Backup).GetAwaiter().GetResult();throw new Exception("Changed proxy permitted");}catch(InvalidDataException){}
        if(File.Exists(loaded.ConfigPath))throw new Exception("Stale settings write");
        File.WriteAllBytes(proxy,files["vulkan-1.dll"]);
        var fresh=flow.PreviewSettingsAsync(flow.Context(helper),[new(writer,loaded,edits)]).GetAwaiter().GetResult();
        fresh.Confirm(fresh.Digest);
        var saved=flow.SaveAsync(fresh,f.Backup).GetAwaiter().GetResult();
        if(writer.Load(loaded.ConfigPath,g.Root,file.Artifact.Version).Settings.Any(s=>s.EffectiveValue!="0"))throw new Exception("Reload");
        f.Backup.RestoreSettingsHistoryAsync(g.Root,saved.TransactionId).GetAwaiter().GetResult();
        if(File.Exists(loaded.ConfigPath))throw new Exception("Restore to absent");
        f.Backup.RestoreAsync(g.Root,tx.TransactionId).GetAwaiter().GetResult();
        using var desktop=new StandalonePhase1Checks.Fixture();
        var x64=desktop.Game with {SelectedApi=ReShadeGraphicsApi.Vulkan};
        var id=desktop.Store.Put(snapshot);
        var plan=StandalonePlan.Preview(x64,"winmm.dll",id,snapshot,desktop.Backup,_=>false);
        var result=plan.CommitAsync(files["MFGUnlock-Helper64/winmm.dll"],desktop.Store,desktop.Backup,()=>true,_=>false).GetAwaiter().GetResult();
        desktop.Backup.RestoreAsync(x64.Root,result.TransactionId).GetAwaiter().GetResult();
    }
    internal static void Maintenance(){
        using var f=new StandalonePhase1Checks.Fixture();
        var root=Path.Combine(f.Game.Root,"sessions");
        var paths=new List<string>();
        for(int i=0;i<4;i++){
            var dir=SelfUpdatePaths.NewSession(root);
            var exe=Path.Combine(dir,"original.exe");
            File.Copy(Path.Combine(AppContext.BaseDirectory,"RenoDX MFG Unlocker.exe"),exe);
            paths.Add(exe);
            var json=Path.Combine(dir,"result.json");
            File.WriteAllText(json,JsonSerializer.Serialize(new SelfUpdateResult(i==0?"Failed":"Installed","",true,false)));
            File.SetLastWriteTimeUtc(json,DateTime.UtcNow.AddDays(i-9));
            File.WriteAllText(Path.Combine(dir,"operation.json"),JsonSerializer.Serialize(new{Schema=1,Phase="Prepared",Target=Path.Combine(root,"RenoDX MFG Unlocker.exe"),OldSha256=SelfUpdateVerifier.Sha(exe),NewSha256=new string('a',64),Version="1.8.0"}));
        }
        SelfUpdatePaths.CleanupStaleSessions(root);
        if(!File.Exists(paths[0])||File.Exists(paths[1])||!File.Exists(paths[2])||!File.Exists(paths[3]))throw new Exception("Recovery retention");
    }
    internal static void Kits(){
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        var dx=File.ReadAllBytes(Path.Combine(dir,"dxvk-3.2.1.tar.gz"));
        foreach(var api in new[]{"DX9","DX11"}){
            using var f=new StandalonePhase1Checks.Fixture();
            var g=f.Game;var exe=File.ReadAllBytes(g.RuntimeExecutable);
            exe[132]=0x4c;exe[133]=1;exe[152]=11;exe[153]=1;
            File.WriteAllBytes(g.RuntimeExecutable,exe);
            var stack=new Stack<string>();
            var ini=Path.Combine(g.RuntimeDirectory,GameKit.Helper,"MFGAdaUnlock.ini");
            foreach(var r in list.RootElement.EnumerateArray().Take(2).Reverse()){
                var a=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Helper);
                using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r));
                using var client=new OfficialAddonEvidenceClient(f.Store,http);
                var pack=client.DownloadKitAsync(a,default).GetAwaiter().GetResult();
                var files=GameKit.Read(pack,a.Digest,dx,api);
                var rows=f.Backup.KitPreview(g,files,api);
                var tx=f.Backup.CommitKit(g,rows,new(StandalonePlan.RelativeExe(g),a.Tag,a.Digest,api),()=>true);
                stack.Push(tx.TransactionId);
                if(!File.Exists(ini))File.WriteAllText(ini,"[SceneFeed]\r\nJitter=0");
                if(files.Any(x=>!File.ReadAllBytes(Path.Combine(g.RuntimeDirectory,x.Key)).SequenceEqual(x.Value)))throw new Exception("incomplete");
                Console.WriteLine(api+" "+a.Tag+" OK");
            }
            if(api=="DX11"){
                var r=list.RootElement[0];
                var a=MfgReleaseAsset.Classify(r).Single(x=>x.Kind==MfgAssetKind.Standalone);
                using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),r));
                using var client=new OfficialAddonEvidenceClient(f.Store,http);
                var context=KitScope.Settings(g,f.Backup);
                var observed=StandaloneSettingsContract.Observe(context);
                var bound=client.BindAsync(observed.Path,a.Tag,a.Name).GetAwaiter().GetResult().Snapshot!;
                var before=File.ReadAllBytes(ini);
                var groups=KitScope.Editors(context,bound,StandaloneSettingsContract.Review(bound));
                var (writer,loaded)=StandaloneSettingsContract.ReadSettings(context,observed,MfgDynamicSettingsCatalog.ReviewedFallback(),groups,AdaptiveHostSettings.Additional(bound));
                if(loaded.Settings.Any(s=>writer.SectionFor(s.Definition)!="SceneFeed")||loaded.ConfigPath!=ini)throw new Exception("Helper scope");
                var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(g.Root,"..","catalog")),new(Path.Combine(g.Root,"..","approvals")),f.Store,_=>false);
                var edits=System.Collections.Immutable.ImmutableDictionary<string,string>.Empty.Add(loaded.Settings.Single(s=>s.Definition.Key=="Jitter").Definition.EditId,"1");
                var ticket=flow.PreviewSettingsAsync(flow.Context(context),[new(writer,loaded,edits)]).GetAwaiter().GetResult();
                ticket.Confirm(ticket.Digest);
                var change=flow.SaveAsync(ticket,f.Backup).GetAwaiter().GetResult();
                if(writer.Load(ini,g.Root,observed.Artifact.Version).Settings.Single(s=>s.Definition.Key=="Jitter").EffectiveValue!="1"||File.Exists(Path.Combine(g.RuntimeDirectory,"MFGAdaUnlock.ini")))throw new Exception("Helper reload");
                f.Backup.RestoreSettingsHistoryAsync(g.Root,change.TransactionId).GetAwaiter().GetResult();
                if(!File.ReadAllBytes(ini).SequenceEqual(before))throw new Exception("Helper restore");
                Console.WriteLine("Helper settings "+loaded.Settings.Count()+" OK");
                var sdk=SceneRuntime.Prepare(g,context.RuntimeDirectory,bound,Environment.GetEnvironmentVariable("RENODX_TEST_STREAMLINE_ARCHIVE")!,true);
                if(sdk.Length!=9||!sdk.All(x=>x.RelativeTargetPath.Contains(GameKit.Helper+"/")))throw new Exception("Helper SDK target");
                var staged=f.Backup.ExecuteAsync(g.Root,sdk).GetAwaiter().GetResult();
                f.Backup.RestoreAsync(g.Root,staged.TransactionId).GetAwaiter().GetResult();
                Console.WriteLine("Helper Streamline Restore OK");
            }
            foreach(var id in stack)f.Backup.RestoreAsync(g.Root,id).GetAwaiter().GetResult();
            var next=MfgReleaseAsset.Classify(list.RootElement[0]).Single(x=>x.Kind==MfgAssetKind.Helper);
            var contents=GameKit.Read(File.ReadAllBytes(Path.Combine(dir,next.Tag,next.Name)),next.Digest,dx,api);
            var unowned=Path.Combine(g.RuntimeDirectory,GameKit.Helper,"dxgi.dll");
            File.WriteAllText(unowned,"foreign");
            try{f.Backup.KitPreview(g,contents,api);throw new Exception("Unmanaged helper proxy");}catch(IOException){}
            File.Delete(unowned);
            var clean=f.Backup.KitPreview(g,contents,api);
            if(clean.Length!=contents.Count)throw new Exception("Reinstall with existing config");
            var receipt=new KitReceipt(StandalonePlan.RelativeExe(g),next.Tag,next.Digest,api);
            var first=f.Backup.CommitKit(g,clean,receipt,()=>true);
            var damaged=Path.Combine(g.RuntimeDirectory,GameKit.Dx(api)[0]);
            File.Delete(damaged);
            var repair=f.Backup.CommitKit(g,f.Backup.KitPreview(g,contents,api),receipt,()=>true);
            if(!File.ReadAllBytes(damaged).SequenceEqual(contents[GameKit.Dx(api)[0]]))throw new Exception("DXVK repair");
            f.Backup.RestoreAsync(g.Root,repair.TransactionId).GetAwaiter().GetResult();
            if(File.Exists(damaged))throw new Exception("Repair restore");
            File.WriteAllBytes(damaged,contents[GameKit.Dx(api)[0]]);
            f.Backup.RestoreAsync(g.Root,first.TransactionId).GetAwaiter().GetResult();
            Console.WriteLine(api+" missing-file repair and reverse restore OK");
            if(File.Exists(Path.Combine(g.RuntimeDirectory,"vulkan-1.dll"))||File.ReadAllText(ini)!="[SceneFeed]\r\nJitter=0")throw new Exception("kit restore");
        }
    }
    internal static void Run()
    {
        var dir=Environment.GetEnvironmentVariable("RENODX_180")??throw new SkipCheckException("Official pinned sources required");
        using var list=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"releases.json")));
        using var f=new StandalonePhase1Checks.Fixture();
        var tx=new Stack<(string Id,string Path,byte[]? Old)>();
        foreach(var release in list.RootElement.EnumerateArray().Take(5).Reverse()){
            var assets=MfgReleaseAsset.Classify(release).ToArray();
            var a=assets.Single(x=>x.Kind==MfgAssetKind.Standalone);
            Console.WriteLine(a.Tag);
            using var http=new HttpClient(new MultiChecks(Path.Combine(dir,a.Tag),release));
            using var client=new OfficialAddonEvidenceClient(f.Store,http);
            var addon=client.DownloadAddonAsync(assets.Single(x=>x.Kind==MfgAssetKind.Addon),default).GetAwaiter().GetResult();
            addon.Revalidate(default).GetAwaiter().GetResult();
            var p=client.DownloadStandaloneAsync(a,default).GetAwaiter().GetResult();
            client.RevalidateStandaloneAsync(a,p.Snapshot.Binding,default).GetAwaiter().GetResult();
            var addonBound=client.BindAsync(Path.Combine(dir,a.Tag,MfgReleaseAsset.AddonName),a.Tag,MfgReleaseAsset.AddonName).GetAwaiter().GetResult().Snapshot??throw new Exception("addon binding");
            var addWriter=new MfgUnlockSettingsService(true,MfgDynamicSettingsCatalog.ReviewedFallback());
            addWriter.SetAdaptive(AdaptiveHostSettings.Additional(addonBound));
            Console.WriteLine("Add-on definitions "+(addWriter.DefinitionsFor(a.Tag).Count+new MfgUnlockSettingsService(false,MfgDynamicSettingsCatalog.ReviewedFallback()).DefinitionsFor(a.Tag).Count));
            var game=f.Game with {SelectedApi=a.Tag.StartsWith("2.")?ReShadeGraphicsApi.Direct3D11:ReShadeGraphicsApi.Direct3D12};
            var plan=StandalonePlan.Preview(game,"dxgi.dll",p.Identity,p.Snapshot,f.Backup,_=>false);
            var prior=File.Exists(plan.Target)?File.ReadAllBytes(plan.Target):null;
            var result=f.Commit(plan,p.Bytes);
            tx.Push((result.TransactionId,plan.Target,prior));
            if(!File.ReadAllBytes(plan.Target).SequenceEqual(p.Bytes))throw new Exception("install");
            var snapshot=f.Store.Load(p.Identity);
            var files=snapshot.Sources.ToDictionary(x=>x.Path,x=>x.Text);
            var analysis=MfgUpstreamSettingsAnalyzer.Analyze(new(a.Tag,snapshot.Binding.Commit,files.Where(x=>MfgUpstreamSettingsAnalyzer.SafeSourcePath(x.Key)).ToDictionary()),default);
            Console.WriteLine($"Install {game.SelectedApi} OK; blobs {files.Count}; parsed {analysis.ParsedCount}/{analysis.DeclarationCount}");
            if(a.Tag=="2.1.1"){
                var cache=Environment.GetEnvironmentVariable("RENODX_TEST_INTEL_CACHE")!;
                var intel=new IntelRuntimeService(Path.GetDirectoryName(cache)!,null,f.Store);
                var package=new VerifiedIntelRuntime(cache);
                var d12=game with {SelectedApi=ReShadeGraphicsApi.Direct3D12};
                var ip=intel.PreviewAsync(package,d12,d12.RuntimeDirectory,true,IntelIntegration.D3D12).GetAwaiter().GetResult();
                var it=intel.InstallAsync(package,ip,true,f.Backup).GetAwaiter().GetResult()!;
                f.Backup.RestoreAsync(game.Root,it.TransactionId).GetAwaiter().GetResult();
                Console.WriteLine("Intel pair D3D12 OK");
                var rows=SceneRuntime.Prepare(game,game.RuntimeDirectory,snapshot,Environment.GetEnvironmentVariable("RENODX_TEST_STREAMLINE_ARCHIVE")!,true);
                if(rows.Length!=9)throw new Exception("SDK count");
                var sdk=f.Backup.ExecuteAsync(game.Root,rows).GetAwaiter().GetResult();
                if(SceneRuntime.Prepare(game,game.RuntimeDirectory,snapshot,Environment.GetEnvironmentVariable("RENODX_TEST_STREAMLINE_ARCHIVE")!,true).Length!=0)throw new Exception("SDK repeat");
                f.Backup.RestoreAsync(game.Root,sdk.TransactionId).GetAwaiter().GetResult();
                Console.WriteLine("Streamline + DLSS: OK");
            }
            var editors=StandaloneSettingsContract.Review(snapshot);
            var extra=AdaptiveHostSettings.Additional(snapshot);
            var file=StandalonePlan.FoundBeside(game.RuntimeExecutable).Single();
            var (writer,loaded)=StandaloneSettingsContract.ReadSettings(game,file,MfgDynamicSettingsCatalog.ReviewedFallback(),editors,extra);
            Console.WriteLine($"groups {editors} extra={extra.Length} rows={loaded.Settings.Count()}");
                        if(a.Tag.StartsWith("2.")){
                var ini=Path.Combine(game.RuntimeDirectory,"MFGAdaUnlock.ini");
                File.WriteAllText(ini,"; kept\r\n[Other]\r\nJitter=1\r\n");
                var original=File.ReadAllBytes(ini);
                loaded=writer.Load(ini,game.Root,file.Artifact.Version);
                Console.WriteLine($"supported {loaded.IsSupportedAddonVersion} "+string.Join(",",extra.Select(x=>x.Key)));
                var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(game.Root,"..","catalog")),new(Path.Combine(game.Root,"..","approvals")),f.Store,_=>false);
                var edits=extra.Where(d=>d.Section=="SceneFeed").ToDictionary(d=>d.EditId,d=>"0");
                edits.Add("FidelityFX","0");
                var ticket=flow.PreviewSettingsAsync(flow.Context(game),[new(writer,loaded,System.Collections.Immutable.ImmutableDictionary.CreateRange(edits))]).GetAwaiter().GetResult();
                ticket.Confirm(ticket.Digest);
                var change=flow.SaveAsync(ticket,f.Backup).GetAwaiter().GetResult();
                var current=writer.Load(ini,game.Root,file.Artifact.Version);
                if(edits.Any(x=>current.Settings.Single(s=>s.Definition.EditId==x.Key).EffectiveValue!=x.Value))throw new Exception("Reload");
                f.Backup.RestoreSettingsHistoryAsync(game.Root,change.TransactionId).GetAwaiter().GetResult();
                if(!original.SequenceEqual(File.ReadAllBytes(ini)))throw new Exception("Restore");
            }
            if(editors==StandaloneEditors.None){var session=new ReviewAnalysisSession(files);Console.WriteLine(session.Index.Documents.Count);}
        }
        foreach(var (id,path,old) in tx){
            f.Backup.RestoreAsync(f.Game.Root,id).GetAwaiter().GetResult();
            if(old==null?File.Exists(path):!File.ReadAllBytes(path).SequenceEqual(old))throw new Exception("restore");
        }
    }
}