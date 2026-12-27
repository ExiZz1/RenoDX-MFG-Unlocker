using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Text;
namespace RenoDXMfgUnlocker;

internal sealed record KitReceipt(string Exe,string Tag,string AssetHash,string Api);
// A managed x86 game owns a separate x64 settings directory. The receipt is re-read
// for every preview/commit. An arbitrary winmm.dll is never sufficient.
internal sealed record KitScope(GameContext Parent,BackupRestoreService Store,string Transaction,string Tag,string ExeHash)
{
    internal static GameContext Settings(GameContext game,BackupRestoreService store)
    {
        if(!Directory.Exists(Path.Combine(game.RuntimeDirectory,GameKit.Helper))||!GameKit.X86(game.RuntimeExecutable))return game;
        var owner=store.KitOwner(game);
        if(owner is not {} kit)return game;
        var helper=Path.Combine(game.RuntimeDirectory,GameKit.Helper,"MFGUnlockHelper64.exe");
        return GameContext.Create(game.Root,helper,game.RuntimeExecutable) with {
            SelectedApi=ReShadeGraphicsApi.Vulkan,
            HelperScope=new(game,store,kit.Id,kit.Receipt.Tag,SelfUpdateVerifier.Sha(game.RuntimeExecutable))
        };
    }

    internal void Validate(GameContext context)
    {
        GameKit.Closed(Parent);
        if(context.RuntimeExecutable!=Path.Combine(Parent.RuntimeDirectory,GameKit.Helper,"MFGUnlockHelper64.exe")||
           context.Root!=Parent.Root||context.SelectedApi!=ReShadeGraphicsApi.Vulkan||
           Store.KitOwner(Parent) is not {} kit||kit.Id!=Transaction||kit.Receipt.Tag!=Tag||
           SelfUpdateVerifier.Sha(Parent.RuntimeExecutable)!=ExeHash)
            throw new InvalidDataException("Adaptive6.Stale");
        var names=new List<string>();
        foreach(var (path,hash) in kit.Hashes){
            var file=Path.Combine(Parent.Root,path);
            EvidencePolicy.SafePath(file);
            if(!File.Exists(file)||SelfUpdateVerifier.Sha(file)!=hash)throw new InvalidDataException("Helper64 · SHA-256 · "+file);
            names.Add(Path.GetRelativePath(Parent.RuntimeDirectory,file).Replace('\\','/'));
        }
        if(GameKit.Core.Concat(GameKit.Dx(kit.Receipt.Api)).Except(names,StringComparer.OrdinalIgnoreCase).Any())
            throw new InvalidDataException("Incomplete Helper64");
        GameKit.Conflicts(Parent,names);
    }

    internal static StandaloneEditors Editors(GameContext game,EvidenceSnapshot snapshot,StandaloneEditors regular)
    {
        if(game.HelperScope is not {} scope)return regular;
        if(scope.Tag!=snapshot.Binding.Tag)throw new InvalidDataException(StandaloneSettingsContract.Provenance);
        return StandaloneEditors.HelperScene;
    }
}

