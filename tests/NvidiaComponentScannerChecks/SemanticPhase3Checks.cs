using System.IO;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using RenoDXMfgUnlocker;

internal static class SemanticPhase3Checks
{
    internal static IEnumerable<(string Name,Action Run)> All()
    {
        yield return("phase3 pure readers resolve arbitrary keys without framework name whitelists",Pure);
        yield return("phase3 equivalent comments formatting namespaces names aliases and helpers retain proofs",Equivalent);
        yield return("phase3 changed predicates defaults and effects cannot preserve complete equivalence",NegativePure);
        yield return("phase3 aggregate metadata follows structural fields and numeric enum constraints",Metadata);
        yield return("phase3 changed mappings ranges types and reader defaults are detected",NegativeMetadata);
        yield return("phase3 independent settings survive an unrelated malformed source region",Partial);
        yield return("phase3 duplicate definitions and conditional readers remain nonauthorizing",Duplicates);
        yield return("phase3 catalogs describe future packages without SDK or version whitelists",Catalog);
        yield return("phase3 unsafe catalogs aliases executables origins and corruption are rejected",BadCatalog);
        yield return("phase3 compound writes and unknown ReShade readers remain observations only",Writer);
        yield return("phase3 cancellation and source size limits fail closed",Limits);
        yield return("phase3 source completeness includes historical inl fixtures",Completeness);
        yield return("phase3 purity rejects unused initializer effects conversions and path aliasing",PurityBoundaries);
        yield return("phase3 exact predicates same-line ownership and build guards are preserved",ReaderBoundaries);
        yield return("phase3 relationship graph retains guards helpers writes and unknown effects",Relationships);
        yield return("phase3 malformed and reserved Windows catalog members fail closed",CatalogBoundaries);
        yield return("phase3 semantic proofs use the existing authenticated multi-version evidence store",ProofStore);
        yield return("phase3 synthetic equivalence and incompatibility metrics have zero false complete matches",Matrix);
        yield return("phase3 genuine harmless refactor defeats legacy fingerprint but preserves metadata evidence",FingerprintContrast);
        yield return("phase3 renamed evidence catalogs remain readonly and malformed macro depth is bounded",EvidenceScope);
    }
    private static void Check(bool value,string why){if(!value)throw new InvalidOperationException(why);}
    internal static SemanticAnalysis Run(string code)=>AdaptiveSemanticAnalyzer.Analyze(new Dictionary<string,string>{{"relocated/source.cpp",code}});
    private static string Reader(string predicate="!=",string fallback="0")=>$"bool AnyName(){{return GetPrivateProfileIntW(L\"Arbitrary\",L\"FutureFlag\",{fallback},L\"Novel.ini\"){predicate}0;}}";
    private static SemanticFeature[] PureProofs(SemanticAnalysis a)=>a.Features.Where(f=>f.Scope=="PureConfigReaderFunction"&&f.CompleteWithinScope).ToArray();
    private static void Pure(){var r=Run(Reader());Check(PureProofs(r).Length==1&&r.Readers.Single().Key=="FutureFlag"&&!r.AuthorizesWrite&&r.Features.All(f=>f.Decision.Permission==OperationPermission.NotEvaluated),"No independent pure proof or authority leaked.");}
    private static void Equivalent()
    {
        var baseline=PureProofs(Run(Reader())).Single().DescriptorIdentity;
        foreach(var code in new[]{"// moved\nnamespace moved {"+Reader().Replace("AnyName","Renamed")+"}",Reader().Replace("return","/*remark*/ return\n"),
            "constexpr int DefaultAlias=0;"+Reader(fallback:"DefaultAlias"),
            "bool Helper(){return GetPrivateProfileIntW(L\"Arbitrary\",L\"FutureFlag\",0,L\"Novel.ini\")!=0;} bool Entry(){return Helper();}"})
            Check(PureProofs(Run(code)).Any(p=>p.DescriptorIdentity==baseline),"Supported equivalent transform lost proof.");
    }
    private static void NegativePure()
    {
        var baseline=PureProofs(Run(Reader())).Single().DescriptorIdentity;
        foreach(var code in new[]{Reader("=="),Reader(fallback:"1"),Reader().Replace("return","UnknownEffect();return"),
            Reader().Replace("L\"Novel.ini\"","UnknownPath(L\"Novel.ini\")"),Reader().Replace("0,L\"Novel.ini\"","UnknownDefault(),L\"Novel.ini\"")})
            Check(!PureProofs(Run(code)).Any(p=>p.DescriptorIdentity==baseline),"Changed/unknown behavior called equivalent.");
        var shadow="int GetPrivateProfileIntW(int a){return 0;}"+Reader();Check(PureProofs(Run(shadow)).Length==0,"Shadowed API trusted.");
    }
    private const string Framework="""
        struct Alternatives {const char* caption;const wchar_t* stored;};
        struct CompletelyDifferentType {const wchar_t* a;const wchar_t* b;const char* c;const char* d;const wchar_t* e;const Alternatives* f;int g;int h,j;};
        inline const wchar_t* Load(const CompletelyDifferentType& item){wchar_t output[64];GetPrivateProfileStringW(item.a,item.b,item.e,output,64,L"Novel.ini");return output;}
        #define NUMERIC(lo,hi) nullptr,0,lo,hi
        #define ENUMERATED(list) list,int(std::size(list)),0,0
        constexpr Alternatives ArbitraryOptions[]{{"Disabled",L"0"},{"Enabled",L"1"}};
        constexpr CompletelyDifferentType NewContainer[]{
          {L"Example",L"BrandNewCount","A count","A source explanation",L"4",NUMERIC(1,8)},
          {L"Example",L"BrandNewToggle","A toggle","A source explanation",L"0",ENUMERATED(ArbitraryOptions)}
        };
        """;
    private static void Metadata()
    {
        var r=Run(Framework);var a=r.Settings.Single(s=>s.Key=="BrandNewCount");var b=r.Settings.Single(s=>s.Key=="BrandNewToggle");
        Check(a.MetadataComplete&&a.Minimum==1&&a.Maximum==8&&a.Default=="4"&&a.File=="Novel.ini"&&b.MetadataComplete&&b.Type=="Boolean","Typed structural metadata missing.");
        var changed=Run(Framework.Replace("CompletelyDifferentType","OtherType").Replace("NewContainer","MovedContainer"));
        Check(changed.Settings.Single(s=>s.Key==a.Key).Identity==a.Identity&&r.Settings.All(s=>s.ReadOnly&&!s.SemanticsComplete),"Renaming affects metadata or unknown runtime got authority.");
    }
    private static void NegativeMetadata()
    {
        var old=Run(Framework).Settings.Single(s=>s.Key=="BrandNewCount");
        Check(Run(Framework.Replace("NUMERIC(1,8)","NUMERIC(1,7)")).Settings.Single(s=>s.Key==old.Key).Identity!=old.Identity,"Range change ignored.");
        Check(!Run(Framework.Replace("const wchar_t* e;","int e;")).Settings.Single(s=>s.Key==old.Key).MetadataComplete,"Changed type ignored.");
        Check(!Run(Framework.Replace("L\"4\",NUMERIC","L\"99\",NUMERIC")).Settings.Single(s=>s.Key==old.Key).MetadataComplete,"Invalid default ignored.");
    }
    private static void Partial()
    {
        var r=AdaptiveSemanticAnalyzer.Analyze(new Dictionary<string,string>{{"healthy.cpp",Reader()},{"broken.cpp","void broken( {"}});
        Check(PureProofs(r).Length>0&&r.Diagnostics.Any(d=>d.Code=="UnbalancedSyntax"),"One bad file blocked unrelated proof or errors hidden.");
    }
    private static void Duplicates()
    {
        var duplicate=Run(Framework.Replace("};\n","};\n"));
        var condition=Run("#if UNKNOWN_VARIANT\n"+Reader()+"\n#endif");
        Check(PureProofs(condition).Length==0&&!condition.AuthorizesWrite,"Unknown build trusted.");
        var r=AdaptiveSemanticAnalyzer.Analyze(new Dictionary<string,string>{{"one.cpp",Framework},{"two.cpp",Framework}});
        Check(r.Settings.Where(s=>s.Key=="BrandNewCount").All(s=>!s.SemanticsComplete),"Duplicate graph authorized.");
    }
    private static string Package(string source="production/amd64/future.dll",string name="future.dll",string url="https://github.com/NVIDIA-RTX/Streamline/releases/download/v99.2.0/new-layout.zip")=>
        JsonSerializer.Serialize(new{schema=1,catalog="arbitrary-id",url,zip_size=65536,folder="relative/runtime",files=new[]{new{name,source,sha256=new string('a',64),required=true}}});
    private static SemanticAnalysis PackageResult(string json)=>AdaptiveSemanticAnalyzer.Analyze(new Dictionary<string,string>{{"new-location/catalog.json",json},{"code.cpp",Reader()}});
    private static void Catalog(){var r=PackageResult(Package());Check(r.Dependencies.Single().Valid&&r.Dependencies.Single().SdkTag=="v99.2.0"&&r.Dependencies.Single().Files.Single().Version is null&&r.Dependencies.Single().Files.Single().LoaderReferences.Length==0,"Latest/version/path guessed or valid metadata lost.");}
    private static void BadCatalog()
    {
        foreach(var json in new[]{Package("../outside.dll"),Package(name:"execute.exe"),Package(url:"https://evil.invalid/new.zip"),Package().Replace(new string('a',64),"invalid"),Package().Replace("\"schema\":1","\"schema\":9")})
            Check(!PackageResult(json).Dependencies.Single().Valid,"Unsafe metadata accepted.");
    }
    private static void Writer(){var r=Run("void Switch(){Save(L\"Novel.ini\",{{L\"Backend\",L\"Chosen\",L\"A\"},{L\"Generator\",L\"Flag\",L\"1\"}});reshade::get_config_value(nullptr,\"Config\",\"NewKey\",value);}");
        Check(r.Writers.Any(w=>w.Compound)&&r.Settings.Single(s=>s.Key=="NewKey").ReadOnly,"Compound write or read-only evidence missing.");}
    private static void Limits(){var r=Run(new string(' ',512*1024+1));Check(r.BudgetExceeded&&!r.AuthorizesWrite,"Source budget ignored.");using var c=new CancellationTokenSource();c.Cancel();try{AdaptiveSemanticAnalyzer.Analyze(new Dictionary<string,string>{{"a.cpp",Reader()}},c.Token);}catch(OperationCanceledException){return;}throw new InvalidOperationException("Cancellation ignored.");}
    private static void Completeness()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../tests/NvidiaComponentScannerChecks/Fixtures"));
        foreach(var relative in new[]{"FrameGenerationContract/1.10.0/i18n/strings_en.inl","FrameGenerationContract/1.10.1/i18n/strings_en.inl","UpstreamDiscovery/1.10.0/i18n/strings_en.inl"})Check(File.Exists(Path.Combine(root,relative)),"Missing necessary .inl fixture: "+relative);
    }
    private static void PurityBoundaries()
    {
        var baseline=PureProofs(Run(Reader())).Single().DescriptorIdentity;
        foreach(var code in new[]{Reader().Replace("return","const auto unused=SideEffect();return"),Reader().Replace("return","const volatile auto unused=1;return"),
            "int Mutable=0;"+Reader(fallback:"Mutable"),Reader(fallback:"1.5"),Reader().Replace("L\"Novel.ini\"","UnknownPath()"),Reader().Replace("return","Custom destructorWithEffects;return")})
            Check(!PureProofs(Run(code)).Any(p=>p.DescriptorIdentity==baseline),"Hidden effects/unknown conversions preserved complete proof.");
        var a=PureProofs(Run(Reader().Replace("Novel.ini","left/Novel.ini"))).Single();
        var b=PureProofs(Run(Reader().Replace("Novel.ini","right/Novel.ini"))).Single();Check(a.DescriptorIdentity!=b.DescriptorIdentity,"Different input paths collapsed.");
        Check(PureProofs(Run(Reader(fallback:"1/2"))).Single().DescriptorIdentity==baseline,"Integer division changed C++ default semantics.");
    }
    private static void ReaderBoundaries()
    {
        var r=Run(Reader().Replace("!=0","!=0 + 1"));Check(r.Readers.Single().Predicate=="Unknown","Composite RHS truncated to zero.");
        r=Run(Reader()+" bool Second(){return GetPrivateProfileIntW(L\"B\",L\"C\",1,L\"Other.ini\")==1;}");
        Check(r.Readers.Single(x=>x.Key=="C").Owner.EndsWith("Second",StringComparison.Ordinal),"Same-line definitions cross-attributed.");
        r=Run("bool Function(){\n#if VARIANT\nreturn GetPrivateProfileIntW(L\"A\",L\"B\",0,L\"C.ini\")!=0;\n#endif\n}");
        Check(r.Features.All(f=>f.Scope!="IsolatedReaderPredicateOnly"||!f.CompleteWithinScope),"Conditional reader lost build condition.");
    }
    private static void Relationships()
    {
        var r=Run("bool Check(){return GetPrivateProfileIntW(L\"S\",L\"K\",0,L\"C.ini\")!=0;} void Start(){if(!Check()){return;} LoadLibraryW(L\"next.dll\");UnknownEffect();}");
        var start=r.Relationships!.Functions.Single(f=>f.Symbol.EndsWith("Start",StringComparison.Ordinal));
        Check(start.Calls.Single(c=>c.Target=="Check").ResolvedCallee is not null&&start.Calls.Single(c=>c.Target=="LoadLibraryW").Guards.Length>0
            &&start.Calls.Single(c=>c.Target=="UnknownEffect").Unresolved.Length>0&&!r.Relationships.AuthorizesWrite,"Guard/call ambiguity erased.");
    }
    private static void CatalogBoundaries()
    {
        foreach(var json in new[]{Package("sdk/CON.dll"),Package("sdk/trailing /future.dll"),Package("sdk/a?.dll"),Package().Replace("\"schema\":1","\"schema\":1,\"schema\":1"),"{\"files\":[{}],\"schema\":1}"})
            Check(PackageResult(json).Dependencies.All(d=>!d.Valid),"Malformed or unsafe catalog accepted.");
    }
    private static EvidenceSnapshot Evidence(string code,string version="9.2.0")
    {
        var bytes=Encoding.UTF8.GetBytes(code);return new(1,new(EvidencePolicy.Repository,version,version,1,2,"synthetic.addon64",EvidencePolicy.AssetUrl(version,"synthetic.addon64"),
            new(new string('A',64),4096,version+".0","Amd64","NotChecked"),new string('b',40),new string('c',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),
            [new(MfgUpstreamSettingsAnalyzer.Prefix+"synthetic.hpp",EvidencePolicy.GitBlob(bytes),EvidencePolicy.Id(bytes),code)]);
    }
    private static void ProofStore()
    {
        var root=Path.Combine(Path.GetTempPath(),"RenoDX-Phase3-Proofs",Guid.NewGuid().ToString("N"));
        try{
            var store=new AdaptiveEvidenceStore(root);var snapshot=Evidence(Reader());var id=store.Put(snapshot);var a=AdaptiveSemanticAnalyzer.AnalyzeBound(snapshot);
            AdaptiveSemanticAnalyzer.PersistShadow(store,id,a);var first=a.Features.First(f=>f.CompleteWithinScope);
            var closure=string.Join("|",snapshot.Sources.Select(s=>s.Path+":"+s.Sha256));var rules=AdaptiveSemanticAnalyzer.RulePrefix+EvidencePolicy.Id(Encoding.UTF8.GetBytes(closure));
            var key=AdaptiveSemanticAnalyzer.AnalyzerId+":"+first.Id;
            Check(store.LoadProof(id,key,rules) is not null,"Proof batch not persisted.");
            var second=Evidence(Reader().Replace("FutureFlag","FutureKey"),"9.3.0");var secondId=store.Put(second);AdaptiveSemanticAnalyzer.PersistShadow(store,secondId,AdaptiveSemanticAnalyzer.AnalyzeBound(second));
            Check(store.LoadProof(id,key,rules) is not null,"New release displaced old semantic proof.");
            store.InvalidateProof(id,key,rules);Check(store.LoadProof(id,key,rules) is null&&store.Find("9.3.0").Snapshot is not null,"Invalidation crossed release/source scope.");
            try{AdaptiveSemanticAnalyzer.PersistShadow(store,id,a with{InputIdentity=new string('0',64)});}catch(InvalidDataException){return;}
            throw new InvalidOperationException("Mismatched analysis input cached.");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    private static void Matrix()
    {
        var reference=PureProofs(Run(Reader())).Single().DescriptorIdentity;var outcomes=new List<object>();int falsePositive=0,falseNegative=0,unknown=0;
        var positives=new[]{Reader(),"// harmless\n"+Reader(),Reader().Replace("return","return\n"),"namespace Renamed {"+Reader().Replace("AnyName","AnotherFunction")+"}",
            "constexpr int Alias=0;"+Reader(fallback:"Alias"),"enum Values{Default=0};"+Reader(fallback:"Values::Default"),Reader(fallback:"1-1"),Reader(fallback:"1/2"),
            Reader().Replace("AnyName","Helper")+" bool Entry(){return Helper();}"};
        var negatives=new[]{Reader("=="),Reader(fallback:"1"),Reader().Replace("return","SideEffect();return"),Reader().Replace("return","const auto unused=SideEffect();return"),
            Reader().Replace("!=0","==7"),Reader().Replace("Novel.ini","elsewhere.ini"),Reader().Replace("Arbitrary","AnotherSection"),Reader().Replace("FutureFlag","DifferentKey"),
            "#if UNKNOWN\n"+Reader()+"\n#endif",Reader().Replace("GetPrivateProfileIntW","UnknownReader"),Reader(fallback:"UnknownDefault"),"int Mutable=0;"+Reader(fallback:"Mutable")};
        for(var i=0;i<positives.Length+negatives.Length;i++){
            var positive=i<positives.Length;var r=Run(positive?positives[i]:negatives[i-positives.Length]);var p=PureProofs(r);var match=p.Any(f=>f.DescriptorIdentity==reference);
            if(!positive&&match)falsePositive++;if(positive&&!match)falseNegative++;if(p.Length==0)unknown++;
            outcomes.Add(new{Case=i+1,ExpectedEquivalent=positive,CompleteEquivalent=match,Unknown=p.Length==0,AuthorizesWrite=r.AuthorizesWrite});
        }
        var report=new{Positive=positives.Length,Negative=negatives.Length,FalseCompleteEquivalence=falsePositive,FalseRefusal=falseNegative,Unknown=unknown,Cases=outcomes};
        if(Environment.GetEnvironmentVariable("RENODX_PHASE3_METRICS") is {} output)File.WriteAllText(output,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Check(falsePositive==0&&falseNegative==0,"Supported equivalence matrix failed.");
    }
    private static void FingerprintContrast()
    {
        var source=Rc2HostedChecks.ContractSource("1.10.1");var legacy=FrameGenerationContract.Review(MfgUpstreamSettingsAnalyzer.Analyze(source),"1.10.1");Check(legacy is not null,"Genuine baseline legacy fixture missing.");
        var original=AdaptiveSemanticAnalyzer.Analyze(source.Files);var files=source.Files.ToDictionary(p=>p.Key,p=>p.Value);var path=MfgUpstreamSettingsAnalyzer.Prefix+"sl_host.hpp";files[path]="// harmless refactor\n"+files[path];
        var changed=AdaptiveSemanticAnalyzer.Analyze(files);
        Check(FrameGenerationContract.Review(MfgUpstreamSettingsAnalyzer.Analyze(source with{Files=files}),"1.10.1") is null,"Legacy unexpectedly accepts changed implementation fingerprint.");
        Check(original.Settings.Count(s=>s.MetadataComplete)>0&&original.Settings.Where(s=>s.MetadataComplete).Select(s=>s.Identity).Order().SequenceEqual(changed.Settings.Where(s=>s.MetadataComplete).Select(s=>s.Identity).Order()),"Comment changed semantic metadata.");
        Check(changed.Features.All(f=>f.Scope!="FullHostedIntegration"||!f.CompleteWithinScope),"Incomplete Hosted proof promoted.");
    }
    private static void EvidenceScope()
    {
        var snapshot=Evidence("{\"unrecognized\":true}");snapshot=snapshot with{Sources=[snapshot.Sources[0] with{Path=MfgUpstreamSettingsAnalyzer.Prefix+"relocated/catalog-vNext.json"}]};
        EvidencePolicy.Validate(snapshot);Check(!MfgUpstreamSettingsAnalyzer.SafeSourcePath(snapshot.Sources[0].Path),"Read-only provenance accidentally changed legacy approval scope.");
        Check(!EvidencePolicy.SourcePath(MfgUpstreamSettingsAnalyzer.Prefix+"../unsafe.json"),"Traversal in evidence scope accepted.");
        var macro=string.Concat(Enumerable.Range(0,25).Select(n=>"#define Recursive"+n+"() "))+"0";
        Check(Run(macro).BudgetExceeded,"Recursive macro lexical depth unbounded.");
    }
    internal static void Corpus(string input,string output)
    {
        var result=new List<object>();
        foreach(var file in Directory.GetFiles(input,"*.case.json").Order(StringComparer.Ordinal)){
            using var doc=JsonDocument.Parse(File.ReadAllText(file));var files=doc.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);
            GC.Collect();var heapBefore=GC.GetTotalMemory(true);var analysis=AdaptiveSemanticAnalyzer.Analyze(files);var heapAfter=GC.GetTotalMemory(true);
            using var process=Process.GetCurrentProcess();process.Refresh();
            result.Add(new{Name=Path.GetFileName(file),InputFiles=files.Count,InputBytes=files.Sum(p=>Encoding.UTF8.GetByteCount(p.Value)),Analysis=analysis,
                ManagedRetainedDeltaBytes=heapAfter-heapBefore,ProcessCumulativePeakWorkingSetBytes=process.PeakWorkingSet64});
            Console.WriteLine($"{Path.GetFileName(file)}: settings={analysis.Settings.Length} metadata={analysis.Settings.Count(s=>s.MetadataComplete)} readers={analysis.Readers.Length} features={analysis.Features.Count(f=>f.CompleteWithinScope)} time={analysis.ElapsedMilliseconds}ms limits={analysis.BudgetExceeded}");
        }
        File.WriteAllText(output,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
    }
    internal static void Holdout(string root,string output)
    {
        using var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"manifest.json")));var results=new List<object>();
        foreach(var fixture in manifest.RootElement.GetProperty("fixtures").EnumerateArray()){
            var name=fixture.GetProperty("name").GetString()!;var files=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var file in fixture.GetProperty("files").EnumerateArray()){
                if(!file.TryGetProperty("sha256",out var expected))continue;
                var relative=file.GetProperty("path").GetString()!;
                if(relative.Split('/').Any(p=>p is ".." or ".")||Path.IsPathRooted(relative))throw new InvalidDataException("Unsafe holdout member.");
                var bytes=File.ReadAllBytes(Path.Combine(root,name,relative));if(EvidencePolicy.Id(bytes)!=expected.GetString())throw new InvalidDataException("Frozen holdout modified.");
                if(EvidencePolicy.SourcePath(relative))files.Add(relative,Encoding.UTF8.GetString(bytes));
            }
            GC.Collect();var before=GC.GetTotalMemory(true);var analysis=AdaptiveSemanticAnalyzer.Analyze(files);var after=GC.GetTotalMemory(true);
            using var process=Process.GetCurrentProcess();process.Refresh();
            results.Add(new{Name=name,Commit=fixture.GetProperty("commit").GetString(),Analysis=analysis,InputFiles=files.Count,
                ManagedRetainedDeltaBytes=after-before,ProcessCumulativePeakWorkingSetBytes=process.PeakWorkingSet64});
            Console.WriteLine($"{name}: settings={analysis.Settings.Length} metadata={analysis.Settings.Count(s=>s.MetadataComplete)} readers={analysis.Readers.Length} completeSubproofs={analysis.Features.Count(f=>f.CompleteWithinScope)} limits={analysis.BudgetExceeded}");
        }
        File.WriteAllText(output,JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
