using System.IO;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class SemanticPhase3BChecks
{
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase3b logical macro lines digit separators and stringification retain syntax balance",Lexing);
        yield return("phase3b typed migration predicate preserves unsigned sentinel and missing-key semantics",Sentinel);
        yield return("phase3b equivalent Boolean predicates reduce to identical interval decisions",BooleanEquivalence);
        yield return("phase3b changed defaults writer effects and unsupported calls cannot match operation proof",OperationNegatives);
        yield return("phase3b reader-to-reader comparisons and invalid string operands remain incomplete",UnsupportedTypes);
        yield return("phase3b Boolean constant conversion follows C++ zero and nonzero semantics",BooleanConstants);
        yield return("phase3b object macro API shadowing is detected",ObjectMacro);
        yield return("phase3b transitive helper constants and lookup bindings close only the pure subset",Closure);
        yield return("phase3b authenticated receipt rebind preserves independent changes and rejects changed helpers",Receipt);
        yield return("phase3b fabricated closure witnesses and omitted dependencies are rejected",TamperedClosure);
        yield return("phase3b full Hosted gate requires build context evidence and complete dependency graph",Completeness);
        yield return("phase3b genuine Hosted obligations remain separate from source facts and write permission",Genuine);
    }
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    private static CppContractIndex Index(string code)=>new(new Dictionary<string,string>{{MfgUpstreamSettingsAnalyzer.Prefix+"novel.hpp",code}},new ContractBudget(default));
    internal static string Operation(string predicate=""){
        if(predicate.Length==0)predicate="GetPrivateProfileIntW(L\"S\",L\"Modern\",-1,L\"Example.ini\")==-1 && (GetPrivateProfileIntW(L\"S\",L\"LegacyA\",0,L\"Example.ini\")!=0 || GetPrivateProfileIntW(L\"S\",L\"LegacyB\",0,L\"Example.ini\")!=0)";
        return "void Arbitrary(){if("+predicate+"){WritePrivateProfileStringW(L\"S\",L\"Modern\",L\"1\",L\"Example.ini\");WritePrivateProfileStringW(L\"S\",L\"LegacyA\",nullptr,L\"Example.ini\");WritePrivateProfileStringW(L\"S\",L\"LegacyB\",nullptr,L\"Example.ini\");}}";
    }
    private static ConfigOperationProof Proof(string code)=>ConfigOperationSemantics.ReadOperations(Index(code)).Single();
    private static void Lexing(){
        var code="""
        #define DECLARE(name) \
          if (name) { Consume(#name); \
          Complete(); }
        constexpr unsigned long long delay=2'000'000'000ull;
        void Function(){ DECLARE(delay) }
        """;
        var index=Index(code);Check(!index.Diagnostics.Any(d=>d.Code is "UnbalancedSyntax" or "IncompleteBlock" or "UnterminatedLiteral"),"Valid C++ macro/digit tokens broke balance.");
        Check(index.Macros["DECLARE"].Body.Any(t=>t.Text=="#")&&index.Blocks.Any(b=>b.Name=="Function"),"Stringification or function index lost.");
        Check(Index("void Broken(){").Diagnostics.Any(d=>d.Code=="UnbalancedSyntax"),"Real incomplete region ignored.");
    }
    private static void Sentinel(){var a=Proof(Operation());Check(a.Complete&&a.Readers.Any(r=>r.Key=="Modern"&&r.Default==-1)&&a.Attempts.Count(w=>w.Value is null)==2&&a.PartitionAssignments>0,"Sentinel migration operation missing.");
        var b=Proof(Operation().Replace("L\"Modern\",-1","L\"Modern\",0"));Check(b.Complete&&a.Identity!=b.Identity,"Absent setting sentinel became a normal zero fallback.");}
    private static void BooleanEquivalence(){
        const string a="GetPrivateProfileIntW(L\"S\",L\"A\",0,L\"Example.ini\")";const string b="GetPrivateProfileIntW(L\"S\",L\"B\",0,L\"Example.ini\")";
        var expressions=new[]{a+"!=0 || "+b+"!=0","!("+a+"==0 && "+b+"==0)",a+">=1 || "+b+">0",b+"!=0 || "+a+"!=0"};
        var proofs=expressions.Select(p=>Proof(Operation(p))).ToArray();Check(proofs.All(p=>p.Complete)&&proofs.Select(p=>p.Identity).Distinct().Count()==1,"Equivalent typed Boolean forms lost behavior identity.");
    }
    private static void OperationNegatives(){
        var a=Proof(Operation());
        foreach(var source in new[]{Operation().Replace("==-1","==0"),Operation().Replace("L\"1\"","L\"0\""),Operation().Replace("L\"Modern\",-1","L\"Modern\",0"),Operation().Replace("if(","if(UnknownEffect() && "),Operation().Replace(";WritePrivateProfileStringW",";HiddenEffect();WritePrivateProfileStringW"),"#if FUTURE_VARIANT\n"+Operation()+"\n#endif"}){
            var b=Proof(source);Check(!b.Complete||b.Identity!=a.Identity,"Changed/unknown operation preserved a complete equivalent proof.");}
    }
    private static void UnsupportedTypes(){
        const string read="GetPrivateProfileIntW(L\"S\",L\"A\",0,L\"Example.ini\")";
        Check(!Proof(Operation(read+"<"+read.Replace("L\"A\"","L\"B\""))).Complete,"Finite intervals incorrectly proved correlated readers.");
        Check(!Proof(Operation().Replace("L\"S\",L\"Modern\",-1","7,L\"Modern\",-1")).Complete,"Numeric pointer operand treated as string.");
    }
    private static void ObjectMacro(){var r=AdaptiveSemanticAnalyzer.Analyze(new Dictionary<string,string>{{"scope.cpp","#define GetPrivateProfileIntW Evil\n bool F(){return GetPrivateProfileIntW(L\"S\",L\"K\",0,L\"X.ini\")!=0;}"}});
        Check(!r.Features.Any(f=>f.Scope=="PureConfigReaderFunction"&&f.CompleteWithinScope)&&r.Readers.All(r=>r.Unresolved.Contains("ShadowedExternalApi")),"Object macro replaced an intrinsic without invalidation.");}
    private static void BooleanConstants(){
        var literal=Proof(Operation().Replace("L\"Modern\",-1","L\"Modern\",1"));
        var alias=Proof("constexpr bool Nonzero=2;"+Operation().Replace("L\"Modern\",-1","L\"Modern\",Nonzero"));
        Check(literal.Complete&&alias.Complete&&literal.Identity==alias.Identity,"Boolean constant retained its unconverted initializer.");
    }
    private const string Pure="constexpr int Default=0; bool Helper(){return GetPrivateProfileIntW(L\"S\",L\"K\",Default,L\"X.ini\")!=0;} bool Root(){return Helper();} bool Independent(){return false;}";
    private static SemanticDependencyClosure Capture(string code){var index=Index(code);return SemanticProofClosure.Capture(index,index.Blocks.Single(b=>b.Name=="Root"));}
    private static void Closure(){var a=Capture(Pure);var b=Capture(Pure.Replace("Default=0","Default=1"));
        Check(a.Closed&&a.Witnesses.Count(w=>w.Role=="FunctionDefinition")==2&&a.Witnesses.Any(w=>w.Role=="ResolvedConstant")&&a.SemanticIdentity!=b.SemanticIdentity,"Transitive constants/helper closure incomplete.");
        Check(!Capture(Pure.Replace("return Helper();","UnknownEffect();return Helper();")).Closed,"Hidden root effect lost.");}
    private static EvidenceSnapshot Snapshot(string code,string version){var bytes=Encoding.UTF8.GetBytes(code);return new(1,new(EvidencePolicy.Repository,version,version,1,2,"fixture.addon64",EvidencePolicy.AssetUrl(version,"fixture.addon64"),new(new string('A',64),4096,version+".0","Amd64","NotChecked"),new string('b',40),new string('c',40),ProvenanceState.OfficialReleaseBound,BuildEvidenceState.Unknown,DateTimeOffset.UtcNow),[new(MfgUpstreamSettingsAnalyzer.Prefix+"novel.hpp",EvidencePolicy.GitBlob(bytes),EvidencePolicy.Id(bytes),code)]);}
    private static void Receipt(){var root=Path.Combine(Path.GetTempPath(),"RenoDX-Phase3B",Guid.NewGuid().ToString("N"));try{
        var store=new AdaptiveEvidenceStore(root);var previous=store.Put(Snapshot(Pure,"9.0.0"));var a=Capture(Pure);SemanticProofClosure.Save(store,previous,a);
        var independent=Pure.Replace("Independent(){return false;}","Independent(){return true;}");var next=store.Put(Snapshot(independent,"9.0.1"));
        Check(SemanticProofClosure.ReuseReceipt(store,previous,a,next,Capture(independent)),"Unrelated function invalidated a closed reader receipt.");
        var changed=Pure.Replace("Default=0","Default=1");var last=store.Put(Snapshot(changed,"9.0.2"));
        Check(!SemanticProofClosure.ReuseReceipt(store,previous,a,last,Capture(changed))&&store.Find("9.0.0").Snapshot is not null,"Helper/default mutation reused stale proof or removed old version.");
    }finally{if(Directory.Exists(root))Directory.Delete(root,true);}}
    private static void TamperedClosure(){var root=Path.Combine(Path.GetTempPath(),"RenoDX-Phase3B",Guid.NewGuid().ToString("N"));try{
        var store=new AdaptiveEvidenceStore(root);var id=store.Put(Snapshot(Pure,"9.1.0"));var a=Capture(Pure);
        foreach(var bad in new[]{a with{Witnesses=a.Witnesses.Take(1).ToArray()},a with{Witnesses=a.Witnesses.Select((w,i)=>i==0?w with{RegionSha256=new string('0',64)}:w).ToArray()},a with{Identity=new string('0',64)}}){
            bool refused=false;try{SemanticProofClosure.Save(store,id,bad);}catch(InvalidDataException){refused=true;}Check(refused,"Fabricated closure receipt accepted.");}
    }finally{if(Directory.Exists(root))Directory.Delete(root,true);}}
    private static void Completeness(){var o=new SemanticObligation("Required",true,ObligationVerdict.Proven,"Claim",[],[],[],[],[],HostedSemanticObligations.Recognizer);
        Check(!new HostedObligationReport("D3D12",[o]).CompleteSourceContract&&!new HostedObligationReport("D3D12",[]).CompleteSourceContract,"Empty evidence/obligation set certified full contract.");
        Check(!new HostedObligationReport("Unknown",[o]).AuthorizesWrite,"Shadow grant leaked.");}
    private static void Genuine(){foreach(var version in new[]{"1.10.0","1.10.1"}){
        var source=Rc2HostedChecks.ContractSource(version);var a=AdaptiveSemanticAnalyzer.Analyze(source.Files);
        Check(!a.BudgetExceeded&&a.HostedObligations is not null&&!a.HostedObligations.CompleteSourceContract&&!a.HostedObligations.AuthorizesWrite,"Partial/genuine source was promoted without closure.");
        Check(a.HostedObligations!.Obligations.Any(o=>o.Id=="Hosted.ReaderDefaults"&&o.Verdict==ObligationVerdict.Proven),"Genuine -1/0 reader evidence missing.");
    }}
}