internal static class GameKit
{
    internal const string Helper="MFGUnlock-Helper64";
    internal const string DxvkHash="18798917339c189a6b310f7f72a52fb85bbffc3b2c947b7934b5d271e522405c";
    internal const string DxvkUrl="https://github.com/doitsujin/dxvk/releases/download/v3.2.1/dxvk-3.2.1.tar.gz";
    internal static readonly string[] Core=["vulkan-1.dll",Helper+"/MFGUnlockHelper64.exe",Helper+"/winmm.dll"];
    internal static string[] Dx(string api)=>api switch{"DX9"=>["d3d9.dll"],"DX11"=>["dxgi.dll","d3d11.dll"],_=>throw new InvalidDataException("DX9 / DX11")};
    internal static bool Native32(Stream stream,bool dll){
        using var pe=new PEReader(stream,PEStreamOptions.LeaveOpen);
        return pe.PEHeaders.PEHeader?.Magic==PEMagic.PE32 && pe.PEHeaders.CoffHeader.Machine==Machine.I386 &&
            pe.PEHeaders.CorHeader==null && pe.PEHeaders.CoffHeader.Characteristics.HasFlag(Characteristics.Dll)==dll;
    }
    internal static bool X86(string exe){
        EvidencePolicy.SafePath(exe);
        using var file=File.OpenRead(exe);return Native32(file,false);
    }
    internal static void Closed(GameContext g){
        RuntimeTargetPolicy.Validate(g.Root,g.RuntimeExecutable,g.RuntimeDirectory,false);
        EvidencePolicy.SafePath(Path.Combine(g.RuntimeDirectory,Helper,"MFGUnlockHelper64.exe"));
        if(!X86(g.RuntimeExecutable))throw new InvalidDataException("Requires x86 EXE");
        if(RuntimeTargetPolicy.ProcessIsRunning(g.RuntimeExecutable,out _)||
            RuntimeTargetPolicy.ProcessIsRunning(Path.Combine(g.RuntimeDirectory,Helper,"MFGUnlockHelper64.exe"),out _))throw new IOException("Close the game and MFGUnlockHelper64.");
    }
    private static byte[] Member(Stream input,long size){
        if(size is <1 or >67108864)throw new InvalidDataException();
        var bytes=new byte[(int)size]; input.ReadExactly(bytes);if(input.ReadByte()!=-1)throw new InvalidDataException();return bytes;
    }
    internal static Dictionary<string,byte[]> Read(byte[] pack,string digest,byte[] dxvk,string api){
        if(!digest.Equals("sha256:"+EvidencePolicy.Id(pack),StringComparison.OrdinalIgnoreCase)||
            !DxvkHash.Equals(EvidencePolicy.Id(dxvk),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SHA-256 mismatch");
        var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip=new ZipArchive(new MemoryStream(pack,false));
        if(zip.Entries.Count>32)throw new InvalidDataException();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in zip.Entries){
            var n=e.FullName;
            if(!names.Add(n)||n.Contains('\\')||n.Contains(':')||n.StartsWith('/')||n.Split('/').Any(s=>s is "." or "..")||
               ((e.ExternalAttributes>>16)&0xf000)==0xa000 || (e.ExternalAttributes&1024)!=0)throw new InvalidDataException("Invalid ZIP path");
            if(n.EndsWith('/') && e.Length==0)continue;
            var target=Core.SingleOrDefault(p=>n==p||n.EndsWith("/"+p,StringComparison.Ordinal));
            if(target==null){
                if(Path.GetFileName(n) is not ("README.txt" or "LICENSES.txt") || e.Length>1048576)throw new InvalidDataException("Unknown package member: "+n);
                target=Helper+"/"+Path.GetFileName(n);
            }
            using var input=e.Open();files.Add(target,Member(input,e.Length));
        }
        if(!Core.All(files.ContainsKey)||!files.ContainsKey(Helper+"/LICENSES.txt"))throw new InvalidDataException("Incomplete Helper64");
        var dx=Dx(api);
        using var gz=new GZipStream(new MemoryStream(dxvk,false),CompressionMode.Decompress);
        using var tar=new TarReader(gz);
        while(tar.GetNextEntry() is {} e){
            var n=Path.GetFileName(e.Name);
            if(!dx.Contains(n)||!e.Name.EndsWith("/x32/"+n,StringComparison.Ordinal))continue;
            if(e.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)||e.DataStream==null)throw new InvalidDataException();
            files.Add(n,Member(e.DataStream,e.Length));
        }
        foreach(var n in Core.Concat(dx)){
            using var s=new MemoryStream(files[n],false);
            if(n.StartsWith(Helper+"/",StringComparison.Ordinal)){
                using var pe=new PEReader(s);
                if(!StandaloneBinary.NativeX64(pe,n.EndsWith(".dll")))throw new InvalidDataException(n);
            }else if(!Native32(s,true))throw new InvalidDataException(n);
        }
        return files;
    }
    // File metadata is a diagnostic hint only. It never grants ownership.
    internal static string ProxyHint(string path){
        try{
            EvidencePolicy.SafePath(path);
            if(!File.Exists(path))return "";
            var info=System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            var text=info.ProductName+" "+info.FileDescription+" "+info.OriginalFilename;
            foreach(var name in new[]{"ASI Loader","DXVK","ReShade"})
                if(text.Contains(name,StringComparison.OrdinalIgnoreCase))return " · "+name+" ?";
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception){}
        return "";
    }
    // support_files.hpp: PID, crash streak, running/closing stage, BeginSession FILETIME.
    // Even a closing session can still have a live process. Never consume or delete its marker.
    private static bool InactiveMarker(string path){
        try{
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is < 7 or > 64)return false;
            Span<byte> bytes=stackalloc byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            var fields=Encoding.ASCII.GetString(bytes).Split(' ');
            if(fields.Length!=4||fields.Any(f=>f.Length==0||!f.All(char.IsAsciiDigit))||
               !int.TryParse(fields[0],out var pid)||pid<=0||!uint.TryParse(fields[1],out _)||
               fields[2] is not ("0" or "1")||!long.TryParse(fields[3],out var start)||
               start<=0||start>DateTime.UtcNow.ToFileTimeUtc())return false;
            System.Diagnostics.Process process;
            try{process=System.Diagnostics.Process.GetProcessById(pid);}
            catch(ArgumentException){return true;}
            using(process)return process.HasExited||process.StartTime.ToUniversalTime().ToFileTimeUtc()>start;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException){return false;}
    }
    // Only non-package files directly beside Helper64. Recognition never grants write or removal rights.
    private static readonly HashSet<string> PreservedRuntimeFiles=new(StringComparer.OrdinalIgnoreCase){
        "MFGAdaUnlock.ini","MFGUnlock-Core.ini","ReShade.ini","MFGAdaUnlock.profiles.json",
        "MFGUnlock-Core.log","MFGUnlock-Core.log.prev","MFGUnlock-Core-crash.log","ReShade.log",
        "sl.log","MFGAdaUnlock-XeMFG.log","MFGAdaUnlock-XeMFG-compatibility.json",
        "MFGAdaUnlock-crash.txt","MFGAdaUnlock-hang.txt","MFGAdaUnlock-archtrace.txt","MFGAdaUnlock-vramtrace.txt"
    };
    private static bool RuntimeArtifact(string path){
        var name=Path.GetFileName(path);
        if(name.Equals("MFGAdaUnlock.session",StringComparison.OrdinalIgnoreCase))return InactiveMarker(path);
        if(name.Equals("MFGAdaUnlock.safe-mode",StringComparison.OrdinalIgnoreCase)){
            // support_files.hpp: zero is an unclaimed request, otherwise the owner PID.
            var raw=MfgSettingsCatalogStore.ReadBounded(path,10);
            if(!int.TryParse(Encoding.ASCII.GetString(raw),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var pid)||raw.Any(b=>b<48||b>57))return false;
            if(pid==0)return true;
            try{using var process=System.Diagnostics.Process.GetProcessById(pid);return false;}
            catch(ArgumentException){return true;}
        }
        if(PreservedRuntimeFiles.Contains(name))return true;
        var normalized=name.ToLowerInvariant();
        foreach(var prefix in new[]{"mfgadaunlock-crash-","mfgadaunlock-hang-"}){
            if(normalized.StartsWith(prefix,StringComparison.Ordinal)&&normalized.EndsWith(".dmp",StringComparison.Ordinal)){
                var id=normalized[prefix.Length..^4];
                return id.All(char.IsAsciiDigit)&&uint.TryParse(id,out var pid)&&pid>0;
            }
        }
        if(!normalized.StartsWith("mfgunlock-mfgunlockhelper64-",StringComparison.Ordinal)&&
           !normalized.StartsWith("mfgadaunlock-mfgunlockhelper64-",StringComparison.Ordinal))return false;
        // vendor/diagnostic_paths.h uses the normalized executable path for log identity.
        ulong identity=14695981039346656037UL;
        foreach(var c in Path.Combine(Path.GetDirectoryName(path)!,"MFGUnlockHelper64.exe").Replace('/','\\'))
            identity=unchecked((identity^(c is >= 'A' and <= 'Z'?(char)(c+32):c))*1099511628211UL);
        var stem=normalized.StartsWith("mfgunlock-",StringComparison.Ordinal)?"mfgunlock":"mfgadaunlock";
        var root=stem+"-mfgunlockhelper64-"+identity.ToString("x16");
        if(!normalized.StartsWith(root,StringComparison.Ordinal))return false;
        var suffix=normalized[root.Length..];
        return suffix==".log"||stem=="mfgadaunlock"&&(suffix==".pacing.trace"||
            System.Text.RegularExpressions.Regex.IsMatch(suffix,@"\A\.pacediag\.[0-9]{8}-[0-9]{6}\.g[0-9]{1,20}\.[0-9]{1,20}\.csv\z"));
    }
    internal static void Conflicts(GameContext game,IEnumerable<string> targets){
        var helper=Path.Combine(game.RuntimeDirectory,Helper);
        EvidencePolicy.SafePath(helper);
        if(Directory.Exists(helper)){
            foreach(var path in Directory.EnumerateFileSystemEntries(helper)){
                EvidencePolicy.SafePath(path);
                if(Directory.Exists(path)){
                    if(Path.GetFileName(path)!=HostedStreamlineInstaller.Folder)throw new IOException("Unexpected folder: "+path);
                    continue;
                }
                var ext=Path.GetExtension(path);
                // AtomicWrite stages non-loadable files next to their targets.
                if(ext==".rdx-tmp" && Path.GetFileName(path).StartsWith('.') &&
                    Guid.TryParseExact(Path.GetExtension(Path.GetFileNameWithoutExtension(path)).TrimStart('.'),"N",out _)) continue;
                if(!targets.Contains(Helper+"/"+Path.GetFileName(path),StringComparer.OrdinalIgnoreCase)&&
                   !RuntimeArtifact(path))
                    throw new IOException("Helper64 conflict: "+path);
            }
        }
        if(RuntimeDiagnosticsService.FindAddonCopies(game.Root,game.RuntimeExecutable).Count>0)
            throw new IOException(StandaloneSettingsContract.Ambiguous);
        foreach(var n in StandalonePlan.HostSlots.Append("vulkan-1.dll").Append("renodx-mfgunlock.addon64").Except(targets,StringComparer.OrdinalIgnoreCase)){
            var p=Path.Combine(game.RuntimeDirectory,n);EvidencePolicy.SafePath(p);
            if(File.Exists(p)||Directory.Exists(p))throw new IOException("Proxy conflict: "+p+ProxyHint(p));
        }
    }
}

