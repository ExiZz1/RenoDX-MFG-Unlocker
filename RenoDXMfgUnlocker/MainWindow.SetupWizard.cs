using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private SetupWizardView? activeSetupWizard;
    private Action? resumeSetupWizard;
    private Action? invalidateSetupWizard;
    private Action? selectSetupWizardIntel;
    private bool setupWizardOpenIntel;
    private void ShowActiveSetupWizard(bool selectIntel=false)
    {
        if(activeSetupWizard is null || AnyFileOperationBusy || streamlineBusy || intelSdkBusy)return;
        DllInstallationPage.Content=activeSetupWizard;
        SetPage(AppPage.DllInstallation);
        if(selectIntel)selectSetupWizardIntel?.Invoke();
        else resumeSetupWizard?.Invoke();
    }
    private void SetupWizard_Click(object sender, RoutedEventArgs e)
    {
        if(AnyFileOperationBusy || streamlineBusy || intelSdkBusy)return;
        if(manualDllMode){OpenManualNvidia();return;}
        if(activeSetupWizard is not null) {ShowActiveSetupWizard();return;}
        var wizard=this;
        var view=new SetupWizardView();var content=view.ContentPanel;var scroll=view.ContentScroll;var status=view.StatusText;var footer=view.FooterPanel;
        view.SubtitleText.Text="Review the exact runtime files before approving any changes. Compatibility is not inferred from disk files.";
        view.SettingsButton.Click+=ApplicationSettings_Click;
        Button Btn(string text,Action action) { var b=new Button{Content=text,Padding=new Thickness(16,10,16,10),Margin=new Thickness(0,4,8,0),HorizontalAlignment=HorizontalAlignment.Left};b.Click+=(_,_)=>action();return b; }
        var back=Btn("Back",()=>{});var cancel=Btn("Close",()=>{});var next=Btn("Next",()=>{});
        footer.Children.Add(back);footer.Children.Add(cancel);footer.Children.Add(next);
        var prerequisite=new TextBlock {Name="WizardPrerequisiteHint",TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=SetupWizardView.Brush("#C7B5DE"),Margin=new Thickness(14,4,8,0),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(prerequisite,2);footer.Children.Add(prerequisite);
        Grid.SetColumn(cancel,1);Grid.SetColumn(next,3);next.MinWidth=180;back.MinWidth=90;cancel.MinWidth=90;next.Margin=new Thickness(12,4,0,0);
        next.Background=new LinearGradientBrush(Color.FromRgb(131,77,227),Color.FromRgb(91,56,182),0);
        view.UseEmbeddedLayout();DllInstallationPage.Content=view;
        int step=0;bool busy=false;bool intel=false;bool hosted=false;var scenario=WizardNvidiaScenario.Update;bool inputsConfirmed=false;bool consent=false;bool targetNeedsReview=false;
        InstallationPlan? applicationPlan=null;
        var integration=IntelIntegration.D3D12;bool vulkanRequirementsConfirmed=false;bool intelCacheFailed=false;
        string? target=null;string? targetConfirmedForExe=null;IntelInstallPlan? intelPlan=null;StreamlineComponentPlan? nvidiaPlan=null;
        VerifiedIntelRuntime? intelPackage=null;VerifiedStreamlineStage? stage=null;VerifiedDlssGProvider? provider=null;
        StreamlineSdkAsset? asset=null;CancellationTokenSource? operation=null;
        var intelService=new IntelRuntimeService(Path.Combine(localDataRoot, "Intel"),null,AdaptiveStore);
        PrelaunchTicket? intelTicket=null;
        var gamePicker=new ComboBox {ItemsSource=games,DisplayMemberPath="Name",SelectedItem=GamesCombo.SelectedItem,Margin=new Thickness(0,6,0,10),HorizontalAlignment=HorizontalAlignment.Stretch};
        var sdkPicker=new ComboBox {DisplayMemberPath="Label",Margin=new Thickness(0,10,0,10),HorizontalAlignment=HorizontalAlignment.Stretch};
        LocalizedPresentation.SetPreserveOriginal(gamePicker,true);
        foreach(var picker in new[]{gamePicker,sdkPicker})picker.SetResourceReference(StyleProperty,"MfgDarkComboBox");
        string resultText="";bool recoveryReviewed=false;bool showBackupCopies=false;
        TextBlock Text(string value,int size=12)=>new(){Text=value,TextWrapping=TextWrapping.Wrap,FontSize=size,Margin=new Thickness(0,5,12,8),Foreground=(Brush)FindResource("Text")};
        void AddText(string value,int size=12)=>content.Children.Add(Text(value,size));
        TextBlock? targetContext=null;
        string ContextText()=>$"Game: {(GamesCombo.SelectedItem as Game)?.Name ?? "Not selected"}\nEXE: {(selectedExe is null?"Not selected":Path.GetFileName(selectedExe))}\nTarget: {target ?? "Not confirmed"}";
        HostedStreamlineInstaller HostedInstaller()=>new(streamlineDownloads.DownloadsDirectory,streamlineDownloads.StagingDirectory,
            CreateBackupService(selectedGameRoot!),exe=>IsSelectedGameProcessRunning(exe,out _),
            contract:ReviewedFrameGenerationContract(selectedAddonEvidence?.Version));
        bool SdkAllowed(StreamlineSdkAsset a)=>a.Sha256 is {Length:64} &&
            (hosted ? HostedStreamlineInstaller.IsReviewedSdk(a) : a.ReleaseTag.TrimStart('v','V') is "2.14.1" or "2.14.16");
        bool GameOwned()=>!intel && scenario==WizardNvidiaScenario.Add && !hosted;
        bool Manual()=>!intel && scenario==WizardNvidiaScenario.Manual;
        bool InputsReady()=>inputsConfirmed && (!(intel||hosted) || integration!=IntelIntegration.VulkanExperimental || vulkanRequirementsConfirmed);
        void RefreshNext(){next.IsEnabled=step==2&&(Manual()||GameOwned()) ? !busy&&Manual()&&HasCurrentExecutable() : SetupWizardView.CanContinue(step,busy,HasCurrentExecutable(),InputsReady()&&CurrentTarget()&&(!hosted||step!=2||HostedRequirementsReady()),intel||asset is not null,(intel?intelPlan is not null:nvidiaPlan is {CanInstall:true})&&consent);prerequisite.Text=step==2&&!busy&&!GameOwned()&&!Manual()?WizardScanPresentation.MissingRequirement(HasCurrentExecutable(),InputsReady(),CurrentTarget(),targetNeedsReview):"";}
        void ResetTargetConfirmation(){targetConfirmedForExe=null;targetNeedsReview=true;}
        void NumberedSection(int number,string title){var row=new Grid {Margin=new Thickness(0,8,0,4)};row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());var badge=Text(number.ToString(),12);badge.Margin=new Thickness(0);badge.VerticalAlignment=VerticalAlignment.Center;badge.HorizontalAlignment=HorizontalAlignment.Center;row.Children.Add(new Border {Child=badge,Width=26,Height=26,CornerRadius=new CornerRadius(13),Background=SetupWizardView.Brush("#39274F"),BorderBrush=SetupWizardView.Brush("#8E65C3"),BorderThickness=new Thickness(1)});var label=Text(title,14);label.FontWeight=FontWeights.SemiBold;label.Margin=new Thickness(9,0,0,0);label.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(label,1);row.Children.Add(label);content.Children.Add(row);}
        void Invalidate(){applicationPlan=null;intelPlan=null;nvidiaPlan=null;consent=false;RefreshNext();if(step>=2)status.Text="Plan invalidated. Reconfirm integration and target requirements, then prepare a fresh Preview.";}
        void Context(){
            targetContext=Text(ContextText());content.Children.Add(targetContext);
            if(step is 1 or 2){AddText("Selected EXE: "+(selectedExe??"Not selected"),13);AddText("EXE directory: "+(selectedExe is null?"Not selected":Path.GetDirectoryName(selectedExe)),12);}
            content.Children.Add(Btn("Game / location details",()=>ShowComponentDetails("Game / location details",$"Game: {(GamesCombo.SelectedItem as Game)?.Name ?? "Not selected"}\nRoot: {selectedGameRoot ?? "Not selected"}\nEXE: {selectedExe ?? "Not selected"}\nTarget: {target ?? "Not confirmed"}",wizard)));
        }
        bool CurrentTarget()=>selectedExe is not null && target is not null && targetConfirmedForExe==selectedExe;
        string? renderedExe=null;
        int renderedStep=-1;
        int renderGeneration=0;
        double? pendingOffset=null;
        bool openIntel=setupWizardOpenIntel;
        setupWizardOpenIntel=false;
        if(openIntel){step=2;intel=true;}
        void CloseWizard(){if(busy)return;DllInstallationPage.Content=null;activeSetupWizard=null;resumeSetupWizard=null;invalidateSetupWizard=null;selectSetupWizardIntel=null;SetPage(AppPage.Home);}
        void Render()
        {
            var generation=++renderGeneration;
            var keepOffset=renderedStep==step && string.Equals(renderedExe,selectedExe,StringComparison.OrdinalIgnoreCase);
            var offset=keepOffset?pendingOffset??scroll.VerticalOffset:0;
            pendingOffset=offset;
            renderedStep=step;
            // The same pickers are reused after leaving a section card.
            foreach(var picker in new[]{gamePicker,sdkPicker})if(picker.Parent is Panel parent)parent.Children.Remove(picker);
            renderedExe=selectedExe;
            content.Children.Clear();view.ApprovalPanel.Children.Clear();view.ReviewActionsPanel.Children.Clear();view.ReviewConditionsPanel.Children.Clear();view.SetReviewLayout(step==4);
            scroll.Dispatcher.InvokeAsync(()=>{
                if(generation!=renderGeneration || !ReferenceEquals(activeSetupWizard,view))return;
                scroll.ScrollToVerticalOffset(SetupWizardView.ClampOffset(offset,scroll.ScrollableHeight));
                pendingOffset=null;
            },System.Windows.Threading.DispatcherPriority.Loaded);
            view.Navigate(step,false,requested=>{if(!SetupWizardView.CanVisit(step,requested,busy)||requested==step)return;step=requested;Invalidate();Render();});
            view.Summary(intel?intelPlan?.Entries:nvidiaPlan?.Entries,target,(GamesCombo.SelectedItem as Game)?.Name);
            var currentRows=intel?intelPlan?.Entries:nvidiaPlan?.Entries;
            view.SubtitleText.Text=step==4&&currentRows is {Count:>0}&&currentRows.All(e=>!e.IsSelected&&e.ExistingSha256 is not null&&e.ExistingSha256.Equals(e.Sha256,StringComparison.OrdinalIgnoreCase))?"No changes needed. Identical files are not rewritten; runtime activity remains unverified.":"Review the exact runtime files before approving any changes. Compatibility is not inferred from disk files.";
            status.Text="";back.IsEnabled=step>0 && !busy;next.IsEnabled=!busy;
            next.Visibility=step==5||step==2&&GameOwned()?Visibility.Collapsed:Visibility.Visible;
            next.Content=step switch {0=>"Scan game",1=>"Choose runtime",2=>Manual()?"Manual NVIDIA DLL Installation":"Continue",3=>"Download / Prepare",4=>"Apply reviewed changes",_=>"Next"};
            cancel.Content=busy?"Cancel operation":"Close";
            if(step is not 2 and not 4)Context();
            if(step==0) {
                content.Children.Insert(0,NvidiaModePicker(false));
                AddText("Use a discovered Steam game or browse to the actual running game EXE. The EXE is never launched by this wizard.");
                AddText("Graphics API: not detected. Runtime requirements must be explicitly confirmed.",11);
                content.Children.Add(gamePicker);
                content.Children.Add(Btn("Browse game EXE",()=>{
                    var file=new OpenFileDialog {Title="Choose the actual game executable",Filter="Game executable (*.exe)|*.exe",CheckFileExists=true};
                    if(ShowNativeDialog(file,wizard)!=true) return;
                    if(selectedGameRoot is null || !IsPathWithinRoot(selectedGameRoot,file.FileName)) {
                        if(!ShowThemeConfirmation("Confirm manual game root", "Use this EXE directory as the allowed game root?\n"+file.FileName,wizard)) return;
                        var game=new Game("Manual · "+Path.GetFileNameWithoutExtension(file.FileName),Path.GetDirectoryName(file.FileName)!,"manual");games.Add(game);GamesCombo.SelectedItem=game;gamePicker.SelectedItem=game;
                    }
                    SetExe(file.FileName);RememberConfirmedExecutable();target=null;ResetTargetConfirmation();inputsConfirmed=false;vulkanRequirementsConfirmed=false;Invalidate();Render();
                }));
            } else if(step==1) {
                AddText("Present on disk, installed files, loaded modules and active frame generation are separate evidence levels.");
                if(currentNvidiaScanResult is {} scan) {
                    var backups=new CheckBox {Content="Show backup copies",IsChecked=showBackupCopies,Margin=new Thickness(0,4,0,10)};
                    backups.Checked+=(_,_)=>{showBackupCopies=true;Render();};backups.Unchecked+=(_,_)=>{showBackupCopies=false;Render();};content.Children.Add(backups);
                    var display=NvidiaComponentDisplay.Create(scan,showBackupCopies);AddText(display.Summary);
                    AddText("Only the confirmed EXE destination can enter Preview; other discovered files are diagnostic evidence, not loaded-module proof.",11);
                    foreach(var heading in new[]{WizardScanPresentation.Selected,WizardScanPresentation.Other,WizardScanPresentation.Copies,WizardScanPresentation.Missing}){
                        var entries=display.VisibleEntries.Where(entry=>WizardScanPresentation.Group(entry,selectedExe)==heading).ToArray();if(entries.Length==0)continue;
                        AddText(heading,14);
                        if(heading==WizardScanPresentation.Selected)AddText("Potential destination only; explicit confirmation and safety checks are still required.",11);
                        content.Children.Add(CompactTable(["Component","Installed version","Status","Location","Details"],entries.Select(entry=>(new[]{entry.Name,entry.Version,entry.Status,entry.DisplayLocation,"Details"},(Action)(()=>ShowComponentDetails(entry.Name,ScanDetails(entry),wizard))))));
                    }
                    foreach (var warning in scan.Warnings) AddText(warning, 11);
                    if (scan.PotentialConflicts.Count > 0)
                    {
                        var duplicates = new Expander
                        {
                            Header = SetupWizardView.Label("Multiple runtime copies were found. The loaded copy is unknown.", 12),
                            Content = SetupWizardView.Label(string.Join(Environment.NewLine, scan.PotentialConflicts), 11)
                        };
                        content.Children.Add(duplicates);
                    }
                }
            } else if(step==2) {
                NumberedSection(1,"Choose runtime");
                content.Children.Add(view.RuntimeCards(intel,isIntel=>{if(intel==isIntel)return;intel=isIntel;hosted=false;inputsConfirmed=false;vulkanRequirementsConfirmed=false;ResetTargetConfirmation();stage=null;provider=null;intelPackage=null;Invalidate();Render();}));
                if(!intel) {
                    NumberedSection(2,"Choose an NVIDIA scenario");
                    content.Children.Add(view.ScenarioCards(new[]{
                        (WizardNvidiaScenario.Update,"Refresh","Update existing frame generation","Review and update an existing Streamline and DLSS-G integration."),
                        (WizardNvidiaScenario.Add,"Lightning","Add Frame Generation","Experimental routes for compatible DLSS Super Resolution games without native frame generation."),
                        (WizardNvidiaScenario.Manual,"Sliders","Manual NVIDIA DLL Installation","Select individual official SDK DLLs.")
                    },scenario,choice=>{
                        if(choice==scenario)return;
                        scenario=choice;
                        SetHosted(false);
                    }));
                    if(scenario==WizardNvidiaScenario.Add) {
                        NumberedSection(3,"Choose the Add Frame Generation route");
                        content.Children.Add(view.ScenarioCards(new[]{
                            (false,"Gamepad","Game-owned Streamline","Game-owned Streamline uses the existing game integration and never installs the hosted package."),
                            (true,"FolderPlus","Addon-hosted Streamline","Hosted setup requires a verified official addon source contract and SDK 2.14.16. Installing files does not enable frame generation.")
                        },hosted,value=>{if(value!=hosted)SetHosted(value);}));
                    }
                    void SetHosted(bool value){
                        hosted=value;inputsConfirmed=false;vulkanRequirementsConfirmed=false;integration=IntelIntegration.D3D12;
                        ResetTargetConfirmation();sdkPicker.ItemsSource=null;asset=null;stage=null;provider=null;Invalidate();Render();
                        if(scenario==WizardNvidiaScenario.Add)_=CheckFrameGenerationContract();
                    }
                }
                if(Manual()) { LocalizedPresentation.RefreshGeneratedItems(view);RefreshNext();return; }
                var frameActionHost=new ContentControl();
                void RefreshFrameAction()=>frameActionHost.Content=FrameAction(hosted,false);
                if(GameOwned()) {
                    AddText("D3D12: confirm early ReShade loading, DLSS Super Resolution, Reflex, depth, motion vectors, camera data and no native frame generation.");
                    var confirm=new CheckBox{Content="I confirm D3D12 and a supported integration / input path",IsChecked=inputsConfirmed,Margin=new Thickness(0,6,0,6)};
                    confirm.Checked+=(_,_)=>{inputsConfirmed=true;RefreshFrameAction();};
                    confirm.Unchecked+=(_,_)=>{inputsConfirmed=false;RefreshFrameAction();};
                    content.Children.Add(confirm);
                    RefreshFrameAction();content.Children.Add(frameActionHost);
                    LocalizedPresentation.RefreshGeneratedItems(view);RefreshNext();return;
                }
                if(hosted){RefreshFrameAction();content.Children.Add(frameActionHost);}
                if(!hosted)AddText(intel?"Intel uses the pinned 1.3.1.78 / 1.3.2.10 pair. NVIDIA DLSS-G is not required. D3D12 needs a supported input; experimental Vulkan additionally requires addon 1.7.0 or newer, ReShade Vulkan addon support and game DLSS SR/RR inputs.":"NVIDIA: maintains an existing Streamline 2.x integration. Documented pairs: 2.14.1 / 310.9.1 and 2.14.16 / 310.9.16. Unknown plugins/dependencies block installation.");
                NumberedSection(intel?2:hosted?4:3,"Confirm integration");
                string ConfirmationText()=>hosted?"I confirm the documented hosted route, graphics API, and enabled DLSS Super Resolution":
                    intel&&integration==IntelIntegration.VulkanExperimental?"I accept the experimental Vulkan integration requirements":
                    "I confirm D3D12 and a supported integration / input path";
                var confirmed=new CheckBox {Content=ConfirmationText(),IsChecked=inputsConfirmed,Margin=new Thickness(0,10,0,8)};
                bool changingApi=false;
                if(intel||hosted){
                    AddText("Integration path / Graphics API",13);
                    if(intel)AddText("Both integration paths use the same pinned Intel DLL pair. The API changes compatibility requirements, not the runtime package.",11);
                    var apiPicker=new ComboBox {ItemsSource=new[]{"D3D12",LocalizedPresentation.Language.Lookup("Vulkan (Experimental)")},SelectedIndex=integration==IntelIntegration.D3D12?0:1,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=240,Margin=new Thickness(0,4,0,8)};
                    apiPicker.SetResourceReference(StyleProperty,"MfgDarkComboBox");
                    content.Children.Add(apiPicker);
                    var vulkanOptions=new StackPanel {Visibility=integration==IntelIntegration.VulkanExperimental?Visibility.Visible:Visibility.Collapsed};
                    if(intel)vulkanOptions.Children.Add(Text("Experimental Vulkan replaces the game swap chain. Unknown games can crash or show a black screen. Runtime file installation does not install ReShade or prove Vulkan integration."));
                    var vulkanConfirm=new CheckBox {Content="I confirm ReShade Vulkan addon support and enabled DLSS Super Resolution / Ray Reconstruction in the game",IsChecked=vulkanRequirementsConfirmed,Margin=new Thickness(0,8,0,8)};
                    void UpdateVulkanConfirmation(){if(changingApi)return;vulkanRequirementsConfirmed=vulkanConfirm.IsChecked==true;Invalidate();if(hosted)RefreshFrameAction();}
                    vulkanConfirm.Checked+=(_,_)=>UpdateVulkanConfirmation();
                    vulkanConfirm.Unchecked+=(_,_)=>UpdateVulkanConfirmation();
                    vulkanOptions.Children.Add(vulkanConfirm);
                    content.Children.Add(vulkanOptions);
                    apiPicker.SelectionChanged+=(_,_)=>{
                        changingApi=true;
                        integration=apiPicker.SelectedIndex==1?IntelIntegration.VulkanExperimental:IntelIntegration.D3D12;
                        inputsConfirmed=false;vulkanRequirementsConfirmed=false;
                        confirmed.IsChecked=false;vulkanConfirm.IsChecked=false;
                        confirmed.Content=ConfirmationText();
                        vulkanOptions.Visibility=integration==IntelIntegration.VulkanExperimental?Visibility.Visible:Visibility.Collapsed;
                        changingApi=false;ResetTargetConfirmation();Invalidate();if(hosted)RefreshFrameAction();
                    };
                }
                content.Children.Add(confirmed);
                void UpdateInputConfirmation(){if(changingApi)return;inputsConfirmed=confirmed.IsChecked==true;Invalidate();if(hosted)RefreshFrameAction();}
                confirmed.Checked+=(_,_)=>UpdateInputConfirmation();confirmed.Unchecked+=(_,_)=>UpdateInputConfirmation();
                NumberedSection(intel?3:hosted?5:4,"Confirm target directory");
                AddText("Selected EXE: "+(selectedExe??"Not selected"));
                AddText("Target: "+(target??(selectedExe is null?"Not confirmed":Path.GetDirectoryName(selectedExe))));
                AddText("Explicit target confirmation is required before Continue. A displayed path is not confirmation.",11);
                void ConfirmDestination(string path)
                {
                    if(!HasCurrentExecutable())return;
                    try{RuntimeTargetPolicy.Validate(selectedGameRoot!,selectedExe!,path,intel);}catch(Exception ex)when(ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException){status.Text=ExplainRuntimeError(ex.Message);return;}
                    var targetText=hosted?Path.Combine(path,HostedStreamlineInstaller.Folder)+"\n\n"+
                        LocalizedPresentation.Language.Lookup("Choose the game EXE folder. The wizard creates MFGUnlock-Streamline beside the addon.")
                        :path;
                    if(!ShowThemeConfirmation("Confirm runtime destination",targetText,wizard))return;
                    target=path;targetConfirmedForExe=selectedExe;targetNeedsReview=false;Invalidate();Render();
                }
                if(intel&&HasCurrentExecutable()){
                    var actual=Path.GetDirectoryName(selectedExe!)!;
                    AddText("Intel installs the pinned pair beside the selected EXE. Other copies remain read-only.",11);
                    content.Children.Add(Btn("Confirm EXE folder",()=>ConfirmDestination(actual)));
                    var storage=Path.Combine(actual,"_storage_");
                    if(IntelRuntimeService.Assets.Take(2).All(a=>File.Exists(Path.Combine(storage,a.Name))))
                        content.Children.Add(Btn("Confirm existing _storage_ pair",()=>ConfirmDestination(storage)));
                } else content.Children.Add(Btn("Confirm target folder",()=>{
                    var folder=new OpenFolderDialog {Title="Explicitly choose the runtime destination inside the selected game",InitialDirectory=selectedExe is null?selectedGameRoot:Path.GetDirectoryName(selectedExe)};
                    if(ShowNativeDialog(folder,wizard)==true)ConfirmDestination(folder.FolderName);
                }));
            } else if(step==3) {
                if(intel) {
                    AddText("Prepare the pinned Intel runtime and its license notices. Cached files are verified before use; no game changes occur during preparation.");
                    AddText(IntelCachePresentation.Status(intelService.PackageDirectory,intelPackage is not null,intelCacheFailed),13);
                    foreach(var a in IntelRuntimeService.Assets) AddText(a.Name+" · "+(a.Version.Length==0?"License / notice":TechnicalVersionDisplay.Format(a.Version))+" · "+(intelPackage is null?"Verification pending":"Verified SHA-256"),12);
                    var technical=new Expander {Header="Technical Details",Margin=new Thickness(0,8,0,0)};technical.Content=Text(string.Join("\n\n",IntelRuntimeService.Assets.Select(a=>$"{a.Name} · {UiNumber(a.Size)} bytes\nSHA-256 {a.Sha256}\n{IntelRuntimeService.BaseUrl+a.Source}")),11);content.Children.Add(technical);
                } else {
                    AddText("Select an official SDK. Download / Prepare reuses a size + SHA-256 verified archive, stages production files, and verifies its matching NVIDIA-signed DLSS-G provider. No game files change until Apply.");
                    content.Children.Add(sdkPicker);
                    if(hosted)content.Children.Add(HostedStatus());
                    content.Children.Add(Btn("Refresh official SDKs",()=>_ = LoadSdks()));
                    content.Children.Add(Btn("Import matching local SDK ZIP",()=>_ = Run(async token=>{
                        if(asset is null) throw new InvalidDataException("Select official release metadata first.");
                        var dialog=new OpenFileDialog{Filter="SDK ZIP (*.zip)|*.zip",Title="Select the matching official SDK ZIP"};
                        if(ShowNativeDialog(dialog,wizard)==true) {await StreamlineLocalArchiveImporter.ImportAsync(dialog.FileName,streamlineDownloads.DownloadsDirectory,asset,token);status.Text="Local archive digest verified. Continue with Download / Prepare.";}
                    })));
                    if(!hosted)content.Children.Add(Btn("Import DLSS-G DLL (optional)",()=>_ = Run(async token=>{
                        var dialog=new OpenFileDialog {Title="Select a NVIDIA-signed DLSS-G provider",Filter="DLSS-G DLL (*.dll)|*.dll"};
                        if(ShowNativeDialog(dialog,wizard)==true) {provider=await Task.Run(()=>new DlssGProviderVerifier().Verify(dialog.FileName),token);status.Text=$"Selected DLSS-G {TechnicalVersionDisplay.Format(provider.Version)}; SHA-256 {provider.Sha256}. Pair checked during Preview.";}
                    })));
                }
            } else if(step==4) {
                var rows=intel?intelPlan?.Entries:nvidiaPlan?.Entries;
                if(rows is not null) {
                    content.Children.Add(view.Review(rows,(GamesCombo.SelectedItem as Game)?.Name??Path.GetFileName(selectedExe!),intel?"Intel XeMFG":hosted?"Addon-hosted Streamline":"NVIDIA Dynamic MFG",intel?"Intel XeSS-FG 1.3.1.78 / XeLL 1.3.2.10":asset?.ReleaseTag??"Not selected",intel?"Pinned official Intel catalog":provider?.Version??"Not checked",row=>OriginSnapshot(row,intel,stage,provider),row=>SignatureSnapshot(row,provider)));
                }
                var ready=intel?intelPlan is not null:nvidiaPlan is {CanInstall:true};
                var approval=new CheckBox {Content="I reviewed the exact files and targets and approve this transaction",IsChecked=false,IsEnabled=ready,Margin=new Thickness(0,12,0,12)};
                consent=false;next.IsEnabled=false;view.ApprovalPanel.Children.Add(approval);
                approval.Checked+=(_,_)=>{consent=true;next.IsEnabled=!busy;};approval.Unchecked+=(_,_)=>{consent=false;next.IsEnabled=false;};
                view.ReviewActionsPanel.Children.Add(Btn("Refresh preview",()=>_ = Run(async token=>{await Preview(token);Render();})));
                view.ReviewActionsPanel.Children.Add(Btn("Restore / previous transactions",()=>OpenRecoveryPage()));
                if(applicationPlan is not null)view.ReviewConditionsPanel.Children.Add(SetupWizardView.Label(PrelaunchPresentation.Runtime(applicationPlan,LocalizedPresentation.Language)));
                if(hosted) view.ReviewConditionsPanel.Children.Add(new Expander {Header=LocalizedPresentation.Language.Lookup("Add Frame Generation"),
                    Content=FrameAction(true,HostedStreamlineInstaller.TargetsVerified(nvidiaPlan)),Margin=new Thickness(0,0,0,6)});
            } else {
                view.SidebarPanel.Children.Clear();view.SidebarPanel.Children.Add(SetupWizardView.Label("Installation record",18));view.SidebarPanel.Children.Add(SetupWizardView.Label(resultText));view.SidebarPanel.Children.Add(SetupWizardView.Label("Runtime loaded: NOT VERIFIED."));view.SidebarPanel.Children.Add(SetupWizardView.Label("Open Transactions to recheck current files and backups."));
                AddText(resultText,14);
                AddText((recoveryReviewed?"Current file state: refresh Preview after recovery review.":"The completion result above is historical. Open Transactions to recheck current files.")+"\nRuntime loaded: NOT VERIFIED.\nDynamic MFG / XeMFG active: NOT VERIFIED.\nRestart required before runtime verification. Select the backend in the MFG Unlock in-game panel; this wizard does not change driver overrides or addon settings.");
                content.Children.Add(Btn("Runtime diagnostics (read-only)",()=>OpenDiagnosticsPage()));
                content.Children.Add(Btn("Restore / review transactions",()=>{recoveryReviewed=true;OpenRecoveryPage();}));
                content.Children.Add(Btn("Open game folder",()=>OpenFolder_Click(this,new RoutedEventArgs())));
                if(hosted)content.Children.Add(FrameAction(true,true));
                content.Children.Add(Btn("MFG Settings",()=>MfgSettings_Click(this,new RoutedEventArgs())));
            }
            if(step==0){var section=new StackPanel();var children=content.Children.Cast<UIElement>().ToArray();content.Children.Clear();foreach(var child in children)section.Children.Add(child);content.Children.Add(SetupWizardView.Card(section,18));}
            LocalizedPresentation.RefreshGeneratedItems(view);
            RefreshNext();

        }
        bool HostedRequirementsReady()=>AddonReadiness()=="Confirmed"&&RouteFilesReadiness()=="Confirmed";
        async Task CheckFrameGenerationContract()=>await Run(async token=>{
            var evidence=selectedAddonEvidence;
            if(evidence is null||!evidence.IsCurrent()||!evidence.MatchesTarget(selectedGameRoot,selectedExe))
                throw new InvalidDataException("Select the actual game EXE first.");
            status.Text=LocalizedPresentation.Language.Lookup("Checking official addon release source on upstream GitHub…");
            await VerifyFrameGenerationContractAsync(evidence.Version,token);
            if(!evidence.IsCurrent()||!evidence.MatchesTarget(selectedGameRoot,selectedExe))
                throw new InvalidDataException("The addon changed after Preview.");
            Render();
        });
        string AddonReadiness()
        {
            var evidence=selectedAddonEvidence;
            if(evidence is null||!evidence.MatchesTarget(selectedGameRoot,selectedExe)||!evidence.IsCurrent())
                return "Could not verify";
            if(!evidence.Exists)return "Missing components";
            if(evidence.Version.Length==0)return "Could not verify";
            return HostedStreamlineInstaller.ReviewedAddon(evidence.Version,ReviewedFrameGenerationContract(evidence.Version))
                ?"Confirmed":"Requires review";
        }
        string RouteFilesReadiness()
        {
            if(!HasCurrentExecutable())return "Could not verify";
            var folder=Path.GetDirectoryName(selectedExe!)!;
            try {
                if(GameOwned()){VerifyGameOwnedInputs(selectedGameRoot!,folder);return "Confirmed";}
                var scan=currentNvidiaScanResult;
                if(scan?.Error is not null || scan is null || !SamePath(scan.RootDirectory,selectedGameRoot) || scan.Warnings.Count>0)return "Could not verify";
                var target=Path.Combine(folder,HostedStreamlineInstaller.Folder);
                var found=scan.Entries.Where(e=>e.Status=="Found"&&!e.IsBackup&&!StreamlineStagingEvidenceService.IsSameOrChild(target,e.Path)).ToArray();
                if(found.Any(e=>e.Name.StartsWith("sl.",StringComparison.OrdinalIgnoreCase)))return "Not supported";
                return found.Any(e=>e.Name=="nvngx_dlss.dll")?"Confirmed":"Missing components";
            } catch(FileNotFoundException) { return "Missing components"; }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or BadImageFormatException) { return "Could not verify"; }
        }
        FrameworkElement HostedStatus()
        {
            var panel=new StackPanel();
            panel.Children.Add(view.ReadinessRow("Hosted Streamline cache",stage is not null&&provider is not null?"Verified at last preparation":"SDK not prepared"));
            panel.Children.Add(view.ReadinessRow("Hosted Streamline files",HostedStreamlineInstaller.TargetsVerified(nvidiaPlan)?"Verified SHA-256":nvidiaPlan is null?"Not checked":"Requires review"));
            var files=new StackPanel();
            foreach(var name in HostedStreamlineInstaller.Files) {
                var row=nvidiaPlan?.Entries.SingleOrDefault(r=>r.FileName==name);
                files.Children.Add(view.ReadinessRow(name,HostedStreamlineInstaller.TargetStatus(row)));
            }
            panel.Children.Add(new Expander { Header=LocalizedPresentation.Language.Lookup("Files on disk"),Content=files,Margin=new Thickness(0,3,0,5) });
            return panel;
        }
        FrameworkElement FrameAction(bool forHosted,bool stageReady)
        {
            var language=LocalizedPresentation.Language;
            var panel=new StackPanel();
            var ready=AddonReadiness();
            var addonStatus=ready;
            string? savedMethod=null,backendDetails=null;
            bool? enabled=null;
            if(ready=="Confirmed")
                try {
                    var service=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(ReviewedFrameGenerationContract(selectedAddonEvidence!.Version));
                    var config=Path.Combine(Path.GetDirectoryName(selectedExe!)!,"MFGAdaUnlock.ini");
                    var snapshot=service.Load(config,selectedGameRoot!,selectedAddonEvidence!.Version);
                    var values=snapshot.Settings.Where(s=>MfgSettingsLayout.IsMethodKey(s.Definition.Key))
                        .ToDictionary(s=>s.Definition.Key,s=>(string?)s.EffectiveValue);
                    savedMethod=GenerationMethodPresenter.Describe(snapshot,values)?.SavedMethod;
                    var state=snapshot.Settings.Single(s=>s.Definition.Key=="AddFrameGeneration");
                    if(state.IsValid)enabled=state.EffectiveValue=="1";
                    if(enabled is not null)EnsureFrameGenerationConfiguration(snapshot,enabled==true?"0":"1",forHosted,integration);
                } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException) {
                    if(ex.Message==FrameGenerationBackendError){backendDetails=ex.Message;ready="Blocked";}
                    else ready=MfgSettingsDisplay.Error(ex.Message,language);
                }
            if(enabled is null&&ready=="Confirmed")ready="Could not verify";
            if(ready=="Confirmed"&&enabled!=true) {
                if(!InputsReady())ready="Requires your confirmation";
                else if(forHosted&&(!stageReady||!HostedStreamlineInstaller.TargetsVerified(nvidiaPlan)))ready="Prepare and install the hosted SDK before enabling frame generation.";
                else ready=RouteFilesReadiness();
            }
            var readiness=new StackPanel();
            var addonLabel="MFG Unlock · "+(selectedAddonEvidence?.Version is {Length:>0} v?TechnicalVersionDisplay.Format(v):language.Lookup("Not checked"));
            readiness.Children.Add(view.ReadinessRow(addonLabel,addonStatus,true));
            readiness.Children.Add(view.ReadinessRow(language.Format("Saved method: {0}",language.Lookup(savedMethod??"Not checked")),
                backendDetails is not null?"Blocked":savedMethod is null?"Not checked":"Confirmed",true));
            readiness.Children.Add(view.ReadinessRow("Game integration files",RouteFilesReadiness()));
            readiness.Children.Add(view.ReadinessRow(language.Lookup("Graphics API")+" · "+language.Lookup(integration==IntelIntegration.D3D12?"D3D12":"Vulkan (Experimental)"),
                inputsConfirmed?"Confirmed by you":"Requires your confirmation",true));
            readiness.Children.Add(view.ReadinessRow("Graphics API and runtime inputs",InputsReady()?"Confirmed by you":"Requires your confirmation"));
            if(forHosted)readiness.Children.Add(HostedStatus());
            var caption=enabled==true?"Disable Add Frame Generation":"Enable Add Frame Generation";
            var actionStatus=ready switch {
                "Confirmed"=> "Available",
                "Requires your confirmation" or "Could not verify" or "Missing components" or "Not supported"=>ready,
                "Prepare and install the hosted SDK before enabling frame generation."=>"Requires review",
                _=>"Blocked"
            };
            readiness.Children.Add(view.ReadinessRow(caption,actionStatus));
            panel.Children.Add(readiness);
            var action=Btn(caption,async()=>{
                await ConfigureAddFrameGeneration(forHosted,forHosted?integration:IntelIntegration.D3D12,stage,provider,enabled==true?"0":"1");
                Render();
            });
            action.Content=language.Lookup(caption);
            action.IsEnabled=ready=="Confirmed";
            panel.Children.Add(action);
            if(backendDetails is not null) {
                panel.Children.Add(Text("Select and save NVIDIA DLSS-G or XeMFG DLSS-G in MFG Settings to enable this route.",11));
                panel.Children.Add(Btn("MFG Settings",()=>MfgSettings_Click(this,new RoutedEventArgs())));
                var original=Text(backendDetails,11);LocalizedPresentation.SetPreserveOriginal(original,true);
                panel.Children.Add(new Expander { Header="Technical Details",Content=original });
            } else if(!action.IsEnabled)panel.Children.Add(Text(language.Translate(ready),11));
            if(addonStatus=="Requires review")
                panel.Children.Add(Btn("Official addon source",()=>_=CheckFrameGenerationContract()));
            return panel;
        }
        async Task Run(Func<CancellationToken,Task> action)
        {
            if(busy || AnyFileOperationBusy) return;busy=true;wizardOperationBusy=true;operation=new CancellationTokenSource();content.IsEnabled=false;view.ReviewActionsPanel.IsEnabled=false;view.ReviewConditionsPanel.IsEnabled=false;view.NavigationPanel.IsEnabled=false;back.IsEnabled=false;next.IsEnabled=false;cancel.Content="Cancel operation";view.OperationProgress.IsIndeterminate=true;view.OperationProgress.Visibility=Visibility.Visible;
            try {await action(operation.Token);}
            catch(OperationCanceledException){Invalidate();if(step==4||(step==3&&intel))Render();status.Text="Cancelled. Completed writes are rolled back where safe; inspect Restore if an error is reported.";}
            catch(Exception ex){Invalidate();if(step==4||(step==3&&intel))Render();var language=LocalizedPresentation.Language;
                status.Text=language.Format("Stopped: {0}",MfgSettingsDisplay.Error(ExplainRuntimeError(ex.Message),language));Log("Setup Wizard: "+ex.Message);}
            finally {operation.Dispose();operation=null;busy=false;wizardOperationBusy=false;content.IsEnabled=true;view.ReviewActionsPanel.IsEnabled=true;view.ReviewConditionsPanel.IsEnabled=true;view.NavigationPanel.IsEnabled=true;view.OperationProgress.Visibility=Visibility.Collapsed;back.IsEnabled=step>0;RefreshNext();cancel.Content="Close";}
        }
        async Task LoadSdks()=>await Run(async token=>{
            status.Text="Loading official SDK metadata…";
            var releases=await streamlineApi.GetReleasesAsync(token);
            var available=releases.SelectMany(r=>r.Assets).Where(SdkAllowed).ToArray();
            sdkPicker.ItemsSource=available.Select(a=>new WizardSdkChoice(a,$"{TechnicalVersionDisplay.Format(a.ReleaseTag)} · {a.Name} · {UiNumber(a.Size)} bytes")).ToArray();
            if(available.Length==0) throw new InvalidDataException("No supported official SDK with a SHA-256 digest was returned. Retry metadata loading.");
            sdkPicker.SelectedIndex=0;status.Text="Official metadata loaded. Choose a documented runtime pair.";
            LocalizedPresentation.RefreshGeneratedItems(sdkPicker);
        });
        async Task Preview(CancellationToken token)
        {
            if(!CurrentTarget()) throw new InvalidDataException("Select a game and explicitly confirm its target folder again.");
            var actualGame=intel?StandaloneGame():GameContext.Create(selectedGameRoot!,selectedExe!);
            var planTicket=Prelaunch.Context(intel?actualGame:actualGame with {SelectedApi=integration==IntelIntegration.D3D12?ReShadeGraphicsApi.Direct3D12:ReShadeGraphicsApi.Vulkan});
            if(hosted)LegacyHostedApplicationScope.Validate(AddonTargetEvidence.Read(selectedGameRoot!,selectedExe!),ReviewedFrameGenerationContract(selectedAddonEvidence?.Version));
            if(intel) {
                using var previewCancellation=CancellationTokenSource.CreateLinkedTokenSource(token,planTicket.Token);
                intelPlan=await intelService.PreviewAsync(intelPackage ?? throw new InvalidDataException("Prepare Intel runtime first."),actualGame,target!,InputsReady(),integration,previewCancellation.Token);
                intelTicket=planTicket;
            }
            else if(hosted)nvidiaPlan=await HostedInstaller().PreviewAsync(stage ?? throw new InvalidDataException("Prepare the SDK first."),provider,
                selectedGameRoot!,selectedExe!,integration,InputsReady(),token);
            else nvidiaPlan=await GetAdvancedInstaller(selectedGameRoot).PreviewAsync(stage ?? throw new InvalidDataException("Prepare the SDK first."),selectedGameRoot!,selectedExe!,target!,inputsConfirmed,token,provider);
            applicationPlan=await ObserveLegacyRuntimePlanAsync(selectedGameRoot!,selectedExe!,integration==IntelIntegration.D3D12?ReShadeGraphicsApi.Direct3D12:ReShadeGraphicsApi.Vulkan,intel?intelPlan:null,intel?null:nvidiaPlan,hosted,planTicket,token);
        }
        gamePicker.SelectionChanged+=(_,_)=>{
            if(gamePicker.SelectedItem is not Game game || ReferenceEquals(GamesCombo.SelectedItem,game))return;
            GamesCombo.SelectedItem=game;target=null;ResetTargetConfirmation();inputsConfirmed=false;vulkanRequirementsConfirmed=false;Invalidate();
            if(step==0 && !busy && targetContext is not null){
                renderedExe=selectedExe;targetContext.Text=ContextText();
                view.Summary(null,null,game.Name);
            } else if(hosted)Render();
        };
        sdkPicker.SelectionChanged+=(_,_)=>{asset=(sdkPicker.SelectedItem as WizardSdkChoice)?.Asset;stage=null;provider=null;Invalidate();};
        back.Click+=(_,_)=>{if(!busy && step>0){step--;Invalidate();Render();if(step==4) _=Run(async token=>{await Preview(token);Render();});}};
        cancel.Click+=(_,_)=>{if(busy)operation?.Cancel();else CloseWizard();};
        next.Click+=async (_,_)=>{
            if(step==2&&Manual()){if(!busy)OpenManualNvidia();return;}
            await Run(async token=>{
            if(step==0) {
                if(!HasCurrentExecutable()) throw new InvalidDataException("Select the actual game EXE first.");
                status.Text="Scanning component paths, versions and hashes…";
                var scanExe=selectedExe!;var scanRoot=selectedGameRoot!;var request=BeginAdaptiveInventory(scanRoot,scanExe);
                using var scanCancellation=CancellationTokenSource.CreateLinkedTokenSource(token,request.Token);
                var scanResult=await Task.Run(()=>nvidiaComponentScanner.Scan(scanExe,scanRoot,scanCancellation.Token),scanCancellation.Token);
                if(!PublishAdaptiveInventory(request,scanResult))return;
                currentNvidiaScanResult=scanResult;
                if(currentNvidiaScanResult.Error is not null) throw new IOException(currentNvidiaScanResult.Error);
                await InspectSelectedAddonAsync(selectedGameRoot!,selectedExe!);
                step=1;Render();
            } else if(step==1) {step=2;Render();}
            else if(step==2) {
                if(!InputsReady() || !CurrentTarget() || hosted&&!HostedRequirementsReady()) throw new InvalidDataException("Confirm the selected integration/input path and target directory first.");
                step=3;Render();
                // Already prepared SDK metadata can be reused, otherwise the explicit refresh button loads it.
                if(!intel && sdkPicker.Items.Count==0) {
                    status.Text="Loading official SDK release metadata…";
                    var releases=await streamlineApi.GetReleasesAsync(token);
                    sdkPicker.ItemsSource=releases.SelectMany(r=>r.Assets).Where(SdkAllowed).Select(a=>new WizardSdkChoice(a,$"{TechnicalVersionDisplay.Format(a.ReleaseTag)} · {a.Name} · {UiNumber(a.Size)} bytes")).ToArray();
                    if(sdkPicker.Items.Count>0){sdkPicker.SelectedIndex=0;status.Text="Official metadata loaded. Choose a documented runtime pair.";}else status.Text="No supported official SDK metadata. Refresh to retry.";
                    LocalizedPresentation.RefreshGeneratedItems(sdkPicker);
                }
            } else if(step==3) {
                var progress=new Progress<string>(value=>status.Text=value);
                if(intel){intelPackage=null;intelCacheFailed=false;try{intelPackage=await intelService.PrepareAsync(progress,token);}catch(OperationCanceledException){throw;}catch{intelCacheFailed=true;throw;}}
                else {
                    var chosen=asset ?? throw new InvalidDataException("Select an official SDK with SHA-256 metadata.");
                    var download=await streamlineDownloads.DownloadAsync(chosen,new Progress<StreamlineDownloadProgress>(p=>status.Text=$"Download / verify {chosen.Name}: {UiNumber(p.BytesReceived)} / {UiNumber(chosen.Size)} bytes"),token);
                    if(!download.DigestVerified) throw new InvalidDataException("Official SDK digest is required.");
                    status.Text="Staging and verifying production files…";
                    var prepared=await streamlineStager.StageAsync(download.FilePath,streamlineDownloads.StagingDirectory,chosen.ReleaseTag,token,chosen.Sha256);
                    stage=await streamlineEvidenceService.CaptureAsync(streamlineDownloads.DownloadsDirectory,streamlineDownloads.StagingDirectory,download.FilePath,chosen,prepared.DirectoryPath,token);
                    provider ??=await DlssGProviderImporter.FromSdkAsync(stage,streamlineDownloads.DownloadsDirectory,streamlineDownloads.StagingDirectory,Path.Combine(streamlineDownloads.StorageRoot,"Providers"),token);
                }
                status.Text="Building read-only Preview…";await Preview(token);step=4;Render();
            } else if(step==4) {
                if(!consent || !CurrentTarget()) throw new InvalidDataException("Refresh and explicitly approve Preview first.");
                if(!ShowThemeConfirmation("Apply reviewed runtime files?","This writes ONLY the exact Preview list, with original-byte backups and Restore. Game compatibility is unconfirmed. No game will be launched. Continue?",wizard))return;
                var consentedPlan=applicationPlan?.Digest;
                await Preview(token);
                if(consentedPlan is null||applicationPlan?.Digest!=consentedPlan)throw new InvalidDataException("Adaptive6.Stale");
                recoveryReviewed=false;
                view.OperationProgress.IsIndeterminate=false;view.OperationProgress.Value=0;
                var progress=new Progress<int>(p=>{status.Text=$"Applying transaction: {p}%";view.OperationProgress.Value=p;});
                if(intel) {
                    var root=selectedGameRoot!;var exe=selectedExe!;
                    if(intelTicket is null||!Prelaunch.IsCurrent(intelTicket)||StandaloneGame()!=intelTicket.Game)
                        throw new InvalidDataException("Adaptive6.Stale");
                    using var installCancellation=CancellationTokenSource.CreateLinkedTokenSource(token,intelTicket.Token);
                    var result=await intelService.InstallAsync(intelPackage!,intelPlan!,InputsReady(),CreateBackupService(root),progress,installCancellation.Token);
                    resultText=result is null?"Already configured: every pinned file hash matches. No transaction was needed.":$"Files installed and hashes verified. Transaction {result.TransactionId}: {result.Status}.";
                    await RefreshAddonAfterInstallAsync(root,exe);
                } else if(hosted) {
                    var result=await HostedInstaller().InstallAsync(stage!,provider,selectedGameRoot!,selectedExe!,integration,InputsReady(),nvidiaPlan!,progress,token);
                    await Preview(token);
                    if(!HostedStreamlineInstaller.TargetsVerified(nvidiaPlan))
                        throw new InvalidDataException("Verify the hosted package in Preview before enabling frame generation.");
                    resultText=$"Files installed and hashes verified. Transaction {result.TransactionId}: {result.Status}.";
                } else {
                    var result=await GetAdvancedInstaller(selectedGameRoot).InstallAsync(stage!,selectedGameRoot!,selectedExe!,target!,inputsConfirmed,nvidiaPlan!,progress,token,provider);
                    resultText=$"{result.InstalledFiles.Count} files installed and hashes verified. Transaction {result.Transaction.TransactionId}: {result.Transaction.Status}.";
                }
                step=5;Render();
            }
        });
        };
        activeSetupWizard=view;
        selectSetupWizardIntel=()=>{
            if(busy)return;
            step=2;intel=true;hosted=false;inputsConfirmed=false;vulkanRequirementsConfirmed=false;integration=IntelIntegration.D3D12;
            target=null;ResetTargetConfirmation();Invalidate();Render();
        };
        invalidateSetupWizard=()=>{Invalidate();if(step>3)step=3;Render();};
        resumeSetupWizard=()=>{
            if(busy)return;
            if(!string.Equals(renderedExe,selectedExe,StringComparison.OrdinalIgnoreCase)){
                step=0;target=null;ResetTargetConfirmation();inputsConfirmed=false;vulkanRequirementsConfirmed=false;
                stage=null;provider=null;intelPackage=null;Invalidate();gamePicker.SelectedItem=GamesCombo.SelectedItem;
                Render();
            } else if(!intel&&scenario==WizardNvidiaScenario.Add){
                if(hosted&&step is 4 or 5&&stage is not null&&CurrentTarget()){
                    Invalidate();Render();
                    _=Run(async token=>{await Preview(token);Render();});
                } else if(step is 2 or 3 or 5)Render();
            }
        };
        Render();SetPage(AppPage.DllInstallation);
    }
    private enum WizardNvidiaScenario { Update, Add, Manual }
    private sealed record WizardSdkChoice(StreamlineSdkAsset Asset,string Label);
}
