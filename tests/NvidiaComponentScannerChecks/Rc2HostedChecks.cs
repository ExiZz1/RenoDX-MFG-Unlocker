using System.IO;
using RenoDXMfgUnlocker;

internal static class Rc2HostedChecks
{
    internal static IEnumerable<(string Name,Action Run)> All()
    {
        yield return ("rc2 imports original enum labels and preserves explicit approvals",EnumAndApproval);
        yield return ("rc2 isolated Add Frame Generation preference is reversible and excluded from profiles",Preferences);
        yield return ("rc2 genuine hosted SDK preview install repeat rollback and restore",Hosted);
        yield return ("v152 reviewed 1.10.1 preference contract activates and restores without granting unknown releases",HotfixContract);
        yield return ("v152 official 1.10.1 addon hosted install activation repeat preview and independent restore",HotfixHosted);
    }

    private static void Check(bool value,string reason){if(!value)throw new InvalidOperationException(reason);}
    private static void Reject(Action action)
    {
        try{action();}catch(Exception ex) when(ex is InvalidDataException or IOException or OperationCanceledException or InvalidOperationException){return;}
        throw new InvalidOperationException("An unsafe action was accepted");
    }
    internal static UpstreamSourceSnapshot ContractSource(string tag)
    {
        var baseline=tag=="1.10.0"?"1.10.0":"1.10.1";
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../tests/NvidiaComponentScannerChecks/Fixtures/FrameGenerationContract",baseline));
        var files=Directory.GetFiles(root,"*",SearchOption.AllDirectories)
            .Where(p=>Path.GetExtension(p) is ".hpp" or ".cpp" or ".inl" or ".json")
            .ToDictionary(p=>MfgUpstreamSettingsAnalyzer.Prefix+Path.GetRelativePath(root,p).Replace('\\','/'),File.ReadAllText);
        var commit=baseline=="1.10.0"?"c25358c1c3fc2486bdce2508d2f74f897897106f":"395ed3221ea5d644b4982a84b6c7f351bfebf523";
        if(tag!=baseline){
            var path=MfgUpstreamSettingsAnalyzer.Prefix+"addon.cpp";
            files[path]=files[path].Replace("MFG Unlock "+baseline+" - DLSS-G and XeMFG backends",
                "MFG Unlock "+tag+" - DLSS-G and XeMFG backends",StringComparison.Ordinal);
            commit=new string('a',40); // Synthetic future release, never fetched or approved as an official tag.
        }
        return new(tag,commit,files);
    }
    internal static FrameGenerationContract Contract(string tag="1.10.0") =>
        FrameGenerationContract.Review(MfgUpstreamSettingsAnalyzer.Analyze(ContractSource(tag)),tag)
            ??throw new InvalidOperationException("Official source contract was not recognized.");

