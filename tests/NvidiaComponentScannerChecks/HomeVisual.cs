using RenoDXMfgUnlocker;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class HomeVisual
{
    internal static void Preview(string folder){
        Directory.CreateDirectory(folder);
        foreach(var locale in UiLocalization.Cultures)WpfCheckHost.Run(()=>{
            var lang=LocalizedPresentation.Language;
            lang.SetCulture(locale,false);
            var w=WpfCheckHost.CreateWindow();
            try{
                foreach(var (mode,count) in new[]{("Helper64",15),("Standalone",1),("ReShade",1)}){
                    var small=locale!="en-US";
                    var area=new Rect(0,0,small?760:1280,small?492:920);
                    var rows=string.Join("\n\n",Enumerable.Range(1,count).Select(i=>mode+" · "+i+
                        "\n"+@"D:\Steam\steamapps\common\The Witcher Enhanced Edition\System\"+
                        (count==15?@"MFGUnlock-Helper64\Streamline\sl.common.dll":mode=="Standalone"?"dxgi.dll":"renodx-mfgunlock.addon64")+
                        "\n"+new string('A',64)+" → "+new string('B',64)));
                    var summary=mode=="Helper64"?"• Helper64 × 4\n• DXVK × 1\n• NVIDIA Streamline × 8\n• DLSS / DLAA × 2\n\n"+
                        lang.Lookup("Only for games without anti-cheat. Antivirus may block files. Do not disable protection."):mode+" × 1";
                    var d=w.CreateConfirmation("MFG Unlock · 2.1.1",summary,rows,area);
                    if(small){
                        d.Resources["InterfaceFont"]=new FontFamily("Segoe UI");
                        foreach(var key in new[]{"TypeBody","TypeSecondary","TypeSection","TypeHighlight","TypeDialog","TypeCaption"})
                            if(d.TryFindResource(key) is double size)d.Resources[key]=size*1.5;
                    }
                    var root=(Border)d.Content;
                    var grid=(Grid)root.Child;
                    var main=(ScrollViewer)grid.Children[1];
                    var details=(Expander)((StackPanel)main.Content).Children[1];
                    var scroll=(ScrollViewer)details.Content;
                    var actions=(Panel)grid.Children[2];
                    var confirm=mode=="Standalone";
                    Exception? failure=null;
                    void Inspect(string state){
                        d.UpdateLayout();
                        var bounds=new Rect(0,0,root.ActualWidth,root.ActualHeight);
                        Rect Box(FrameworkElement e)=>e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
                        if(d.ActualHeight>area.Height||d.Top<0||d.Top+d.ActualHeight>area.Height+1||d.Left<0||d.Left+d.ActualWidth>area.Width+1||
                            Box(main).Bottom>Box(actions).Top+.1||actions.Children.Cast<Button>().Any(b=>!bounds.Contains(Box(b))||b.ActualHeight<20||!b.IsVisible)||
                            Box((Button)actions.Children[0]).IntersectsWith(Box((Button)actions.Children[1])))throw new Exception("Preview layout "+locale+" "+mode+" "+state);
                        if(mode!="Helper64"&&locale!="uk-UA"||locale is not ("uk-UA" or "de-DE" or "en-US"))return;
                        var bmp=new RenderTargetBitmap((int)Math.Ceiling(bounds.Width),(int)Math.Ceiling(bounds.Height),96,96,PixelFormats.Pbgra32);
                        bmp.Render(root);
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                        using var output=File.Create(Path.Combine(folder,$"{mode}-{locale}-{state}.png"));png.Save(output);
                    }
                    d.Opacity=0;
                    d.ContentRendered+=async (_,_)=>{
                        try{
                            Inspect("closed");details.IsExpanded=true;
                            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                            Inspect("expanded");
                            if(((TextBlock)scroll.Content).Text!=rows||count==15&&scroll.ScrollableHeight<=0)throw new Exception("Technical detail loss");
                            scroll.ScrollToEnd();d.UpdateLayout();Inspect("end");
                            if(scroll.VerticalOffset<scroll.ScrollableHeight-.5)throw new Exception("Cannot scroll");
                            ((Button)actions.Children[confirm?1:0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }catch(Exception e){failure=e;d.Close();}
                    };
                    if(d.ShowDialog()!=confirm||failure!=null)throw failure??new Exception("Dialog result");
                }
                Console.WriteLine("PASS "+locale+" Helper64 x15, Standalone, Add-on, scroll, confirm and cancel");
            }finally{w.Close();}
        });
        WpfCheckHost.Close();
    }
    internal static void Stable(string folder){
        Directory.CreateDirectory(folder);
        foreach(var locale in UiLocalization.Cultures)WpfCheckHost.Run(()=>{
            LocalizedPresentation.Language.SetCulture(locale,false);
            var w=WpfCheckHost.CreateWindow();
            try{
                var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                foreach(var page in new[]{"About","Guide"}){
                    var action=typeof(MainWindow).GetMethod(page=="About"?"About_Click":"HomeHelp_Click",flags)!;
                    action.Invoke(w,[w,new RoutedEventArgs()]);
                    var root=(FrameworkElement)w.Content;
                    foreach(var width in new[]{900,1440}){
                        var height=width==900?650:1060;
                        root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
                        typeof(LocalizedPresentation).GetMethod("VisitTree",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[root]);
                        Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                        root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
                        var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                        bmp.Render(root);
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                        using var output=File.Create(Path.Combine(folder,$"{page}-{locale}-{width}.png"));png.Save(output);
                    }
                }
                Console.WriteLine(locale+" About + Guide");
            }finally{w.Close();}
        });
        WpfCheckHost.Close();
    }
    internal static void Capture(string folder)
    {
        Directory.CreateDirectory(folder);
        var scenarios=new[]{"start","standalone","addon","helper","conflict","loading","versions","update"};
        string[] locales=["en-US","uk-UA","de-DE","fr-FR","cs-CZ","es-ES","pt-BR","pl-PL"];
        foreach(var (state,i) in scenarios.Select((s,i)=>(s,i)))
        WpfCheckHost.Run(()=>{
            var locale=locales[i];LocalizedPresentation.Language.SetCulture(locale,false);
            var w=WpfCheckHost.CreateWindow();
            try{
                var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
                void Set(string name,object? v)=>typeof(MainWindow).GetField(name,flags)!.SetValue(w,v);
                T Get<T>(string n)=>(T)w.FindName(n);
                var kit=state=="helper";var stand=state is "standalone" or "update" or "conflict";
                Get<RadioButton>(kit?"HomeKitMode":stand?"HomeStandaloneMode":"HomeAddonMode").IsChecked=true;
                var type=typeof(MainWindow).GetNestedType("Release",BindingFlags.NonPublic)!;
                var list=Get<ListBox>("ReleasesList");
                list.ItemsSource=null;
                for(int n=0;n<3;n++){
                    var tag=new[]{"2.1.1","2.1.0","2.0.0"}[n];
                    var kind=stand?MfgAssetKind.Standalone:kit?MfgAssetKind.Helper:MfgAssetKind.Addon;
                    var asset=new MfgReleaseAsset(kind,tag,stand?MfgReleaseAsset.StandaloneName:kit?MfgReleaseAsset.KitName:MfgReleaseAsset.AddonName,1,1+n,"",20000,"sha256:"+new string('a',64),false);
                    list.Items.Add(Activator.CreateInstance(type,["MFG Unlock "+tag,tag,"MFG Unlock","",asset.Name,"",null,null,null,asset]));
                }
                list.SelectedIndex=0;
                var name=kit?"The Witcher: Enhanced Edition":state=="conflict"?"Dying Light 2":stand?"Lords of the Fallen":"The Witcher 3: Wild Hunt";
                if(i!=0){
                    var combo=Get<ComboBox>("GamesCombo");combo.ItemsSource=null;combo.DisplayMemberPath="";combo.Items.Add(name);combo.SelectedIndex=0;
                    Get<ComboBox>("HomeGraphicsApi").SelectedIndex=1;
                    Get<ComboBox>("KitApi").SelectedIndex=0;
                    Get<TextBlock>("ShellGameName").Text=name;
                    Get<TextBlock>("ShellGameApi").Text=kit?"DX9":"Direct3D 12";
                    Get<TextBlock>("ShellGameExe").Text=kit?"witcher.exe":state=="conflict"?"DyingLightGame_x64_rwdi.exe":stand?"LOTF2-Win64-Shipping.exe":"witcher3.exe";

                    if(kit||state=="standalone")Get<CheckBox>("SceneSelect").IsChecked=true;
                    Get<Button>("RuntimeWizard").IsEnabled=!kit&&state!="loading";
                    Get<TextBlock>("ReleaseCount").Text="3";
                    if(kit)Get<RadioButton>("HomeAddonMode").Opacity=Get<RadioButton>("HomeStandaloneMode").Opacity=.58;
                    else Get<RadioButton>("HomeKitMode").Opacity=.58;
                    if(state=="update"||state=="addon")Get<TextBlock>("ShellGameAddon").Text=state=="update"?"Standalone 2.0.0 · dxgi.dll":"ReShade Add-on · 2.1.1";
                    Set("architecture",kit?"x86":"x64");
                    Get<TextBlock>("ExeName").Text=Get<TextBlock>("ShellGameExe").Text;
                    Get<TextBlock>("ArchBadge").Text=kit?"x86":"x64";
                    Get<TextBlock>("HomeAssetStatus").Text=state=="loading"?"":state=="update"?"Standalone 2.0.0 · dxgi.dll":state=="addon"?"ReShade Add-on · 2.1.1":LocalizedPresentation.Language.Lookup("Not found beside EXE");
                    Get<TextBlock>("HomeSummary").Text=(kit?"Helper64 + DXVK":stand?"Standalone":"ReShade Add-on")+"  ·  2.1.1"+(kit||state=="standalone"?"  +  Streamline":"");
                    Get<Button>("InstallButton").IsEnabled=state!="conflict"&&state!="loading";
                    if(state=="update"){Get<Button>("HomeStandaloneRestore").Visibility=Visibility.Visible;Get<Button>("HomeStandaloneRestore").Content=LocalizedPresentation.Language.Lookup("Restore previous file");}
                    if(state=="addon")Get<Button>("HomeRemoveAddon").Visibility=Visibility.Visible;
                    Get<Button>("InstallButton").Content=LocalizedPresentation.Language.Lookup(state=="update"?"Update":state=="addon"?"Reinstall":"Install");
                    Get<TextBlock>("ReleaseSubhead").Text="MFG Unlock · "+LocalizedPresentation.Language.Lookup("Latest package")+" 2.1.1";
                    if(state=="update"){
                        Get<Button>("NewBuild").Visibility=Visibility.Visible;Get<Button>("NewBuild").IsEnabled=true;
                        Get<TextBlock>("NewBuildText").Text="↑ "+LocalizedPresentation.Language.Lookup("Update available")+" · 2.0.0 → 2.1.1";
                    }
                    if(state=="addon")Get<TextBlock>("SdkState").Text="Streamline · 6/6 · DLSS / DLAA";
                    if(state=="conflict"){Get<TextBlock>("HomeSummary").Text=LocalizedPresentation.Language.Lookup("Review the installation method.");var hint=Get<TextBlock>("HomeStandaloneWarning");hint.Visibility=Visibility.Visible;hint.Text=LocalizedPresentation.Language.Format("Proxy or host conflict: {0}","dxgi.dll · ReShade");}
                    if(state=="loading"){Get<ProgressBar>("HomeProgress").Visibility=Visibility.Visible;Get<TextBlock>("HomeSummary").Text=LocalizedPresentation.Language.Lookup("Checking files…");}
                    if(state=="versions")Get<System.Windows.Controls.Primitives.ToggleButton>("ChooseVersion").IsChecked=true;
                }
                if(kit){
                    var exe=@"C:\Fixture\System\witcher.exe";
                    var game=new LibraryGame(@"C:\Fixture",name,Executable:exe,Health:new GameHealthReport(exe,ReShadeGraphicsApi.Unknown,DateTimeOffset.UtcNow,true,false,"","","",[]));
                    var hosts=(System.Collections.IDictionary)typeof(MainWindow).GetField("diskHosts",flags)!.GetValue(w)!;
                    hosts[exe]=Activator.CreateInstance(typeof(MainWindow).GetNestedType("InstalledHost",flags)!,[MfgAssetKind.Helper,"2.1.1","Helper64 2.1.1 · x86 · DX9 · DXVK 3.2.1","Streamline · 6/6 · DLSS / DLAA",true]);
                    foreach(var method in new[]{"BuildLibraryComponentStatus","BuildLibraryCard"}){
                        var panel=(FrameworkElement)typeof(MainWindow).GetMethod(method,flags)!.Invoke(w,[game,LibraryCheckState.Checked])!;
                        var border=new Border{Child=panel,Padding=new Thickness(18),Background=new SolidColorBrush(Color.FromRgb(19,21,27))};
                        var wide=method.EndsWith("Card")?410:610;
                        border.Measure(new Size(wide,double.PositiveInfinity));border.Arrange(new Rect(border.DesiredSize));border.UpdateLayout();
                        var shot=new RenderTargetBitmap((int)Math.Ceiling(border.ActualWidth),(int)Math.Ceiling(border.ActualHeight),96,96,PixelFormats.Pbgra32);
                        shot.Render(border);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(shot));
                        using var stream=File.Create(Path.Combine(folder,method+".png"));encoder.Save(stream);
                    }
                }
                var root=(FrameworkElement)w.Content;
                var width=i is 2 or 4?900:i==0?1280:1440;
                var height=i is 2 or 4?650:i==0?820:900;
                var scale=i is 2 or 5?1.5:i is 3 or 6?1.25:1;
                void Layout(){root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();}
                Layout(); typeof(LocalizedPresentation).GetMethod("VisitTree",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[root]);
                Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle); Layout();
                if(state=="versions"||state=="addon")Get<ScrollViewer>("HomeScroll").ScrollToBottom();
                Layout();
                var bmp=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
                bmp.Render(root);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                using var output=File.Create(Path.Combine(folder,state+".png"));png.Save(output);
                Console.WriteLine($"{state} {locale} {width}x{height} {scale} scroll {Get<ScrollViewer>("HomeScroll").ScrollableHeight}");
            }finally{w.Close();}
        });
        WpfCheckHost.Close();
    }
}
