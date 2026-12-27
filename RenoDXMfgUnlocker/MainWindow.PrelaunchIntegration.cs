using System.Collections.Immutable;
using System.IO;
using System.Windows;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private PrelaunchApplicationWorkflow? prelaunchWorkflow;
    private PreparedSettingsSave? lastPrelaunchSettings;
    private bool prelaunchSourceMismatch;
    private void RenderPrelaunchSummary(){if(MfgSettingsSaveButton is not null)MfgSettingsSaveButton.Tag=LocalizedPresentation.Language.Lookup("Adaptive6.PreviewTitle");if(AdaptiveSettingsPlanText is not null){AdaptiveSettingsPlanText.Visibility=lastPrelaunchSettings is null?Visibility.Collapsed:Visibility.Visible;AdaptiveSettingsPlanText.Text=lastPrelaunchSettings is {} p?PrelaunchPresentation.SettingsSummary(p,LocalizedPresentation.Language):LocalizedPresentation.Language.Lookup("Adaptive6.PreviewHint");}}
    private PrelaunchApplicationWorkflow Prelaunch=>prelaunchWorkflow??=new(settingsCatalogStore,upstreamSettingsStore,AdaptiveStore,exe=>IsSelectedGameProcessRunning(exe,out _));
    private void InvalidatePrelaunchPlans(){lastPrelaunchSettings=null;prelaunchWorkflow?.Invalidate();if(AdaptiveSettingsPlanText is not null)AdaptiveSettingsPlanText.Text=LocalizedPresentation.Language.Lookup("Adaptive6.Stale");}
    private async Task<PreparedSettingsSave> PrepareSettingsPlanAsync()
    {
        var root=selectedGameRoot??throw new IOException("Adaptive6.Stale");var exe=selectedExe??throw new IOException("Adaptive6.Stale");var api=ReShadeApi;
        var edits=PendingMfgEdits().Select(e=>new SettingsPlanEdit(e.Doc.Service,e.Doc.Snapshot,e.Changes.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase))).ToArray();
        var workflow=Prelaunch;
        var game=GameContext.Create(root,exe) with {SelectedApi=api};
        if(edits.Any(e=>e.Writer.IsStandaloneWriter)){
            var host=StandaloneGame();var backup=CreateBackupService(root);
            game=await Task.Run(()=>KitScope.Settings(host,backup));
            if(!HasCurrentExecutable()||StandaloneGame()!=host)throw new IOException("Adaptive6.Stale");
        }
        var ticket=workflow.Context(game);
        var prepared=await workflow.PreviewSettingsAsync(ticket,edits);
        if(!SamePath(root,selectedGameRoot)||!SamePath(exe,selectedExe)||api!=ReShadeApi||!workflow.IsCurrent(ticket))throw new IOException("Adaptive6.Stale");
        lastPrelaunchSettings=prepared;AdaptiveSettingsPlanText.Text=PrelaunchPresentation.SettingsSummary(prepared,LocalizedPresentation.Language);
        return prepared;
    }
    private async void MfgSettingsPreview_Click(object sender,RoutedEventArgs e)
    {
        if(AnyFileOperationBusy||PendingMfgEdits().Length==0)return;
        mfgSettingsBusy=true;UpdateMfgSettingsButtons();
        try{var prepared=await PrepareSettingsPlanAsync();ShowComponentDetails("Adaptive6.PreviewTitle",PrelaunchPresentation.SettingsDetails(prepared,LocalizedPresentation.Language),this);}
        catch(Exception ex){ShowThemeDialog("Adaptive6.PreviewTitle",PrelaunchPresentation.Error(ex,LocalizedPresentation.Language),true);}
        finally{mfgSettingsBusy=false;UpdateMfgSettingsButtons();}
    }
    private Task<InstallationPlan> PrepareRestorePlanAsync(string root,string exe,BackupRestoreService service,string id)
    {
        var ticket=Prelaunch.Context(GameContext.Create(root,exe) with {SelectedApi=ReShadeApi});
        return Prelaunch.PreviewRestoreAsync(ticket,service,id);
    }
    private async Task<InstallationPlan> ObserveLegacyRuntimePlanAsync(string root,string exe,ReShadeGraphicsApi api,IntelInstallPlan? intel,StreamlineComponentPlan? nvidia,bool hosted,PrelaunchTicket expected,CancellationToken token)
    {
        var workflow=Prelaunch;
        return await Task.Run(()=>{
            var ticket=expected;if(!workflow.IsCurrent(ticket))throw new IOException("Adaptive6.Stale");
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,ticket.Token);
            var scan=nvidia?.Entries??intel?.Entries??[];
            var inventory=UnifiedGameInventory.Capture(ticket.Game,scan.Select(r=>r.TargetPath).Concat(currentNvidiaScanResult?.Inventory?.Files.Select(f=>f.Path)??[]).Append(intel?.HostPath ?? AddonTargetEvidence.AddonPath(exe)),linked.Token);
            var operation=intel is not null?AdaptivePreparationOperation.IntelRuntimeUpdate:hosted?AdaptivePreparationOperation.HostedInstall:AdaptivePreparationOperation.NvidiaExistingUpdate;
            var refs=ImmutableArray.Create(new AdaptiveEvidenceReference("ExistingServicePreview","NoNewAdaptiveAuthority",operation.ToString()));
            var input=new PlanInput(operation,inventory,new(ticket.Generation,0,0,0,"Unknown","Unknown","NoProductionRules","NoProductionRules"),
                new(SourceCompatibility.Unknown,ProvenanceState.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,RuntimeActivity.NotObserved),null,null,refs,[],[]);
            var plan=intel is not null?AdaptiveLegacyPlanBridge.Intel(input,intel):AdaptiveLegacyPlanBridge.Nvidia(input,nvidia??throw new IOException("Adaptive6.Stale"));
            if(!workflow.IsCurrent(ticket))throw new IOException("Adaptive6.Stale");return plan;
        },token);
    }
}

