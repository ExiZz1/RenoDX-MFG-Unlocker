using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    internal const string FrameGenerationBackendError="Add Frame Generation requires the saved DLSS-G or XeMFG DLSS-G backend.";
    private async Task ConfigureAddFrameGeneration(bool hosted,IntelIntegration api,VerifiedStreamlineStage? stage,VerifiedDlssGProvider? provider,string requested)
    {
        if(AnyFileOperationBusy||!HasCurrentExecutable()||!await ResolveFrameGenerationDraftAsync())return;
        var root=selectedGameRoot!;
        var exe=selectedExe!;
        var parent=Path.GetDirectoryName(exe)!;
        var addon=Path.Combine(parent,HostedStreamlineInstaller.AddonName);
        var config=Path.Combine(parent,"MFGAdaUnlock.ini");
        var contract=ReviewedFrameGenerationContract(selectedAddonEvidence?.Version);
        var service=MfgUnlockSettingsService.ForReviewedAddFrameGeneration(contract);
        var backup=CreateBackupService(root);
        var installer=new HostedStreamlineInstaller(streamlineDownloads.DownloadsDirectory,streamlineDownloads.StagingDirectory,
            backup,p=>IsSelectedGameProcessRunning(p,out _),contract:contract);
        wizardOperationBusy=true;
        try {
            string? addonVersion=null;
            string ReadAddonHash()
            {
                if (StandalonePlan.FoundBeside(exe).Any()) throw new InvalidDataException("Standalone settings are read-only. ReShade.ini belongs to the separate ReShade host.");
                RuntimeTargetPolicy.Validate(root,exe,parent,false);
                if(hosted&&requested=="1")LegacyHostedApplicationScope.Validate(AddonTargetEvidence.Read(root,exe),contract);
                StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,addon);
                var currentVersion=File.Exists(addon)?FileVersionInfo.GetVersionInfo(addon).FileVersion:null;
                if(IsSelectedGameProcessRunning(exe,out _) || !File.Exists(addon)
                    || !HostedStreamlineInstaller.ReviewedAddon(currentVersion,contract)
                    || Directory.EnumerateFiles(parent,"*mfgunlock*.addon64").Count()!=1)
                    throw new InvalidDataException("Verify the official addon source contract for this installed version before continuing.");
                if(addonVersion is not null && currentVersion!=addonVersion)
                    throw new InvalidDataException("The addon changed after Preview.");
                addonVersion=currentVersion;
                using var input=File.OpenRead(addon);
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));
            }
            var addonHash=await Task.Run(ReadAddonHash);
            var snapshot=await Task.Run(()=>service.Load(config,root,addonVersion!));
            var setting=snapshot.Settings.Single(s=>s.Definition.Key=="AddFrameGeneration");
            if(!setting.IsValid || requested is not ("0" or "1") || requested==setting.EffectiveValue)
                throw new InvalidDataException("The saved frame generation preference changed. Review it again.");
            var proposed=requested;
            EnsureFrameGenerationConfiguration(snapshot,proposed,hosted,api);
            var language=LocalizedPresentation.Language;
            var instruction=proposed=="0"?"Disable Add Frame Generation?":
                hosted?"Enable Add Frame Generation for the documented hosted route and the confirmed graphics API?"
                :"Enable Add Frame Generation for game-owned Streamline? Confirm D3D12, early ReShade loading, enabled DLSS Super Resolution, Reflex, depth, motion vectors, camera data and no native frame generation.";
            if(!ShowThemeConfirmation("Configure Add Frame Generation separately",language.Lookup(instruction)+"\n\n[DLSSG] AddFrameGeneration = "+proposed))return;
            StreamlineComponentPlan? ready=null;
            if(proposed=="1"){
                if(hosted){
                    if(stage is null)throw new InvalidDataException("Verify the hosted package in Preview before enabling frame generation.");
                    ready=await installer.PreviewAsync(stage,provider,root,exe,api,true);
                    if(ready.Entries.Any(r=>r.Action!="No change"))
                        throw new InvalidDataException("Verify the hosted package in Preview before enabling frame generation.");
                } else await Task.Run(()=>VerifyGameOwnedInputs(root,parent));
            }
            if(selectedGameRoot!=root||selectedExe!=exe)throw new InvalidDataException("The selected game changed. Open a fresh Preview.");
            var change=service.PrepareTransaction(snapshot,new Dictionary<string,string>{{"AddFrameGeneration",proposed}},
                ()=>!IsSelectedGameProcessRunning(exe,out _));
            var transaction=await backup.ExecuteGuardedAsync(root,[change],_=>{
                if(ReadAddonHash()!=addonHash)throw new InvalidDataException("The addon changed after Preview.");
                if(proposed!="1")return;
                if(!hosted){VerifyGameOwnedInputs(root,parent);return;}
                var interposer=Path.Combine(parent,"sl.interposer.dll");
                StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,interposer);
                if(File.Exists(interposer))throw new InvalidDataException("Game-owned Streamline detected; hosted setup is blocked.");
                foreach(var row in ready!.Entries) {
                    StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,row.TargetPath);
                    using var input=File.OpenRead(row.TargetPath);
                    if(!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).Equals(row.Sha256,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Verify the hosted package in Preview before enabling frame generation.");
                }
            },null,CancellationToken.None);
            var game=(GamesCombo.SelectedItem as Game)?.Name??Path.GetFileName(root);
            if(!RecordMfgHistory(exe,game,transaction.TransactionId,[FrameGenerationHistoryChange(setting,proposed)]))
                Log("Settings were saved, but the settings history could not be written.");
            ShowThemeDialog("Configure Add Frame Generation separately",language.Lookup("Preference saved. Restart the game. Frame generation activity is unverified."));
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or BadImageFormatException) {
            ShowThemeDialog("Configure Add Frame Generation separately",ExplainRuntimeError(ex.Message),true);
        } finally {wizardOperationBusy=false;}
    }

    internal static MfgHistoryChange FrameGenerationHistoryChange(MfgUnlockSettingState setting,string proposed)=>
        new(new MfgProfileValue("MFGAdaUnlock.ini","DLSSG",setting.Definition.Key,proposed).Caption,
            setting.EffectiveValue,proposed);

    internal static void EnsureFrameGenerationConfiguration(MfgUnlockSettingsSnapshot snapshot,string value,bool hosted,IntelIntegration api)
    {
        if(!HostedStreamlineInstaller.ReviewedAddon(snapshot.AddonVersion,snapshot.FrameGenerationContract))
            throw new InvalidDataException("Only the reviewed Add Frame Generation setting can be written in this workflow.");
        if(snapshot.UnknownSettings.Any(s=>s.Section.Equals("DLSSG",StringComparison.OrdinalIgnoreCase)
            && (s.Key.Equals("ForceFrameGeneration",StringComparison.OrdinalIgnoreCase)||s.Key.Equals("HostStreamline",StringComparison.OrdinalIgnoreCase))
            && s.RawValue.Trim()!="0"))
            throw new InvalidDataException("The legacy frame generation switches need migration in the original addon panel first.");
        if(value!="1")return;
        if(snapshot.Settings.Single(s=>s.Definition.Key=="Selected").EffectiveValue!="DLSSG")
            throw new InvalidDataException(FrameGenerationBackendError);
        if(hosted&&api==IntelIntegration.VulkanExperimental&&snapshot.UnknownSettings.Any(s=>s.Section.Equals("DLSSG",StringComparison.OrdinalIgnoreCase)
            && s.Key.Equals("HostVulkan",StringComparison.OrdinalIgnoreCase)&&s.RawValue.Trim()!="1"))
            throw new InvalidDataException("The hosted Vulkan route is disabled or its saved value is invalid.");
    }

    internal static void VerifyGameOwnedInputs(string root,string folder)
    {
        foreach(var name in new[]{"sl.interposer.dll","sl.common.dll","sl.reflex.dll","sl.dlss.dll","nvngx_dlss.dll"}) {
            var path=Path.Combine(folder,name);
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,path);
            if(!File.Exists(path))throw new FileNotFoundException("Game-owned setup needs an existing Streamline and DLSS Super Resolution / Reflex integration beside the EXE.");
            using var input=File.OpenRead(path);
            HostedStreamlineInstaller.CheckNativeDll(input);
        }
        var reshade=Path.Combine(folder,"ReShade.ini");
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,reshade);
        if(!File.Exists(reshade)||new FileInfo(reshade).Length>1024*1024)
            throw new InvalidDataException("Verify early addon loading in ReShade.ini before enabling the game-owned route.");
        var blocks=Regex.Split(File.ReadAllText(reshade),@"(?m)^\s*(?=\[)");
        var early=blocks.Where(s=>Regex.IsMatch(s,@"^\[ADDON\]\s*\r?\n",RegexOptions.IgnoreCase))
            .SelectMany(s=>Regex.Matches(s,@"(?im)^\s*LoadFromDllMain\s*=\s*(?<value>[^\r\n]+)"))
            .ToArray();
        if(early.Length!=1 || !early[0].Groups["value"].Value.Split(',').Any(v=>v.Trim().Equals(HostedStreamlineInstaller.AddonName,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Verify early addon loading in ReShade.ini before enabling the game-owned route.");
    }
}
