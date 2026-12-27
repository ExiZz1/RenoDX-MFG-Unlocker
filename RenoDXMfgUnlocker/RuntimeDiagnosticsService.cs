using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

public sealed record RuntimeLogInput(string Path, string Text, DateTimeOffset LastWriteUtc);
public sealed record RuntimeProcessSnapshot(int? Id, DateTimeOffset? StartedUtc, string Description);
public enum RuntimeDiskLocation { Unknown, BesideExecutable, GameSubfolder, ConfirmedBackup, AddonHostedStreamline }
public sealed record RuntimeDiskComponent(string Name, string Version, RuntimeDiskLocation Location, bool BackupFolderMarker = false);
public enum RuntimeMessageSeverity { Information, Warning, Error }
public sealed record RuntimeDiagnosticMessage(RuntimeMessageSeverity Severity, string Summary, string? Component = null, string? Details = null)
{
    internal string? SourceLog { get; init; }
    internal DateTimeOffset? RecordedUtc { get; init; }
    internal bool CurrentSession { get; init; }
    internal bool IntelSetupRelevant { get; init; }
}

public sealed record RuntimeDiagnosticReport(IReadOnlyList<string> Statuses, IReadOnlyList<string> Evidence, IReadOnlyList<string> Warnings,IReadOnlyList<RuntimeLogInput>? Logs=null,
    IReadOnlyList<RuntimeDiskComponent>? DiskComponents=null)
{
    public IReadOnlyList<RuntimeDiagnosticMessage> Messages { get; init; } = [];
    internal GameFileInventory? Inventory {get;init;}
    internal IReadOnlyList<string>? SessionEvidence { get; init; }
}

/// <summary>Read-only, bounded log evidence. No writes, hooks, driver edits or inferred compatibility grants.</summary>
public sealed class RuntimeDiagnosticsService
{
    internal const string DuplicateAddonWarning = "Multiple MFG Unlock addon files are present beside the selected EXE.";
    internal const string FactoryHookWarning = "The recorded session reported a XeMFG DXGI factory hook failure.";
    internal const string EarlyLoadWarning = "The recorded session reported an early addon loading issue or a pending restart.";
    internal const string ProviderGateWarning = "A DLSS-G candidate failed the architecture check in the recorded session.";

