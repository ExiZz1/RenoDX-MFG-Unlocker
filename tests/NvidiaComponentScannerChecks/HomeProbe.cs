using RenoDXMfgUnlocker;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class HomeProbe
{
    internal static void Run(string steam)
    {
        WpfCheckHost.Run(()=>{
            var w=WpfCheckHost.CreateWindow();
            try{
                var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
                object? Get(string name)=>typeof(MainWindow).GetField(name,flags)!.GetValue(w);
                var gameType=typeof(MainWindow).GetNestedType("Game",BindingFlags.NonPublic)!;
                var combo=(ComboBox)w.FindName("GamesCombo");combo.ItemsSource=null;
                var root=(FrameworkElement)w.Content;
                void Layout(){root.Measure(new Size(1280,820));root.Arrange(new Rect(0,0,1280,820));root.UpdateLayout();}
                var names=new[]{"Lords of the Fallen","The Witcher 3","The Witcher Enhanced Edition"};
                var ids=new[]{"1501750","292030","20900"};
                var exes=new[]{"LOTF2/Binaries/Win64/LOTF2-Win64-Shipping.exe","bin/x64_dx12/witcher3.exe","System/witcher.exe"};
                for(int i=0;i<names.Length;i++){
                    var path=Path.GetFullPath(Path.Combine(steam,names[i]));
                    if(!File.Exists(Path.Combine(path,exes[i])))throw new FileNotFoundException(names[i]);
                    combo.Items.Add(Activator.CreateInstance(gameType,[names[i],path,ids[i],null]));
                }
                Layout();
                void Select(int index,bool burst){
                    var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(10)};
                    var frame=new DispatcherFrame();var watch=Stopwatch.StartNew();
                    long max=0,last=0;
                    var expected=Path.GetFullPath(Path.Combine(steam,names[index],exes[index]));
                    var arch=index==2?"x86":"x64";
                    bool settled=false,explicitExe=false;
                    timer.Tick+=(_,_)=>{
                        var now=watch.ElapsedMilliseconds;max=Math.Max(max,now-last);last=now;
                        if(now>20000){frame.Continue=false;return;}
                        if(Get("searchingTarget") is false&&Get("selectedExe")==null&&!explicitExe){
                            explicitExe=true;
                            typeof(MainWindow).GetMethod("SetExe",flags)!.Invoke(w,[expected,false]);
                        }
                        Layout();
                        if(Get("searchingTarget") is false&&Get("homeInspection")==null&&Get("pendingAddonInspection")==null&&
                           Get("architecture") as string==arch&&Get("selectedExe") as string==expected&&Get("standaloneHome")!=null){
                            settled=true;frame.Continue=false;
                        }
                    };
                    timer.Start();
                    if(burst){combo.SelectedIndex=index;combo.SelectedIndex=1-index;}
                    combo.SelectedIndex=index;
                    var handler=watch.ElapsedMilliseconds;
                    Dispatcher.PushFrame(frame);timer.Stop();
                    Console.WriteLine($"{names[index]} burst={burst} selected={Get("selectedExe")} explicit={explicitExe} arch={Get("architecture")} handler={handler}ms max_dispatch_interval={max}ms total={watch.ElapsedMilliseconds}ms");
                    if(!settled||((TextBlock)w.FindName("ExeName")).Text!=Path.GetFileName(expected))throw new Exception("Stale target");
                }
                Select(0,false);Select(1,false);Select(0,true);Select(1,true);
                Select(2,false);
                if(((RadioButton)w.FindName("HomeKitMode")).IsChecked!=true)throw new Exception("Auto x86");
                if(Get("kitTransaction")==null&&((ComboBox)w.FindName("KitApi")).SelectedIndex>=0)throw new Exception("Unproven API");
                ((ComboBox)w.FindName("KitApi")).SelectedIndex=0;
                if(((TextBlock)w.FindName("ShellGameApi")).Text!="DX9")throw new Exception("Helper API");
                Select(1,false);
                if(((RadioButton)w.FindName("HomeKitMode")).IsChecked==true)throw new Exception("Auto x64");
                Console.WriteLine("PASS Home target and dispatcher");
            }finally{w.Close();}
        });
        WpfCheckHost.Close();
    }
}
