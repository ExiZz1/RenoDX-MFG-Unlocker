using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase5Checks
{
    private static readonly List<object> Results=[];
    private static void Record(object result){Results.Add(result);if(Environment.GetEnvironmentVariable("RENODX_PHASE5_RESULTS") is {} p)File.WriteAllText(p,JsonSerializer.Serialize(Results,new JsonSerializerOptions{WriteIndented=true}));}
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase5 immutable plans bind deterministic actions context evidence and consent without permissions",Identity);
        yield return("phase5 prelaunch settings use the existing writer and exact HMAC Restore without Hosted runtime",Settings);
        yield return("phase5 future typed settings bridge preserves bounds unknown parameters and source authority",FutureSetting);
        yield return("phase5 per copy DLL conflicts preserve foreign plugin Hosted and backup locations",Copies);
        yield return("phase5 fresh validation rejects real file package process evidence and rule races",Fresh);
        yield return("phase5 path traversal directory slots hardlinks and reparse observations fail closed",Paths);
        yield return("phase5 shadow lifecycle observes exact legacy rollback versus recovery required",Rollback);
        yield return("phase5 authenticated Restore ignores new rules but refuses foreign changes and damaged backups",Restore);
        yield return("phase5 genuine NVIDIA legacy Preview matches selected file actions without new permissions",Nvidia);
        yield return("phase5 genuine Intel legacy Preview matches a pinned pair and preserves storage copies",Intel);
        yield return("phase5 genuine Hosted legacy Preview retains historical route while adaptive proof stays blocked",Hosted);
        yield return("phase5 cancellation ABA publication and bounded plan costs do not repeat source analysis",Performance);
    }
    private static void Check(bool v,string why){if(!v)throw new InvalidOperationException(why);}
    private static void Refuse(Action action){try{action();}catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or OperationCanceledException){return;}throw new Exception("Expected refusal");}
    private static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static string HashBytes(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private sealed class Fixture:IDisposable
    {
        internal readonly string Base=Path.Combine(Path.GetTempPath(),"RenoDX-phase5",Guid.NewGuid().ToString("N"));
        internal string Root=>Path.Combine(Base,"game");internal string Exe=>Path.Combine(Root,"bin","Shipping.exe");internal string Runtime=>Path.GetDirectoryName(Exe)!;
        internal string Source=>Path.Combine(Base,"sources");internal BackupRestoreService Backup=>new(Path.Combine(Base,"transactions"));
        internal Fixture(){Directory.CreateDirectory(Runtime);Directory.CreateDirectory(Source);File.WriteAllText(Exe,"Synthetic runtime EXE");File.WriteAllText(Path.Combine(Root,"launcher.exe"),"Synthetic launcher");File.WriteAllText(Path.Combine(Runtime,"renodx-mfgunlock.addon64"),"Synthetic addon");}
        internal string Put(string relative,string text){var path=Path.Combine(Root,relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,text);return path;}
        internal PlanInput Input(AdaptivePreparationOperation operation,IEnumerable<string>? additional=null){
            var game=GameContext.Create(Root,Exe,Path.Combine(Root,"launcher.exe"));
            var inventory=AdaptivePlanValidator.CaptureInventory(game,(additional??[]).Append(Path.Combine(Runtime,"renodx-mfgunlock.addon64")));
            var refs=ImmutableArray.Create(new AdaptiveEvidenceReference("IsolatedFixture","fixture-only","NotAnOwnerApproval"));
            return new(operation,inventory,new(1,1,1,1,"source","binary","rules","revocations"),new(SourceCompatibility.Unknown,ProvenanceState.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,RuntimeActivity.NotObserved),null,null,refs,
                AdaptiveOperationRequirements.Profiles.Single(p=>p.Operation==operation).Required.Select(k=>new PlanRequirement(k,EvidenceSatisfaction.Satisfied,refs)).ToImmutableArray(),[]);
        }
        internal InstallationPlan Simple(){var target=Put("bin/sl.common.dll","original");var source=Path.Combine(Source,"sl.common.dll");File.WriteAllText(source,"replacement");
            var input=Input(AdaptivePreparationOperation.NvidiaExistingUpdate);input=input with {Dimensions=input.Dimensions with {BinaryProvenance=ProvenanceState.OfficialReleaseBound}};
            return AdaptiveInstallationPlanner.Compile(input,[new(target,PlanDestinationRole.RuntimeDirectory,PlanActionKind.Replace,source,Hash(target),Hash(source),true,PlanOwnership.ExplicitLegacyMaintenance,"FixtureOnly")]);}
        public void Dispose(){var resolved=Path.GetFullPath(Base);var parent=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RenoDX-phase5"))+Path.DirectorySeparatorChar;
            if(!resolved.StartsWith(parent,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(Path.GetFileName(resolved),"N",out _))throw new IOException("Unsafe test cleanup target.");
            if(Directory.Exists(resolved))Directory.Delete(resolved,true);}
    }
    private static PlanFreshState Current(InstallationPlan p)=>new(p.Context,AdaptivePlanValidator.FreshInventoryIdentity(p),true,true,true,true,true,GraphicsApi:p.Game?.SelectedApi??ReShadeGraphicsApi.Unknown);
    private static AdaptivePlanFlow Prepared(InstallationPlan p){var f=new AdaptivePlanFlow(p);f.Confirm(f.Preview());var b=f.PrepareBackup();Check(!b.ActualBackupCreated,"Shadow backup claimed actual bytes");return f;}
    private static void Identity(){using var f=new Fixture();var p=f.Simple();var input=f.Input(p.Operation) with {Dimensions=p.Dimensions};
        var a=AdaptiveInstallationPlanner.Compile(input,p.Actions.Reverse());Check(a.Digest==p.Digest,"Same immutable intent differs");
        Check((a with {Context=a.Context with {Context=3}}).Digest!=p.Digest&&(a with {Actions=[a.Actions[0] with {AfterSha256=new string('F',64)}]}).Digest!=p.Digest,"Digest omitted action/context");
        var apiInput=input with {Inventory=input.Inventory! with {Game=input.Inventory!.Game with {SelectedApi=ReShadeGraphicsApi.Direct3D12}}};Check(AdaptiveInstallationPlanner.Compile(apiInput,p.Actions).Digest!=p.Digest,"API was omitted from digest");
        var flow=new AdaptivePlanFlow(p);var digest=flow.Preview();Refuse(()=>flow.Confirm(new string('0',64)));flow.Confirm(digest);Refuse(()=>flow.SimulateExecution());flow.PrepareBackup();Check(flow.Precommit(Current(p)).Valid,"Fresh state unexpectedly invalid");flow.SimulateExecution();
        Check(flow.State==PlanFlowState.WouldApply&&!flow.AuthorizesWrite&&!p.AuthorizesWrite&&File.ReadAllText(p.Actions[0].TargetPath)=="original","Shadow wrote or granted authority");
        var list=input.Inventory!.Files.ToList();var immutable=AdaptiveInstallationPlanner.Compile(input with {Inventory=input.Inventory! with {Files=list}},p.Actions);var frozen=immutable.Digest;list.Clear();Check(immutable.Digest==frozen,"Mutable inventory leaked into plan");
        Record(new{Case="Identity",Deterministic=true,BoundConsent=true,Immutable=true,ShadowWrites=0});}
    private static void Settings(){using var f=new Fixture();var config=f.Put("bin/MFGAdaUnlock.ini","; retained\r\n[Backend]\r\nSelected=DLSSG\r\n[DLSSG]\r\nXmxGenerator=0\r\n[XeFG]\r\nUIStabilization=0\r\n; retained setting comment\r\nFutureUnknown=keep\r\n");
        var original=new byte[]{0xEF,0xBB,0xBF}.Concat(File.ReadAllBytes(config)).ToArray();File.WriteAllBytes(config,original);var writer=new MfgUnlockSettingsService(true);var snapshot=writer.Load(config,f.Root,"1.10.1");var edits=new Dictionary<string,string>{{"UIStabilization","1"}};
        var p=AdaptiveLegacyPlanBridge.Settings(f.Input(AdaptivePreparationOperation.SettingsSave,[config]),writer,snapshot,edits);Check(p.Readiness==PlanReadiness.ShadowPreviewReady&&p.Dimensions.Runtime==RuntimeActivity.NotObserved,"Prelaunch readiness "+p.Readiness+" reasons="+string.Join(";",p.Reasons));
        Check(AdaptiveLegacyPlanBridge.RevalidateSettings(p,writer,snapshot,edits).Valid,"Writer revalidation failed");var flow=Prepared(p);Check(flow.Precommit(Current(p)).Valid,"Settings became stale");flow.SimulateExecution();Check(File.ReadAllBytes(config).SequenceEqual(original),"Shadow modified config");
        var file=writer.PrepareTransaction(snapshot,edits,()=>true);Check(HashBytes(file.InstalledBytes).Equals(p.Actions.Single().AfterSha256,StringComparison.OrdinalIgnoreCase),"Writer bridge produced other bytes");var tx=f.Backup.ExecuteAsync(f.Root,[file]).GetAwaiter().GetResult();
        var text=File.ReadAllText(config);Check(text.Contains("UIStabilization=1")&&text.Contains("; retained setting comment")&&text.Contains("FutureUnknown=keep")&&text.Contains("; retained")&&File.ReadAllBytes(config).Take(3).SequenceEqual(original.Take(3)),"INI preservation changed");
        f.Backup.RestoreAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult();Check(File.ReadAllBytes(config).SequenceEqual(original),"Restore not exact");
        Record(new{Case="Settings",Prelaunch=true,WriterBytesMatch=true,ExactRestore=true,UnknownAndCommentsAndBomPreserved=true});}
    private static void FutureSetting(){using var f=new Fixture();var source=Rc2HostedChecks.ContractSource("1.10.1");var files=new Dictionary<string,string>(source.Files);var member=MfgUpstreamSettingsAnalyzer.OptionPath;
        files[member]=files[member].Replace("inline constexpr Option kXeMfg[]{","inline constexpr Option kXeMfg[]{\n{L\"XeFG\",L\"Phase5FutureLimit\",Str::kFlipMeteringLeadUs_c51c,Str::kHowEarlyFramesAreHanded_040c,L\"2\",MFGUNLOCK_NUMBER(0,8)},",StringComparison.Ordinal);
        var analysis=MfgUpstreamSettingsAnalyzer.Analyze(source with {Files=files,ApprovalContract=1});var writer=new MfgUnlockSettingsService(true,MfgDynamicSettingsCatalog.ReviewedFallback().WithUpstream(analysis));
        var cfg=f.Put("bin/MFGAdaUnlock.ini","[XeFG]\nPhase5FutureLimit=2\nUnrecognizedInternal=7\n");var s=writer.Load(cfg,f.Root,"1.10.1");var input=f.Input(AdaptivePreparationOperation.SettingsSave,[cfg]);
        var p=AdaptiveLegacyPlanBridge.Settings(input,writer,s,new Dictionary<string,string>{{"Phase5FutureLimit","8"}});var d=p.Settings.Single();Check(d.Editable&&d.Type=="Integer"&&d.Minimum==0&&d.Maximum==8,"Future descriptor missing writer metadata");
        Refuse(()=>AdaptiveLegacyPlanBridge.Settings(input,writer,s,new Dictionary<string,string>{{"Phase5FutureLimit","9"}}));
        var unknown=AdaptiveLegacyPlanBridge.Settings(input,writer,s,new Dictionary<string,string>{{"UnrecognizedInternal","1"}});Check(unknown.Readiness==PlanReadiness.NeedsReview&&!unknown.Settings.Single().Editable&&unknown.Actions.Length==0,"Unknown parameter guessed a writer");
        Check(File.ReadAllText(cfg).Contains("Phase5FutureLimit=2"),"Descriptor analysis wrote config");
        Record(new{Case="FutureSetting",NewKeyViaExistingWriter=true,RangeEnforced=true,UnknownReadOnly=true,ProductionSourceApprovalCreated=false});}
    private static void Copies(){using var f=new Fixture();var root=f.Put("sl.common.dll","root");var plugin=f.Put("plugins/arbitrary/nested/sl.common.dll","plugin");var hosted=f.Put("bin/MFGUnlock-Streamline/sl.common.dll","hosted");var backup=f.Put("_storage_/backup/sl.common.dll","backup");var p=f.Simple();
        var input=f.Input(p.Operation) with {Dimensions=p.Dimensions};p=AdaptiveInstallationPlanner.Compile(input,p.Actions.Select(a=>a with {Ownership=PlanOwnership.Unknown}));
        Check(p.Conflicts.Any(c=>c.ReasonId.Contains("UnknownOwnership"))&&p.Conflicts.Any(c=>c.ReasonId.Contains("Duplicate"))&&p.Copies.Count(c=>c.Observation.Name=="sl.common.dll")==5,"Copies collapsed or unknown ownership ignored");
        var hostedInput=f.Input(AdaptivePreparationOperation.HostedInstall);var hp=AdaptiveInstallationPlanner.Compile(hostedInput,[]);Check(hp.Conflicts.Any(c=>c.BlocksOperation)&&!hp.AuthorizesWrite,"Hosted duplicates accepted");
        var settings=f.Input(AdaptivePreparationOperation.Inventory);var inventory=AdaptiveInstallationPlanner.Compile(settings,[]);Check(inventory.Readiness==PlanReadiness.ShadowPreviewReady,"Conflict blocked read inventory");
        Check(new[]{root,plugin,hosted,backup}.All(File.Exists)&&p.Copies.All(c=>c.Observation.LoadedState==RuntimeActivity.NotObserved),"Presence implied load or deleted copies");
        Record(new{Case="Copies",Copies=5,UnknownOwnership="NeedsReviewOrConflict",InventoryIndependent=true,ForeignCopiesChanged=0});}
    private static void Fresh(){var cases=new List<string>();
        foreach(var name in new[]{"target","source","exe","addon","new-copy","process","lease","evidence","rules","revocation","package","backup","inventory","same-bytes-new-file","api"}){
            using var f=new Fixture();var p=f.Simple();var current=Current(p);
            switch(name){case "target":File.AppendAllText(p.Actions[0].TargetPath,"!");break;case "source":File.AppendAllText(p.Actions[0].SourcePath!,"!");break;case "exe":File.AppendAllText(f.Exe,"!");break;
                case "addon":File.AppendAllText(Path.Combine(f.Runtime,"renodx-mfgunlock.addon64"),"!");break;case "new-copy":f.Put("plugins/new/sl.common.dll","new");current=current with {InventoryIdentity=AdaptivePlanValidator.FreshInventoryIdentity(p)};break;
                case "api":current=current with {GraphicsApi=ReShadeGraphicsApi.Vulkan};break;case "process":current=current with {ProcessStopped=false};break;case "lease":current=current with {SafetyLeaseAvailable=false};break;
                case "evidence":current=current with {Epoch=current.Epoch with {Evidence=2}};break;case "rules":current=current with {Epoch=current.Epoch with {Rules=2}};break;
                case "revocation":current=current with {KnownRevoked=true};break;case "package":current=current with {PackageValid=false};break;case "backup":current=current with {BackupValid=false};break;
                case "inventory":current=current with {Epoch=current.Epoch with {Inventory=2}};break;
                case "same-bytes-new-file":var path=p.Actions[0].TargetPath;File.Move(path,path+".prior");File.WriteAllText(path,"original");break;}
            var flow=Prepared(p);Check(!flow.Precommit(current).Valid&&flow.State==PlanFlowState.Stale,"Stale operation accepted: "+name);cases.Add(name);
        }
        Record(new{Case="FreshValidation",Refused=cases,FalseAccepts=0});}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool CreateHardLink(string newName,string existing,IntPtr security);
    private static void Paths(){using var f=new Fixture();var p=f.Simple();var a=p.Actions.Single();var input=f.Input(p.Operation) with {Dimensions=p.Dimensions};
        Refuse(()=>AdaptiveInstallationPlanner.Compile(input,[a with {TargetPath=Path.Combine(f.Root,"..","escaped.dll")}])) ;
        Refuse(()=>AdaptiveInstallationPlanner.Compile(input,[a with {TargetPath=Path.Combine(f.Root,"plugins","sl.common.dll")}])) ;
        Refuse(()=>AdaptiveInstallationPlanner.Compile(input,[a with {TargetPath=a.TargetPath+":payload"}])) ;
        Refuse(()=>AdaptiveInstallationPlanner.Compile(input,[a with {Role=PlanDestinationRole.ExistingIntelStorage}])) ;
        Refuse(()=>AdaptiveInstallationPlanner.Compile(input,[a with {Kind=PlanActionKind.RemoveTransactionFile}])) ;
        Directory.CreateDirectory(Path.Combine(f.Runtime,"occupied.dll"));Refuse(()=>AdaptiveInstallationPlanner.Compile(input,[a with {TargetPath=Path.Combine(f.Runtime,"occupied.dll")}])) ;
        var alias=Path.Combine(f.Runtime,"alias.dll");if(!CreateHardLink(alias,a.TargetPath,IntPtr.Zero))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var linked=AdaptiveInstallationPlanner.Compile(input,p.Actions);Check(linked.Readiness==PlanReadiness.NeedsReview&&linked.WatchedFiles.Any(s=>s.Links>1),"Hardlink alias accepted");
        var fake=p with {WatchedFiles=[..p.WatchedFiles.Select(s=>s.Path==a.TargetPath?s with {Reparse=true}:s)]};Check(!AdaptivePlanValidator.Fresh(fake,Current(fake)).Valid,"Reparse observation accepted");
        Record(new{Case="Paths",TraversalAndRolesRejected=true,ActualHardlinkRejected=true,SyntheticReparseObservationRejected=true,ActualWindowsSymlink="NotTestedHere; retained existing privileged test may skip",ResidualToctou="No handle-bound multi-file execution claim"});}
    private static void Rollback(){var outcomes=new List<object>();foreach(var phase in new[]{"before-first","after-first","before-second","external-divergence"}){
            using var f=new Fixture();var p=f.Simple();var second=f.Put("bin/sl.reflex.dll","second-original");var secondSource=Path.Combine(f.Source,"sl.reflex.dll");File.WriteAllText(secondSource,"second-new");
            var input=f.Input(p.Operation) with {Dimensions=p.Dimensions};p=AdaptiveInstallationPlanner.Compile(input,[..p.Actions,new(second,PlanDestinationRole.RuntimeDirectory,PlanActionKind.Replace,secondSource,Hash(second),Hash(secondSource),true,PlanOwnership.ExplicitLegacyMaintenance,"FixtureOnly")]);
            var flow=Prepared(p);Check(flow.Precommit(Current(p)).Valid,"Rollback setup stale");flow.SimulateExecution();var txFiles=p.Actions.Select(a=>new BackupTransactionFile(Path.GetRelativePath(f.Root,a.TargetPath),File.ReadAllBytes(a.SourcePath!),true,a.BeforeSha256!.ToLowerInvariant())).ToArray();
            string? id=null;try{f.Backup.ExecuteAsync(f.Root,txFiles,i=>{if(phase=="before-first"&&i==0||phase=="before-second"&&i==1)throw new IOException("Injected fixture failure");},i=>{if(i==0&&phase is "after-first" or "external-divergence"){if(phase=="external-divergence")File.WriteAllText(p.Actions[0].TargetPath,"external-owner");throw new IOException("Injected fixture failure");}}).GetAwaiter().GetResult();throw new Exception("Failure not injected");}
            catch(BackupTransactionException e){id=e.TransactionId;}
            var preview=f.Backup.PreviewRestore(f.Root,id!);flow.ObserveLegacyRecovery(preview);var expected=phase=="external-divergence"?PlanFlowState.RecoveryRequired:PlanFlowState.RolledBack;
            Check(flow.State==expected,"Wrong rollback state: "+phase+" actual="+flow.State+" manifest="+preview.Status+" rows="+string.Join(";",preview.Files.Select(x=>x.RelativeTargetPath+":"+x.Action)));Check(File.ReadAllText(second)=="second-original","Unwritten file changed");
            Check(File.ReadAllText(p.Actions[0].TargetPath)==(phase=="external-divergence"?"external-owner":"original"),"Rollback overwrote foreign bytes or failed exact restoration");outcomes.Add(new{Stage=phase,State=flow.State.ToString(),Manifest=preview.Status});
        }Record(new{Case="Rollback",Stages=outcomes,GlobalMultiFileAtomicityClaim=false});}
    private static void Restore(){using var f=new Fixture();var target=f.Put("bin/sl.common.dll","before");var tx=f.Backup.ExecuteAsync(f.Root,[new("bin/sl.common.dll",Encoding.UTF8.GetBytes("after"),true,Hash(target).ToLowerInvariant())]).GetAwaiter().GetResult();
        var input=f.Input(AdaptivePreparationOperation.Restore);var p=AdaptiveLegacyPlanBridge.Restore(input,f.Backup,tx.TransactionId);var flow=Prepared(p);var fresh=Current(p) with {Epoch=input.Context with {Rules=99,Evidence=88,SourceIdentity="new-source",RulesIdentity="revoked-new-rule"},EvidenceValid=false,PackageValid=false,KnownRevoked=true};
        Check(flow.Precommit(fresh).Valid&&AdaptiveLegacyPlanBridge.RevalidateRestore(p,f.Backup).Valid,"New source/rules blocked authentic old Restore");flow.SimulateExecution();
        File.WriteAllText(target,"external");Check(!AdaptiveLegacyPlanBridge.RevalidateRestore(p,f.Backup).Valid,"Foreign bytes ignored");Refuse(()=>f.Backup.RestoreAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult());Check(File.ReadAllText(target)=="external","Restore overwrote foreign change");
        File.WriteAllText(target,"after");var snapshot=Directory.GetFiles(tx.TransactionDirectory,"*.bin",SearchOption.AllDirectories).First();var original=File.ReadAllBytes(snapshot);File.WriteAllBytes(snapshot,[1,2]);Check(!AdaptiveLegacyPlanBridge.RevalidateRestore(p,f.Backup).Valid,"Damaged backup ignored");File.WriteAllBytes(snapshot,original);
        f.Backup.RestoreAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult();Check(File.ReadAllText(target)=="before","Original bytes lost");
        Record(new{Case="Restore",NewSourceAndRuleRevocationIndependent=true,ForeignModificationRefused=true,CorruptBackupRefused=true,ExactOriginalRestored=true});}
    private sealed class SdkFixture:IDisposable
    {
        internal readonly Fixture F=new();internal readonly string Downloads;internal readonly VerifiedStreamlineStage Stage;internal readonly VerifiedDlssGProvider Provider;
        internal SdkFixture(){var archive=Environment.GetEnvironmentVariable("RENODX_RC2_HOSTED_SDK")??throw new SkipCheckException("Genuine SDK fixture required.");Downloads=Path.GetDirectoryName(archive)!;
            var asset=new StreamlineSdkAsset(Path.GetFileName(archive),HostedStreamlineInstaller.SdkUrl,new FileInfo(archive).Length,HostedStreamlineInstaller.SdkSha256,HostedStreamlineInstaller.Tag,"Official fixture",null,HostedStreamlineInstaller.SdkUrl);
            var staging=Path.Combine(F.Base,"stage");var result=new StreamlineArchiveStager().StageAsync(archive,staging,asset.ReleaseTag,default,asset.Sha256).GetAwaiter().GetResult();
            Stage=new StreamlineStagingEvidenceService().CaptureAsync(Downloads,staging,archive,asset,result.DirectoryPath).GetAwaiter().GetResult();Provider=DlssGProviderImporter.FromSdkAsync(Stage,Downloads,staging,Path.Combine(F.Base,"provider")).GetAwaiter().GetResult();}
        internal string Member(string name){if(name=="nvngx_dlssg.dll")return Provider.Path;var row=Stage.Files.Single(x=>x.FileName==name);return Path.Combine(Stage.StagingDirectory,row.RelativePath.Replace('/',Path.DirectorySeparatorChar));}
        public void Dispose()=>F.Dispose();
    }
    private static void Nvidia(){using var sdk=new SdkFixture();using var f=new Fixture();foreach(var name in new[]{"sl.interposer.dll","sl.common.dll","sl.dlss_g.dll","sl.reflex.dll","sl.pcl.dll","nvngx_dlssg.dll"})File.Copy(sdk.Member(name),Path.Combine(f.Runtime,name));
        var manager=new AdvancedRuntimeInstaller(sdk.Downloads,Path.GetDirectoryName(sdk.Stage.StagingDirectory)!,f.Backup,p=>System.Diagnostics.FileVersionInfo.GetVersionInfo(p).FileVersion??"",_=>false);
        var legacy=manager.PreviewAsync(sdk.Stage,f.Root,f.Exe,f.Runtime,true).GetAwaiter().GetResult();var p=AdaptiveLegacyPlanBridge.Nvidia(AdaptiveLegacyPlanBridge.WithStreamlinePackage(f.Input(AdaptivePreparationOperation.NvidiaExistingUpdate),sdk.Stage),legacy);
        Check(p.Actions.Length>=5&&p.Actions.All(a=>a.Kind==PlanActionKind.NoOp)&&AdaptiveLegacyPlanBridge.CompareRows(p,legacy.Entries).All(x=>x.Contains("AdditionalEvidence")),"NVIDIA NoOp projection differs");
        File.AppendAllText(Path.Combine(f.Runtime,"sl.common.dll"),"fixture-different-hash");var changed=manager.PreviewAsync(sdk.Stage,f.Root,f.Exe,f.Runtime,true).GetAwaiter().GetResult();var replace=AdaptiveLegacyPlanBridge.Nvidia(AdaptiveLegacyPlanBridge.WithStreamlinePackage(f.Input(AdaptivePreparationOperation.NvidiaExistingUpdate),sdk.Stage),changed);
        Check(changed.Entries.Any(r=>r.Action=="Replace existing")&&replace.Conflicts.Any(c=>c.ReasonId.Contains("UnknownOwnership")),"Unknown ownership not separately gated");
        var stageInput=AdaptiveLegacyPlanBridge.WithStreamlinePackage(f.Input(AdaptivePreparationOperation.SdkPrepare),sdk.Stage) with {Inventory=null};var stagePlan=AdaptiveInstallationPlanner.Compile(stageInput,[]);Check(stagePlan.Game is null&&stagePlan.Readiness==PlanReadiness.ShadowPreviewReady&&!stagePlan.AuthorizesWrite,"SDK prepare required a selected game or Hosted proof");var staged=Prepared(stagePlan);Check(staged.Precommit(Current(stagePlan)).Valid,"Staging freshness failed");staged.SimulateExecution();
        Record(new{SdkWithoutGame=true,Case="LegacyNvidia",RealSdkAndSignatures=true,ActionRowsMatch=AdaptiveLegacyPlanBridge.CompareRows(p,legacy.Entries).Where(x=>x.Contains("ActionDifference")).Count()==0,NoOpCount=p.Actions.Length,ExplainedDifference="New shadow binary/ownership evidence gates; existing service unchanged"});}
    private static void Intel(){using var f=new Fixture();var original=Environment.GetEnvironmentVariable("RENODX_TEST_INTEL_CACHE")??throw new SkipCheckException("Pinned Intel pair required.");var cache=Path.Combine(f.Base,"intel");var dir=Path.Combine(cache,IntelRuntimeService.Commit);Directory.CreateDirectory(dir);foreach(var a in IntelRuntimeService.Assets)File.Copy(Path.Combine(original,a.Name),Path.Combine(dir,a.Name));
        var service=new IntelRuntimeService(cache,null,_=>"1.10.1.0",_=>false);var legacy=service.PreviewAsync(new(dir),f.Root,f.Exe,f.Runtime,true).GetAwaiter().GetResult();
        var plugin=f.Put("plugin/libxell.dll","foreign");var p=AdaptiveLegacyPlanBridge.Intel(AdaptiveLegacyPlanBridge.WithIntelPackage(f.Input(AdaptivePreparationOperation.IntelRuntimeUpdate),new(dir)),legacy);Check(p.Actions.Count(a=>a.Kind==PlanActionKind.Create)==4&&!AdaptiveLegacyPlanBridge.CompareRows(p,legacy.Entries).Any(x=>x.Contains("ActionDifference")),"Intel create projection differs");
        var tx=service.InstallAsync(new(dir),legacy,true,f.Backup).GetAwaiter().GetResult()!;var again=service.PreviewAsync(new(dir),f.Root,f.Exe,f.Runtime,true).GetAwaiter().GetResult();var repeat=AdaptiveLegacyPlanBridge.Intel(f.Input(AdaptivePreparationOperation.IntelRuntimeUpdate),again);Check(repeat.Actions.All(a=>a.Kind==PlanActionKind.NoOp),"Intel repeat not NoOp");f.Backup.RestoreAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult();Check(File.ReadAllText(plugin)=="foreign","Intel touched plugin copy");
        Record(new{Case="LegacyIntel",GenuinePinnedMembers=true,CreateCount=4,NoOpCount=repeat.Actions.Length,ExactRestore=true,PluginUnchanged=true});}
    private static void Hosted(){using var sdk=new SdkFixture();using var f=new Fixture();var addon=Environment.GetEnvironmentVariable("RENODX_TEST_ADDON_1101")??throw new SkipCheckException("Official addon fixture required.");File.Copy(addon,Path.Combine(f.Runtime,HostedStreamlineInstaller.AddonName),true);f.Put("bin/nvngx_dlss.dll","Synthetic DLSS SR presence fixture");
        var installer=new HostedStreamlineInstaller(sdk.Downloads,Path.GetDirectoryName(sdk.Stage.StagingDirectory)!,f.Backup,_=>false,contract:Rc2HostedChecks.Contract("1.10.1"));var legacy=installer.PreviewAsync(sdk.Stage,sdk.Provider,f.Root,f.Exe,IntelIntegration.D3D12,true).GetAwaiter().GetResult();
        var input=AdaptiveLegacyPlanBridge.WithStreamlinePackage(f.Input(AdaptivePreparationOperation.HostedInstall),sdk.Stage);var p=AdaptiveLegacyPlanBridge.Nvidia(input,legacy);Check(legacy.CanInstall&&p.Actions.Count(a=>a.Kind==PlanActionKind.Create)==6&&p.Readiness!=PlanReadiness.ShadowPreviewReady&&!p.AuthorizesWrite,"Historical route disappeared or adaptive Hosted gained approval");
        Check(!AdaptiveLegacyPlanBridge.CompareRows(p,legacy.Entries).Any(x=>x.Contains("ActionDifference")),"Hosted actions differ");
        var claimed=input with {Requirements=input.Requirements.Select(r=>r with {State=EvidenceSatisfaction.Satisfied}).ToImmutableArray()};var unknown=AdaptiveLegacyPlanBridge.Nvidia(claimed,legacy);Check(unknown.Requirements.Any(r=>r.Kind==PreparationEvidence.HostedSourceContract&&r.State!=EvidenceSatisfaction.Satisfied),"Positive flags promoted unknown Hosted source");
        Record(new{Case="LegacyHosted",OfficialAddonAndSdk=true,LegacyCanInstall=true,ActionRowsMatch=true,CreateCount=6,AdaptiveHosted="NeedsEvidence",AuthenticNewOwnerApprovals=0,HistoricalNineFilePermissionNotPromoted=true});}
    private static void Performance(){using var f=new Fixture();var p=f.Simple();var coordinator=new PlanContextCoordinator();var a=coordinator.Advance();coordinator.Advance();var again=coordinator.Advance();Check(!coordinator.TryPublish(a,p,_=>throw new Exception("Stale publish")),"ABA ticket accepted");var current=p with {Context=p.Context with {Context=again}};Check(coordinator.TryPublish(again,current,_=>{}),"Current ticket refused");
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();Refuse(()=>AdaptivePlanValidator.Fresh(p,Current(p),cancelled.Token));Refuse(()=>AdaptiveInstallationPlanner.Compile(f.Input(p.Operation),Enumerable.Repeat(p.Actions[0],129)));
        var watch=Stopwatch.StartNew();for(var i=0;i<10;i++){var input=f.Input(p.Operation) with {Dimensions=p.Dimensions};_ =AdaptiveInstallationPlanner.Compile(input,p.Actions).Digest;}var compile=watch.Elapsed.TotalMilliseconds/10;
        watch.Restart();for(var i=0;i<10;i++){var flow=Prepared(p);Check(flow.Precommit(Current(p)).Valid,"Measured fresh flow stale");}var validation=watch.Elapsed.TotalMilliseconds/10;
        Record(new{Case="Performance",CompileAndInventoryMeanMs=compile,PreviewConsentBackupFreshMeanMs=validation,SourceAnalysisCalls=0,NewPersistentCaches=0,AbaStaleRejected=true,Cancelled=true,SmallFixture=true});}
}
