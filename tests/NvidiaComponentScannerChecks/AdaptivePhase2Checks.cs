using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase2Checks
{
    private static readonly List<object> Measurements=[];
    internal static void WriteMeasurements(string path)=>File.WriteAllText(path,JsonSerializer.Serialize(new{
        Measurements,WritePermissionGrants=0,WritePermissionMode="Shadow: no new eligibility decisions",
        SemanticFalseGrants="Not measured: Phase 3 is not implemented"},new JsonSerializerOptions{WriteIndented=true}));
    internal static void Benchmark(string output)
    {
        using var f=new InventoryFixture();for(var n=0;n<80;n++)f.Write("plugin-"+n+"/sl.common.dll",new string('x',16384));
        var scanner=new NvidiaComponentScanner();var times=new List<double>();NvidiaComponentScanResult? result=null;
        for(var n=0;n<5;n++){var watch=System.Diagnostics.Stopwatch.StartNew();result=scanner.Scan(f.Exe,f.Root);watch.Stop();times.Add(watch.Elapsed.TotalMilliseconds);}
        var data=new{Fixture="80 synthetic 16KiB DLL copies, nested Shipping.exe and launcher; no real game",Iterations=5,
            Milliseconds=times,MedianMilliseconds=times.Order().ElementAt(2),FileObservations=result!.Inventory!.Files.Count,
            result.Inventory.Complete,result.InventoryAgreesWithLegacy,HashBudgetBytes=UnifiedGameInventory.HashBudget,
            ProcessWorkingSet=Environment.WorkingSet};
        File.WriteAllText(output,JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(File.ReadAllText(output));
    }
    internal static async Task Live(string addon,string root)
    {
        var identity=ArtifactIdentity.Read(addon);var tag=EvidencePolicy.StableVersion(identity.Version);
        using var client=new OfficialAddonEvidenceClient(new AdaptiveEvidenceStore(root));
        var result=await client.BindAsync(addon,tag,"renodx-mfgunlock.addon64");
        var summary=new {Version=tag,result.Status,result.Offline,result.HistoricalIdentity,
            BinarySha256=identity.Sha256,Binding=result.Snapshot?.Binding,SourceFiles=result.Snapshot?.Sources.Length??0,
            Permission=CapabilityDecision.Shadow("Hosted",result.Snapshot?.Binding).Permission.ToString()};
        Console.WriteLine(JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
        Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"live-"+tag+".json"),JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
    }
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("phase2A dimensions never turn official provenance into build or write authority", Dimensions);
        yield return ("phase2A multi-version immutable cache retains historical contracts", MultipleVersions);
        yield return ("phase2A cache rejects modified ciphertext and recovers only from verified bytes", CorruptCache);
        yield return ("phase2A changed tags assets and binaries do not overwrite last-known-good", ChangedIdentity);
        yield return ("phase2A local consent cannot grant installation rights", Consent);
        yield return ("phase2A legacy source approvals migrate without binary provenance or R2 changes", Legacy);
        yield return ("phase2A source blob identities and unsafe paths fail closed", BadSource);
        yield return ("phase2A genuine addon binds to mocked official metadata and verified Git blobs", GenuineBinding);
        yield return ("phase2A altered genuine addon and wrong asset digest are rejected", TamperedBinary);
        yield return ("phase2A missing historical asset preserves verified evidence offline", MissingAsset);
        yield return ("phase2A absent historical evidence remains Unknown", MissingWithoutEvidence);
        yield return ("phase2A moved tag during fetch is refused", MovingTag);
        yield return ("phase2A replaced asset during fetch is refused", MovingAsset);
        yield return ("phase2A prefixed release tags are bound by IDs not version-name equality", PrefixedTag);
        yield return ("phase2A unsafe redirect and incomplete Git tree are refused", UnsafeTransport);
        yield return ("phase2A cache cannot confuse observed binaries or offline versions", OfflineMismatch);
        yield return ("phase2A selective proof invalidation preserves other releases and rules", ProofInvalidation);
        yield return ("phase2A versioned legacy store supports older games without relaxing approval scope", LegacyAdapter);
        yield return ("phase2A corrupt current object falls back to a previous authenticated observation", LastGood);
        yield return ("phase2B arbitrary nested plugin hosted storage copies have distinct observations", InventoryCopies);
        yield return ("phase2B discovered files never widen legacy target permissions", TargetScope);
        yield return ("phase2B runtime path hash and session attribution remain independent of presence", Modules);
        yield return ("phase2B monotonic scan tickets reject old games and A-B-A completions", StaleScans);
        yield return ("phase2B cancelled scans do not publish partially observed files", CancelledScan);
        yield return ("phase2B actual junction and reparse targets cannot escape inventory", Junction);
        yield return ("phase2B supported legacy scanner observations agree with unified metadata", ShadowComparison);
        yield return ("phase2B bounded inventory keeps original settings profiles and backup bytes unchanged", ReadOnlyInventory);
        yield return ("phase2B background metadata stays WPF independent and localized in eight cultures", MetadataPresentation);
        yield return ("phase2B real NVIDIA Preview explains nested copies without expanding Apply Restore scope", Alpha6Checks.AdaptiveInventoryPreview);
    }
    private static void Check(bool yes, string why) { if (!yes) throw new InvalidOperationException(why); }
    private static void Reject(Action action)
    {
        try { action(); } catch (Exception e) when (e is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException or ArgumentException or JsonException) { return; }
        throw new InvalidOperationException("Unsafe evidence was accepted.");
    }
    private sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "RenoDX-AdaptivePhase2", Guid.NewGuid().ToString("N"));
        internal AdaptiveEvidenceStore Store => new(Path.Combine(Root, "cache"));
        internal Fixture() { Directory.CreateDirectory(Root); }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
    private static EvidenceSnapshot Snapshot(string version = "1.10.1")
    {
        var text = "// synthetic fixture; not an official source attestation\n";
        var bytes = Encoding.UTF8.GetBytes(text);
        return new(1, new(EvidencePolicy.Repository, version, version, 1, 2, "fixture.addon64",
            "https://github.com/" + EvidencePolicy.Repository + "/releases/download/" + version + "/fixture.addon64",
            new(new string('A',64), 4096, version + ".0", "Amd64", "NotChecked"), new string('b',40), new string('c',40),
            ProvenanceState.OfficialReleaseBound, BuildEvidenceState.Unknown, DateTimeOffset.UtcNow),
            [new(MfgUpstreamSettingsAnalyzer.Prefix + "fixture.hpp", EvidencePolicy.GitBlob(bytes), EvidencePolicy.Id(bytes), text)]);
    }
    private static void Dimensions()
    {
        var d = CapabilityDecision.Shadow("Hosted", Snapshot().Binding);
        Check(d.Provenance == ProvenanceState.OfficialReleaseBound && d.Permission == OperationPermission.NotEvaluated
            && d.Runtime == RuntimeActivity.NotObserved && d.Capability == CapabilityState.Unknown, "Dimensions collapsed.");
    }
    private static void MultipleVersions()
    {
        using var f = new Fixture(); var a = Snapshot("1.10.0"); var b = Snapshot();
        var id = f.Store.Put(a); var id2 = f.Store.Put(a); f.Store.Put(b);
        Check(id == id2 && f.Store.Find("1.10.0").Snapshot?.Binding.Tag == "1.10.0"
            && f.Store.Find("1.10.1").Snapshot?.Binding.Tag == "1.10.1", "Version displaced or address changed.");
    }
    private static void CorruptCache()
    {
        using var f = new Fixture(); var s = Snapshot(); var id = f.Store.Put(s);
        var path = Path.Combine(f.Store.Root,"objects",id+".dat"); var bytes = File.ReadAllBytes(path); bytes[^1] ^= 1; File.WriteAllBytes(path,bytes);
        Check(f.Store.Find(s.Binding.Version).Snapshot is null,"Tamper accepted.");
        f.Store.Put(s); Check(f.Store.Load(id).Binding == s.Binding,"Verified repair failed.");
        var pointer = Path.Combine(f.Store.Root,"versions",s.Binding.Version+".dat"); File.WriteAllText(pointer,"changed");
        Reject(()=>f.Store.Find(s.Binding.Version));
        f.Store.Put(s);Check(f.Store.Find(s.Binding.Version).Snapshot is not null,"Verified pointer recovery failed.");
    }
    private static void ChangedIdentity()
    {
        using var f = new Fixture(); var s = Snapshot(); var id = f.Store.Put(s);
        foreach (var b in new[] { s.Binding with {Commit=new string('d',40)}, s.Binding with {AssetId=3},
            s.Binding with {Artifact=s.Binding.Artifact with {Sha256=new string('E',64)}} }) Reject(()=>f.Store.Put(s with {Binding=b}));
        Check(f.Store.Find(s.Binding.Version).HistoricalIdentity==id,"Last-known-good displaced.");
    }
    private static void Consent()
    {
        using var f = new Fixture(); var id = f.Store.Put(Snapshot());
        f.Store.SaveConsent(new(id,"ReadOnlyObservation","fixture",DateTimeOffset.UtcNow));
        Reject(()=>f.Store.SaveConsent(new(id,"Install","fixture",DateTimeOffset.UtcNow)));
        Check(CapabilityDecision.Shadow("Hosted").Permission==OperationPermission.NotEvaluated,"Consent grants permission.");
    }
    private static void Legacy()
    {
        using var f = new Fixture(); var s=Rc2HostedChecks.ContractSource("1.10.0"); var t=Rc2HostedChecks.ContractSource("1.10.1");
        f.Store.PreserveLegacyApproval(s); f.Store.PreserveLegacyApproval(t);
        Check(f.Store.LegacyApproval(s.Tag)?.Commit==s.Commit && f.Store.LegacyApproval(t.Tag)?.Commit==t.Commit
            && f.Store.Find(s.Tag).Snapshot is null,"Migration invented binary binding or lost version.");
        Check(MfgDynamicSettingsCatalog.ReviewedFallback().Revision==2,"R2 changed.");
    }
    private static void BadSource()
    {
        using var f=new Fixture(); var s=Snapshot();
        Reject(()=>f.Store.Put(s with {Sources=[s.Sources[0] with {Text="altered"}]}));
        Reject(()=>f.Store.Put(s with {Sources=[s.Sources[0] with {Path="../escape.hpp"}]}));
        Reject(()=>f.Store.Put(s with {Sources=[s.Sources[0],s.Sources[0]]}));
        Reject(()=>f.Store.Load("../escape"));
    }
    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> run) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) { token.ThrowIfCancellationRequested(); return Task.FromResult(run(request)); } }
    private sealed class Transport : IDisposable
    {
        internal readonly Fixture F=new(); internal string Tag="1.10.1"; internal int MetadataCalls,CommitCalls;
        internal bool Missing,MoveTag,MoveAsset,Redirect,BadTree,BadDigest;
        internal string BinaryPath; internal byte[] Original;
        internal Transport()
        {
            var actual=Environment.GetEnvironmentVariable("RENODX_TEST_ADDON_1101");
            if(actual is null || !File.Exists(actual))throw new SkipCheckException("Genuine 1.10.1 addon fixture is not configured.");
            BinaryPath=Path.Combine(F.Root,"installed.addon64");File.Copy(actual,BinaryPath);Original=File.ReadAllBytes(actual);
        }
        internal OfficialAddonEvidenceClient Client()
        {
            var text=Encoding.UTF8.GetBytes("// synthetic source transport fixture, never executed\n");
            var sha=EvidencePolicy.GitBlob(text);var commit=new string('b',40);var tree=new string('c',40);
            var path=MfgUpstreamSettingsAnalyzer.Prefix+"fixture.hpp";
            HttpResponseMessage Json(object o)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(o))};
            return new(F.Store,new HttpClient(new Handler(request=>{
                var u=request.RequestUri!.AbsoluteUri;
                if(u.Contains("releases/tags/",StringComparison.Ordinal)){
                    MetadataCalls++;
                    if(Missing)return new(HttpStatusCode.NotFound);
                    return Json(new{id=1,tag_name=Tag,draft=false,prerelease=false,html_url="https://github.com/"+EvidencePolicy.Repository+"/releases/tag/"+Tag,
                        assets=new[]{new{id=MoveAsset&&MetadataCalls>1?3:2,name="fixture.addon64",size=Original.Length,updated_at="2026-11-21T00:00:00Z",
                            digest="sha256:"+(BadDigest?new string('A',64):EvidencePolicy.Id(Original)),browser_download_url=EvidencePolicy.AssetUrl(Tag,"fixture.addon64")}}});
                }
                if(u.Contains("/releases/download/",StringComparison.Ordinal)){
                    if(Redirect){var r=new HttpResponseMessage(HttpStatusCode.Redirect);r.Headers.Location=new Uri("https://example.invalid/payload");return r;}
                    return new(HttpStatusCode.OK){Content=new ByteArrayContent(Original)};
                }
                if(u.Contains("/commits/",StringComparison.Ordinal)){CommitCalls++;return Json(new{sha=MoveTag&&CommitCalls>1?new string('d',40):commit,commit=new{tree=new{sha=tree}}});}
                if(u.Contains("/git/trees/",StringComparison.Ordinal))return Json(new{sha=tree,truncated=BadTree,tree=new[]{new{path,sha,type="blob",mode="100644",size=text.Length}}});
                if(u.StartsWith("https://codeload.github.com/",StringComparison.Ordinal)){
                    using var ms=new MemoryStream();using(var z=new ZipArchive(ms,ZipArchiveMode.Create,true)){using var o=z.CreateEntry("MFGAdaUnlock-RenoDx-"+commit+"/"+path).Open();o.Write(text);}
                    return new(HttpStatusCode.OK){Content=new ByteArrayContent(ms.ToArray())};
                }
                throw new InvalidOperationException("Unexpected URL: "+u);
            })));
        }
        internal EvidenceObservation Bind(bool offline=false){using var c=Client();var r=c.BindAsync(BinaryPath,Tag,"fixture.addon64",offline).GetAwaiter().GetResult();
            Measurements.Add(new{Tag,offline,Missing,MoveTag,MoveAsset,Status=r.Status,Known=r.Snapshot is not null,
                BuildAttested=r.Snapshot?.Binding.BuildEvidence==BuildEvidenceState.Attested,
                Permission=CapabilityDecision.Shadow("Hosted",r.Snapshot?.Binding).Permission.ToString()});return r;}
        public void Dispose()=>F.Dispose();
    }
    private static void GenuineBinding(){using var t=new Transport();var r=t.Bind();Check(r.Snapshot?.Binding.Provenance==ProvenanceState.OfficialReleaseBound&&r.Snapshot.Binding.BuildEvidence==BuildEvidenceState.Unknown,"Binding failed.");}
    private static void TamperedBinary(){using var t=new Transport();using(var f=new FileStream(t.BinaryPath,FileMode.Append))f.WriteByte(1);Check(t.Bind().Status=="BinaryMismatch","Modified binary accepted.");using var u=new Transport{BadDigest=true};Reject(()=>u.Bind());}
    private static void MissingAsset(){using var t=new Transport();Check(t.Bind().Snapshot is not null,"Fixture did not bind.");t.Missing=true;var r=t.Bind();Check(r.Status=="HistoricalAssetUnavailable"&&r.Snapshot is not null&&t.Bind(true).Snapshot is not null,"Historical evidence was destroyed.");}
    private static void MissingWithoutEvidence(){using var t=new Transport{Missing=true};Check(t.Bind().Snapshot is null&&t.Bind().Status=="UnknownMissingAsset","Missing asset invented provenance.");}
    private static void MovingTag(){using var t=new Transport{MoveTag=true};Check(t.Bind().Status=="ReleaseChangedDuringVerification","Moving tag accepted.");}
    private static void MovingAsset(){using var t=new Transport{MoveAsset=true};Check(t.Bind().Status=="ReleaseChangedDuringVerification","Replacing asset accepted.");
        using var cached=new Transport();cached.Bind();cached.MoveAsset=true;Check(cached.Bind().Status=="ReleaseIdentityChanged"&&cached.F.Store.Find("1.10.1").Snapshot is not null,"Replaced cached asset silently rebound or destroyed historical evidence.");}
    private static void PrefixedTag(){foreach(var tag in new[]{"release-v1.10.1","releases/v1.10.1","реліз-1.10.1"}){using var t=new Transport{Tag=tag};Check(t.Bind().Snapshot?.Binding.Tag==t.Tag,"Tag format coupled to version.");}}
    private static void UnsafeTransport(){using var t=new Transport{Redirect=true};Reject(()=>t.Bind());using var u=new Transport{BadTree=true};Reject(()=>u.Bind());}
    private static void OfflineMismatch(){using var t=new Transport();t.Bind();using(var f=new FileStream(t.BinaryPath,FileMode.Append))f.WriteByte(1);Check(t.Bind(true).Status=="UnknownOfflineBinary","Unrelated cached binary accepted.");}
    private static void ProofInvalidation()
    {
        using var f=new Fixture();var a=f.Store.Put(Snapshot("1.10.0"));var b=f.Store.Put(Snapshot());
        foreach(var id in new[]{a,b})f.Store.SaveProof(new("shadow-v1","builtin",id,DeclarationState.Unknown,[],["NotAnalyzed"]));
        Check(f.Store.LoadProof(a,"shadow-v1","different-rules") is null,"Stale rules reused.");
        f.Store.InvalidateProof(a,"shadow-v1","builtin");
        Check(f.Store.LoadProof(a,"shadow-v1","builtin") is null&&f.Store.LoadProof(b,"shadow-v1","builtin") is not null&&f.Store.Load(a) is not null,"Invalidation spread to unrelated evidence.");
    }
    private static void LegacyAdapter()
    {
        using var f=new Fixture();var s=new MfgUpstreamSettingsStore(Path.Combine(f.Root,"old"));
        var a=Dev4UpstreamChecks.Snapshot("1.8.5") with {ApprovalContract=MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract};
        var b=Dev4UpstreamChecks.Snapshot("1.8.6") with {ApprovalContract=MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract};
        s.Save(a);s.SaveVersionApproval(b);s.SaveVersionApproval(a);
        Check(s.LoadForVersion(a.Tag)?.Commit==a.Commit&&s.LoadForVersion(b.Tag)?.Commit==b.Commit,"Older release approval lost.");
        Reject(()=>s.SaveVersionApproval(a with {Commit=new string('a',40)}));
        Check(MfgUpstreamSettingsAnalyzer.Analyze(s.LoadForVersion(a.Tag)!).CanApplyCachedApproval,"Existing source scope changed.");
    }
    private static void LastGood()
    {
        using var f=new Fixture();var s=Snapshot();var first=f.Store.Put(s);var second=f.Store.Put(s with{Binding=s.Binding with{ObservedUtc=s.Binding.ObservedUtc.AddSeconds(1)}});
        File.WriteAllText(Path.Combine(f.Store.Root,"objects",second+".dat"),"corrupt");
        Check(f.Store.Find(s.Binding.Version).HistoricalIdentity==first&&f.Store.Find(s.Binding.Version).Status=="PreviousVerifiedObservation","No authenticated fallback.");
    }
    private sealed class InventoryFixture:IDisposable
    {
        internal readonly Fixture F=new(); internal string Root=>Path.Combine(F.Root,"game");
        internal string Launcher=>Path.Combine(Root,"launcher.exe"); internal string Exe=>Path.Combine(Root,"arbitrary","client","Shipping.exe");
        internal GameContext Context=>GameContext.Create(Root,Exe,Launcher,"fixture-library-id");
        internal string[] Files;
        internal InventoryFixture()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Exe)!);File.WriteAllText(Exe,"synthetic runtime exe");File.WriteAllText(Launcher,"synthetic launcher");
            Files=[Write("plugins/deep/provider.dll","A"),Write("another/shape/provider.dll","B"),Write("arbitrary/client/MFGUnlock-Streamline/sl.common.dll","hosted"),
                Write("arbitrary/client/_storage_/libxell.dll","storage"),Write("backups/renodx-mfgunlock.addon64","backup candidate"),Write("arbitrary/client/MFGAdaUnlock.ini","; unique comment\n[Backend]\nSelected=DLSSG")];
        }
        internal string Write(string path,string bytes){var p=Path.Combine(Root,path.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.WriteAllText(p,bytes);return p;}
        internal GameFileInventory Capture()=>UnifiedGameInventory.Capture(Context,Files);
        public void Dispose()=>F.Dispose();
    }
    private static void InventoryCopies()
    {
        using var f=new InventoryFixture();var i=f.Capture();var copies=i.Named("provider.dll");
        Check(copies.Count==2&&copies[0].Sha256!=copies[1].Sha256&&copies.All(c=>c.LoadedState==RuntimeActivity.NotObserved&&c.Provenance==ProvenanceState.LocallyObserved),"Copies conflated or trusted.");
        Check(i.Files.Count(x=>(x.Role&ObservedFileRole.HostedCandidate)!=0)==1&&i.Files.Any(x=>x.RelativePath.Contains("_storage_",StringComparison.Ordinal))
            &&i.Files.Any(x=>(x.Role&ObservedFileRole.LauncherExe)!=0)&&i.Files.Any(x=>(x.Role&ObservedFileRole.BackupCandidate)!=0)
            &&i.Files.All(x=>(x.Role&ObservedFileRole.ConfirmedBackup)==0),"Roles invented or missing.");
        var library=i.WithLibraryContext(new LibraryGame(f.Root,"Synthetic", "test-library",f.Exe,f.Launcher,ReShadeGraphicsApi.Direct3D12));
        Check(library.Game.LauncherExecutable==f.Launcher&&library.Game.LibraryIdentity=="test-library"&&library.Game.SelectedApi==ReShadeGraphicsApi.Direct3D12
            &&library.Files.All(x=>(x.Role&ObservedFileRole.OriginalGameComponent)==0),"Launcher/runtime or original ownership inferred incorrectly.");
    }
    private static void TargetScope()
    {
        using var f=new InventoryFixture();var i=f.Capture();var p=i.Project(f.Context.RuntimeDirectory,new HashSet<string>{"provider.dll"});
        Check(p.Where(x=>x.File.Name=="provider.dll").All(x=>!x.PresentAtTarget&&!x.SelectedForUpdate),"Discovered file selected for bulk replacement.");
        Reject(()=>RuntimeTargetPolicy.Validate(f.Root,f.Exe,Path.GetDirectoryName(f.Files[0])!,false));
        Reject(()=>i.Project(f.F.Root));
    }
    private static void Modules()
    {
        using var f=new InventoryFixture();var i=f.Capture();var a=i.Named("provider.dll")[0];var b=i.Named("provider.dll")[1];
        var report=new RuntimeModuleObservation(f.Exe,2345,i.ObservedUtc.AddSeconds(-3),a.Path,a.Sha256,true,"synthetic-validated-session");
        var loaded=i.WithReportedModules([report]);
        Check(loaded.Files.Single(x=>x.Path==a.Path).LoadedState==RuntimeActivity.CurrentSessionMatched&&loaded.Files.Single(x=>x.Path==b.Path).LoadedState==RuntimeActivity.NotObserved,"Loaded copy inferred from basename.");
        var wrong=i.WithReportedModules([report with{Sha256=b.Sha256}]);
        Check(wrong.Files.Single(x=>x.Path==a.Path).LoadedState==RuntimeActivity.Reported&&wrong.Files.All(x=>x.Priority==LoaderPriority.Unknown),"Wrong binary or loader precedence accepted.");
    }
    private static void StaleScans()
    {
        using var a=new InventoryFixture();using var b=new InventoryFixture();var c=new InventoryCoordinator();
        var old=c.Begin(a.Context);var other=c.Begin(b.Context);var latest=c.Begin(a.Context);
        Check(!c.TryPublish(old,a.Capture())&&!c.TryPublish(other,b.Capture())&&c.TryPublish(latest,a.Capture()),"A-B-A stale scan published.");
        c.Invalidate();Check(c.Current is null&&!c.TryPublish(latest,a.Capture()),"Context invalidation ignored.");
    }
    private static void CancelledScan(){using var f=new InventoryFixture();using var c=new CancellationTokenSource();c.Cancel();try{UnifiedGameInventory.Capture(f.Context,f.Files,c.Token);}catch(OperationCanceledException){return;}throw new InvalidOperationException("Cancellation ignored.");}
    private static void Junction()
    {
        using var f=new InventoryFixture();var outside=Path.Combine(f.F.Root,"outside");Directory.CreateDirectory(outside);var secret=Path.Combine(outside,"private.dll");File.WriteAllText(secret,"must not read through game link");
        var link=Path.Combine(f.Root,"linked");
        var start=new System.Diagnostics.ProcessStartInfo("cmd.exe") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add("/c");start.ArgumentList.Add("mklink");start.ArgumentList.Add("/J");start.ArgumentList.Add(link);start.ArgumentList.Add(outside);
        using(var p=System.Diagnostics.Process.Start(start)!){p.WaitForExit();if(p.ExitCode!=0)throw new SkipCheckException("Windows junction creation unavailable.");}
        try{var i=UnifiedGameInventory.Capture(f.Context,[Path.Combine(link,"private.dll")]);Check(!i.Files.Any(x=>x.Name=="private.dll")&&!i.Complete,"Junction was followed.");Reject(()=>GameContext.Create(link,Path.Combine(link,"private.dll")));Reject(()=>new AdaptiveEvidenceStore(link).Put(Snapshot()));}
        finally{Directory.Delete(link);}
        Check(File.ReadAllText(secret)=="must not read through game link","External bytes changed.");
    }
    private static void ShadowComparison()
    {
        using var f=new InventoryFixture();f.Write("plugins/deep/sl.common.dll","one");f.Write("other/sl.common.dll","two");
        var r=new NvidiaComponentScanner(reportSkippedLinks:true).Scan(f.Exe,f.Root);
        Check(r.Inventory is not null&&r.InventoryAgreesWithLegacy&&r.Inventory.Named("sl.common.dll").Count==3,"Shadow inventory differs.");
    }
    private static void ReadOnlyInventory()
    {
        using var f=new InventoryFixture();var all=Directory.GetFiles(f.Root,"*",SearchOption.AllDirectories).ToDictionary(p=>p,File.ReadAllBytes);
        f.Capture();new NvidiaComponentScanner().Scan(f.Exe,f.Root);
        Check(all.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value))&&Directory.GetFiles(f.Root,"*",SearchOption.AllDirectories).Length==all.Count,"Inventory wrote game files.");
    }
    private static void MetadataPresentation()
    {
        using var f=new InventoryFixture();var observation=f.Capture().Files[0];var previous=InventoryPresentation.Language;
        try {
            var language=new UiLocalization();InventoryPresentation.UseLanguage(language);
            foreach(var culture in UiLocalization.Cultures){language.SetCulture(culture,false);
                var text=Task.Run(()=>InventoryPresentation.Describe(observation)).GetAwaiter().GetResult();
                Check(text.Contains(language.Lookup("Observed locally; publisher not verified"),StringComparison.Ordinal)
                    &&text.Contains(language.Lookup("Not attributed to a loaded module"),StringComparison.Ordinal),"Missing localized metadata.");}
        }finally{InventoryPresentation.UseLanguage(previous);}
    }
}
