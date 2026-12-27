using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

internal sealed record ConfigMerge(string Transaction,string Target,string CurrentHash,string ResultHash,string Summary,bool Conflict);

public sealed partial class BackupRestoreService
{
    private sealed record IniToken(int Line,string Value,int Offset);
    private static readonly UTF8Encoding StrictUtf8=new(false,true);

    private static Dictionary<string,IniToken> ParseSnapshot(byte[] bytes,out string[] lines)
    {
        var text=StrictUtf8.GetString(bytes);
        if(text.Contains('\0')||text.Replace("\r\n","\n").Contains('\r'))throw new InvalidDataException("INI");
        lines=Regex.Split(text,"(?<=\n)");
        var values=new Dictionary<string,IniToken>(StringComparer.OrdinalIgnoreCase);
        var sections=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? section=null;
        if(lines.Length>32768)throw new InvalidDataException("INI");
        for(int i=0;i<lines.Length;i++){
            var raw=lines[i].TrimEnd('\r','\n');
            var line=(i==0?raw.TrimStart('\uFEFF'):raw).Trim();
            if(line.Length==0||line[0] is ';' or '#')continue;
            if(line.StartsWith('[')&&line.EndsWith(']')&&line.Length>2){
                section=line[1..^1].Trim();
                if(section.Length==0||section.Contains(']')||!sections.Add(section))throw new InvalidDataException("INI");
                continue;
            }
            var eq=raw.IndexOf('=');
            if(eq<1||section==null)throw new InvalidDataException("INI");
            var key=raw[..eq].Trim();
            var value=raw[(eq+1)..].TrimStart();
            if(key.Length==0||!values.TryAdd("["+section+"] "+key,new(i,value.TrimEnd(),raw.Length-value.Length)))throw new InvalidDataException("INI");
        }
        return values;
    }

    private (ConfigMerge Plan,byte[] Result)? MergeData(string root,string id,string exe,string? writing=null)
    {
        var (_,m)=ReadBoundManifest(ValidateRoot(root),id);
        if(m.Status!="Completed"||m.Entries.Count!=1||m.Kit!=null||m.Standalone!=null)return null;
        var path=m.Entries[0].RelativeTargetPath;
        var game=GameContext.Create(root,exe);
        if(!string.Equals(ReadRecoveryTarget(root,id)?.RelativeExecutable,StandalonePlan.RelativeExe(game),StringComparison.OrdinalIgnoreCase))return null;
        var file=ResolveTarget(root,path,false);
        var helper=Path.Combine(game.RuntimeDirectory,GameKit.Helper,"MFGAdaUnlock.ini");
        if(file.Equals(helper,StringComparison.OrdinalIgnoreCase)){
            var scope=KitScope.Settings(game,this);
            if(scope.HelperScope==null)return null;
            scope.HelperScope.Validate(scope);
        }else if(!file.Equals(Path.Combine(game.RuntimeDirectory,"MFGAdaUnlock.ini"),StringComparison.OrdinalIgnoreCase))return null;
        var snapshots=ReadRecoveryConfigurations(root,id);
        if(snapshots.Count!=1||!File.Exists(file)||HasNewerOverlappingTransaction(root,id,writing))return null;
        using var stream=SelfUpdatePaths.ReadFile(file);
        if(stream.Length is <1 or >1048576)return null;
        var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        if(Hash(bytes)==m.Entries[0].InstalledSha256)return null;
        var before=ParseSnapshot(snapshots[0].Before,out _);
        var saved=ParseSnapshot(snapshots[0].After,out _);
        var live=ParseSnapshot(bytes,out var lines);
        if(before.Keys.Any(key=>!saved.ContainsKey(key)))return null;
        var changes=new List<string>();bool conflict=false;
        foreach(var (key,token) in saved){
            before.TryGetValue(key,out var old);
            live.TryGetValue(key,out var now);
            if(old?.Value==token.Value||now?.Value==old?.Value)continue;
            if(now==null||now.Value!=token.Value){
                changes.Add("⚠ "+key+" · "+token.Value+" → "+(now?.Value??"∅"));conflict=true;continue;
            }
            changes.Add(key+" · "+now.Value+" → "+(old?.Value??"∅"));
            lines[now.Line]=old==null?"":lines[now.Line].Remove(now.Offset,now.Value.Length).Insert(now.Offset,old.Value);
        }
        if(changes.Count==0)return null;
        var result=StrictUtf8.GetBytes(string.Concat(lines));
        if(!conflict){
            var restored=ParseSnapshot(result,out _);
            if(saved.Keys.Any(k=>before.GetValueOrDefault(k)?.Value!=saved[k].Value&&
                restored.GetValueOrDefault(k)?.Value!=before.GetValueOrDefault(k)?.Value))throw new InvalidDataException("INI");
        }
        return (new(id,path,Hash(bytes),Hash(result),string.Join("\n",changes),conflict),result);
    }

    internal ConfigMerge? PreviewMerge(string root,string id,string exe)
    {
        try{return MergeData(root,id,exe)?.Plan;}
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Security.Cryptography.CryptographicException){return null;}
    }
    internal BackupTransactionResult CommitMerge(string root,string exe,ConfigMerge preview,Func<bool> current)
    {
        (ConfigMerge Plan,byte[] Result) Guard(string? writing){
            if(preview.Conflict||!current()||RuntimeTargetPolicy.ProcessIsRunning(exe,out _)||
               MergeData(root,preview.Transaction,exe,writing) is not {} fresh||fresh.Plan!=preview||!current())
                throw new IOException("Adaptive6.Stale");
            return fresh;
        }
        var data=Guard(null);
        return Execute(root,[new(preview.Target,data.Result,true,preview.CurrentHash)],default,null,null,null,null,id=>Guard(id));
    }
}
