using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase61Checks
{
    private static readonly List<object> Results=[];
    private static void Record(object row){Results.Add(row);if(Environment.GetEnvironmentVariable("RENODX_PHASE61_RESULTS") is {} p)File.WriteAllText(p,JsonSerializer.Serialize(Results,new JsonSerializerOptions{WriteIndented=true}));}
    private static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    private static void Refuse(Action action){try{action();}catch(Exception e)when(e is IOException or InvalidDataException or OperationCanceledException){return;}throw new Exception("Unexpected acceptance");}
    private static string Data=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../../independent-1.12.0"));
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase6.1 provenance scope verifies official cached Git blobs and rejects source substitutions",Binding);
        yield return("phase6.1 scoped facts merge identical claims isolate owners and preserve contradictions",Facts);
        yield return("phase6.1 invalid text payload stays isolated without ordinal or identity drift",Texts);
        yield return("phase6.1 partial text review preserves complete v1 approvals and requires new partial consent",Partial);
        yield return("phase6.1 new independent typed key uses original Preview Save HMAC and exact Restore",Save);
        yield return("phase6.1 real 112 parses independent declarations but unknown storage changes remain readonly",RealSettings);
    }
    private sealed class Temp:IDisposable
    {
        internal readonly string Root=Directory.CreateTempSubdirectory("RenoDX-phase61-").FullName;
        public void Dispose(){var full=Path.GetFullPath(Root);var parent=Path.GetFullPath(Path.GetTempPath());if(!full.StartsWith(parent,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(full).StartsWith("RenoDX-phase61-",StringComparison.Ordinal))throw new IOException("Unsafe cleanup");Directory.Delete(full,true);}
    }
    private sealed class Handler:HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){token.ThrowIfCancellationRequested();var url=request.RequestUri!.AbsoluteUri;
            var file=url.Contains("/releases/tags/",StringComparison.Ordinal)?"release-before.json":url.Contains("/releases/download/",StringComparison.Ordinal)?"renodx-mfgunlock.addon64":url.Contains("/commits/",StringComparison.Ordinal)?"commit-before.json":url.Contains("/git/trees/",StringComparison.Ordinal)?"tree.json":url.StartsWith("https://codeload.github.com/",StringComparison.Ordinal)?"official-source-9562305389069658c1dc41db7f37a7690b8f09a2.zip":throw new Exception("Unexpected URL");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(File.ReadAllBytes(Path.Combine(Data,file))),RequestMessage=request});}
    }
    private static EvidenceSnapshot? bound;
    private static EvidenceSnapshot Bound(){if(bound is not null)return bound;if(!File.Exists(Path.Combine(Data,"release-before.json")))throw new SkipCheckException("Cached official112 inputs are not available; no substitute provenance fixture");using var t=new Temp();using var http=new HttpClient(new Handler());using var client=new OfficialAddonEvidenceClient(new AdaptiveEvidenceStore(t.Root),http);
        var result=client.BindAsync(Path.Combine(Data,"renodx-mfgunlock.addon64"),"1.12.0","renodx-mfgunlock.addon64").GetAwaiter().GetResult();
        Check(result.Snapshot is not null&&result.Status=="OfficialReleaseBoundNotBuildAttested","Application binding failed");return bound=result.Snapshot!;}
    private static byte[] Archive(string commit,Dictionary<string,byte[]> files){using var ms=new MemoryStream();using(var z=new ZipArchive(ms,ZipArchiveMode.Create,true))foreach(var f in files){using var stream=z.CreateEntry("MFGAdaUnlock-RenoDx-"+commit+"/"+f.Key).Open();stream.Write(f.Value);}return ms.ToArray();}
    private static void Binding(){var snap=Bound();Check(snap.Sources.Length==272&&snap.Binding.BuildEvidence==BuildEvidenceState.Unknown,"Provenance scope/attestation changed");
        var commit=new string('b',40);var files=new Dictionary<string,byte[]>{{MfgUpstreamSettingsAnalyzer.Prefix+"module.hpp",Encoding.UTF8.GetBytes("// isolated fixture")},{MfgUpstreamSettingsAnalyzer.Prefix+"profiles.json",Encoding.UTF8.GetBytes("{}")}};
        var hashes=files.ToDictionary(f=>f.Key,f=>EvidencePolicy.GitBlob(f.Value));var good=Archive(commit,files);Check(MfgUpstreamSettingsClient.ReadArchive(good,commit,hashes,true).Count==2,"JSON silently dropped");
        Refuse(()=>MfgUpstreamSettingsClient.ReadArchive(good,commit,hashes));
        files[files.Keys.First()]=Encoding.UTF8.GetBytes("tamper");Refuse(()=>MfgUpstreamSettingsClient.ReadArchive(Archive(commit,files),commit,hashes,true));
        var badHashes=new Dictionary<string,string>(hashes);badHashes[hashes.Keys.First()]=new string('a',40);Refuse(()=>MfgUpstreamSettingsClient.ReadArchive(good,commit,badHashes,true));
        var traversal=new Dictionary<string,byte[]>(files){{"../escape.hpp",Encoding.UTF8.GetBytes("bad")}};Refuse(()=>MfgUpstreamSettingsClient.ReadArchive(Archive(commit,traversal),commit,hashes,true));Refuse(()=>MfgUpstreamSettingsClient.ReadArchive([1,2,3],commit,hashes,true));
        var analysis=AdaptiveSemanticAnalyzer.AnalyzeBound(snap);var decisions=AdaptiveCapabilityEngine.FromBoundAnalysis(snap,analysis);
        Check(decisions.Length>0&&decisions.All(d=>!d.AuthorizesWrite&&d.Runtime==RuntimeActivity.NotObserved)&&decisions.Select(d=>d.Capability).Distinct().Count()==decisions.Length,"Bound engine promoted authority or repeated identities");
        Record(new{Case="BindingAndBoundEngine",Transport="Recorded official bytes through real client; separate live test required",snap.Binding.Commit,SourceFiles=snap.Sources.Length,Build=snap.Binding.BuildEvidence.ToString(),Decisions=decisions.Length,SnapshotIdentityVerified=true,NewWritePermissions=0,FalseSourceAccepts=0});}
    private static SemanticFeature Fact(string logical="reader:key",string owner="Owner",string predicate="!=0",string value="0")=>new(logical,DeclarationState.Recognized,["Default="+value],[],[new("source.hpp",1,1,1)],EvidencePolicy.Id(Encoding.UTF8.GetBytes(value)),true,"LocalReader",owner,predicate);
    private static void Facts(){var f=Fact();var merged=AdaptiveCapabilityEngine.ProjectFacts([f,f with{Sources=[new("source.hpp",8,1,1)]}]);Check(merged.Length==1&&merged[0].Evidence.Count(e=>e.Kind=="SourceRegion")==2,"Equal proofs lost references");
        var separate=AdaptiveCapabilityEngine.ProjectFacts([f,Fact(owner:"Other"),Fact(predicate:"==0"),Fact(logical:"other-capability")]);Check(separate.Length==4,"Owner/predicate/capability collision");
        var conflict=AdaptiveCapabilityEngine.ProjectFacts([f,Fact(value:"1"),Fact(logical:"independent")]);Check(conflict.Count(s=>s.State==SourceCompatibility.Contradictory)==1&&conflict.Count(s=>s.State==SourceCompatibility.AutomaticallySupported)==1,"Conflicting fact was hidden or global");
        var partial=AdaptiveCapabilityEngine.ProjectFacts([f,f with{CompleteWithinScope=false,Declaration=DeclarationState.Partial,Unresolved=["Unknown"]}]);Check(partial.Single().State==SourceCompatibility.Unknown,"Incomplete evidence became approval or false contradiction");
        var malformed=AdaptiveCapabilityEngine.ProjectFacts([f with{Properties=null!},Fact(logical:"independent")]);Check(malformed.Count(s=>s.State==SourceCompatibility.Unknown)==1&&malformed.Count(s=>s.State==SourceCompatibility.AutomaticallySupported)==1,"Malformed group killed independent facts");
        var over=AdaptiveCapabilityEngine.ProjectFacts([f with{Sources=Enumerable.Range(1,140).Select(i=>new ContractSpan("source.hpp",i,1,1)).ToArray()},Fact(logical:"independent")]);Check(over.Count(s=>s.State==SourceCompatibility.Unknown)==1&&over.Count(s=>s.State==SourceCompatibility.AutomaticallySupported)==1,"Truncated evidence became a complete proof");
        var evaluated=AdaptiveCapabilityEngine.Evaluate(conflict,new("fixture","Preview","none",null,null,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,RuntimeActivity.NotObserved,null));Check(evaluated.All(d=>!d.AuthorizesWrite),"Scope granted writes");
        Record(new{Case="ScopedFacts",IdenticalMergedWithReferences=true,OwnersPredicatesCapabilitiesSeparate=true,ContradictoryGroups=1,IndependentSupported=1,IncompleteNotContradictory=true,MalformedGroupIsolated=true,NewWritePermissions=0});}
    private static Dictionary<string,string> Table(string rows)=>new(){{UpstreamPanelStrings.KeysPath,"enum class Str : unsigned {kA,kB,kC,kCount};"},{UpstreamPanelStrings.EnglishPath,rows}};
    private static void Texts(){const string rows="/* kA */ \"alpha\",\n/* kB */ \"bad\\Mvalue\",\n/* kC */ \"charlie\",\n";var result=UpstreamPanelStrings.TryRead(Table(rows),out var errors);Check(result?.Count==2&&result["kA"]=="alpha"&&result["kC"]=="charlie"&&!result.ContainsKey("kB")&&errors.ContainsKey("kB"),"Invalid row shifted or destroyed labels");
        foreach(var invalidValue in new[]{"", "bad\\0value",new string('x',2001)}){var table=Table(rows.Replace("bad\\Mvalue",invalidValue));Check(UpstreamPanelStrings.TryRead(table,out var invalid)?.Count==2&&invalid.ContainsKey("kB"),"Invalid value was not isolated");}
        foreach(var bad in new[]{rows.Replace("/* kC */","/* kA */"),rows.Replace("/* kB */ \"bad\\Mvalue\",\n",""),rows.Replace("/* kB */ \"bad\\Mvalue\",","/* kB */ \"bad\\Mvalue\", \"injected\","),rows.Replace("/* kC */","/* kMissing */")})Check(UpstreamPanelStrings.TryRead(Table(bad)) is null,"Ambiguous initializer identity accepted");
        Record(new{Case="TextRows",IndependentLabelsPreserved=2,InvalidEntry="kB",GuessedText=false,OrdinalSubstitutionAccepted=false});}
    private static UpstreamSourceSnapshot PartialSource(int approval){var source=Rc2HostedChecks.ContractSource("1.10.1");var files=new Dictionary<string,string>(source.Files);
        files[UpstreamPanelStrings.KeysPath]=files[UpstreamPanelStrings.KeysPath].Replace("  kCount","  kPhase61Bad,\n  kPhase61Good,\n  kPhase61Help,\n  kCount",StringComparison.Ordinal);
        files[UpstreamPanelStrings.EnglishPath]+="\n/* kPhase61Bad */ \"invalid\\Mlabel\",\n/* kPhase61Good */ \"Isolated numeric fixture\",\n/* kPhase61Help */ \"Test-only bounded count.\",\n";
        files[MfgUpstreamSettingsAnalyzer.OptionPath]=files[MfgUpstreamSettingsAnalyzer.OptionPath].Replace("inline constexpr Option kDiagnostics[]{","inline constexpr Option kDiagnostics[]{\n{L\"Diagnostics\",L\"Phase61BadCount\",Str::kPhase61Bad,Str::kPhase61Help,L\"4\",MFGUNLOCK_NUMBER(0,8)},\n{L\"Diagnostics\",L\"Phase61GoodCount\",Str::kPhase61Good,Str::kPhase61Help,L\"4\",MFGUNLOCK_NUMBER(0,8)},",StringComparison.Ordinal);
        return source with{Files=files,ApprovalContract=approval};}
    private static void Partial(){var old=Rc2HostedChecks.ContractSource("1.10.1") with{ApprovalContract=1};Check(MfgUpstreamSettingsAnalyzer.Analyze(old).CanApplyCachedApproval,"Complete historical v1 approval lost");
        var a=MfgUpstreamSettingsAnalyzer.Analyze(PartialSource(1));Check(a.Status==UpstreamAnalysisStatus.Partial&&a.CanReview&&!a.CanApplyCachedApproval,"Partial scope inherited old approval");
        Check(a.Findings.Single(f=>f.Key=="Phase61BadCount") is {Definition:null,TextDiagnostics.Count:1}&&a.Editable.Any(f=>f.Key=="Phase61GoodCount"),"Dependent row not isolated");
        var approved=MfgUpstreamSettingsAnalyzer.Analyze(PartialSource(MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract));Check(approved.CanApplyCachedApproval,"Explicit current partial consent failed");
        var original=MfgUpstreamSettingsAnalyzer.Analyze(old).Editable;Check(original.All(f=>approved.Editable.Any(g=>g.Id==f.Id&&g.Label==f.Label)),"Independent old labels lost");
        Record(new{Case="PartialReview",OldCompleteV1Preserved=true,PartialV1CannotReplay=true,CurrentEpoch=MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract,IndependentOldCandidates=original.Count,InvalidDependentReadonly=true});}
    private static void Save(){using var t=new Temp();var game=Path.Combine(t.Root,"game");Directory.CreateDirectory(game);var exe=Path.Combine(game,"fixture.exe");File.Copy(Environment.ProcessPath!,exe);var addon=Environment.GetEnvironmentVariable("RENODX_TEST_ADDON_1101")??throw new SkipCheckException("Official historical addon required");File.Copy(addon,AddonTargetEvidence.AddonPath(exe));
        var cfg=Path.Combine(game,"MFGAdaUnlock.ini");File.WriteAllText(cfg,"; keep\r\n[Diagnostics]\r\nUnrelated=keep\r\n",new UTF8Encoding(true));var before=File.ReadAllBytes(cfg);var source=PartialSource(MfgUpstreamSettingsAnalyzer.LocalizedApprovalContract);var analysis=MfgUpstreamSettingsAnalyzer.Analyze(source);var catalog=MfgDynamicSettingsCatalog.ReviewedFallback().WithUpstream(analysis);var writer=new MfgUnlockSettingsService(true,catalog);var snapshot=writer.Load(cfg,game,"1.10.1");var approvals=new MfgUpstreamSettingsStore(Path.Combine(t.Root,"approvals"));approvals.SaveVersionApproval(source);
        var flow=new PrelaunchApplicationWorkflow(new MfgSettingsCatalogStore(Path.Combine(t.Root,"catalogs")),approvals,new AdaptiveEvidenceStore(Path.Combine(t.Root,"evidence")),_=>false);
        var changes=new Dictionary<string,string>{{"Phase61GoodCount","7"}}.ToImmutableDictionary();var edit=new SettingsPlanEdit(writer,snapshot,changes);var plan=flow.PreviewSettingsAsync(flow.Context(GameContext.Create(game,exe)),[edit]).GetAwaiter().GetResult();Check(File.ReadAllBytes(cfg).SequenceEqual(before),"Preview wrote file");plan.Confirm(plan.Digest);var backups=new BackupRestoreService(Path.Combine(t.Root,"transactions"));var tx=flow.SaveAsync(plan,backups).GetAwaiter().GetResult();Check(File.ReadAllText(cfg).Contains("Phase61GoodCount=7")&&backups.PreviewRestore(game,tx.TransactionId).ManifestVerified,"Existing save/HMAC failed");
        backups.RestoreAsync(game,tx.TransactionId).GetAwaiter().GetResult();Check(File.ReadAllBytes(cfg).SequenceEqual(before),"Exact Restore lost BOM/comments");
        Refuse(()=>writer.CreateUpdatedBytes(snapshot,new Dictionary<string,string>{{"Phase61BadCount","1"}}));Refuse(()=>writer.CreateUpdatedBytes(snapshot,new Dictionary<string,string>{{"Phase61GoodCount","9"}}));
        Record(new{Case="NewTypedKeySave",FixtureOnlyApproval=true,OriginalWriterAndHmac=true,ExactRestore=true,UnknownLabelAndRangeRefused=true,NewProductionAuthority=false});}
    private static void RealSettings(){if(!File.Exists(Path.Combine(Data,"holdout-source.case.json")))throw new SkipCheckException("Consumed official112 source snapshot is unavailable");using var input=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Data,"holdout-source.case.json")));var files=input.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);var source=new UpstreamSourceSnapshot("1.12.0",input.RootElement.GetProperty("commit").GetString()!,files);
        var analysis=MfgUpstreamSettingsAnalyzer.Analyze(source);Check(analysis.DeclarationCount==71&&analysis.ParsedCount==71&&analysis.Findings.Any(f=>f.Key=="Network"&&f.Definition is null),"Real metadata not recovered or NR checkbox authorized");
        Check(!analysis.CanReview&&analysis.Editable.Count==0,"Unknown presentation/storage framework gained permissions");
        var baseline=MfgDynamicSettingsCatalog.ReviewedFallback();Check(new[]{false,true}.Sum(x=>new MfgUnlockSettingsService(x,baseline).DefinitionsFor("1.12.0").Count)==37,"Independent baseline changed");
        var supported=Rc2HostedChecks.ContractSource("1.10.1");foreach(var change in new Func<string,string>[] {s=>s.Replace("inline void Store(","inline void AlteredStore("),s=>s.Replace("config::Save(","UnsafeSave("),s=>s.Replace("Current(option)=value","Current(option)=L\"0\"")}){
            var mutated=new Dictionary<string,string>(supported.Files);mutated[MfgUpstreamSettingsAnalyzer.OptionPath]=change(mutated[MfgUpstreamSettingsAnalyzer.OptionPath]);Check(!MfgUpstreamSettingsAnalyzer.Analyze(supported with{Files=mutated}).CanReview,"Unknown storage effect accepted");}
        Record(new{Case="Real112",analysis.DeclarationCount,analysis.ParsedCount,TypedCandidates=analysis.Editable.Count,ProtectedDefinitions=37,NewNRWritable=0,PresentationStorageRefactor="Deferred: no broad exclusion of DrawOption",UnknownStoreSaveCacheRejected=true});}
}
