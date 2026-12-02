using System.IO;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private AddonTargetEvidence? selectedAddonEvidence;
    private long addonInspectionRevision;
    private (string Root,string Exe)? pendingAddonInspection;

    private void RequestAddonInspection()
    {
        if(!HasCurrentExecutable()||selectedGameRoot is not {} root||selectedExe is not {} exe)return;
        if(pendingAddonInspection is {} pending && SamePath(root,pending.Root) && SamePath(exe,pending.Exe))return;
        _=InspectSelectedAddonAsync(root,exe);
    }

    internal static bool MatchesAddonInspection(long requested,long current,AddonTargetEvidence evidence,string? root,string? exe) =>
        requested==current && evidence.MatchesTarget(root,exe) && evidence.IsCurrent();

    internal static bool IsMfgProposalDirty(MfgUnlockSettingState? loaded,string? proposed) =>
        loaded is { IsValid:true } && !string.Equals(loaded.EffectiveValue,proposed,StringComparison.Ordinal);

    private async Task InspectSelectedAddonAsync(string root,string exe)
    {
        var requested=++addonInspectionRevision;
        pendingAddonInspection=(root,exe);
        try {
            var evidence=await Task.Run(()=>AddonTargetEvidence.Read(root,exe));
            if(MatchesAddonInspection(requested,addonInspectionRevision,evidence,selectedGameRoot,selectedExe))
                selectedAddonEvidence=evidence;
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or System.ComponentModel.Win32Exception) {
            if(requested==addonInspectionRevision)selectedAddonEvidence=null;
        } finally {
            if(requested==addonInspectionRevision) {
                pendingAddonInspection=null;
                RenderShellGameContextCore(requestInspection:false);
            }
        }
    }

    private async Task RefreshAddonAfterInstallAsync(string root,string exe)
    {
        selectedAddonEvidence=null;
        await InspectSelectedAddonAsync(root,exe);
        if(!SamePath(root,selectedGameRoot)||!SamePath(exe,selectedExe))return;
        try {
            if(CurrentLibraryGame() is { } entry) {
                var api=entry.Api;
                var service=new GameHealthService(mfgUnlockSettings.Catalog,ReadLibraryRecovery);
                var report=await Task.Run(()=>service.ScanAsync(entry,latestLibraryAddon,CancellationToken.None));
                if(gameLibrary.Find(root) is { Hidden:false } stored &&
                   SamePath(root,selectedGameRoot)&&SamePath(exe,selectedExe)&&
                   SamePath(WithCurrentLibraryTarget(stored).Executable,exe)&&WithCurrentLibraryTarget(stored).Api==api &&
                   report.AddonEvidence is { } identity && identity.IsCurrent())
                    SaveLibraryEntry(stored with {Health=report});
            }
        } catch(Exception ex) when(GameLibrary.IsStorageError(ex) || ex is System.ComponentModel.Win32Exception) {
            Log("Addon installed; the library health refresh could not finish: "+ex.Message);
        }
    }

    private async Task<bool> ResolveFrameGenerationDraftAsync()
    {
        var exe=selectedExe;
        if(exe is null)return false;
        if(!SamePath(mfgSettingsExePath,exe)&&mfgDrafts.ContainsKey(exe))await LoadMfgSettingsAsync();
        if(!SamePath(exe,selectedExe))return false;
        if(!SamePath(mfgSettingsExePath,exe)||PendingMfgEdits().Length==0)return true;
        var choice=LaunchChoice.Cancel;
        var content=new StackPanel();
        content.Children.Add(ToolText("This game has unsaved MFG settings."));
        var actions=new WrapPanel();
        System.Windows.Window? dialog=null;
        void Add(string text,LaunchChoice result)=>AddLibraryButton(actions,text,()=>{choice=result;dialog!.Close();});
        Add("Save settings",LaunchChoice.Save);
        Add("Discard changes",LaunchChoice.WithoutSaving);
        Add("Cancel",LaunchChoice.Cancel);
        content.Children.Add(actions);
        dialog=CreateInfoDialog("Add Frame Generation",content,620);
        dialog.ShowDialog();
        if(!SamePath(exe,selectedExe)||AnyFileOperationBusy)return false;
        return await ApplyFrameGenerationDraftChoice(choice,()=>SaveMfgSettingsAsync(confirm:false),
            ()=>MfgSettingsDiscard_Click(this,new System.Windows.RoutedEventArgs()));
    }
    internal static Task<bool> ApplyFrameGenerationDraftChoice(LaunchChoice choice,Func<Task<bool>> save,Action discard)
    {
        if(choice==LaunchChoice.Save)return save();
        if(choice!=LaunchChoice.WithoutSaving)return Task.FromResult(false);
        discard();
        return Task.FromResult(true);
    }
}
