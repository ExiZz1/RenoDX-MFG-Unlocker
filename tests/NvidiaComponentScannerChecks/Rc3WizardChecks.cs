using System.IO;
using System.Xml.Linq;
using RenoDXMfgUnlocker;

internal static class Rc3WizardChecks
{
    internal static void Rc4Readiness()
    {
        const string hash="1234567890123456789012345678901234567890123456789012345678901234";
        var rows=HostedStreamlineInstaller.Files.Select(name=>new StreamlineComponentPlanEntry(name,"source","destination",
            "2.14.16.0",hash,"2.14.16.0",hash,"No change",false,false,"")).ToArray();
        StreamlineComponentPlan Plan(IReadOnlyList<StreamlineComponentPlanEntry> entries)=>new("",entries,0,0,0,0,false);
        Check(!HostedStreamlineInstaller.TargetsVerified(null)&&!HostedStreamlineInstaller.TargetsVerified(Plan(rows[..5]))
            &&HostedStreamlineInstaller.TargetsVerified(Plan(rows)),"Cache or incomplete target inventory accepted.");
        rows[0]=rows[0] with{ ExistingSha256=null,Action="New file" };
        Check(!HostedStreamlineInstaller.TargetsVerified(Plan(rows))&&HostedStreamlineInstaller.TargetStatus(rows[0])=="Missing on disk · planned install","A planned write became verified.");
        rows[0]=rows[0] with{ ExistingSha256=new string('f',64),Action="No change" };
        Check(!HostedStreamlineInstaller.TargetsVerified(Plan(rows)),"A mismatched hash authorized hosted activation.");
        Check(SetupWizardView.ClampOffset(315,800)==315&&SetupWizardView.ClampOffset(315,180)==180
            &&SetupWizardView.ClampOffset(315,0)==0,"Offset was not preserved or clamped after layout.");
    }
    internal static IEnumerable<(string Name,Action Run)> All()
    {
        yield return ("rc3 selected addon evidence rejects old scans and a changed target",Evidence);
        yield return ("rc3 dirty state follows actual INI values and user drafts",Dirty);
        yield return ("rc3 upstream completion is terminal and wizard cards remain scrollable",Presentation);
        yield return ("rc5 opens the wizard before starting guarded revalidation and isolates review conditions",Rc5Navigation);
        yield return ("rc5 no-op preview needs no backup and frame generation history preserves both values",Rc5History);
        yield return ("v151 Stable frame generation respects Save Discard Cancel and failed saves",StableDraftChoice);
    }
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}

    private static void Rc5Navigation()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../RenoDXMfgUnlocker"));
        var source=File.ReadAllText(Path.Combine(root,"MainWindow.SetupWizard.cs"));
        var method=source[..source.IndexOf("private void SetupWizard_Click",StringComparison.Ordinal)];
        Check(method.Contains("AnyFileOperationBusy",StringComparison.Ordinal) &&
            method.IndexOf("SetPage(AppPage.DllInstallation);",StringComparison.Ordinal)>=0 &&
            method.IndexOf("SetPage(AppPage.DllInstallation);",StringComparison.Ordinal)<method.IndexOf("resumeSetupWizard?.Invoke();",StringComparison.Ordinal),
            "Read-only revalidation can block navigation before the page is shown.");
        Check(source.Contains("ReviewConditionsPanel.Children.Add(new Expander",StringComparison.Ordinal)&&
            !source.Contains("ReviewActionsPanel.Children.Add(FrameAction",StringComparison.Ordinal),"Expanded requirements change the footer height.");
        Check(!File.ReadAllText(Path.Combine(root,"LocalizedPresentation.cs")).Contains("root.UpdateLayout()",StringComparison.Ordinal),"Deferred localization forces unrelated layout.");
        var theme=XDocument.Load(Path.Combine(root,"ShellTheme.xaml"));
        var recovery=theme.Root!.Elements().Single(node=>node.Attributes().Any(a=>a.Value=="RecoveryTransactionList"));
        Check(recovery.Descendants().Any(node=>node.Name.LocalName=="Border"&&node.Attributes().Any(a=>a.Name.LocalName=="Background"&&a.Value=="{DynamicResource Panel}")),"Recovery list uses a system background when inactive.");
    }

    private static void Rc5History()
    {
        var row=new StreamlineComponentPlanEntry("x.dll","source","target","1",new string('A',64),"1",new string('A',64),"No change",false,false,"");
        Check(SetupWizardView.BackupCaption([row])=="No backup needed"&&
            SetupWizardView.BackupCaption([row with{IsSelected=true,ExistingSha256=null}])=="No original backup needed. Restore records new files."&&
            SetupWizardView.BackupCaption([row with{IsSelected=true}])=="Backup planned","Backup caption does not follow actual writes.");
        var path=Directory.CreateTempSubdirectory("renodx-rc5-history-");
        try {
            var ini=Path.Combine(path.FullName,"MFGAdaUnlock.ini");
            File.WriteAllText(ini,"[Backend]\nSelected=DLSSG\n[DLSSG]\nXmxGenerator=0\nAddFrameGeneration=0\n");
            var before=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(Rc2HostedChecks.Contract()).Load(ini,path.FullName,"1.10.0")
                .Settings.Single(s=>s.Definition.Key=="AddFrameGeneration");
            var history=MainWindow.FrameGenerationHistoryChange(before,"1");
            Check(history.Setting.Contains("[DLSSG] AddFrameGeneration",StringComparison.Ordinal)&&history.Before=="0"&&history.After=="1","History omitted the technical identity or used the wrong values.");
        } finally {path.Delete(true);}
    }

    private static void StableDraftChoice()
    {
        int saves=0,discards=0;
        bool success=false;
        bool Apply(LaunchChoice choice)=>MainWindow.ApplyFrameGenerationDraftChoice(choice,
            ()=>{saves++;return Task.FromResult(success);},()=>discards++).GetAwaiter().GetResult();
        Check(!Apply(LaunchChoice.Cancel)&&saves==0&&discards==0,"Cancel touched pending edits.");
        Check(!Apply(LaunchChoice.Save)&&saves==1&&discards==0,"Failed Save allowed configuration to proceed.");
        success=true;
        Check(Apply(LaunchChoice.Save)&&saves==2&&discards==0,"Successful Save did not continue.");
        Check(Apply(LaunchChoice.WithoutSaving)&&saves==2&&discards==1,"Discard did not clear the draft before continuing.");
    }

    private static void Evidence()
    {
        var dir=Directory.CreateTempSubdirectory("renodx-rc3-evidence-");
        try {
            var exe=Path.Combine(dir.FullName,"fixture.exe");
            var other=Path.Combine(dir.FullName,"other.exe");
            File.WriteAllText(exe,"fixture");
            File.WriteAllText(other,"fixture");
            var absent=AddonTargetEvidence.Read(dir.FullName,exe);
            Check(!absent.Exists && absent.IsCurrent(),"A missing addon was verified.");
            var addon=AddonTargetEvidence.AddonPath(exe);
            File.Copy(typeof(MainWindow).Assembly.Location,addon);
            Check(!absent.IsCurrent(),"Inspect-on-install did not invalidate missing evidence.");
            var installed=AddonTargetEvidence.Read(dir.FullName,exe);
            Check(installed.Exists && installed.Version==System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(MainWindow).Assembly.Location).FileVersion && installed.IsCurrent(),"Expected intact file version and identity.");
            Check(MainWindow.MatchesAddonInspection(2,2,installed,dir.FullName,exe),"A current scan was discarded.");
            Check(!MainWindow.MatchesAddonInspection(1,2,installed,dir.FullName,exe),"An older operation overwrote a newer scan.");
            Check(!MainWindow.MatchesAddonInspection(2,2,installed,dir.FullName,other),"Another EXE inherited version evidence.");
            var stamp=File.GetLastWriteTimeUtc(addon);
            using(var file=new FileStream(addon,FileMode.Open,FileAccess.Write))file.WriteByte(0);
            File.SetLastWriteTimeUtc(addon,stamp);
            Check(!MainWindow.MatchesAddonInspection(2,2,installed,dir.FullName,exe),"Changed addon bytes reused confirmed version.");
            File.WriteAllText(addon,"Unversioned fixture");
            var unknown=AddonTargetEvidence.Read(dir.FullName,exe);
            Check(unknown.Exists && unknown.Version=="" && !HostedStreamlineInstaller.ReviewedAddon(unknown.Version),"Unversioned file acquired authority.");
        } finally {dir.Delete(true);}
    }

    private static void Dirty()
    {
        var state=new MfgUnlockSettingState(new("Test","Example","Description","0",true,[new("0","Disabled"),new("1","Verbose")]),
            null,"0","0",false,true);
        Check(!MainWindow.IsMfgProposalDirty(state,"0"),"An absent INI key's default marked the editor dirty.");
        Check(!MainWindow.IsMfgProposalDirty(state with {IsValid=false},null),"An untouched invalid INI key marked the editor dirty.");
        Check(MainWindow.IsMfgProposalDirty(state,"1")&&MainWindow.IsMfgProposalDirty(state,""),"A user's changed or cleared value was lost.");
        var localized=state with {Definition=state.Definition with {Choices=[new("0","Aus"),new("1","Ausführlich")]}};
        Check(!MainWindow.IsMfgProposalDirty(localized,"0"),"A display label was used as a stored INI value.");
    }

    private static void Presentation()
    {
        var locale=new UiLocalization();
        var terminal=new UpstreamSettingsAnalysis(new("1.10.1",new string('a',40),[]),[],true);
        foreach(var culture in UiLocalization.Cultures){
            locale.SetCulture(culture,false);
            var catalog=locale.GetCatalog(culture);
            foreach(var status in new[] {
                MfgUpstreamSettingsPresentation.StatusKey(terminal with { Status=UpstreamAnalysisStatus.Complete },6,true),
                MfgUpstreamSettingsPresentation.StatusKey(terminal with { Status=UpstreamAnalysisStatus.Complete },0),
                MfgUpstreamSettingsPresentation.StatusKey(terminal with { Status=UpstreamAnalysisStatus.Partial },0),
                MfgUpstreamSettingsPresentation.StatusKey(terminal with { Status=UpstreamAnalysisStatus.Unsupported },0),
                "Source approval cancelled. Existing settings were preserved."
            })Check(!status.StartsWith("Checking")&&catalog.ContainsKey(status),"A terminal outcome was unavailable in "+culture);
        }
        locale.SetCulture("uk-UA",false);
        Check(locale.Lookup("Vulkan (Experimental)")!="Vulkan (Experimental)","Vulkan option remained English.");
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../RenoDXMfgUnlocker"));
        var xaml=XDocument.Load(Path.Combine(root,"SetupWizardView.xaml"));
        Check(xaml.Descendants().Any(e=>e.Name.LocalName=="ScrollViewer"&&e.Attributes().Any(a=>a.Value=="ContentScroll")),"Wizard body has no scroll surface.");
        var source=File.ReadAllText(Path.Combine(root,"MainWindow.SetupWizard.cs"));
        foreach(var key in new[]{"WizardNvidiaScenario.Update","WizardNvidiaScenario.Add","WizardNvidiaScenario.Manual","Game-owned Streamline","Addon-hosted Streamline"})
            Check(source.Contains(key,StringComparison.Ordinal),"A wizard route is missing.");
        Check(source.Contains("FrameAction(true,true)",StringComparison.Ordinal),"Hosted completion has no visible preference action.");
    }
}
