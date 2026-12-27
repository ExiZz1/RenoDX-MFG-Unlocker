using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private CancellationTokenSource? targetSearch, homeInspection;
    private bool searchingTarget, manualOfficial;
    private string? sceneSummary;
    private string? selectedHostTag;
    private void HomeWidthChanged(object sender,SizeChangedEventArgs args)
    {
        if(ComponentsSheet==null||ChipIcon==null)return;
        var stack=args.NewSize.Width<600;
        var compact=args.NewSize.Width<750;
        LayersIcon.Visibility=WindowIcon.Visibility=ChipIcon.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        SetupTitle.Margin=new Thickness(0,0,0,compact?6:14);
        Grid.SetRow(ComponentsSheet,stack?1:0);
        Grid.SetColumn(ComponentsSheet,stack?0:1);
        Grid.SetColumnSpan(ComponentsSheet,stack?2:1);
        Grid.SetColumnSpan(ReleaseSheet,stack?2:1);
        ReleaseSheet.Margin=stack?new(0,0,0,10):new(0,0,10,0);
    }
    private (bool Scene,bool Dlss) Options => (SceneSelect.IsChecked==true,SceneSelect.IsChecked==true&&SceneDlss.IsChecked==true);
    private async Task<BackupTransactionFile[]> PrepareRuntime(GameContext g,EvidenceSnapshot? snapshot,bool helper,bool dlss,SceneRuntime.ExistingFiles retained,CancellationToken token)
    {
        if(snapshot==null||!helper&&!StandalonePlan.Supports(g.SelectedApi,snapshot))throw new InvalidDataException(StandaloneSettingsContract.Provenance);
        var folder=helper?Path.Combine(g.RuntimeDirectory,GameKit.Helper):g.RuntimeDirectory;
        var sdk=await streamlineDownloads.DownloadAsync(SceneRuntime.Asset,null,token);
        return await Task.Run(()=>SceneRuntime.Prepare(g,folder,snapshot,sdk.FilePath,dlss,retained),token);
    }
    private async Task<bool> ConfirmBundle(GameContext game,MfgReleaseAsset asset,BackupTransactionFile[] rows,string intro)
    {
        string Group(BackupTransactionFile row){
            var path=row.RelativeTargetPath;
            var n=Path.GetFileName(path).ToLowerInvariant();
            if(n is "sl.dlss.dll" or "nvngx_dlss.dll")return "DLSS / DLAA";
            if(path.Contains(HostedStreamlineInstaller.Folder,StringComparison.OrdinalIgnoreCase))return "NVIDIA Streamline 2.14.16";
            if(asset.Kind==MfgAssetKind.Helper){
                if(n is "d3d9.dll" or "d3d11.dll" or "dxgi.dll")return "DXVK 3.2.1";
                if(path.Contains(GameKit.Helper,StringComparison.OrdinalIgnoreCase))return "Helper64";
            }
            return "MFG Unlock";
        }
        var groups=rows.GroupBy(Group).ToArray();
        var summary=string.Join("\n",groups.Select(g=>"•  "+g.Key+"  × "+g.Count()));
        var details=await Task.Run(()=>(asset.Kind==MfgAssetKind.Helper?asset.Name+"\n"+asset.Digest+"\n\n":"")+string.Join("\n\n",groups.SelectMany(g=>g.Select(r=>
            g.Key+"\n"+(r.ExpectedOriginalExists==true?"↻ ":"+ ")+Path.Combine(game.Root,r.RelativeTargetPath)+"\n"+(r.ExpectedOriginalSha256 is {} old?old+" → ":"")+EvidencePolicy.Id(r.InstalledBytes)))));
        if(!SamePath(game.RuntimeExecutable,selectedExe)||!SamePath(game.Root,selectedGameRoot)||asset.Kind!=homeAssetKind||ReleasesList.SelectedItem is not Release current||current.Asset!=asset)throw new IOException("Adaptive6.Stale");
        return ShowThemeConfirmation("MFG Unlock · "+asset.Tag,summary+"\n\n"+intro,details:details);
    }
    private void KitGraphicsChanged(object sender,SelectionChangedEventArgs e)
    {
        if(homeAssetKind==MfgAssetKind.Helper&&ShellGameApi!=null)RenderShellGameContextCore(false);
    }
    private void SceneSelection(object sender,RoutedEventArgs e)
    {
        if(SceneDlss==null)return;
        if(SceneSelect.IsChecked!=true) SceneDlss.IsChecked=false;
        RenderStandaloneControls();
    }
    private void RenderHomePlan(UiLocalization l)
    {
        if(RuntimeWizard==null||ArchBadge==null||SceneSelect==null||SceneDlss==null||InstallButton==null)return;
        bool kit=homeAssetKind==MfgAssetKind.Helper,standalone=homeAssetKind==MfgAssetKind.Standalone;
        var valid=HasCurrentExecutable();
        var incompatible=valid&&architecture!=null&&architecture!=(kit?"x86":"x64");
        var busy=searchingTarget||valid&&(architecture==null||homeInspection!=null)||addonInstallBusy||releasesLoading;
        HomeProgress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
        HomeKitMode.IsEnabled=!AnyFileOperationBusy;
        HomeStandaloneMode.IsEnabled=HomeAddonMode.IsEnabled=!AnyFileOperationBusy;
        ChooseVersion.IsEnabled=SceneSelect.IsEnabled=!AnyFileOperationBusy;
        HomeProxySlot.IsEnabled=!AnyFileOperationBusy;
        SceneDlss.IsEnabled=SceneSelect.IsChecked==true&&!AnyFileOperationBusy;
        RuntimeWizard.Visibility=kit?Visibility.Collapsed:Visibility.Visible;
        RuntimeWizard.IsEnabled=valid&&!busy&&!AnyFileOperationBusy;
        KitPrompt.Visibility=kit&&KitApi.SelectedIndex<0?Visibility.Visible:Visibility.Collapsed;
        KitApi.Visibility=kit?Visibility.Visible:Visibility.Collapsed;
        ApiPrompt.Visibility=!kit&&HomeGraphicsApi.SelectedIndex<0?Visibility.Visible:Visibility.Collapsed;
        ArchBadge.Text=architecture??(busy?"…":"EXE");
        ExeName.Text=valid?Path.GetFileName(selectedExe):l.Lookup("Choose a game or browse to its executable.");
        HomeDependencies.Text=l.Lookup(kit?"DXVK included. Scene Feed requires Streamline.":standalone?
            "ReShade is not required. Add Streamline for Scene Feed.":"Requires ReShade with full add-on support.");
        SdkState.Text=sceneSummary??l.Lookup(kit?"Choose Scene Feed for frame generation. DLSS / DLAA is optional.":"Optional for games with native frame generation.");
        var rel=ReleasesList.SelectedItem as Release;
        var mode=standalone?"Standalone":kit?"Helper64 + DXVK":"ReShade Add-on";
        var hasAddon=valid&&File.Exists(AddonTargetEvidence.AddonPath(selectedExe!));
        var hasStandalone=standaloneHome?.Files.Length>0;
        var conflict=valid&&((standalone&&hasAddon)||(!standalone&&hasStandalone)||(kit&&hasAddon)||(!kit&&kitTransaction!=null));
        if(!standalone||!valid)HomeStandaloneWarning.Text="";
        if(incompatible)HomeStandaloneWarning.Text=l.Lookup(kit?"Select a 32-bit game for Helper64.":"Select Helper64 for a 32-bit game.");
        else if(conflict)HomeStandaloneWarning.Text=l.Lookup("Restore the current installation before switching methods.")+
            (standalone&&standaloneHome?.Conflict is {} path&&!path.EndsWith(".addon64",StringComparison.OrdinalIgnoreCase)?"\n"+l.Format("Proxy or host conflict: {0}",Path.GetFileName(path))+standaloneHome.Detail:"");
        else if(standalone&&manualOfficial)HomeStandaloneWarning.Text=l.Lookup("Official manual installation. Updating saves the current file first.");
        if(standalone&&!conflict&&!incompatible&&standaloneHome?.Companion is {} name&&(manualOfficial||string.IsNullOrEmpty(HomeStandaloneWarning.Text)))
            HomeStandaloneWarning.Text+=(manualOfficial?"\n":"")+name+" · "+l.Lookup(StandalonePlan.Warning);
        if(!valid){HomeAssetStatus.Text="";HomeStandaloneWarning.Text="";}
        else if(hasStandalone&&!standalone)HomeAssetStatus.Text=StandaloneDiskStatus(l);
        else if(hasAddon&&selectedAddonEvidence is {Exists:true} info&&info.MatchesTarget(selectedGameRoot,selectedExe))
            HomeAssetStatus.Text="ReShade Add-on · "+info.Version;
        else if(kitTransaction!=null)HomeAssetStatus.Text="Helper64 · "+kitStatus;
        else if(kit&&string.IsNullOrEmpty(kitStatus))HomeAssetStatus.Text=l.Lookup("Not found beside EXE");
        if(valid&&architecture==null)HomeAssetStatus.Text=l.Lookup("Checking files…");
        if(standalone&&!hasStandalone&&valid&&architecture=="x64"&&standaloneHome is {Unsafe:false,Conflict:null})
            HomeAssetStatus.Text+="   ·   "+HomeProxySlot.SelectedItem;
        HomeStandaloneWarning.Visibility=string.IsNullOrEmpty(HomeStandaloneWarning.Text)?Visibility.Collapsed:Visibility.Visible;
        HomeStandaloneRestore.Visibility=standalone&&standaloneHome?.Recovery!=null?Visibility.Visible:Visibility.Collapsed;
        KitRestore.Visibility=kit&&kitTransaction!=null?Visibility.Visible:Visibility.Collapsed;
        var version=standalone?standaloneHome?.Files.FirstOrDefault()?.Artifact.Version:kit?selectedHostTag:hasAddon&&selectedAddonEvidence?.MatchesTarget(selectedGameRoot,selectedExe)==true?selectedAddonEvidence.Version:null;
        var latest=PackageTag(homeAssetKind,architecture);
        var installed=BuildNumber(version);
        var desired=BuildNumber(rel?.Tag);
        bool update=latest!=null&&installed!=null&&installed<BuildNumber(latest);
        NewBuild.Visibility=update?Visibility.Visible:Visibility.Collapsed;
        NewBuild.IsEnabled=!releaseOffline&&!busy;
        NewBuildText.Text="↑  "+l.Lookup("Update available")+" · "+version+" → "+latest;
        ReleaseSubhead.Text=(releaseOffline?l.Lookup("Last known")+" · ":"")+(latest!=null?"MFG Unlock · "+l.Lookup("Latest package")+" "+latest:rel?.Name??l.Lookup("Select a release to continue"));
        SelectedReleaseText.Text=rel?.DisplayTag??l.Lookup("Select a release to continue");
        HomeKitMode.Opacity=valid&&architecture=="x64"?.58:1;
        HomeAddonMode.Opacity=HomeStandaloneMode.Opacity=valid&&architecture=="x86"?.58:1;
        HomeSummary.Text=busy?l.Lookup("Checking files…"):!valid?l.Lookup("Choose a game or browse to its executable."):
            incompatible||conflict||standalone&&standaloneHome?.Conflict!=null&&!manualOfficial?l.Lookup("Review the installation method."):rel==null?l.Lookup("Select a release to continue"):
            !kit&&ReShadeApi==ReShadeGraphicsApi.Unknown&&(standalone||Options.Scene)?l.Lookup("Select graphics API"):
            mode+"  ·  "+rel.DisplayTag+(SceneSelect.IsChecked==true?"  +  Streamline"+(SceneDlss.IsChecked==true?"  +  DLSS / DLAA":""):"");
        InstallButton.Content=l.Lookup(installed==null?"Install":desired>installed?"Update":desired==installed?
            Options.Scene?"Install Components":standalone||kit?"Verify installation":"Reinstall":"Install");
        if(kit&&KitApi.SelectedIndex<0){InstallButton.IsEnabled=false;if(valid&&!incompatible)HomeSummary.Text=l.Lookup("Select graphics API");}
        if(conflict||incompatible||busy||!kit&&Options.Scene&&ReShadeApi==ReShadeGraphicsApi.Unknown||standalone&&(standaloneHome is null or {Unsafe:true}||standaloneHome.Conflict!=null&&!manualOfficial))InstallButton.IsEnabled=false;
    }
}