internal static class PrelaunchPresentation
{
    internal static string Error(Exception error,UiLocalization l)=>l.GetCatalog("en-US").ContainsKey(error.Message)?l.Lookup(error.Message):l.Lookup("Adaptive6.Failed")+"\n"+MfgSettingsDisplay.Error(error.Message,l);
    internal static string SettingsSummary(PreparedSettingsSave save,UiLocalization l)=>l.Format("Adaptive6.SettingsReady {0} {1}",save.Plans.Sum(p=>p.Settings.Length),save.Plans.Length);
    internal static string Sha256Details(string digest) => "SHA-256\n" + (digest.Length == 64 ? digest.Insert(32,"\n") : digest);
    internal static string SettingsDetails(PreparedSettingsSave save,UiLocalization l)=>SettingsSummary(save,l)+"\n\n"+l.Lookup("Adaptive6.LegacyAuthority")+"\n"+l.Lookup("Adaptive6.NotRuntime")+"\n\n"+
        string.Join("\n",save.Plans.SelectMany(p=>p.Settings.Select(s=>p.Actions.Single().TargetPath+" · ["+s.Section+"] "+s.Key+" → "+s.ProposedValue)))+"\n\n"+Sha256Details(save.Digest);
    internal static string Runtime(InstallationPlan plan,UiLocalization l)=>l.Lookup("Adaptive6.LegacyAuthority")+"\n"+l.Format("Adaptive6.ActionCounts {0} {1}",plan.Actions.Count(a=>a.Selected),plan.Actions.Count(a=>a.Kind==PlanActionKind.NoOp))+"\n"+
        l.Lookup(plan.Operation==AdaptivePreparationOperation.HostedInstall?"Adaptive6.HostedBlocked":"Adaptive6.NotRuntime")+(plan.Conflicts.Any(c=>c.BlocksOperation)?"\n"+l.Lookup("Adaptive6.Ownership"):"");
}
