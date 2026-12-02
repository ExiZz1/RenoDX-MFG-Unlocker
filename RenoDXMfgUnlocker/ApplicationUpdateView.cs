using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;

/// <summary>Network work is explicit/cancellable; opening a folder or browser is always a user event.</summary>
internal sealed class ApplicationUpdateView:StackPanel,IDisposable
{
    internal readonly Button CheckButton=new(),DownloadButton=new(),InstallButton=new(),ReleaseButton=new(),FolderButton=new(),CancelButton=new();
    internal readonly TextBlock Status=new(),VersionText=new(),ProgressText=new();
    internal readonly TextBox Notes=new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,Height=175,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    internal readonly ProgressBar Progress=new(){Height=7,Minimum=0,Maximum=100,Margin=new Thickness(0,8,0,4)};
    private readonly TextBox errorDetails=new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=130,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private readonly ApplicationUpdateService service;
    private readonly string installed,directory;
    private readonly Action<string> openRelease,openFolder;
    private readonly EventHandler languageHandler;
    private CancellationTokenSource? operation;
    private ApplicationUpdateCheck? result;
    private ApplicationUpdateCheck? lastSuccessfulResult;
    private readonly Func<bool> canBeginInstall;
    private readonly Expander notesSection;
    private readonly TextBlock assetDetails = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
    private bool disposed;
    private string state = "Check for stable application updates.";
    private string? downloaded;
    private long received,total;
    private readonly Func<bool> signingReady;
    private readonly Func<ApplicationRelease,string,SignedUpdateMetadata,IProgress<string>,CancellationToken,Task<bool>>? install;
    private readonly TextBlock security=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,10)};
    internal event Action? CheckStarted;
    internal event Action<ApplicationUpdateCheck>? CheckCompleted;
    internal event Action? CheckFailed;
    internal bool CriticalRestart {get;private set;}
    internal bool Busy => operation is not null;
    internal bool HasChecked { get; private set; }
    internal bool Installing { get; private set; }
    internal ApplicationUpdateView(ApplicationUpdateService service,string installed,string directory,Action<string> openRelease,Action<string> openFolder,Func<bool>? signingReady=null,Func<ApplicationRelease,string,SignedUpdateMetadata,IProgress<string>,CancellationToken,Task<bool>>? install=null, Func<bool>? canBeginInstall = null) {
        this.service=service;this.installed=installed;this.directory=directory;this.openRelease=openRelease;this.openFolder=openFolder;
        this.signingReady=signingReady??(()=>SelfUpdateTrust.AutomaticReady);this.install=install;
        this.canBeginInstall = canBeginInstall ?? (() => true);
        foreach(var text in new[]{VersionText,Status,ProgressText}){text.TextWrapping=TextWrapping.Wrap;text.Margin=new Thickness(0,5,0,8);Children.Add(text);LocalizedPresentation.SetPreserveOriginal(text,true);}
        Children.Add(Progress);
        var buttons=new WrapPanel();foreach(var button in new[]{CheckButton,InstallButton,DownloadButton,CancelButton,ReleaseButton,FolderButton}){button.Margin=new Thickness(0,4,8,8);button.Padding=new Thickness(12,8,12,8);buttons.Children.Add(button);LocalizedPresentation.SetPreserveOriginal(button,true);}Children.Add(buttons);
        LocalizedPresentation.SetPreserveOriginal(security,true);Children.Add(security);
        LocalizedPresentation.SetPreserveOriginal(Notes, true);
        Notes.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), Application.Current.FindResource("PremiumScrollBar"));
        notesSection = new Expander { Header = "Release Notes", Content = Notes, Margin = new Thickness(0, 5, 0, 0) };
        Children.Add(notesSection);

        var technical = new StackPanel();
        technical.Children.Add(new TextBlock { Text = ApplicationUpdateService.IntegrityNotice, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 8) });
        LocalizedPresentation.SetPreserveOriginal(assetDetails, true);
        technical.Children.Add(assetDetails);
        LocalizedPresentation.SetPreserveOriginal(errorDetails, true);
        technical.Children.Add(errorDetails);
        var technicalSection = new Expander { Header = "Technical Details", Content = technical, Margin = new Thickness(0, 8, 0, 0) };
        Children.Add(technicalSection);
        CheckButton.Click+=async(_,_)=>await CheckAsync(true);DownloadButton.Click+=async(_,_)=>await DownloadAsync();InstallButton.Click+=async(_,_)=>await DownloadAndInstallAsync();CancelButton.Click+=(_,_)=>{if(!CriticalRestart)operation?.Cancel();};
        ReleaseButton.Click+=(_,_)=>{if(lastSuccessfulResult?.Latest is {} release)openRelease(release.ReleaseUrl);};
        FolderButton.Click+=(_,_)=>{if(downloaded is not null)openFolder(Path.GetDirectoryName(downloaded)!);};
        languageHandler = (_, _) =>
        {
            if (Dispatcher.CheckAccess()) Refresh();
            else Dispatcher.BeginInvoke(new Action(Refresh));
        };LocalizedPresentation.Language.Changed+=languageHandler;Refresh();
    }
    internal void Refresh() {
        if (disposed) return;
        var l=LocalizedPresentation.Language;
        CheckButton.Content=l.Lookup("Check for Updates");InstallButton.Content=l.Lookup("Download and Install");DownloadButton.Content=l.Lookup("Download Update");ReleaseButton.Content=l.Lookup("View Release on GitHub");FolderButton.Content=l.Lookup("Open download folder");CancelButton.Content=l.Lookup("Cancel");
        VersionText.Text=l.Format("Current application version: {0}",installed);
        assetDetails.Text = "";
        if (lastSuccessfulResult?.Latest is {} release)
        {
            VersionText.Text += "\n" + (release.Published == default
                ? l.Format("Latest stable release: {0}", release.Tag)
                : l.Format("Latest stable release: {0} · Published {1}", release.Tag, release.Published.ToLocalTime().ToString("d", l.Culture)));
            if (release.AssetName is not null)
                assetDetails.Text = l.Format("Release asset: {0} · {1} bytes", release.AssetName, release.Size);
            if (release.Sha256 is not null)
                assetDetails.Text += "\n" + l.Format("Expected GitHub SHA-256: {0}", release.Sha256);
        }
        if (lastSuccessfulResult?.CheckedAt is {} checkedAt)
            VersionText.Text += "\n" + l.Format("Last successful check: {0}", checkedAt.ToLocalTime().ToString("g", l.Culture));

        assetDetails.Visibility = assetDetails.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Status.Text = l.Translate(state);
        ProgressText.Text = Busy && total > 0 ? l.Format("Downloaded {0} / {1} bytes", received, total) : "";
        ProgressText.Visibility = ProgressText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        CheckButton.IsEnabled = !Busy;
        var available = result?.UpdateAvailable == true;
        var canDownload = available && result?.Latest is { Sha256: not null, DownloadUrl: not null };
        var hasSignedMetadata = result?.Latest is { Manifest: not null, Signature: not null };
        DownloadButton.Visibility = canDownload ? Visibility.Visible : Visibility.Collapsed;
        DownloadButton.IsEnabled = !Busy && canDownload;
        InstallButton.Visibility = canDownload ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.IsEnabled = !Busy && install is not null && signingReady() && canBeginInstall() && canDownload && hasSignedMetadata;
        security.Visibility = canDownload ? Visibility.Visible : Visibility.Collapsed;
        security.Text = l.Lookup(!signingReady() ? SelfUpdateTrust.BlockReason : hasSignedMetadata
            ? "Automatic installation requires a valid signed manifest. Downloaded bytes alone do not authorize replacement."
            : "This release has no signed update manifest. Manual download remains available.");
        InstallButton.ToolTip = security.Text;
        ToolTipService.SetShowOnDisabled(InstallButton, true);

        CancelButton.IsEnabled = Busy && !CriticalRestart;
        CancelButton.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        ReleaseButton.IsEnabled = lastSuccessfulResult?.Latest is not null;
        ReleaseButton.Visibility = ReleaseButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        FolderButton.IsEnabled = downloaded is not null;
        FolderButton.Visibility = FolderButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        notesSection.Visibility = lastSuccessfulResult?.Latest is null ? Visibility.Collapsed : Visibility.Visible;
        errorDetails.Visibility = errorDetails.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Progress.Value=total>0?100.0*received/total:0;
        Progress.IsIndeterminate=Busy&&state.StartsWith("Verifying",StringComparison.Ordinal);
        Progress.Visibility=Busy&&(state.StartsWith("Downloading",StringComparison.Ordinal)||state.StartsWith("Verifying",StringComparison.Ordinal)||CriticalRestart)?Visibility.Visible:Visibility.Collapsed;
    }
    internal async Task CheckAsync(bool force=false) {
        if (Busy || disposed) return;
        operation = new();
        HasChecked = true;
        state = "Checking official GitHub releases…";
        errorDetails.Text = "";
        received = total = 0;
        Refresh();
        CheckStarted?.Invoke();
        try {
            result=await service.CheckAsync(installed,force,operation.Token);
            if (disposed) return;
            lastSuccessfulResult = result;
            Notes.Text=UpdateNotesSummary.Readable(result.Latest?.Notes);CheckCompleted?.Invoke(result);
            state=result.Latest is null?"No eligible stable application release was found.":!result.UpdateAvailable?"No newer stable version is available.":result.Latest.Sha256 is null||result.Latest.DownloadUrl is null?"Update available. Automatic download requires the official Windows x64 ZIP and GitHub SHA-256 digest. Use the release page for manual review.":"A newer stable version is available.";
        }catch(OperationCanceledException){result=null;state="Update operation cancelled or timed out. You can retry.";if (!disposed) CheckFailed?.Invoke();}
        catch(Exception ex){result=null;state="Update check failed. Check your connection or GitHub rate limits, then retry.";errorDetails.Text=ex.Message;if (!disposed) CheckFailed?.Invoke();}
        finally{operation.Dispose();operation=null;Refresh();}
    }
    internal Task DownloadAndInstallAsync() => DownloadCoreAsync(installAfterDownload: true);

    internal Task DownloadAsync() => DownloadCoreAsync(installAfterDownload: false);

    private async Task DownloadCoreAsync(bool installAfterDownload)
    {
        if (Busy || disposed || result is not { UpdateAvailable: true, Latest: { Sha256: not null, DownloadUrl: not null } release }) return;
        if (installAfterDownload && (install is null || !signingReady() || !canBeginInstall() ||
            release.Manifest is null || release.Signature is null))
        {
            Refresh();
            return;
        }

        using var request = new CancellationTokenSource();
        operation = request;
        Installing = installAfterDownload;
        state = "Downloading official release ZIP…";
        errorDetails.Text = "";
        received = 0;
        total = release.Size;
        Refresh();
        try
        {
            var downloadProgress = new Progress<StreamlineDownloadProgress>(progress =>
            {
                if (disposed || !ReferenceEquals(operation, request)) return;
                received = progress.BytesReceived;
                total = progress.TotalBytes ?? release.Size;
                Refresh();
            });
            downloaded = await service.DownloadAsync(release, directory, downloadProgress, request.Token);
            received = total;
            if (installAfterDownload)
            {
                state = "Verifying signed package…";
                Refresh();
                var signed = await service.GetSignedMetadataAsync(release, request.Token);
                var progress = new InstallProgress(this, request);
                var committed = await install!(release, downloaded, signed, progress, request.Token);
                state = committed ? "Restarting after verified update…" :
                    "Update cancelled. The verified ZIP remains available for manual installation.";
            }
            else state = "Update ZIP verified and saved. Nothing was installed or executed. Close this app before updating manually.";
        }
        catch (OperationCanceledException) { state = "Update operation cancelled or timed out. You can retry."; }
        catch (Exception ex)
        {
            state = installAfterDownload
                ? "Automatic update was blocked or failed. The current installation is preserved; use manual download if needed."
                : "Update download failed. Existing completed files were preserved. Check Details and retry.";
            errorDetails.Text = ex.Message;
        }
        finally
        {
            CriticalRestart = Installing = false;
            operation = null;
            if (!disposed) Refresh();
        }
    }

    private sealed class InstallProgress(ApplicationUpdateView view, CancellationTokenSource request) : IProgress<string>
    {
        public void Report(string message)
        {
            void Apply()
            {
                if (view.disposed || !ReferenceEquals(view.operation, request)) return;
                view.state = message;
                view.CriticalRestart = message == "Restarting after verified update…";
                view.Refresh();
            }
            if (view.Dispatcher.CheckAccess()) Apply();
            else view.Dispatcher.BeginInvoke(new Action(Apply));
        }
    }

    public void Dispose()
    {
        disposed = true;
        LocalizedPresentation.Language.Changed -= languageHandler;
        if (!CriticalRestart) operation?.Cancel();
    }
}
