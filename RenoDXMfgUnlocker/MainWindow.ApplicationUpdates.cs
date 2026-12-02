using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;
public partial class MainWindow
{
    private readonly ApplicationUpdateService applicationUpdates=new();
    private ApplicationUpdateView? applicationUpdateView;
    private bool updateShutdownAuthorized;
    private UpdateIndicatorState applicationUpdateState;
    private string? availableApplicationVersion;
    private static string CurrentApplicationVersion=>typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    private void InitializeApplicationUpdates() {
        LocalizedPresentation.SetPreserveOriginal(ApplicationUpdateBadge,true);
        EventHandler language=(_,_)=>RenderApplicationUpdateIndicator();LocalizedPresentation.Language.Changed+=language;
        Closed+=(_,_)=>LocalizedPresentation.Language.Changed-=language;RenderApplicationUpdateIndicator();
        var button=new Button{Content="Check for Updates",HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,10)};
        button.Click += (_, _) => OpenApplicationUpdates();
        // Keep the feature-card grid intact (the update control lives directly above it).
        if(AboutFeaturesPanel.Parent is Panel parent)parent.Children.Insert(parent.Children.IndexOf(AboutFeaturesPanel),button);
        Closed += (_, _) => applicationUpdateView?.Dispose();
    }
    private void ApplicationUpdateBadge_Click(object sender,RoutedEventArgs e)=>OpenApplicationUpdates();
    internal void ShowPreviousUpdateFailure()=>ShowThemeDialog("Application updates",LocalizedPresentation.Language.Lookup("The update did not complete. The previous application has reopened. Check for Updates or use manual download."),true);
    private void RenderApplicationUpdateIndicator() {
        var presentation=UpdateIndicatorPresentation.Describe(applicationUpdateState,availableApplicationVersion,LocalizedPresentation.Language);
        ApplicationUpdateBadgeDot.Visibility=presentation.Notify?Visibility.Visible:Visibility.Collapsed;ApplicationUpdateBadge.ToolTip=presentation.Tooltip;
        System.Windows.Automation.AutomationProperties.SetName(ApplicationUpdateBadge,presentation.Tooltip);
    }
    private void AcceptApplicationUpdateCheck(ApplicationUpdateCheck result) {
        availableApplicationVersion=result.Latest?.Tag;applicationUpdateState=result.UpdateAvailable?UpdateIndicatorState.Available:UpdateIndicatorState.Current;RenderApplicationUpdateIndicator();
    }
    private void RememberConfirmedExecutable() {
        if(!HasCurrentExecutable()||selectedGameRoot is null)return;
        try
        {
            applicationPreferences.ConfirmExe(selectedGameRoot, selectedExe!);
            if (GamesCombo.SelectedItem is Game game && GameLibrary.ValidExecutable(selectedGameRoot, selectedExe))
            {
                var registered = gameLibrary.Find(selectedGameRoot) ?? new LibraryGame(selectedGameRoot, game.Name);
                var api = SamePath(registered.Executable, selectedExe) && ReShadeApi == ReShadeGraphicsApi.Unknown
                    ? registered.Api : ReShadeApi;
                var next = registered with { Executable = selectedExe, Api = api, Hidden = false };
                if (next != registered) gameLibrary.Upsert(next);
            }
        }
        catch(Exception ex)when(GameLibrary.IsStorageError(ex)){Log("Could not save the executable preference: "+ex.Message);}
    }
    private void OpenApplicationUpdates()
    {
        if (AnyFileOperationBusy) return;
        OpenPreferencesPage();
        var view = GetApplicationUpdateView();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (PreferencesPage.Visibility == Visibility.Visible) view.BringIntoView();
        }));
        // Badge and About perform the same first check as startup, through the same view.
        if (!view.HasChecked && !view.Busy) _ = view.CheckAsync();
    }

    private ApplicationUpdateView GetApplicationUpdateView()
    {
        if (applicationUpdateView is not null) return applicationUpdateView;
        var destination = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "RenoDX MFG Unlocker Updates");
        var view = new ApplicationUpdateView(applicationUpdates, CurrentApplicationVersion, destination,
            url =>
            {
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && ApplicationUpdateService.SafeUri(uri) &&
                    uri.AbsoluteUri.StartsWith(ApplicationUpdateService.WebRoot + "/releases/tag/", StringComparison.Ordinal))
                    OpenExternalLink(uri.AbsoluteUri);
            },
            folder =>
            {
                try
                {
                    if (!Directory.Exists(folder)) return;
                    StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(folder)!, folder);
                    Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
                }
                catch (Exception ex) { ShowThemeDialog("Application updates", ex.Message, true); }
            },
            () => SelfUpdateTrust.AutomaticReady, InstallApplicationUpdateAsync, () => !LanguageChangeBlocked);
        view.CheckStarted += () => { applicationUpdateState = UpdateIndicatorState.Checking; RenderApplicationUpdateIndicator(); };
        view.CheckCompleted += AcceptApplicationUpdateCheck;
        view.CheckFailed += () => { applicationUpdateState = UpdateIndicatorState.Unavailable; RenderApplicationUpdateIndicator(); };
        applicationUpdateView = view;
        return view;
    }

    private async Task<bool> InstallApplicationUpdateAsync(ApplicationRelease release,string archive,SignedUpdateMetadata signed,IProgress<string> progress,CancellationToken token) {
        if(!SelfUpdateTrust.AutomaticReady)throw new IOException(SelfUpdateTrust.BlockReason);
        if(LanguageChangeBlocked)throw new IOException("Finish active file operations before updating the application.");
        var target=Path.GetFullPath(Environment.ProcessPath??throw new IOException("Current executable unavailable."));
        var identity=SelfUpdateReplacement.ReadIdentity(target);
        if(identity.Product!="RenoDX MFG Unlocker"||identity.Version!=CurrentApplicationVersion||identity.Machine!=0x8664)throw new IOException("Current application identity is invalid.");
        var gameRoot = selectedGameRoot;
        PreparedSelfUpdate? prepared=null;var handedOff=false;
        try {
            progress.Report("Verifying signed package…");
            prepared=await Task.Run(()=>SelfUpdateHandoff.Prepare(new SelfUpdateVerifier(),archive,signed,release,CurrentApplicationVersion,target,gameRoot,progress:(_,done,count)=>{token.ThrowIfCancellationRequested();progress.Report($"Verifying signed files: {done} / {count}");}),token);
            token.ThrowIfCancellationRequested();
            if(!ShowThemeConfirmation("Replace application and restart?",LocalizedPresentation.Language.Format("Authenticated update: {0} → {1}. RenoDX will close, back up its EXE, replace it and restart. Game files and local settings are not changed. Continue?",CurrentApplicationVersion,release.Tag)))return false;
            if(LanguageChangeBlocked)throw new IOException("Finish active file operations before updating the application.");
            progress.Report("Restarting after verified update…");handedOff=await SelfUpdateHandoff.StartAsync(prepared,token);
            if (handedOff)
            {
                updateShutdownAuthorized = true;
                Application.Current.Shutdown();
            }
            return handedOff;
        }finally{if(prepared is not null&&!handedOff)SelfUpdatePaths.CleanupSession(prepared.Session);}
    }
    private Task CheckApplicationUpdatesAtLaunchAsync() => GetApplicationUpdateView().CheckAsync();
}
