using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase6Checks
{
    private static readonly List<object> Results=[];
    private static void Record(object result){Results.Add(result);if(Environment.GetEnvironmentVariable("RENODX_PHASE6_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Results,new JsonSerializerOptions{WriteIndented=true}));}
    private static void Check(bool v,string message){if(!v)throw new InvalidOperationException(message);}
    private static void Refuse(Func<Task> action){try{action().GetAwaiter().GetResult();}catch(Exception e)when(e is IOException or InvalidDataException or OperationCanceledException){return;}throw new Exception("Unexpected acceptance");}
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase6 actual prelaunch service saves compound drafts through original writer HMAC and exact Restore",Save);
        yield return("phase6 trusted source store imports new bool enum integer descriptors and refuses forged metadata",Typed);
        yield return("phase6 stale context API consent file and authority changes cannot save",Stale);
        yield return("phase6 source binary mismatch blocks derived edits without disabling independent settings",Mismatch);
        yield return("phase6 interrupted two document save rolls back without losing original configuration",Interrupted);
        yield return("phase6 consumed 111 overlay declarations remain readonly and historical Hosted pins cannot enroll new binaries",Upstream);
        yield return("phase6 application wiring eight languages and per copy diagnostic details remain nonvisual",Wiring);
        yield return("phase6 verified SDK preparation needs no game and scaled settings preview avoids unrelated DLL scans",PackagesAndCost);
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly string Base=Path.Combine(Path.GetTempPath(),"RenoDX-phase6",Guid.NewGuid().ToString("N"));
        internal string Root=>Path.Combine(Base,"game");internal string Runtime=>Path.Combine(Root,"bin");internal string Exe=>Path.Combine(Runtime,"Phase6-"+Path.GetFileName(Base)+".exe");
        internal string Config=>Path.Combine(Runtime,"MFGAdaUnlock.ini");internal string ReShade=>Path.Combine(Runtime,"ReShade.ini");
        internal MfgSettingsCatalogStore Catalogs {get;}internal MfgUpstreamSettingsStore Approvals {get;}internal AdaptiveEvidenceStore Evidence {get;}
        internal BackupRestoreService Backups=>new(Path.Combine(Base,"transactions"));internal bool Running=false;
        internal readonly PrelaunchApplicationWorkflow Workflow;
        internal Fixture(){Directory.CreateDirectory(Runtime);File.Copy(Environment.ProcessPath!,Exe);var binary=Environment.GetEnvironmentVariable("RENODX_TEST_ADDON_1101")??throw new SkipCheckException("Official addon fixture required.");File.Copy(binary,AddonTargetEvidence.AddonPath(Exe));
            File.WriteAllText(Config,"; retained\r\n[Backend]\r\nSelected=DLSSG\r\n[DLSSG]\r\nXmxGenerator=0\r\n[XeFG]\r\nUIStabilization=0\r\nFutureUnknown=keep\r\n");File.WriteAllText(ReShade,"; original\n[RenoDX.MFGUnlock]\nTemporalFix=0\nForeign=keep\n");
            Catalogs=new(Path.Combine(Base,"catalogs"));Approvals=new(Path.Combine(Base,"approvals"));Evidence=new(Path.Combine(Base,"evidence"));Workflow=new(Catalogs,Approvals,Evidence,_=>Running);}
        internal PrelaunchTicket Ticket(ReShadeGraphicsApi api=ReShadeGraphicsApi.Direct3D12)=>Workflow.Context(GameContext.Create(Root,Exe) with {SelectedApi=api});
        internal SettingsPlanEdit Edit(string key="UIStabilization",string value="1",MfgDynamicSettingsCatalog? catalog=null,bool xe=true){var writer=new MfgUnlockSettingsService(xe,catalog??MfgDynamicSettingsCatalog.ReviewedFallback());return new(writer,writer.Load(xe?Config:ReShade,Root,"1.10.1"),new Dictionary<string,string>{{key,value}}.ToImmutableDictionary());}
        public void Dispose(){Workflow.Invalidate();var full=Path.GetFullPath(Base);var allowed=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RenoDX-phase6"))+Path.DirectorySeparatorChar;if(!full.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(Path.GetFileName(full),"N",out _))throw new IOException("Unsafe fixture cleanup");if(Directory.Exists(full))Directory.Delete(full,true);}
    }
    private static void Save(){using var f=new Fixture();var bytes=File.ReadAllBytes(f.Config);File.WriteAllBytes(f.Config,[0xEF,0xBB,0xBF,..bytes]);var beforeA=File.ReadAllBytes(f.Config);var beforeB=File.ReadAllBytes(f.ReShade);
        var edits=new[]{f.Edit(),f.Edit("TemporalFix","1",xe:false)};var ticket=f.Ticket();var preview=f.Workflow.PreviewSettingsAsync(ticket,edits).GetAwaiter().GetResult();
        Check(preview.Plans.Length==2&&preview.Plans.All(p=>p.Dimensions.Runtime==RuntimeActivity.NotObserved)&&!preview.AdaptiveWriteAuthority,"Prelaunch adopted runtime/permission");
        Check(File.ReadAllBytes(f.Config).SequenceEqual(beforeA),"Preview wrote configuration");preview.Confirm(preview.Digest);var tx=f.Workflow.SaveAsync(preview,f.Backups).GetAwaiter().GetResult();
        Check(f.Backups.PreviewRestore(f.Root,tx.TransactionId).ManifestVerified&&File.ReadAllText(f.Config).Contains("UIStabilization=1")&&File.ReadAllText(f.ReShade).Contains("TemporalFix=1"),"Persisted settings not verified");
        Check(File.ReadAllText(f.Config).Contains("FutureUnknown=keep")&&File.ReadAllText(f.Config).Contains("; retained")&&File.ReadAllBytes(f.Config).Take(3).SequenceEqual(beforeA.Take(3)),"INI content/BOM lost");
        Check(new MfgUnlockSettingsService(true,MfgDynamicSettingsCatalog.ReviewedFallback()).Load(f.Config,f.Root,"1.10.1").Settings.Single(s=>s.Definition.Key=="UIStabilization").EffectiveValue=="1","Reload lost saved value");
        Directory.CreateDirectory(Path.Combine(f.Base,"approvals"));File.WriteAllText(Path.Combine(f.Base,"approvals","approved.dat"),"broken optional source cache");
        var restore=f.Workflow.PreviewRestoreAsync(ticket,f.Backups,tx.TransactionId).GetAwaiter().GetResult();Check(AdaptiveLegacyPlanBridge.RevalidateRestore(restore,f.Backups).Valid,"Source cache blocked independent Restore");
        f.Backups.RestoreAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult();Check(File.ReadAllBytes(f.Config).SequenceEqual(beforeA)&&File.ReadAllBytes(f.ReShade).SequenceEqual(beforeB),"Exact Restore failed");
        Refuse(async()=>await f.Workflow.SaveAsync(preview,f.Backups));
        Record(new{ConsumedConsentCannotReplay=true,Case="ActualSave",Documents=2,VerifiedPersisted=true,ExactRestore=true,OriginalWriterAndHmac=true,RuntimeRequired=false,NewAdaptiveAuthority=false});}
    private static UpstreamSourceSnapshot Future(){var source=Rc2HostedChecks.ContractSource("1.10.1");var files=new Dictionary<string,string>(source.Files);var rows="""
 {L"XeFG",L"Phase6NewBool",Str::kFlipMeteringLeadUs_c51c,Str::kHowEarlyFramesAreHanded_040c,L"0",MFGUNLOCK_CHOICES(kOnOff)},
 {L"XeFG",L"Phase6NewCount",Str::kFlipMeteringLeadUs_c51c,Str::kHowEarlyFramesAreHanded_040c,L"2",MFGUNLOCK_NUMBER(0,8)},
 {L"XeFG",L"Phase6NewEnum",Str::kFlipMeteringLeadUs_c51c,Str::kHowEarlyFramesAreHanded_040c,L"0",MFGUNLOCK_CHOICES(kStreamlineLog)},
 """;
        files[MfgUpstreamSettingsAnalyzer.OptionPath]=files[MfgUpstreamSettingsAnalyzer.OptionPath].Replace("inline constexpr Option kXeMfg[]{","inline constexpr Option kXeMfg[]{\n"+rows,StringComparison.Ordinal);return source with {Files=files,ApprovalContract=1};}
    private static MfgDynamicSettingsCatalog InstallSource(Fixture f){var source=Future();f.Approvals.SaveVersionApproval(source);return MfgDynamicSettingsCatalog.ReviewedFallback().WithUpstream(MfgUpstreamSettingsAnalyzer.Analyze(source));}
    private static void Typed(){using var f=new Fixture();var source=Future();var catalog=MfgDynamicSettingsCatalog.ReviewedFallback().WithUpstream(MfgUpstreamSettingsAnalyzer.Analyze(source));
        Refuse(async()=>await f.Workflow.PreviewSettingsAsync(f.Ticket(),[f.Edit("Phase6NewCount","7",catalog)]));f.Approvals.SaveVersionApproval(source);
        var edits=new SettingsPlanEdit(new MfgUnlockSettingsService(true,catalog),new MfgUnlockSettingsService(true,catalog).Load(f.Config,f.Root,"1.10.1"),new Dictionary<string,string>{{"Phase6NewBool","1"},{"Phase6NewCount","7"},{"Phase6NewEnum","2"}}.ToImmutableDictionary());
        var p=f.Workflow.PreviewSettingsAsync(f.Ticket(),[edits]).GetAwaiter().GetResult();p.Confirm(p.Digest);var tx=f.Workflow.SaveAsync(p,f.Backups).GetAwaiter().GetResult();
        Check(File.ReadAllText(f.Config).Contains("Phase6NewCount=7")&&File.ReadAllText(f.Config).Contains("Phase6NewEnum=2"),"New names required hardcoded mapping");
        var fresh=f.Edit("Phase6NewCount","9",catalog);Refuse(async()=>await f.Workflow.PreviewSettingsAsync(f.Ticket(),[fresh]));Refuse(async()=>await f.Workflow.PreviewSettingsAsync(f.Ticket(),[f.Edit("FutureUnknown","1",catalog)]));
        Check(f.Workflow.DeclarationAnalyses==1,"Source was reanalyzed on every Preview or Save");f.Backups.RestoreAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult();
        // Independent, ephemeral test-authority catalog exercises the existing Float adapter only.
        using var rsa=RSA.Create(2048);using var embedded=typeof(MfgDynamicSettingsCatalog).Assembly.GetManifestResourceStream("RenoDXMfgUnlocker.SettingsCatalog.reviewed-r2.json")!;using var json=JsonDocument.Parse(embedded);
        var entries=json.RootElement.GetProperty("Entries").Deserialize<MfgCatalogEntry[]>()!;
        var entry=new MfgCatalogEntry("MFGAdaUnlock.ini","XeFG","Phase6Float","Float","0.5","1.8.0",null,"Advanced","Isolated float fixture","https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/395ed3221ea5d644b4982a84b6c7f351bfebf523/src/addons/mfgunlock/advanced_settings.hpp",true,Minimum:0,Maximum:1);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Schema=1,Purpose=MfgDynamicSettingsCatalog.Purpose,KeyId="phase6-test-only",Revision=3,Entries=entries.Append(entry).ToArray()});
        var signature=rsa.SignData([..MfgDynamicSettingsCatalog.SignatureDomain,..bytes],HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        var testCatalogs=new MfgSettingsCatalogStore(Path.Combine(f.Base,"test-authority"),new Dictionary<string,string>{{"phase6-test-only",Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())}});
        var floatCatalog=testCatalogs.Import(bytes,signature);var floatFlow=new PrelaunchApplicationWorkflow(testCatalogs,f.Approvals,f.Evidence,_=>false);
        var floatPlan=floatFlow.PreviewSettingsAsync(floatFlow.Context(GameContext.Create(f.Root,f.Exe)),[f.Edit("Phase6Float","0.75",floatCatalog)]).GetAwaiter().GetResult();floatPlan.Confirm(floatPlan.Digest);
        var floatTx=floatFlow.SaveAsync(floatPlan,f.Backups).GetAwaiter().GetResult();Check(File.ReadAllText(f.Config).Contains("Phase6Float=0.75"),"Existing Float writer not integrated");f.Backups.RestoreAsync(f.Root,floatTx.TransactionId).GetAwaiter().GetResult();
        Refuse(()=>{MfgDynamicSettingsCatalog.Verify(bytes,signature);return Task.CompletedTask;});
        Record(new{Case="NewTypedKeys",Types=new[]{"Boolean","Integer","Enum","FloatViaTestAuthorityCatalog"},KnownWriterRoute=true,UnapprovedSourceRejected=true,UnknownReadOnly=true,RangeRejected=true,DeclarationAnalyses=1,FixtureOnlySource=true});}
    private static void Stale(){var refused=new List<string>();foreach(var kind in new[]{"consent","context-aba","api","config","addon","catalog"}){using var f=new Fixture();var p=f.Workflow.PreviewSettingsAsync(f.Ticket(),[f.Edit()]).GetAwaiter().GetResult();if(kind!="consent")p.Confirm(p.Digest);
            switch(kind){case "context-aba":f.Workflow.Invalidate();f.Ticket();break;case "api":f.Ticket(ReShadeGraphicsApi.Vulkan);break;case "config":File.AppendAllText(f.Config,"; external\n");break;case "addon":File.AppendAllText(AddonTargetEvidence.AddonPath(f.Exe),"tamper");break;
                case "catalog":var bad=Path.Combine(f.Base,"catalogs",new string('A',64));Directory.CreateDirectory(bad);File.WriteAllText(Path.Combine(bad,"catalog.json"),"{}");File.WriteAllBytes(Path.Combine(bad,"catalog.sig"),new byte[256]);break;}
            Refuse(async()=>await f.Workflow.SaveAsync(p,f.Backups));Check(!File.ReadAllText(f.Config).Contains("UIStabilization=1"),"Stale plan wrote: "+kind);refused.Add(kind);}
        using(var f=new Fixture()){var edit=f.Edit();var forged=edit with {Snapshot=edit.Snapshot with {Settings=edit.Snapshot.Settings.Select(s=>s.Definition.Key=="UIStabilization"?s with {EffectiveValue="forged",IsValid=true}:s).ToArray()}};Refuse(async()=>await f.Workflow.PreviewSettingsAsync(f.Ticket(),[forged]));refused.Add("forged-snapshot-flags");}
        Record(new{Case="Stale",Rejected=refused,FalseAccepts=0});}
    private static void Mismatch(){using var f=new Fixture();var catalog=InstallSource(f);var artifact=ArtifactIdentity.Read(AddonTargetEvidence.AddonPath(f.Exe));var source=Future();var text="// isolated source binding fixture\n";var data=Encoding.UTF8.GetBytes(text);
        f.Evidence.Put(new(1,new(EvidencePolicy.Repository,"1.10.1","1.10.1",1,2,HostedStreamlineInstaller.AddonName,EvidencePolicy.AssetUrl("1.10.1",HostedStreamlineInstaller.AddonName),artifact,source.Commit,new string('a',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),[new(MfgUpstreamSettingsAnalyzer.Prefix+"fixture.hpp",EvidencePolicy.GitBlob(data),EvidencePolicy.Id(data),text)]));
        var original=f.Evidence.ApplicationBinding("1.10.1",artifact.Sha256).Match!;
        Refuse(()=>{f.Evidence.Put(original with {Binding=original.Binding with {AssetId=3,Artifact=artifact with {Sha256=new string('F',64)}}});return Task.CompletedTask;});
        Check(f.Evidence.ApplicationBinding("1.10.1",artifact.Sha256).Match is not null,"Replaced asset hid historical installed binary");
        File.AppendAllText(AddonTargetEvidence.AddonPath(f.Exe),"same-version-other-binary");Refuse(async()=>await f.Workflow.PreviewSettingsAsync(f.Ticket(),[f.Edit("Phase6NewCount","5",catalog)]));
        var independent=f.Workflow.PreviewSettingsAsync(f.Ticket(),[f.Edit("UIStabilization","1",catalog)]).GetAwaiter().GetResult();Check(independent.Plans.Single().Dimensions.BinaryProvenance==ProvenanceState.Unknown,"Source proof hid mismatch");
        Record(new{Case="Mismatch",SourceDerivedEditRefused=true,IndependentBaselinePreview=true,BinaryProvenance="Unknown",SyntheticStoredBinding=true});}
    private static void Interrupted(){using var f=new Fixture();var original=File.ReadAllBytes(f.Config);var originalR=File.ReadAllBytes(f.ReShade);var workflow=new PrelaunchApplicationWorkflow(f.Catalogs,f.Approvals,f.Evidence,_=>File.ReadAllText(f.Config).Contains("UIStabilization=1"));
        var ticket=workflow.Context(GameContext.Create(f.Root,f.Exe));var p=workflow.PreviewSettingsAsync(ticket,[f.Edit(),f.Edit("TemporalFix","1",xe:false)]).GetAwaiter().GetResult();p.Confirm(p.Digest);Refuse(async()=>await workflow.SaveAsync(p,f.Backups));
        Check(File.ReadAllBytes(f.Config).SequenceEqual(original)&&File.ReadAllBytes(f.ReShade).SequenceEqual(originalR),"Interrupted write failed exact rollback");
        Record(new{Case="Interrupted",ActualTransaction=true,ProcessStartsAfterFirstWrite=true,ExactRollback=true});}
    private static void Upstream(){var path=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../phase3c/holdout-source.case.json"));using var d=JsonDocument.Parse(File.ReadAllText(path));var files=d.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
        var analysis=MfgUpstreamSettingsAnalyzer.Analyze(new("1.11.0","6e378efb69afda3c87a773e5e2c7aac518211eae",files));var overlay=analysis.Findings.Where(f=>f.Section=="Overlay"&&f.Key.StartsWith("PerfOverlay",StringComparison.Ordinal)).ToArray();
        Check(overlay.Length==7&&overlay.All(f=>f.IsContextual&&f.Definition is null&&f.DeclaredMetadata is not null),"Overlay was guessed writable or undiscovered");
        using var f=new Fixture();LegacyHostedApplicationScope.Validate(AddonTargetEvidence.Read(f.Root,f.Exe),Rc2HostedChecks.Contract("1.10.1"));File.AppendAllText(AddonTargetEvidence.AddonPath(f.Exe),"unknown build");
        try{LegacyHostedApplicationScope.Validate(AddonTargetEvidence.Read(f.Root,f.Exe),Rc2HostedChecks.Contract("1.10.1"));throw new Exception("Unknown binary inherited old fingerprint");}catch(InvalidDataException){}
        Record(new{Case="Real111",Declarations=analysis.ParsedCount,Overlay=overlay.Select(x=>new{x.Section,x.Key,Writable=false,Reason="ContextualStorageRouteNotProven"}).ToArray(),IndependentHoldout=false,UnknownHostedArtifactRefused=true});}
    private static void Wiring(){var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../RenoDXMfgUnlocker"));var main=File.ReadAllText(Path.Combine(root,"MainWindow.xaml.cs"));Check(main.Contains("await Prelaunch.SaveAsync(prepared,CreateBackupService(root))")&&main.Contains("prepared.Confirm(prepared.Digest)"),"UI Save not wired to tested executor");
        Check(File.ReadAllText(Path.Combine(root,"MainWindow.SetupWizard.cs")).Contains("ObserveLegacyRuntimePlanAsync")&&File.ReadAllText(Path.Combine(root,"MainWindow.xaml")).Contains("MfgSettingsPreview_Click"),"Plan invisible to app");
        var l=new UiLocalization();Check(l.ValidateCatalogs().Count==0,"Locale integrity");foreach(var culture in UiLocalization.Cultures){l.SetCulture(culture,false);Check(l.Lookup("Adaptive6.PreviewTitle")!="Adaptive6.PreviewTitle"&&l.Format("Adaptive6.SettingsReady {0} {1}",3,2).Contains('3'),"New resources missing: "+culture);}
        using var f=new Fixture();Directory.CreateDirectory(Path.Combine(f.Runtime,"plugins"));File.WriteAllText(Path.Combine(f.Runtime,"sl.common.dll"),"root");File.WriteAllText(Path.Combine(f.Runtime,"plugins","sl.common.dll"),"plugin");var scan=new NvidiaComponentScanner().Scan(f.Exe,f.Root);var copies=PrelaunchInventoryPresentation.Copies(scan.Inventory!,l).Where(c=>c.Title=="sl.common.dll").ToArray();Check(copies.Length==2&&copies.All(c=>!c.Details.Contains(f.Root)&&c.Details.Contains(l.Lookup("Adaptive6.OwnershipUnknown"))),"Copies lost identity or exposed personal root");
        Record(new{Case="Wiring",ActualSaveHandler=true,PreviewControl=true,ExistingWizard=true,Locales=8,SeparateDiagnosticCopies=2,NoVisualAcceptance=true});}
    private static void PackagesAndCost(){using var f=new Fixture();var archive=Environment.GetEnvironmentVariable("RENODX_RC2_HOSTED_SDK")??throw new SkipCheckException("Official SDK fixture required");var stageRoot=Path.Combine(f.Base,"stage");var asset=new StreamlineSdkAsset(Path.GetFileName(archive),HostedStreamlineInstaller.SdkUrl,new FileInfo(archive).Length,HostedStreamlineInstaller.SdkSha256,HostedStreamlineInstaller.Tag,"Official fixture",null,HostedStreamlineInstaller.SdkUrl);
        var extracted=new StreamlineArchiveStager().StageAsync(archive,stageRoot,asset.ReleaseTag,default,asset.Sha256).GetAwaiter().GetResult();var stage=new StreamlineStagingEvidenceService().CaptureAsync(Path.GetDirectoryName(archive)!,stageRoot,archive,asset,extracted.DirectoryPath).GetAwaiter().GetResult();var prepared=PrelaunchPackageObservation.StreamlineAsync(Path.GetDirectoryName(archive)!,stageRoot,stage,default).GetAwaiter().GetResult();Check(prepared.Game is null&&!prepared.AuthorizesWrite,"SDK required game or authorized copy");
        for(var i=0;i<500;i++){var folder=Path.Combine(f.Runtime,"plugins",i.ToString());Directory.CreateDirectory(folder);File.WriteAllBytes(Path.Combine(folder,"sl.common.dll"),new byte[8192]);}
        var timer=Stopwatch.StartNew();var p=f.Workflow.PreviewSettingsAsync(f.Ticket(),[f.Edit()]).GetAwaiter().GetResult();var ms=timer.Elapsed.TotalMilliseconds;Check(p.Plans[0].Copies.Length<10,"Unrelated game DLLs scanned on Save Preview");p.Confirm(p.Digest);f.Workflow.SaveAsync(p,f.Backups).GetAwaiter().GetResult();
        Record(new{Case="PackagesAndCost",GenuineSdkVerifiedWithoutGame=true,UnrelatedPluginCopies=500,PluginBytes=4096000,PreviewMs=ms,ObservedSettingsDependencies=p.Plans[0].Copies.Length,SourceCppParses=0,RealGameBenchmark=false,SavedDespiteUnrelatedCopies=true});}
}