    internal static IReadOnlyList<string> FindAddonCopies(string root, string executable)
    {
        var folder = Path.GetDirectoryName(executable)!;
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(root, folder);
        return Directory.EnumerateFiles(folder, "*mfgunlock*.addon64", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal const string HostedStreamlineFolder = HostedStreamlineInstaller.Folder;
    

    internal static IEnumerable<NvidiaComponentEntry> InspectHostedStreamline(string gameRoot, string exeFolder)
    {
        var folder=Path.Combine(exeFolder,HostedStreamlineFolder);
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(gameRoot,folder);
        foreach(var name in HostedStreamlineInstaller.Files) {
            var path=Path.Combine(folder,name);
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(gameRoot,path);
            if(!File.Exists(path))continue;
            var version=FileVersionInfo.GetVersionInfo(path).FileVersion;
            yield return new(name,"Found",string.IsNullOrWhiteSpace(version)?"Unknown version":version,path,HostedStreamlineFolder,false);
        }
    }

    internal static IReadOnlyList<RuntimeDiskComponent> BuildDiskInventory(IEnumerable<NvidiaComponentEntry> entries, string executable, string gameRoot)
    {
        var exeFolder = Path.GetDirectoryName(Path.GetFullPath(executable))!;
        return entries.Where(e => e.Status == "Found").Select(entry =>
        {
            var location = RuntimeDiskLocation.Unknown;
            try
            {
                var fullPath = Path.GetFullPath(entry.Path);
                // A conventional backup folder name does not authenticate the file's provenance.
                if (!entry.IsBackup && StreamlineStagingEvidenceService.IsStrictChild(gameRoot, fullPath))
                {
                    var directory = Path.GetDirectoryName(fullPath);
                    location = string.Equals(directory,Path.Combine(exeFolder,HostedStreamlineFolder),StringComparison.OrdinalIgnoreCase)
                        ? RuntimeDiskLocation.AddonHostedStreamline
                        : string.Equals(directory,exeFolder,StringComparison.OrdinalIgnoreCase)
                            ? RuntimeDiskLocation.BesideExecutable : RuntimeDiskLocation.GameSubfolder;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
            return new RuntimeDiskComponent(entry.Name, entry.Version, location, entry.IsBackup);
        }).ToArray();
    }

    internal const string ReShadeTemplate = "If you are reading this after launching the game at least once, it likely means ReShade was not loaded by the game.";
    internal const string LogLimits = "Logs are mutable diagnostic evidence. Old logs, capability support, accepted options, copied DLLs and driver overrides do not prove current MFG activity. NVIDIA App / NVPI profiles are not read or changed.";
    internal const string IntelReferenceDifference = "The installed Intel file differs from the reviewed package. This alone does not establish damage or incompatibility.";

    private const long MaxLogBytes=8*1024*1024;
    internal static RuntimeDiskComponent[] BackupInventory(IEnumerable<BackupTransactionInfo> transactions) =>
        transactions.Where(t => t.ManifestVerified).SelectMany(t => t.Files)
            .Where(f => f.OriginalBackupVerified)
            .Select(f => Path.GetFileName(f.RelativeTargetPath))
            .Where(n => NvidiaComponentScanner.KnownComponentNames.Contains(n, StringComparer.OrdinalIgnoreCase))
            .Select(n => new RuntimeDiskComponent(n, "", RuntimeDiskLocation.ConfirmedBackup)).ToArray();

    public async Task<RuntimeDiagnosticReport> InspectAsync(string executable,string gameRoot,DateTimeOffset? installedUtc=null,bool installationHashesVerified=false,CancellationToken token=default,bool configurationHashesVerified=false)
    {
        executable=Path.GetFullPath(executable);
        if(!File.Exists(executable) || !StreamlineStagingEvidenceService.IsStrictChild(gameRoot,executable)) throw new InvalidDataException("Select the current game's existing EXE.");
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(executable)!,executable);
        var logs=new List<RuntimeLogInput>();var warnings=new List<string>();
        var messages = new List<RuntimeDiagnosticMessage>();
        void Notice(string summary, string details, string? component = null, RuntimeMessageSeverity severity = RuntimeMessageSeverity.Information)
        {
            warnings.Add((component is null ? "" : component + ": ") + details);
            messages.Add(new(severity, summary, component, details));
        }
        bool x86=false;
        try{x86=GameKit.X86(executable);}
        catch(Exception ex)when(ex is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidDataException){ /* No architecture evidence */ }
        if(x86){
            var folder32=Path.GetDirectoryName(executable)!;
            var files=new[]{"vulkan-1.dll","d3d9.dll","dxgi.dll","d3d11.dll",Path.Combine(GameKit.Helper,"MFGUnlockHelper64.exe")}
                .Concat(HostedStreamlineInstaller.Files.Concat(new[]{"sl.dlss.dll","nvngx_dlss.dll"}).Distinct()
                    .Select(n=>Path.Combine(GameKit.Helper,HostedStreamlineInstaller.Folder,n)))
                .Where(n=>File.Exists(Path.Combine(folder32,n))).ToArray();
            if(files.Length>0)messages.Add(new(RuntimeMessageSeverity.Information,"On disk","x86",string.Join("\n",files)));
        }
        foreach(var folder in new[]{Path.GetDirectoryName(executable)!,Path.Combine(Path.GetDirectoryName(executable)!,"_storage_")})
        foreach(var name in new[]{"ReShade.log","MFGAdaUnlock-XeMFG.log","MFGUnlock-Core.log","MFGUnlock32.log","MFGUnlock-Helper64/MFGUnlock-Core.log"}) {
            if (name != "ReShade.log" && name != "MFGAdaUnlock-XeMFG.log" && !string.Equals(folder, Path.GetDirectoryName(executable), StringComparison.OrdinalIgnoreCase)) continue;
            token.ThrowIfCancellationRequested();var path=Path.Combine(folder,name);
            try {
                StreamlineStagingEvidenceService.EnsureNoReparsePoints(gameRoot,path);
                if(!File.Exists(path))continue;
                var before=new FileInfo(path);var stamp=before.LastWriteTimeUtc;var length=before.Length;
                if(length>MaxLogBytes){Notice("The log could not be read as a complete snapshot.", "Exceeds the 8 MiB limit.", name);continue;}
                using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,true);
                using var reader=new StreamReader(file,new UTF8Encoding(false,true),true);
                var builder=new StringBuilder();var buffer=new char[8192];int read;
                while((read=await reader.ReadAsync(buffer,token).ConfigureAwait(false))>0) {
                    if(builder.Length+read>MaxLogBytes)throw new InvalidDataException("Log grew beyond the read limit; no partial session interpreted.");
                    builder.Append(buffer,0,read);
                }
                var text=builder.ToString();
                before.Refresh();
                if(before.LastWriteTimeUtc!=stamp || before.Length!=length){Notice("The log could not be read as a complete snapshot.", "Changed while reading; refresh for a consistent snapshot.", name);continue;}
                if(text.Length>MaxLogBytes)throw new InvalidDataException("Log expanded beyond the read limit.");
                logs.Add(new(path,text,new DateTimeOffset(stamp,TimeSpan.Zero)));
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException) {Notice("The log could not be read as a complete snapshot.", ex.Message, name);}
        }
        var scan=await Task.Run(()=>new NvidiaComponentScanner().Scan(executable,gameRoot,token),token).ConfigureAwait(false);
        var version=FileVersionInfo.GetVersionInfo(executable).FileVersion??"";
        var process = FindProcess(executable);
        StandaloneFile[] standaloneFiles=[];
        var observedModules=new List<string>();
        try
        {
            standaloneFiles=StandalonePlan.FoundBeside(executable).ToArray();
            var candidates=standaloneFiles.Select(f=>f.Path)
                .Concat(scan.Entries.Where(e=>e.Status=="Found"&&!e.IsBackup&&IsComponentFile(e.Path)).Select(e=>e.Path));
            observedModules.AddRange(ObserveModules(executable,process,candidates));
            foreach (var standalone in standaloneFiles)
            {
                var loaded = observedModules.Contains(standalone.Path,StringComparer.OrdinalIgnoreCase);
                messages.Add(new(RuntimeMessageSeverity.Information,
                    loaded ? "Standalone module observed in the selected process. FG activity is not verified."
                        : "Standalone file found. Runtime loading is not verified.", Path.GetFileName(standalone.Path), standalone.Artifact.Version));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Notice("The file inventory may be incomplete.", ex.Message, "Standalone"); }
        var parsed=Analyze(executable,version,process,logs,DateTimeOffset.UtcNow,installedUtc,installationHashesVerified,configurationHashesVerified,
            standaloneFiles.Length>0, standaloneFiles.Length==1&&observedModules.Contains(standaloneFiles[0].Path,StringComparer.OrdinalIgnoreCase));
        var sessionEvidence=observedModules.Select(path=>"Current process module observed · "+Path.GetFileName(path)+"\n"+path)
            .Concat(parsed.Evidence).ToArray();
        var inventory=scan.Entries.ToList();
        try {
            foreach(var entry in InspectHostedStreamline(gameRoot,Path.GetDirectoryName(executable)!))
                if(!inventory.Any(existing=>existing.Status=="Found"&&string.Equals(existing.Path,entry.Path,StringComparison.OrdinalIgnoreCase)))
                    inventory.Add(entry);
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException) {
            Notice("The file inventory may be incomplete.",ex.Message,HostedStreamlineFolder,RuntimeMessageSeverity.Warning);
        }
        var found=inventory.Where(e=>e.Status=="Found" && !e.IsBackup).ToArray();
        const string warpName="nvngx_latewarp.dll";
        var warp=found.Where(e=>e.Name.Equals(warpName,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(warp.Length==0) messages.Add(new(RuntimeMessageSeverity.Information,"Optional Frame Warp runtime not detected.",warpName));
        foreach(var item in warp.Take(8))
        {
            token.ThrowIfCancellationRequested();
            var signature=NvidiaSdkManualManager.Inspect(item.Path,false).Signature;
            var loaded=observedModules.Contains(item.Path,StringComparer.OrdinalIgnoreCase);
            messages.Add(new(RuntimeMessageSeverity.Information,loaded ? "Frame Warp module observed. Activity unverified." : "Frame Warp file found. Loading unverified.",
                warpName,signature+"\n"+item.Path));
        }
        var dllCount=found.Count(e=>e.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
        var configEvidence=new List<string>();
        try {
            if (FindAddonCopies(gameRoot, executable).Count > 1)
                Notice(DuplicateAddonWarning, DuplicateAddonWarning, severity: RuntimeMessageSeverity.Warning);
            var addon=Path.Combine(Path.GetDirectoryName(executable)!,"renodx-mfgunlock.addon64");
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(gameRoot,addon);
            var addonIdentity=AddonTargetEvidence.Read(gameRoot,executable);
            var addonVersion=standaloneFiles.Length==0?addonIdentity.Version:"";
            if(standaloneFiles.Length==1&&!addonIdentity.Exists &&
                StandalonePlan.IsSlot(Path.GetFileName(standaloneFiles[0].Path)) &&
                !StandalonePlan.Conflicts(GameContext.Create(gameRoot,executable),standaloneFiles[0].Path).Any())
                addonVersion=standaloneFiles[0].Artifact.Version;
            if(MfgUnlockSettingsService.HasGenerationMethods(addonVersion)){
                var config=new MfgUnlockSettingsService(true).Load(Path.Combine(Path.GetDirectoryName(executable)!,"MFGAdaUnlock.ini"),gameRoot,addonVersion);
                configEvidence.Add(ConfigurationEvidence(config));
                var verifier=new IntelRuntimeService(Path.GetDirectoryName(executable)!);
                foreach(var asset in IntelRuntimeService.Assets.Where(a=>a.Version.Length>0)){
                    var path=Path.Combine(Path.GetDirectoryName(executable)!,asset.Name);
                    if (!File.Exists(path)) continue;
                    if (await InspectIntelReferenceAsync(verifier, path, asset, token).ConfigureAwait(false) is { } diagnostic)
                    {
                        messages.Add(diagnostic);
                        warnings.Add(asset.Name + ": " + diagnostic.Details);
                    }
                    else configEvidence.Add("Pinned Intel file SHA-256 verified (not loaded proof): "+asset.Name+" · "+asset.Version);
                }
            }
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidDataException){Notice("Could not verify the saved configuration.", ex.Message);}
        return parsed with {Statuses=new[]{"Runtime detected on disk: "+(dllCount==0?"no known DLLs found (not proof of a broken game).":$"{dllCount} non-backup DLLs; loaded copies unknown.")}.Concat(parsed.Statuses).Concat(configEvidence.Take(1)).ToArray(),
            Evidence=found.Select(e=>$"Disk · {e.Name} · {e.Version}\n{e.Path}\n{e.IntegritySummary}").Concat(sessionEvidence).Concat(configEvidence).Concat(scan.Inventory?.Files.Where(f=>IsComponentFile(f.Path)).Select(f=>string.Format(InventoryPresentation.Language.Culture,InventoryPresentation.Language.Lookup("Physical file: {0}"),f.RelativePath)+" · "+f.Version+"\n"+InventoryPresentation.Describe(f)+"\nSHA-256: "+(f.Sha256??"Unknown"))??[]).ToArray(),Warnings=warnings.Concat(scan.Warnings).Concat(parsed.Warnings).ToArray(),Logs=logs.AsReadOnly(),
            SessionEvidence=sessionEvidence,
            Inventory=scan.Inventory,
            DiskComponents=BuildDiskInventory(inventory, executable, gameRoot),
            Messages=messages.Concat(parsed.Messages).Concat(scan.Warnings.Select(detail => new RuntimeDiagnosticMessage(
                RuntimeMessageSeverity.Warning, "The file inventory may be incomplete.", Details: detail))).ToArray()};
    }
    internal static async Task<RuntimeDiagnosticMessage?> InspectIntelReferenceAsync(
        IntelRuntimeService verifier, string path, IntelRuntimeAsset asset, CancellationToken token)
    {
        try
        {
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(Path.GetFullPath(path))!, path);
            try
            {
                await verifier.VerifyFileAsync(path, asset, token).ConfigureAwait(false);
            }
            catch (InvalidDataException ex)
            {
                return new(RuntimeMessageSeverity.Information, IntelReferenceDifference, asset.Name, ex.Message);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or BadImageFormatException)
        {
            return new(RuntimeMessageSeverity.Information, "The Intel reference comparison could not be completed.", asset.Name, ex.Message);
        }
    }

    internal static string ConfigurationEvidence(MfgUnlockSettingsSnapshot snapshot)
    {
        if(!MfgUnlockSettingsService.HasGenerationMethods(snapshot.AddonVersion)||!snapshot.IsSupportedAddonVersion||snapshot.Settings.Any(s=>!s.IsValid))return "Generation configuration: Not verified";
        var selected=snapshot.Settings.Single(s=>s.Definition.Key=="Selected").EffectiveValue;
        return "Generation configuration: "+(selected=="XeMFG"?"Intel XeMFG (CUDA)":MfgUnlockSettingsService.XmxSelected(snapshot.Settings)?(MfgSettingsCapabilityCatalog.UsesXeMfgDlssGName(snapshot.AddonVersion)?"XeMFG DLSS-G":"XMX (experimental)"):"NVIDIA DLSS-G")+" · saved preference only; loaded runtime and generation activity are not verified.";
    }
    private static RuntimeProcessSnapshot FindProcess(string exe)
    {
        var matches=new List<(int Id,DateTimeOffset Started)>();bool unknown=false;
        foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) using(process) {
            try {if(string.Equals(Path.GetFullPath(process.MainModule!.FileName),exe,StringComparison.OrdinalIgnoreCase))matches.Add((process.Id,process.StartTime.ToUniversalTime()));}
            catch {unknown=true;}
        }
        return matches.Count==1 && !unknown?new(matches[0].Id,matches[0].Started,"Current process path/start verified"):
            new(null,null,unknown||matches.Count>1?"Process identity unavailable or ambiguous; current activity cannot be verified":"No matching game process; logs describe previous launches");
    }

    internal static bool IsComponentFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".dll" or ".addon64";

    private static IReadOnlyList<string> ObserveModules(string executable, RuntimeProcessSnapshot session, IEnumerable<string> modulePaths)
    {
        if (session.Id is not int id || session.StartedUtc is not DateTimeOffset started) return [];
        try
        {
            var candidates=modulePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            using var process = Process.GetProcessById(id);
            if(process.StartTime.ToUniversalTime()!=started.UtcDateTime ||
                !string.Equals(process.MainModule?.FileName,executable,StringComparison.OrdinalIgnoreCase)) return [];
            var matching=process.Modules.Cast<ProcessModule>().Select(m=>m.FileName)
                .Where(candidates.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return process.HasExited ? [] : matching;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return []; }
    }
    internal static RuntimeDiagnosticReport Analyze(string exe,string exeVersion,RuntimeProcessSnapshot process,IReadOnlyList<RuntimeLogInput> logs,DateTimeOffset now,DateTimeOffset? installedUtc=null,bool installationHashesVerified=false,bool configurationHashesVerified=false,
        bool standalonePresent=false,bool standaloneModuleObserved=false)
    {
        var evidence=new List<string>();var warnings=new List<string>();
        var messages = new List<RuntimeDiagnosticMessage>();
        void LogNotice(string details, RuntimeLogInput? log = null)
        {
            warnings.Add(details);
            messages.Add(new(RuntimeMessageSeverity.Information, "The log could not be read as a complete snapshot.",
                log is null ? null : Path.GetFileName(log.Path), details));
        }
        var matchingCurrentSession = false;
        var reshadeLogs = new List<RuntimeLogInput>();
        var standaloneLogs = new List<RuntimeLogInput>();
        bool dormantStandalone=false;
        var verifiedChange=installationHashesVerified||configurationHashesVerified;
        string loaded="Not confirmed for the current session",dynamic="Not verified",xemfg="Not verified",restart=installedUtc is not null && verifiedChange?"Verified file change; a later matching game session has not been confirmed":"Not confirmed (no verified pending file change)";
        var jsonSessions=new List<(RuntimeLogInput Log,JsonElement Header,JsonElement[] Events)>();
        foreach(var log in logs) {
            if(log.Text.Length>MaxLogBytes){LogNotice("Log exceeds parse limit: "+log.Path, log);continue;}
            if(Path.GetFileName(log.Path).Equals("MFGUnlock-Core.log",StringComparison.OrdinalIgnoreCase)&&
                Path.GetFileName(Path.GetDirectoryName(log.Path))!=GameKit.Helper){
                foreach(var marker in new[]{"SCENEFEED_CARD chain 0: api=d3d11","SCENEFEED_LIVE"}){
                    var line=log.Text.Split('\n').LastOrDefault(x=>x.Contains(marker,StringComparison.OrdinalIgnoreCase));
                    if(line!=null&&(marker!="SCENEFEED_LIVE"||line.Contains("bridge=1 d3d12=1")))
                        messages.Add(new(RuntimeMessageSeverity.Information,marker=="SCENEFEED_LIVE"?"Scene Feed log · D3D12 bridge":"Scene Feed log · D3D11 swap chain",Path.GetFileName(log.Path),line.Trim()[..Math.Min(256,line.Trim().Length)]));
                }
            }
            if(Path.GetFileName(log.Path).Equals("ReShade.log",StringComparison.OrdinalIgnoreCase)) { reshadeLogs.Add(log);continue; }
            if(Path.GetFileName(log.Path).Equals("MFGUnlock32.log",StringComparison.OrdinalIgnoreCase)||
                Path.GetFileName(Path.GetDirectoryName(log.Path))==GameKit.Helper){
                messages.Add(new(RuntimeMessageSeverity.Information,"Helper64 log found. Session and activation are unverified.",Path.GetFileName(log.Path),null));
                if(Path.GetFileName(log.Path).Equals("MFGUnlock32.log",StringComparison.OrdinalIgnoreCase)){
                    if(log.Text.Contains("no_folder")||log.Text.Contains("missing_"))
                        messages.Add(new(RuntimeMessageSeverity.Warning,"Check the Streamline files in the Helper64 folder.",Path.GetFileName(log.Path),null));
                    if(log.Text.Contains("the 64-bit helper ended before it was ready",StringComparison.OrdinalIgnoreCase))
                        messages.Add(new(RuntimeMessageSeverity.Warning,"Helper64 stopped early. Check AddFrameGeneration and Windows Protection history.",Path.GetFileName(log.Path),null));
                }
                continue;
            }
            if (Path.GetFileName(log.Path).Equals("MFGUnlock-Core.log", StringComparison.OrdinalIgnoreCase))
            {
                var lines = log.Text.Split('\n');
                var dormant = lines.LastOrDefault(line => line.Contains("mfgunlock standalone:", StringComparison.Ordinal) && line.Contains("dormant", StringComparison.OrdinalIgnoreCase));
                dormantStandalone |= dormant is not null;
                if(dormant is null && lines.Any(line=>line.Contains("Initializing crosire's ReShade version '",StringComparison.Ordinal)))
                    standaloneLogs.Add(log);
                // This text log has a thread id, not a verified process id or UTC start header.
                // Timestamp freshness alone cannot bind it to the selected process.
                messages.Add(new(RuntimeMessageSeverity.Information, dormant is null ? "Standalone log found. Session is unverified."
                    : "Standalone log reports dormant mode. Session is unverified.", "MFGUnlock-Core.log", dormant?.Trim()) { SourceLog = "MFGUnlock-Core.log" });
                continue;
            }
            if(!Path.GetFileName(log.Path).Equals("MFGAdaUnlock-XeMFG.log",StringComparison.OrdinalIgnoreCase))continue;
            var events=new List<JsonElement>();int malformed=0;
            foreach(var line in log.Text.Split('\n')) {
                if(string.IsNullOrWhiteSpace(line))continue;
                if(line.Length>131072){malformed++;continue;}
                try {using var json=JsonDocument.Parse(line,new(){MaxDepth=16});
                    if(json.RootElement.ValueKind!=JsonValueKind.Object || json.RootElement.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=json.RootElement.EnumerateObject().Count()){malformed++;continue;}
                    events.Add(json.RootElement.Clone());
                } catch(JsonException){malformed++;}
            }
            if(malformed>0)LogNotice($"{log.Path}: {malformed} malformed/oversized record(s); current activity is not verified from an incomplete log.", log);
            var last=events.FindLastIndex(e=>Str(e,"event")=="native_session");
            if(last<0){LogNotice(log.Path+": no native_session header; events cannot be attributed to a launch.", log);continue;}
            var end=last;
            for(int history=0;history<3&&end>0;history++) {
                var start=events.FindLastIndex(end-1,e=>Str(e,"event")=="native_session");
                if(start<0)break;
                var earlier=events[start];
                var earlierPid=Number(earlier,"pid");
                if(earlierPid>0 && Str(earlier,"executable").Equals(Path.GetFileName(exe),StringComparison.OrdinalIgnoreCase) &&
                   MfgSettingsCapabilityCatalog.Find(Str(earlier,"addon")) is {NativeLog:true} &&
                   DateTimeOffset.TryParseExact(Str(earlier,"utc"),"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture,
                       DateTimeStyles.AssumeUniversal,out var earlierTime))
                    AddIntelFileMessages(log,events.Skip(start+1).Take(end-start-1).Where(e=>Number(e,"pid")==earlierPid),earlier,earlierTime,false);
                end=start;
            }
            var header=events[last];
            if(!Str(header,"executable").Equals(Path.GetFileName(exe),StringComparison.OrdinalIgnoreCase)) {LogNotice(log.Path+": last session belongs to a different EXE; earlier sessions are not substituted.", log);continue;}
            var slice=events.Skip(last+1).Where(e=>Number(e,"pid")==Number(header,"pid")).ToArray();
            // A malformed log remains useful for historical evidence, never current-active authorization.
            if(malformed>0)header=JsonSerializer.SerializeToElement(new{ @event="native_session",executable=Str(header,"executable"),executable_version=Str(header,"executable_version"),utc=Str(header,"utc"),pid=0,tick=Number(header,"tick")});
            jsonSessions.Add((log,header,slice));
        }
        if (jsonSessions.Count > 1)
        {
            const string multiple = "Multiple addon log locations found; current-active classification is withheld.";
            warnings.Add(multiple);
            messages.Add(new(RuntimeMessageSeverity.Warning, multiple, "Intel XeMFG"));
        }
        foreach(var session in jsonSessions) {
            var h=session.Header;var pid=Number(h,"pid");var tick=Number(h,"tick");
            if(!DateTimeOffset.TryParseExact(Str(h,"utc"),"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var started)
                || started>now.AddSeconds(5) || session.Log.LastWriteUtc<started.AddSeconds(-5) || pid<=0 || tick<0) {LogNotice(session.Log.Path+": inconsistent/missing session identity or UTC; Not verified.", session.Log);continue;}
            var versionMatch=BuiltInGameCompatibilityProfileCatalog.NormalizeVersion(Str(h,"executable_version"))==BuiltInGameCompatibilityProfileCatalog.NormalizeVersion(exeVersion) && !string.IsNullOrWhiteSpace(exeVersion);
            // 1.7.0 native_session/native_modules fields reviewed at upstream 7fa2e69.
            // This only recognizes the log schema; Vulkan/Reflex capability is not inferred.
            var knownSchema=MfgSettingsCapabilityCatalog.Find(Str(h,"addon")) is {NativeLog:true};
            var current=jsonSessions.Count==1 && knownSchema && process.Id==pid && process.StartedUtc is {} launch && started>=launch.AddSeconds(-2) && started<=launch.AddMinutes(5) && versionMatch;
            if((standalonePresent||standaloneLogs.Count>0||dormantStandalone)&&(!standaloneModuleObserved||dormantStandalone))current=false;
            if(installedUtc is {} newer && started<=newer)current=false; // old session cannot validate newly installed bytes
            evidence.Add($"{(current?"Current process session matched":"Previous / unverified session")} · {started:O} · PID {pid}\n{session.Log.Path}\nEXE version {Str(h,"executable_version")} · addon {Str(h,"addon")}\n{process.Description}");
            bool mapped=false;JsonElement? output=null;bool failure=false;var handles=new HashSet<long>();
            foreach(var item in session.Events) {
                var itemTick=Number(item,"tick");
                if(itemTick<tick || (double)itemTick-tick>(now-started).TotalMilliseconds+5000) {LogNotice("Inconsistent tick ignored; current activity withheld.", session.Log);current=false;continue;}
                var name=Str(item,"event");
                if(name=="native_modules" && item.TryGetProperty("modules",out var modules) && modules.ValueKind==JsonValueKind.Array) {
                    foreach(var module in modules.EnumerateArray()) if(Str(module,"name") is var moduleName && NvidiaComponentScanner.KnownComponentNames.Contains(moduleName,StringComparer.OrdinalIgnoreCase)) {
                        var version=Str(module,"version");
                        if(version.Equals("not_mapped",StringComparison.OrdinalIgnoreCase))continue;
                        evidence.Add("Mapped module reported · "+moduleName+" · "+version);
                        if(moduleName.Equals("libxess_fg.dll",StringComparison.OrdinalIgnoreCase)||moduleName.Equals("sl.interposer.dll",StringComparison.OrdinalIgnoreCase))mapped=true;
                    }
                }
                if(name=="native_streamline_version") {
                    foreach(var field in item.EnumerateObject().Where(p=>p.Name=="interposer" || p.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))) {
                        if(field.Value.ValueKind!=JsonValueKind.String)continue;var v=field.Value.GetString()!;
                        if(v.Equals("not_mapped",StringComparison.OrdinalIgnoreCase))continue;
                        evidence.Add("Mapped version reported · "+field.Name+" · "+v);
                        if(Regex.IsMatch(v,@"^\d+\.\d+\.\d+"))mapped=true;
                    }
                }
                if(name=="output_status") {output=item;handles.Add(Number(item,"handle"));}
                if(name is "startup_rejected" or "port_rejected" or "native_swapchain_init_failed" or "native_factory_hook_failure" || name=="runtime_call" && Bool(item,"failed")) {
                    failure=true;evidence.Add("Error reported · "+item.GetRawText());
                    var summary = name == "native_factory_hook_failure" ? FactoryHookWarning : "The recorded session reported an Intel XeMFG runtime failure.";
                    if (name == "native_factory_hook_failure" && !warnings.Contains(FactoryHookWarning)) warnings.Add(FactoryHookWarning);
                    if (!messages.Any(message => message.Summary == summary))
                        messages.Add(new(RuntimeMessageSeverity.Error, summary, "Intel XeMFG", item.GetRawText()));
                }
                if(name=="native_frame_admission" && !string.IsNullOrWhiteSpace(Str(item,"blocker")) && Str(item,"blocker")!="ready")evidence.Add("Input / display blocker · "+Str(item,"blocker"));
                if(name=="runtime_selection")evidence.Add(DescribeIntelSelection(item));
            }
            matchingCurrentSession |= current;
            if(MfgSettingsCapabilityCatalog.Find(Str(h,"addon")) is {NativeLog:true})
                AddIntelFileMessages(session.Log,session.Events,h,started,current);
            if(installedUtc is {} install && verifiedChange && current && started>install)restart="Restart observed: matching process session began after installation";
            if(mapped)loaded=current?"Module mapping reported by a matching current addon session (snapshot, not live instrumentation)":"Not verified for current launch; mapped versions reported in previous session";
            if(output is {} status) {
                var sample=started.AddMilliseconds(Number(status,"tick")-tick);
                var enabled=Number(status,"enabled")==1;var frames=Number(status,"frames_presented");
                evidence.Add($"XeMFG SDK output at {sample:O} · enabled={Number(status,"enabled")} · frames_presented={frames} · interpolation_result={Number(status,"interpolation_result")} · tensor_launches={Number(status,"tensor_launches")}");
                xemfg=enabled?"Enabled reported in recorded session; active Not verified":"Disabled reported in recorded session; active Not verified";
                if(current && mapped && handles.Count==1 && Number(status,"handle")>0 && enabled && frames>1 && Number(status,"interpolation_result")==0 && Number(status,"tensor_launches")>0
                    && now-sample<=TimeSpan.FromSeconds(15) && sample<=now.AddSeconds(2) && !failure)
                    xemfg="Active reported by a fresh matching XeMFG SDK output sample (not a monitor/FPS measurement)";
                else if(failure)xemfg="Error reported; active Not verified";
            } else if(failure)xemfg="Error / unsupported initialization reported; active Not verified";
        }
        // An earlier rejected launch remains useful even when the latest launch selected the pair.
        // Historical records never affect the latest session's loaded/active judgments.
        void AddIntelFileMessages(RuntimeLogInput log,IEnumerable<JsonElement> events,JsonElement header,DateTimeOffset started,bool current)
        {
            var tick=Number(header,"tick");
            if(tick<0 || started>now.AddSeconds(5) || log.LastWriteUtc<started.AddSeconds(-5))return;
            var missing=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
            var rejected=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in events) {
                var elapsed=(double)Number(item,"tick")-tick;
                if(elapsed<0 || elapsed>(now-started).TotalMilliseconds+5000)continue;
                if(Str(item,"event")=="runtime_files")
                    foreach(var dll in IntelRuntimeService.Assets.Take(2))
                        if(item.TryGetProperty(dll.Name,out var file)&&file.ValueKind==JsonValueKind.Object&&Str(file,"state")=="missing")
                            missing[dll.Name]=item;
                if(Str(item,"event")=="startup_rejected")
                    foreach(var dll in IntelRuntimeService.Assets.Take(2))
                        if(Str(item,"reason")=="missing_Intel_runtime:"+dll.Name) {
                            missing[dll.Name]=item;
                            rejected.Add(dll.Name);
                        }
                if(Str(item,"event")=="native_bridge" && Str(item,"detail") is {Length:>0} detail && current)
                    evidence.Add("Native bridge · "+detail);
            }
            foreach(var pair in missing) {
                var recorded=started.AddMilliseconds((double)Number(pair.Value,"tick")-tick);
                if(messages.Any(m=>m.SourceLog==Path.GetFileName(log.Path)&&m.Component==pair.Key&&m.RecordedUtc==recorded))continue;
                var failed=rejected.Contains(pair.Key);
                messages.Add(new(current?RuntimeMessageSeverity.Error:RuntimeMessageSeverity.Information,failed
                    ?"XeMFG could not start because this DLL was missing in the recorded session."
                    :"The addon reported this DLL missing in the recorded session.",pair.Key,pair.Value.GetRawText()){
                    SourceLog=Path.GetFileName(log.Path),RecordedUtc=recorded,CurrentSession=current,IntelSetupRelevant=true
                });
            }
        }
        if(logs.Count==0)warnings.Add("No supported logs found beside the EXE or in _storage_. Start the game yourself only when ready, then refresh; this tool never launches it.");
        if (logs.Count == 0)
            messages.Add(new(RuntimeMessageSeverity.Information, "No supported runtime logs were found."));
        else if (reshadeLogs.Count == 0 && !standalonePresent && standaloneLogs.Count==0 && !dormantStandalone)
            messages.Add(new(RuntimeMessageSeverity.Information, "No ReShade log was found.", "ReShade"));
        foreach (var log in reshadeLogs)
            ParseReShade(log, exe, process, matchingCurrentSession, evidence, warnings, messages, ref dynamic);
        foreach (var log in standaloneLogs)
        {
            var recordedDynamic="Not verified";
            ParseReShade(log, exe, process, false, evidence, warnings, messages, ref recordedDynamic, standalone:true);
        }
        if(standaloneModuleObserved)loaded="Standalone module observed in the selected process. FG activity is not verified.";
        warnings.Add(LogLimits);
        return new(new[]{"DLL installed: "+(installationHashesVerified?"verified against an authenticated current installation transaction":"Not verified by an installation transaction; use the disk inventory"),
            "Loaded modules: "+loaded,"NVIDIA Dynamic MFG: "+dynamic+"; active Not verified (no unambiguous mode-specific presentation evidence)","Intel XeMFG: "+xemfg,"XMX: Not verified; configuration, hook and execute records do not prove current activity.","Restart: "+restart},evidence,warnings) { Messages = messages.ToArray() };
    }
    internal static string DescribeIntelSelection(JsonElement item)
    {
        var names=new List<string>(2);
        if(Path.GetFileName(Str(item,"provider_path")).Equals("libxess_fg.dll",StringComparison.OrdinalIgnoreCase))
            names.Add("libxess_fg.dll");
        if(Path.GetFileName(Str(item,"xell_path")).Equals("libxell.dll",StringComparison.OrdinalIgnoreCase))
            names.Add("libxell.dll");
        return "Runtime selected (not loaded proof)"+(names.Count==0?"":" · "+string.Join(" / ",names))+"\n"+item.GetRawText();
    }
    private static void ParseReShade(RuntimeLogInput log, string exe, RuntimeProcessSnapshot process, bool matchingCurrentSession,
        List<string> evidence, List<string> warnings, List<RuntimeDiagnosticMessage> messages, ref string dynamic, bool standalone=false)
    {
        var lines=log.Text.Split('\n');var header=Array.FindLastIndex(lines,l=>l.Contains("Initializing crosire's ReShade version '",StringComparison.Ordinal));
        if (header < 0)
        {
            var template = lines.Any(line => line.Trim().Equals(ReShadeTemplate, StringComparison.Ordinal));
            var summary = template
                ? "ReShade initialization is unconfirmed. The log contains the installer template. This is normal before the first launch."
                : "The ReShade log is empty or lacks a usable initialization record.";
            messages.Add(new(RuntimeMessageSeverity.Information, summary, "ReShade"));
            if (matchingCurrentSession && process.StartedUtc > log.LastWriteUtc)
                messages.Add(new(RuntimeMessageSeverity.Warning, "A newer game session was detected without a matching ReShade initialization record.", "ReShade"));
            return;
        }
        var path=Regex.Match(lines[header],@" into '([^']+)' \(0x[0-9A-Fa-f]+\)");
        if (!path.Success || !path.Groups[1].Value.Equals(exe, StringComparison.OrdinalIgnoreCase))
        {
            if(!standalone)messages.Add(new(RuntimeMessageSeverity.Information, "The ReShade log could not be matched to the selected game.", "ReShade", lines[header].Trim()));
            return;
        }
        var initAborted = lines.Skip(header + 1).TakeWhile(line => !line.Contains("| INFO  | Exiting ...", StringComparison.Ordinal))
            .FirstOrDefault(line => line.Contains("Another ReShade instance was already loaded from '", StringComparison.Ordinal) &&
                line.TrimEnd().EndsWith("! Aborting initialization ...", StringComparison.Ordinal));
        if (!standalone && initAborted is not null)
            messages.Add(new(RuntimeMessageSeverity.Error, "ReShade aborted initialization in the recorded session because another instance was loaded.", "ReShade", initAborted.Trim()));
        else if(!standalone)
            messages.Add(new(RuntimeMessageSeverity.Information,
                process.StartedUtc > log.LastWriteUtc
                    ? "ReShade initialization was recorded before the current game session."
                    : "ReShade initialization was recorded. Current activity is unconfirmed.",
                "ReShade", lines[header].Trim()));
        evidence.Add((standalone?"Standalone log found. Session is unverified.":"ReShade recorded session (clock-only timestamps; current-process identity not proven)")+
            "\n"+log.Path+"\n"+lines[header].Trim());
        if (initAborted is not null) return;
        var session = lines.Skip(header + 1).TakeWhile(line =>
            !line.TrimEnd().EndsWith("| Exiting ...", StringComparison.Ordinal)).ToArray();
        var providerConfirmed = session.Any(line => line.Contains("verified mapped DLSS-G provider candidate version", StringComparison.Ordinal));
        var refusedCandidates = new HashSet<string>(StringComparer.Ordinal);
        foreach(var line in session) {
            if(!line.Contains("mfgunlock:",StringComparison.OrdinalIgnoreCase))continue;
            if (line.Contains("ADDON.LoadFromDllMain", StringComparison.OrdinalIgnoreCase))
            {
                if (!warnings.Contains(EarlyLoadWarning))
                {
                    warnings.Add(EarlyLoadWarning);
                    messages.Add(new(RuntimeMessageSeverity.Warning, EarlyLoadWarning, "MFG Unlock", line.Trim()));
                }
                evidence.Add(line.Trim());
            }
            if (line.Contains("mfgunlock: architecture gate refused", StringComparison.Ordinal))
            {
                if (!warnings.Contains(ProviderGateWarning)) warnings.Add(ProviderGateWarning);
                if (refusedCandidates.Count < 12 && refusedCandidates.Add(line.Trim()))
                    messages.Add(new(providerConfirmed ? RuntimeMessageSeverity.Information : RuntimeMessageSeverity.Warning,
                        ProviderGateWarning, "NVIDIA Dynamic MFG", line.Trim()));
                evidence.Add(line.Trim());
            }
            if(line.Contains("mfgunlock: Streamline host:",StringComparison.OrdinalIgnoreCase)
                ||line.Contains("mfgunlock: sl_vulkan",StringComparison.OrdinalIgnoreCase)
                ||line.Contains("mfgunlock: XeMFG DLSS-G",StringComparison.OrdinalIgnoreCase))
                evidence.Add(line.Trim());
            if(line.Contains("mfgunlock: xmx ",StringComparison.Ordinal))evidence.Add("Recorded XMX evidence (not current activity proof) · "+line.Trim());
            if(line.Contains("verified mapped DLSS-G provider candidate version",StringComparison.Ordinal)||line.Contains("observed Streamline DLSS-G wrapper version",StringComparison.Ordinal))evidence.Add(line.Trim());
            if(line.Contains("mfgunlock: NVIDIA Dynamic MFG accepted (target ",StringComparison.Ordinal)||line.Contains("mfgunlock: Dynamic MFG accepted on the bounded retry",StringComparison.Ordinal)
                ||line.Contains("mfgunlock: Dynamic MFG accepted after UI recomposition was removed",StringComparison.Ordinal)||line.Contains("mfgunlock: Dynamic MFG with UI Composition was accepted",StringComparison.Ordinal)) {dynamic="Enabled / accepted in recorded ReShade session";evidence.Add(line.Trim());}
            if(line.Contains("Dynamic MFG was rejected",StringComparison.Ordinal)||line.Contains("Dynamic MFG unsupported",StringComparison.Ordinal)||line.Contains("Dynamic MFG is blocked",StringComparison.Ordinal)) {dynamic="Error / unsupported reported in recorded ReShade session";evidence.Add(line.Trim());}
            if(line.Contains("| ERROR",StringComparison.Ordinal)||line.Contains("mfgunlock: Dynamic MFG was not submitted",StringComparison.Ordinal))evidence.Add(line.Trim());
        }
    }
    private static string Str(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
    private static long Number(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object && e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetInt64(out var n)?n:long.MinValue;
    private static bool Bool(JsonElement e,string key)=>e.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.True;
}