public sealed partial class BackupRestoreService
{
    internal (string Id,KitReceipt Receipt,Dictionary<string,string> Hashes)? KitOwner(GameContext game){
        if(!Directory.Exists(transactionStoreRoot))return null;
        EnsureSafeStoreRoot(false);
        var rootHash=Hash(Encoding.UTF8.GetBytes(ValidateRoot(game.Root).ToUpperInvariant()));
        TransactionManifest? latest=null;
        foreach(var dir in Directory.EnumerateDirectories(transactionStoreRoot)){
            var id=Path.GetFileName(dir);if(!Guid.TryParseExact(id,"N",out _))continue;
            EnsureNoReparsePoints(transactionStoreRoot,Path.Combine(dir,"manifest.json"),true);
            var m=ReadAndValidateManifest(dir,id);
            if(m.AllowedRootSha256!=rootHash||m.Kit?.Exe!=StandalonePlan.RelativeExe(game)||m.Status=="RolledBack")continue;
            if(m.Status!="Completed")throw new IOException("Pending Helper64 recovery");
            if(latest==null||latest.CreatedUtc<m.CreatedUtc)latest=m;
        }
        return latest==null?null:(latest.TransactionId,latest.Kit!,latest.Entries.Where(e=>!e.RelativeTargetPath.Contains("/"+HostedStreamlineInstaller.Folder+"/",StringComparison.OrdinalIgnoreCase)).ToDictionary(e=>e.RelativeTargetPath,e=>e.InstalledSha256,StringComparer.OrdinalIgnoreCase));
    }
    internal BackupTransactionFile[] KitPreview(GameContext game,Dictionary<string,byte[]> files,string api){
        GameKit.Closed(game);GameKit.Conflicts(game,files.Keys);
        var owner=KitOwner(game);

        if(owner!=null && owner.Value.Receipt.Api!=api)throw new IOException("Restore DXVK first");
        var rows=new List<BackupTransactionFile>();
        foreach(var (name,bytes) in files){
            var path=Path.Combine(game.RuntimeDirectory,name);EvidencePolicy.SafePath(path);
            var rel=NormalizeRelative(Path.GetRelativePath(game.Root,path));
            var hash=File.Exists(path)?HashFile(path):null;
            if(Directory.Exists(path)||hash!=null && hash!=owner?.Hashes.GetValueOrDefault(rel))throw new IOException("Unmanaged or modified: "+path+GameKit.ProxyHint(path));
            rows.Add(new(rel,bytes,hash!=null,hash));
        }
        if(owner!=null&&owner.Value.Hashes.Keys.Except(rows.Select(x=>x.RelativeTargetPath)).Any())throw new IOException("Package layout changed");
        return rows.ToArray();
    }
    internal BackupTransactionResult CommitKit(GameContext game, BackupTransactionFile[] rows,KitReceipt receipt,Func<bool> current,BackupTransactionFile[]? dependencies=null){
        var exeHash=HashFile(game.RuntimeExecutable);
        void Guard(string id){
            if(!current()||HashFile(game.RuntimeExecutable)!=exeHash)throw new IOException("Stale Preview");
            GameKit.Closed(game);
            GameKit.Conflicts(game,rows.Select(r=>Path.GetRelativePath(game.RuntimeDirectory,Path.Combine(game.Root,r.RelativeTargetPath)).Replace('\\','/')));
        }
        Guard("");
        return Execute(game.Root,[.. dependencies??[],.. rows],default,null,null,null,null,Guard,receipt);
    }
}