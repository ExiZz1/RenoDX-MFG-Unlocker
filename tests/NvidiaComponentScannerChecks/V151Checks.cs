using System.IO;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class V151Checks
{
    private static string Root=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../.."));
    private static UpstreamSourceSnapshot Source(string version="1.10.0")
    {
        var root=Path.Combine(Root,"tests/NvidiaComponentScannerChecks/Fixtures/UpstreamDiscovery",version);
        var files=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Where(p=>Path.GetExtension(p) is ".hpp" or ".inl")
            .ToDictionary(p=>MfgUpstreamSettingsAnalyzer.Prefix+Path.GetRelativePath(root,p).Replace('\\','/'),File.ReadAllText);
        return new(version,version=="1.10.0"?"c25358c1c3fc2486bdce2508d2f74f897897106f":"d81220de8bf4f237fe81517f10b21b546f0a64f2",files);
    }
    internal static IEnumerable<(string Name,Action Run)> All()
    {
        yield return ("v151 exact 1.9 and 1.10 source fixtures parse both contracts",RealSources);
        yield return ("v151 future localized declaration and same write metadata need per-release approval",Future);
        yield return ("v151 missing strings, duplicate rows, unknown mode and incomplete syntax block approvals",FailClosed);
        yield return ("v151 1.10 retirement preserves old INI and blocks direct edits",Retired);
        yield return ("v151 hosted DLL inventory and recorded host messages grant no live status",Diagnostics);
        yield return ("v151 status, contextual findings and version-aware naming are localized",Status);
    }
    private static void Check(bool result,string reason){if(!result)throw new InvalidOperationException(reason);}
    private static void RealSources()
    {
        var older=MfgUpstreamSettingsAnalyzer.Analyze(Source("1.9.0"));
        var modern=MfgUpstreamSettingsAnalyzer.Analyze(Source());
        Check(older.CanReview&&older.DeclarationCount==32&&older.ParsedCount==32,"Legacy fixture changed");
        Check(modern.CanReview&&modern.UsesLocalizedContract&&modern.DeclarationCount==43&&modern.ParsedCount==43,"Localized fixture parse incomplete");
        Check(!modern.CanApplyCachedApproval,"v1.5.0 cache was automatically given newly recognized write permissions");
        var approved=MfgUpstreamSettingsAnalyzer.Analyze(Source() with {ApprovalContract=1});
        Check(approved.CanApplyCachedApproval,"New reviewed contract did not activate");
        Check(modern.Findings.Single(f=>f.Key=="AddFrameGeneration").Definition is null,"Route received write authority");
        Check(modern.Findings.Single(f=>f.Key=="XmxSaveVram") is {Definition:null,DeclaredMetadata.Default:"1"},"Contextual scalar received write authority");
        Check(modern.Editable.Single(f=>f.Key=="StreamlineLog").Definition?.Values?.SequenceEqual(["0","1","2","3"])==true,"Lost enum modes");
        Check(modern.Editable.Single(f=>f.Key=="GenericGate").Label=="Generic provider gate","Str was not resolved");
        var review=MfgUpstreamApprovalReview.Compare(modern,MfgDynamicSettingsCatalog.ReviewedFallback(),Source("1.9.0"));
        Check(review.Single(r=>r.Finding.Key=="GenericGate").Kind==MfgUpstreamApprovalReview.Unchanged,"Localization alone changed GenericGate");
        Check(!modern.CanRequestApproval(0),"Empty review could be approved");
    }
    private static UpstreamSourceSnapshot Change(UpstreamSourceSnapshot source,string path,Func<string,string> modify)
    {
        var copy=new Dictionary<string,string>(source.Files);
        copy[path]=modify(copy[path]);return source with {Files=copy};
    }
    private const string Header=MfgUpstreamSettingsAnalyzer.OptionPath;
    private const string Group="inline constexpr Option kDiagnostics[]{";
    private const string FutureRow="{L\"Diagnostics\",L\"FutureBudget\",Str::kFutureLabel_x,Str::kFutureHelp_y,L\"4\",MFGUNLOCK_NUMBER(0,80)},";
    private static void Future()
    {
        var future=Source() with {Tag="1.11.0"};
        future=Change(future,Header,s=>s.Replace(Group,Group+"\n"+FutureRow));
        future=Change(future,UpstreamPanelStrings.KeysPath,s=>s.Replace("  kCount","  kFutureLabel_x,\n  kFutureHelp_y,\n  kCount"));
        future=Change(future,UpstreamPanelStrings.EnglishPath,s=>s+"\n/* kFutureLabel_x */ \"Future name\",\n/* kFutureHelp_y */ \"Reviewed test text.\",\n");
        var baseline=MfgDynamicSettingsCatalog.ReviewedFallback();
        var good=MfgUpstreamSettingsAnalyzer.Analyze(future);
        Check(good.Editable.Single(f=>f.Key=="FutureBudget").Definition is {Type:"Integer",Default:"4",Minimum:0,Maximum:80},"Future numeric declaration missed");
        var next=Change(future with{Tag="1.12.0"},UpstreamPanelStrings.EnglishPath,s=>s.Replace("Future name","New display name"));
        Check(MfgUpstreamApprovalReview.Compare(MfgUpstreamSettingsAnalyzer.Analyze(next),baseline,future).Single(i=>i.Finding.Key=="FutureBudget").Kind==MfgUpstreamApprovalReview.Unchanged,"Display text changed write identity");
        var changed=Change(next,Header,s=>s.Replace(FutureRow,FutureRow.Replace("(0,80)","(0,90)")));
        Check(MfgUpstreamApprovalReview.Compare(MfgUpstreamSettingsAnalyzer.Analyze(changed),baseline,future).Single(i=>i.Finding.Key=="FutureBudget").Kind==MfgUpstreamApprovalReview.Changed,"Range change was approved by equality");
        var granted=baseline.WithUpstream(good);
        Check(!new MfgUnlockSettingsService(true,granted).DefinitionsFor("1.12.0").Any(d=>d.Key=="FutureBudget"),"Authority leaked to next release");
    }
    private static void FailClosed()
    {
        var input=Source();
        var copy=new Dictionary<string,string>(input.Files);
        copy.Remove(UpstreamPanelStrings.EnglishPath);
        var absent=MfgUpstreamSettingsAnalyzer.Analyze(input with {Files=copy});
        Check(absent.Status==UpstreamAnalysisStatus.Unsupported&&absent.DeclarationCount==43&&absent.ParsedCount==0,"Absent table looked like successful empty result");
        var guesses=new[]{
            Change(input,Header,s=>s.Replace("Str::kCrashRecord_b1c1","Str::kMissing")),
            Change(input,Header,s=>s.Replace(Group,Group+ "\n"+s.Split('\n').First(l=>l.Contains("L\"CrashDump\"")))),
            Change(input,Header,s=>s.Replace("MFGUNLOCK_NUMBER(100,600000)","DYNAMIC_NUMBER(100,600000)")),
            Change(input,Header,s=>s.Replace(Group,Group+"{")),
            Change(input,Header,s=>s.Replace("inline void DrawOption(const Option& option) {","inline void DrawOption(const Option& option) { if (runtime()) return;")),
            Change(input,UpstreamPanelStrings.EnglishPath,s=>s.Replace("/* kGame_2327 */","/* kForeignText */"))
        };
        foreach(var bad in guesses) {
            var result=MfgUpstreamSettingsAnalyzer.Analyze(bad);
            Check(!result.CanReview&&!result.CanRequestApproval(1)&&result.Editable.Count==0,"Unsafe or incomplete source gained write access");
        }
    }
    private static void Retired()
    {
        var service=new MfgUnlockSettingsService(true,MfgDynamicSettingsCatalog.ReviewedFallback());
        var key="XeFGFlipQueueFirst";
        Check(service.DefinitionsFor("1.9.0").Any(d=>d.Key==key)&&!service.DefinitionsFor("1.10.0").Any(d=>d.Key==key),"Version retirement failed");
        var root=Directory.CreateTempSubdirectory("renodx-v151-");
        try {
            var cfg=Path.Combine(root.FullName,"MFGAdaUnlock.ini");
            var original="[XeFG]\r\nXeFGFlipQueueFirst=ready\r\n; keep bytes\r\n";
            File.WriteAllText(cfg,original);
            var snapshot=service.Load(cfg,root.FullName,"1.10.0");
            Check(snapshot.UnknownSettings.Any(d=>d.Key==key),"Retired setting discarded on read");
            try{service.CreateUpdatedBytes(snapshot,new Dictionary<string,string>{{key,"buffer"}});throw new Exception("Retired setting editable");}
            catch(InvalidDataException){ }
            Check(File.ReadAllText(cfg)==original,"Retired setting was changed");
        } finally {root.Delete(true);}
    }
    private static void Diagnostics()
    {
        var root=Directory.CreateTempSubdirectory("renodx-v151-");
        try {
            var dir=Directory.CreateDirectory(Path.Combine(root.FullName,RuntimeDiagnosticsService.HostedStreamlineFolder));
            File.WriteAllText(Path.Combine(dir.FullName,"sl.pcl.dll"),"Synthetic non-executable inventory fixture");
            var entries=RuntimeDiagnosticsService.InspectHostedStreamline(root.FullName,root.FullName).ToArray();
            var inventory=RuntimeDiagnosticsService.BuildDiskInventory(entries,Path.Combine(root.FullName,"synthetic.exe"),root.FullName);
            Check(inventory.Single() is {Location:RuntimeDiskLocation.AddonHostedStreamline,Version:"Unknown version"},"Hosted files misclassified");
            var exe=Path.Combine(root.FullName,"synthetic.exe");var now=DateTimeOffset.UtcNow;
            const string marker="mfgunlock: Streamline host: DLSS-G turned on from the game's DLSS Super Resolution";
            var report=RuntimeDiagnosticsService.Analyze(exe,"1.0.0",new(null,null,"Isolated"),[
                new(Path.Combine(root.FullName,"ReShade.log"),$"12:00:00:000 [491] | INFO  | Initializing crosire's ReShade version '6.8.0.0' into '{exe}' (0xAA) ...\n"+marker,now)
            ],now);
            Check(report.Evidence.Any(e=>e.Contains(marker))&&report.Statuses.All(s=>!s.Contains(": Active reported")),"Recorded host statement was lost or promoted to active");

        } finally {root.Delete(true);}
    }
    private static void Status()
    {
        var language=new UiLocalization();
        Check(language.ValidateCatalogs().Count==0,"Localization catalog mismatch");
        var analysis=MfgUpstreamSettingsAnalyzer.Analyze(Source());
        foreach(var culture in UiLocalization.Cultures) {
            language.SetCulture(culture,false);
            var status=MfgUpstreamSettingsPresentation.Summary(analysis,4,language);
            Check(status.Contains("43")&&status.Contains("4")&&!status.Contains("{0}"),"Status formatting failed in "+culture);
        }
        Check(MfgUnlockSettingsService.XeMfgDlssGLabel("1.9.0").Contains("XMX")&&MfgUnlockSettingsService.XeMfgDlssGLabel("1.10.0")=="XeMFG DLSS-G","Version display order incorrect");
    }
    internal static async Task Live(string dir)
    {
        using var client=new MfgUpstreamSettingsClient();
        foreach(var version in new[]{"1.9.0","1.10.0"}){
            var source=await client.FetchAsync(version);
            var expected=Source(version);
            Check(source.Commit==expected.Commit&&expected.Files.All(f=>source.Files.GetValueOrDefault(f.Key)==f.Value),"Official source differs from Git fixture");
            var analysis=MfgUpstreamSettingsAnalyzer.Analyze(source);
            var review=MfgUpstreamApprovalReview.Compare(analysis,MfgDynamicSettingsCatalog.ReviewedFallback(),null);
            Console.WriteLine($"{source.Tag} {source.Commit} {source.Files.Count} sources {analysis.Status} {analysis.DeclarationCount} declarations, {analysis.Editable.Count} before catalog protections, {review.Count} after, {analysis.Findings.Count} findings total");
            Console.WriteLine("Approval candidates: "+string.Join(", ",review.Select(x=>"["+x.Finding.Section+"] "+x.Finding.Key)));
            File.WriteAllText(Path.Combine(dir,version+"-client-findings.json"),JsonSerializer.Serialize(analysis.Findings,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}