    private static void EnumAndApproval()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../tests/NvidiaComponentScannerChecks/Fixtures/UpstreamDiscovery/1.10.0"));
        var files=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Where(p=>Path.GetExtension(p) is ".hpp" or ".inl")
            .ToDictionary(p=>MfgUpstreamSettingsAnalyzer.Prefix+Path.GetRelativePath(root,p).Replace('\\','/'),File.ReadAllText);
        var source=new UpstreamSourceSnapshot("1.10.0","c25358c1c3fc2486bdce2508d2f74f897897106f",files);
        var result=MfgUpstreamSettingsAnalyzer.Analyze(source);
        var approved=MfgUpstreamSettingsAnalyzer.Analyze(source with {ApprovalContract=1});
        var baseline=MfgDynamicSettingsCatalog.ReviewedFallback();
        var service=new MfgUnlockSettingsService(true,baseline.WithUpstream(approved));
        var log=service.DefinitionsFor("1.10.0").Single(d=>d.Key=="StreamlineLog");
        Check(log.Choices.Select(c=>c.Value).SequenceEqual(["0","1","2","3"]) && log.Choices.All(c=>c.IsOriginal&&c.Label!=c.Value),"Exact Enum mapping or original labels lost");
        Check(MfgUpstreamSettingsPresentation.IsApproved(result,approved) && !MfgUpstreamSettingsPresentation.IsApproved(result,result),"Previously approved source state is wrong");
        var text=MfgUpstreamSettingsPresentation.Render(result,baseline,approved.Snapshot,[],new UiLocalization(),approved);
        Check(text.Contains("Available for approval: 0")&&text.Contains("Contextual read-only: 11")
            && text.Contains("Approved source editors: 6")&&text.Contains("Verbose"),"Approved analysis did not report separate counts and original Enum labels");
        var altered=new Dictionary<string,string>(files);
        altered[UpstreamPanelStrings.EnglishPath]+="\n";
        Check(!MfgUpstreamSettingsPresentation.IsApproved(MfgUpstreamSettingsAnalyzer.Analyze(source with { Files=altered }),approved),"A different source was treated as approved");
    }

    private static void Preferences()
    {
        using var f=new Fixture();
        var file=Path.Combine(f.Game,"MFGAdaUnlock.ini");
        var old="[Backend]\r\nSelected=DLSSG\r\n[DLSSG]\r\nUnrelated=1\r\n";
        File.WriteAllText(file,old);
        var service=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(Contract());
        var snapshot=service.Load(file,f.Game,"1.10.0");
        MainWindow.EnsureFrameGenerationConfiguration(snapshot,"1",true,IntelIntegration.VulkanExperimental);
        var edits=new Dictionary<string,string>{{"AddFrameGeneration","1"}};
        Reject(()=>{var ordinary=new MfgUnlockSettingsService(true);ordinary.CreateUpdatedBytes(ordinary.Load(file,f.Game,"1.10.0"),edits);});
        var result=f.Backup.ExecuteAsync(f.Game,[service.PrepareTransaction(snapshot,edits,()=>true)]).GetAwaiter().GetResult();
        Check(File.ReadAllText(file).Contains("AddFrameGeneration=1"),"Preference not saved");
        f.Backup.RestoreAsync(f.Game,result.TransactionId).GetAwaiter().GetResult();
        Check(File.ReadAllText(file)==old,"Preference restore changed the original");
        foreach(var suffix in new[]{"HostStreamline=1\r\n","HostVulkan=0\r\n"}) {
            File.WriteAllText(file,old+suffix);
            Reject(()=>MainWindow.EnsureFrameGenerationConfiguration(service.Load(file,f.Game,"1.10.0"),"1",true,IntelIntegration.VulkanExperimental));
        }
        File.WriteAllText(file,old.Replace("Selected=DLSSG","Selected=XeMFG"));
        Reject(()=>MainWindow.EnsureFrameGenerationConfiguration(service.Load(file,f.Game,"1.10.0"),"1",false,IntelIntegration.D3D12));
    }

    private static void HotfixContract()
    {
        using var f=new Fixture();
        var file=Path.Combine(f.Game,"MFGAdaUnlock.ini");
        var original="[Backend]\r\nSelected=DLSSG\r\n[DLSSG]\r\nXmxGenerator=0\r\nAddFrameGeneration=0\r\n; keep this comment\r\nUnrelated=7\r\n";
        File.WriteAllText(file,original);
        foreach(var version in new[]{"1.10.0","1.10.0.0","1.10.1","1,10,1,0"}) {
            var contract=Contract(version is "1.10.0" or "1.10.0.0"?"1.10.0":"1.10.1");
            var service=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(contract);
            Check(HostedStreamlineInstaller.ReviewedAddon(version,contract),"Reviewed contract unavailable.");
            var snapshot=service.Load(file,f.Game,version);
            Check(snapshot.AddonVersion==version,"The actual addon version was replaced.");
            foreach(var api in new[]{IntelIntegration.D3D12,IntelIntegration.VulkanExperimental})
                MainWindow.EnsureFrameGenerationConfiguration(snapshot,"1",true,api);
            var tx=f.Backup.ExecuteAsync(f.Game,[service.PrepareTransaction(snapshot,new Dictionary<string,string>{{"AddFrameGeneration","1"}},()=>true)]).GetAwaiter().GetResult();
            Check(service.Load(file,f.Game,version).Settings.Single(s=>s.Definition.Key=="AddFrameGeneration").EffectiveValue=="1","Activation did not persist.");
            f.Backup.RestoreAsync(f.Game,tx.TransactionId).GetAwaiter().GetResult();
            Check(File.ReadAllText(file)==original,"Hotfix changed comments or unrelated values on Restore.");
        }
        foreach(var version in new[]{"1.9.0","1.10.2","1.11.0","2.0.0","1.10.1-beta.1","1.10.1.1","unknown",""}) {
            var service=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(Contract("1.10.1"));
            Check(!HostedStreamlineInstaller.ReviewedAddon(version,Contract("1.10.1")),"Another release inherited evidence without source verification.");
            var snapshot=service.Load(file,f.Game,version);
            Check(snapshot.Settings.All(s=>s.Definition.Key!="AddFrameGeneration"),"An unknown release got a writable setting.");
            Reject(()=>MainWindow.EnsureFrameGenerationConfiguration(snapshot,"1",true,IntelIntegration.D3D12));
            Reject(()=>service.PrepareTransaction(snapshot,new Dictionary<string,string>{{"AddFrameGeneration","1"}},()=>true));
        }
        foreach(var future in new[]{"1.10.2","1.11.0","2.0.0"}) {
            var source=ContractSource(future);
            var contract=Contract(future);
            Check(contract.Matches(future)&&!contract.Matches("1.10.1"),"Unchanged future contract was blocked or lost its release scope.");
            var futureService=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(contract);
            var snapshot=futureService.Load(file,f.Game,future);
            MainWindow.EnsureFrameGenerationConfiguration(snapshot,"1",true,IntelIntegration.D3D12);
            Check(futureService.CreateUpdatedBytes(snapshot,new Dictionary<string,string>{{"AddFrameGeneration","1"}}).Length>0,"Compatible future source could not prepare a write.");
            foreach(var changedFile in new[]{"addon.cpp","sl_host.hpp","backend_selection.hpp","xemfg/dependency_catalog.json","xemfg/sl_vulkan.cpp"}) {
                var changed=new Dictionary<string,string>(source.Files);
                var path=MfgUpstreamSettingsAnalyzer.Prefix+changedFile;
                var before=changed[path];
                changed[path]=changedFile switch {
                    "addon.cpp"=>before.Replace("L\"AddFrameGeneration\"","L\"IncompatibleFlag\"",StringComparison.Ordinal),
                    "sl_host.hpp"=>before.Replace("MFGUnlock-Streamline","Changed-Runtime-Directory",StringComparison.Ordinal),
                    "backend_selection.hpp"=>before.Replace("DLSSG","IncompatibleBackend",StringComparison.Ordinal),
                    "xemfg/dependency_catalog.json"=>before.Replace("1.3.1.78","9.9.9.9",StringComparison.Ordinal),
                    _=>before.Replace("L\"HostVulkan\", 1","L\"HostVulkan\", 0",StringComparison.Ordinal)
                };
                Check(changed[path]!=before,"Mutation fixture did not change the contract.");
                Check(FrameGenerationContract.Review(MfgUpstreamSettingsAnalyzer.Analyze(source with{Files=changed}),future) is null,"Changed contract inherited write authority.");
            }
        }
        Check(File.ReadAllText(file)==original,"Rejected release changed configuration.");
    }
    internal static async Task VerifyOfficialContracts()
    {
        using var client=new MfgUpstreamSettingsClient();
        foreach(var release in new[]{"1.10.0","1.10.1"}) {
            var source=await client.FetchAsync(release);
            var analysis=MfgUpstreamSettingsAnalyzer.Analyze(source);
            var contract=FrameGenerationContract.Review(analysis,release);
            Check(contract is not null,"Live official source did not match the reviewed contract.");
            Console.WriteLine($"PASS official source {release} commit {source.Commit} contract {contract!.Identity}");
        }
    }

    private static void Hosted()=>HostedCycle(Environment.GetEnvironmentVariable("RENODX_TEST_ADDON_1100"));
    private static void HotfixHosted()
    {
        var addon=Environment.GetEnvironmentVariable("RENODX_TEST_ADDON_1101");
        if(addon is null)throw new SkipCheckException("Official MFG Unlock 1.10.1 addon fixture is unavailable.");
        Check(System.Diagnostics.FileVersionInfo.GetVersionInfo(addon).FileVersion=="1.10.1.0","Wrong genuine addon fixture.");
        HostedCycle(addon);
    }
    private static void HostedCycle(string? officialAddon)
    {
        var sdk=Environment.GetEnvironmentVariable("RENODX_RC2_HOSTED_SDK");
        if(sdk is null)throw new SkipCheckException("Set RENODX_RC2_HOSTED_SDK to the genuine official SDK 2.14.16 ZIP.");
        using var f=new Fixture();
        var downloads=Path.GetDirectoryName(sdk)!;
        var staging=Path.Combine(f.Root,"stage");
        const string digest="32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b";
        const string url="https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip";
        var asset=new StreamlineSdkAsset(Path.GetFileName(sdk),url,new FileInfo(sdk).Length,digest,"v2.14.16","Official fixture",null,url);
        var prepared=new StreamlineArchiveStager().StageAsync(sdk,staging,asset.ReleaseTag,default,asset.Sha256).GetAwaiter().GetResult();
        var stage=new StreamlineStagingEvidenceService().CaptureAsync(downloads,staging,sdk,asset,prepared.DirectoryPath).GetAwaiter().GetResult();
        var provider=DlssGProviderImporter.FromSdkAsync(stage,downloads,staging,Path.Combine(f.Root,"providers")).GetAwaiter().GetResult();
        var addon=Path.Combine(f.Game,HostedStreamlineInstaller.AddonName);
        var exe=Path.Combine(f.Game,"fixture.exe");
        if(officialAddon is null)File.WriteAllText(addon,"Synthetic addon identity");
        else File.Copy(officialAddon,addon);
        File.WriteAllText(exe,"Synthetic executable");
        var sr=Path.Combine(f.Game,"nvngx_dlss.dll");
        var parent=Path.Combine(f.Game,HostedStreamlineInstaller.Folder);
        var running=false;
        var release=officialAddon is null?new Version(1,10,0):
            Version.Parse(System.Diagnostics.FileVersionInfo.GetVersionInfo(officialAddon).FileVersion!);
        var reviewed=Contract(release.ToString(3));
        var installer=new HostedStreamlineInstaller(downloads,staging,f.Backup,_=>running,
            officialAddon is null ? _=>"1.10.0.0" : null,reviewed);
        StreamlineComponentPlan Preview(IntelIntegration api=IntelIntegration.D3D12) =>
            installer.PreviewAsync(stage,provider,f.Game,exe,api,true).GetAwaiter().GetResult();
        BackupTransactionResult Install(StreamlineComponentPlan plan,CancellationToken token=default,IProgress<int>? progress=null)=>
            installer.InstallAsync(stage,provider,f.Game,exe,IntelIntegration.D3D12,true,plan,progress,token).GetAwaiter().GetResult();
        Reject(()=>Preview());
        File.WriteAllText(sr,"Synthetic DLSS Super Resolution presence");
        var interposer=Path.Combine(f.Game,"sl.interposer.dll");
        File.WriteAllText(interposer,"Synthetic game-owned Streamline");
        Reject(()=>Preview());
        File.Delete(interposer);
        Check(Preview(IntelIntegration.VulkanExperimental).SelectedNewFiles==6,"Vulkan did not use the separate hosted package");
        var plan=Preview();
        Check(plan.CanInstall&&plan.SelectedNewFiles==6&&!Directory.Exists(parent),"Preview created files or missed the package");
        var tx=Install(plan);
        Check(Preview().Entries.All(e=>e.Action=="No change"),"Repeat installation did not produce no changes");
        if(officialAddon is not null) {
            var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(addon).FileVersion!;
            var cfg=Path.Combine(f.Game,"MFGAdaUnlock.ini");
            const string originalConfig="[Backend]\r\nSelected=DLSSG\r\n[DLSSG]\r\nXmxGenerator=0\r\nAddFrameGeneration=0\r\n";
            File.WriteAllText(cfg,originalConfig);
            var service=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(reviewed);
            var before=service.Load(cfg,f.Game,version);
            MainWindow.EnsureFrameGenerationConfiguration(before,"1",true,IntelIntegration.D3D12);
            Check(HostedStreamlineInstaller.TargetsVerified(Preview()),"Prepared files were mistaken for verified deployment.");
            var configTx=f.Backup.ExecuteAsync(f.Game,[service.PrepareTransaction(before,
                new Dictionary<string,string>{{"AddFrameGeneration","1"}},()=>!running)]).GetAwaiter().GetResult();
            Check(service.Load(cfg,f.Game,version).Settings.Single(s=>s.Definition.Key=="AddFrameGeneration").EffectiveValue=="1","Official version could not activate.");
            f.Backup.RestoreAsync(f.Game,configTx.TransactionId).GetAwaiter().GetResult();
            Check(File.ReadAllText(cfg)==originalConfig && HostedStreamlineInstaller.TargetsVerified(Preview()),"Config Restore altered the DLL transaction.");
            var unreviewed=new HostedStreamlineInstaller(downloads,staging,f.Backup,_=>false,_=>"1.10.2.0",reviewed);
            Reject(()=>unreviewed.PreviewAsync(stage,provider,f.Game,exe,IntelIntegration.D3D12,true).GetAwaiter().GetResult());
        }
        var externallyChanged=Path.Combine(parent,"sl.reflex.dll");
        var installed=File.ReadAllBytes(externallyChanged);
        File.AppendAllText(externallyChanged,"External change");
        Check(!f.Backup.PreviewRestore(f.Game,tx.TransactionId).CanRestore,"Restore would overwrite a divergent hosted DLL");
        File.WriteAllBytes(externallyChanged,installed);
        var marker=Path.Combine(parent,"preserve.txt");
        File.WriteAllText(marker,"Third-party data");
        f.Backup.RestoreAsync(f.Game,tx.TransactionId).GetAwaiter().GetResult();
        Check(Directory.GetFiles(parent).SequenceEqual([marker]),"Restore changed unrelated content");
        using(var cancellation=new CancellationTokenSource()){
            var cancelledPlan=Preview();
            Reject(()=>Install(cancelledPlan,cancellation.Token,new SynchronousProgress(i=>{if(i>0)cancellation.Cancel();})));
            Check(Directory.GetFiles(parent).SequenceEqual([marker]),"Cancelled transaction left files");
        }
        var fresh=Preview();
        var foreign=Path.Combine(parent,"sl.common.dll");
        File.WriteAllText(foreign,"Third-party DLL placeholder");
        Reject(()=>Install(fresh));
        Check(Preview().Entries.Single(e=>e.FileName=="sl.common.dll").Action=="Blocked"&&File.ReadAllText(foreign)=="Third-party DLL placeholder","Foreign bytes were not protected");
        File.Delete(foreign);
        var earlier=f.Backup.ExecuteAsync(f.Game,[new(Path.GetRelativePath(f.Game,foreign),[1,2,3],false)]).GetAwaiter().GetResult();
        var replacementPlan=Preview();
        Check(replacementPlan.SelectedReplacements==1&&replacementPlan.SelectedNewFiles==5,"Verified managed replacement was not offered");
        var replacement=Install(replacementPlan);
        f.Backup.RestoreAsync(f.Game,replacement.TransactionId).GetAwaiter().GetResult();
        Check(File.ReadAllBytes(foreign).AsSpan().SequenceEqual(new byte[]{1,2,3}),"Restore lost the managed prior bytes");
        f.Backup.RestoreAsync(f.Game,earlier.TransactionId).GetAwaiter().GetResult();
        var corrupt=Path.Combine(stage.StagingDirectory,"bin","x64","sl.pcl.dll");
        var original=File.ReadAllBytes(corrupt);
        File.WriteAllText(corrupt,"Corrupt");
        Reject(()=>Preview());
        File.Delete(corrupt);
        Check(Preview().Entries.Single(e=>e.FileName=="sl.pcl.dll").Action=="Blocked","Incomplete SDK was not blocked");
        File.WriteAllBytes(corrupt,original);
        Directory.Move(parent,Path.Combine(f.Game,"preserved"));
        File.WriteAllText(parent,"A directory cannot be created here");
        Reject(()=>Preview());
        File.Delete(parent);
        Reject(()=>installer.PreviewAsync(stage with{Asset=asset with{ReleaseTag="v2.14.1"}},provider,f.Game,exe,IntelIntegration.D3D12,true).GetAwaiter().GetResult());
        Reject(()=>installer.PreviewAsync(stage,provider,f.Root+"-other",exe,IntelIntegration.D3D12,true).GetAwaiter().GetResult());
        Reject(()=>MainWindow.VerifyGameOwnedInputs(f.Game,f.Game));
        foreach(var name in new[]{"sl.interposer.dll","sl.common.dll","sl.reflex.dll","sl.dlss.dll","nvngx_dlss.dll"})
            File.Copy(Path.Combine(stage.StagingDirectory,"bin","x64","sl.pcl.dll"),Path.Combine(f.Game,name),true);
        var reshade=Path.Combine(f.Game,"ReShade.ini");
        File.WriteAllText(reshade,"[GENERAL]\r\nExample=1\r\n[ADDON]\r\nLoadFromDllMain=renodx-mfgunlock.addon64\r\n");
        MainWindow.VerifyGameOwnedInputs(f.Game,f.Game);
        Check(!Directory.Exists(parent),"Game-owned route created a hosted folder");
        Reject(()=>Preview());
        running=true;
        Reject(()=>Preview());
    }

    private sealed class SynchronousProgress(Action<int> report):IProgress<int>
    {
        public void Report(int value)=>report(value);
    }

    private sealed class Fixture:IDisposable
    {
        internal string Root {get;}=Directory.CreateTempSubdirectory("renodx-rc2-").FullName;
        internal string Game=>Path.Combine(Root,"game");
        internal BackupRestoreService Backup=>new(Path.Combine(Root,"transactions"));
        internal Fixture()=>Directory.CreateDirectory(Game);
        public void Dispose()=>Directory.Delete(Root,true);
    }
}
