using System.IO;
using System.Windows;
using System.Windows.Threading;
namespace RenoDXMfgUnlocker;
public partial class MainWindow
{
    internal enum Availability { Present, Missing, Offline }
    private readonly Dictionary<string,Availability> availability=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,(string Exe,LibraryCheckState State,GameHealthReport? Report)> checkedGames=new(StringComparer.OrdinalIgnoreCase);
    private bool discovering,releaseOffline,autoRoutePending;
    private DateTimeOffset lastReleaseCheck,lastDiscovery;
    private int diskRevision;
    private readonly DispatcherTimer libraryTimer=new(){Interval=TimeSpan.FromMinutes(2)};
    private void StartDiscovery(){
        libraryTimer.Tick+=(_,_)=>{
            RefreshDiscovery();
            if(DateTimeOffset.Now-lastReleaseCheck>TimeSpan.FromMinutes(30))_=LoadReleasesAsync(true);
        };
        Activated+=(_,_)=>{if(DateTimeOffset.Now-lastDiscovery>TimeSpan.FromSeconds(15))RefreshDiscovery();};
        Closed+=(_,_)=>libraryTimer.Stop();
        libraryTimer.Start();RefreshDiscovery();
    }
    internal static Availability Locate(LibraryGame entry,bool manifest){
        try{
            var steam=GameLibrary.ValidAppId(entry.SteamId);
            var parent=Path.GetDirectoryName(entry.Root);
            if(!Directory.Exists(Path.GetPathRoot(entry.Root))||!Directory.Exists(parent))return Availability.Offline;
            if(steam&&!manifest){
                var apps=Path.GetDirectoryName(parent!);
                if(!Directory.Exists(apps)||File.Exists(Path.Combine(apps!,"appmanifest_"+entry.SteamId+".acf")))return Availability.Offline;
                return Availability.Missing;
            }
            try{
                if(!File.GetAttributes(entry.Root).HasFlag(FileAttributes.Directory))return Availability.Missing;
                if(!steam&&entry.Executable!=null&&File.GetAttributes(entry.Executable).HasFlag(FileAttributes.Directory))return Availability.Missing;
            }catch(Exception e)when(e is FileNotFoundException or DirectoryNotFoundException){return Availability.Missing;}
            return Availability.Present;
        }catch(Exception e)when(GameLibrary.IsStorageError(e)){return Availability.Offline;}
    }
    private LibraryCheckState LibraryState(LibraryGame game){
        if(availability.GetValueOrDefault(game.Root)!=Availability.Present)return LibraryCheckState.Unavailable;
        if(!availability.ContainsKey(game.Root))return GameHealthReport.State(game,DateTimeOffset.UtcNow);
        if(game.Executable==null)return LibraryCheckState.NeedsExecutable;
        if(checkedGames.TryGetValue(game.Root,out var info)&&info.Exe==game.Executable&&info.Report==game.Health&&(game.Health==null||game.Api==game.Health.Api))
            return info.State;
        if(game.Health==null)return LibraryCheckState.NotChecked;
        return game.Health.Executable==game.Executable&&game.Api==game.Health.Api&&game.Health.ScannedUtc>game.ChangedUtc.GetValueOrDefault()
            ?game.Health.Available?LibraryCheckState.Checked:LibraryCheckState.Unavailable:LibraryCheckState.OutOfDate;
    }
    private async void RefreshDiscovery(){
        if(discovering||AnyFileOperationBusy||libraryScan!=null)return;
        discovering=true;
        var revision=diskRevision;
        try{
            var registered=gameLibrary.Entries.ToArray();
            var targets=registered.Select(WithCurrentLibraryTarget).ToArray();
            var scan=await Task.Run(()=>{
                var steam=DiscoverSteam();
                var roots=steam.Games.Select(x=>x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var rows=targets.Concat(steam.Games.Select(x=>new LibraryGame(x.Path,x.Name,x.AppId)))
                    .DistinctBy(g=>g.Root,StringComparer.OrdinalIgnoreCase).Select(g=>{
                        var state=Locate(g,roots.Contains(g.Root));
                        var status=state==Availability.Present?GameHealthReport.State(g,DateTimeOffset.UtcNow):LibraryCheckState.Unavailable;
                        if(status==LibraryCheckState.Unavailable&&state==Availability.Present&&g.SteamId!=null&&!File.Exists(g.Executable))
                            status=LibraryCheckState.NeedsExecutable;
                        return (g,state,status,host:state==Availability.Present?InspectDisk(g):null);
                    }).ToArray();
                return (steam,rows);
            });
            if(AnyFileOperationBusy||libraryScan!=null||revision!=diskRevision||!registered.SequenceEqual(gameLibrary.Entries))return;
            lastDiscovery=DateTimeOffset.Now;
            librarySteamRoots=scan.steam.Roots;
            excludedSteamRoots.Clear();excludedSteamRoots.UnionWith(scan.steam.Excluded);
            availability.Clear();checkedGames.Clear();
            foreach(var (entry,state,status,host) in scan.rows){
                if(entry.Executable!=null){
                    if(host!=null)diskHosts[entry.Executable]=host;
                    else{
                        diskHosts.Remove(entry.Executable);
                        libraryStandalone.Remove(entry.Root);
                    }
                }
                availability[entry.Root]=state;
                checkedGames[entry.Root]=(entry.Executable??"",status,entry.Health);
            }
            var detected=scan.steam.Games.Where(g=>availability.GetValueOrDefault(g.Path)==Availability.Present).ToArray();
            foreach(var game in games.ToArray())
                if(availability.GetValueOrDefault(game.Path)!=Availability.Present||excludedSteamRoots.Contains(game.Path))
                    games.Remove(game);
            foreach(var game in detected.OrderBy(x=>x.Name))
                if(!games.Any(item=>SamePath(item.Path,game.Path)))games.Add(game);
            IntegrateDiscoveredGames();
            RenderSteamCount();
            if(GameLibraryPage.IsVisible)RefreshLibrary();
        }catch(Exception e)when(GameLibrary.IsStorageError(e)){Log(e.Message);}
        finally{discovering=false;}
    }
}
