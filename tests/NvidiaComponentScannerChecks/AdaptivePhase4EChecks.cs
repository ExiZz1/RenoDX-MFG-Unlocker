using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase4EChecks
{
    private const string Prefix="src/addons/mfgunlock/";
    private static string Root=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
    private static readonly List<object> Results=[];
    private static Dictionary<string,string> Read(string path){using var j=JsonDocument.Parse(File.ReadAllText(path));return j.RootElement.GetProperty("files").EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.GetString()!);}
    private static Dictionary<string,string> Files()=>Read(Path.Combine(Root,"phase3/training/1.10.1.case.json")).Where(p=>p.Key==Prefix+"backend_selection.hpp"||p.Key==Prefix+"config_store.hpp"||p.Key==Prefix+"sl_host.hpp").ToDictionary(p=>p.Key,p=>p.Value);
    private static BoundaryRequest Backend()=>new("Hosted.Backend.PreferenceReader",BoundaryAdapter.BackendPreferenceReader,[new("ReadMode",Prefix+"backend_selection.hpp"),new("Effective",Prefix+"backend_selection.hpp")]);
    private static BoundaryRequest Wanted()=>new("Hosted.Activation.Wanted",BoundaryAdapter.HostedActivationWanted,[new("Wanted",Prefix+"sl_host.hpp"),..Backend().Roots]);
    private static string? Local(IslandObservation o)=>o.Closure.Inventory.FirstOrDefault(f=>f.Category=="LocalDescriptorIdentity")?.Detail;
    private static void Check(bool v,string why){if(!v)throw new InvalidOperationException(why);}
    private static void Save(){if(Environment.GetEnvironmentVariable("RENODX_PHASE4E_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Results,new JsonSerializerOptions{WriteIndented=true}));}
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase4e backend declaration visibility audit refuses late headers without changing real source proof",BackendAudit);
        yield return("phase4e real Wanted observation separates local predicate latch consumers and open timing",Actual);
        yield return("phase4e predefined Activation positives preserve local observations without full compatibility claims",Positives);
        yield return("phase4e critical Activation changes never acquire a positive full compatibility result",Negatives);
        yield return("phase4e Activation shares immutable source and remains isolated from owner authority and stale context",Isolation);
    }
    private static void BackendAudit(){var source=Files();var session=new ReviewAnalysisSession(source);var backend=session.Observe(Backend());Check(backend.Closure.Complete&&backend.Closure.Identity=="A120A595113B29D9F4E9E78DBE6E2594DB7AB594A9D383FD61DCE5D928C8907E","Actual backend contract changed");
        var text=source[Prefix+"backend_selection.hpp"].Split('\n');source[Prefix+"backend_selection.hpp"]=string.Join('\n',text.Where(l=>!l.StartsWith("#include",StringComparison.Ordinal)).Concat(text.Where(l=>l.StartsWith("#include",StringComparison.Ordinal))));
        var bad=new ReviewAnalysisSession(source).Observe(Backend());Check(!bad.Closure.Complete&&bad.Closure.OpenCriticalLinks.Contains("InterfaceIncludeNotVisibleAtDefinition"),"Late interfaces accepted");
        Results.Add(new{Corpus="BackendAudit",RealComplete=backend.Closure.Complete,backend.Closure.Identity,LateHeadersRejected=true,OwnerApproved=false});Save();}
    private static void Actual(){var s=new ReviewAnalysisSession(Files());var o=s.Observe(Wanted());Check(Local(o) is not null,"Actual local Wanted pattern missing: "+string.Join(";",o.Closure.OpenCriticalLinks));
        Check(!o.Closure.Complete&&o.Closure.OpenCriticalLinks.Contains("FirstInvocationAndConsumerEventOrderNotProven")&&o.Closure.OpenCriticalLinks.Contains("BackendOwnerApprovalStillPending"),"Incomplete scope promoted");
        Check(o.Closure.Inventory.Any(f=>f.Category=="PossibleConsumer"&&f.Detail.Contains("OnDevice",StringComparison.Ordinal)),"OnDevice consumer omitted");
        Results.Add(new{Corpus="ActualWanted",LocalIdentity=Local(o),o.InputIdentity,o.Closure.Complete,Open=o.Closure.OpenCriticalLinks,Inventory=o.Closure.Inventory});Save();}
    private static IEnumerable<(string Name,Func<string,string> Edit)> PositiveCases(){
        yield return("comments",s=>s.Replace("inline bool Wanted()","/* observation */ inline bool Wanted()"));
        yield return("whitespace",s=>s.Replace("return backend::Read()","return\tbackend::Read()"));
        yield return("line-ending",s=>s.Replace("\r\n","\n").Replace("\n","\r\n"));
        yield return("ini-local-name",s=>s.Replace("const auto ini = backend::Directory()","const auto settingsPath = backend::Directory()").Replace("ini.c_str()","settingsPath.c_str()"));
        yield return("latch-local-name",s=>s.Replace("bool wanted =","bool remembered =").Replace("return wanted;","return remembered;"));
        yield return("implicit-legacy-nonzero",s=>s.Replace("L\"HostStreamline\", 0, ini.c_str()) != 0","L\"HostStreamline\", 0, ini.c_str())"));
        yield return("implicit-modern-nonzero",s=>s.Replace("L\"AddFrameGeneration\", 0, ini.c_str()) != 0","L\"AddFrameGeneration\", 0, ini.c_str())"));
        yield return("reversed-legacy-nonzero",s=>s.Replace("GetPrivateProfileIntW(L\"DLSSG\", L\"HostStreamline\", 0, ini.c_str()) != 0","0 != GetPrivateProfileIntW(L\"DLSSG\", L\"HostStreamline\", 0, ini.c_str())"));
        yield return("reversed-modern-nonzero",s=>s.Replace("GetPrivateProfileIntW(L\"DLSSG\", L\"AddFrameGeneration\", 0, ini.c_str()) != 0","0 != GetPrivateProfileIntW(L\"DLSSG\", L\"AddFrameGeneration\", 0, ini.c_str())"));
        yield return("independent-release-label",s=>s+"\n// future release 99.42, no contract change\n");
    }
    private static void Positives(){var baseline=new ReviewAnalysisSession(Files()).Observe(Wanted());foreach(var c in PositiveCases()){
        var source=Files();source[Prefix+"sl_host.hpp"]=c.Edit(source[Prefix+"sl_host.hpp"]);var next=new ReviewAnalysisSession(source).Observe(Wanted());
        Check(Local(next)==Local(baseline)&&Local(next) is not null&&!next.Closure.Complete,c.Name+" local observation changed: "+string.Join(";",next.Closure.OpenCriticalLinks));Results.Add(new{Corpus="PositiveActivation",c.Name,LocalDescriptor="Same",FullBoundary="Unknown"});}Save();}
    private static IEnumerable<(string Name,string Before,string After)> NegativeCases(){
        yield return("backend-value","backend::Read() == backend::Kind::DlssG","backend::Read() == backend::Kind::XeMfg");
        yield return("effective-not-saved","backend::Read() == backend::Kind::DlssG","backend::Effective(backend::Read()) == backend::Kind::DlssG");
        yield return("modern-default","L\"AddFrameGeneration\", 0, ini.c_str()","L\"AddFrameGeneration\", 1, ini.c_str()");
        yield return("legacy-default","L\"HostStreamline\", 0, ini.c_str()","L\"HostStreamline\", 1, ini.c_str()");
        yield return("legacy-key","L\"HostStreamline\", 0, ini.c_str()","L\"OtherLegacy\", 0, ini.c_str()");
        yield return("legacy-predicate","L\"HostStreamline\", 0, ini.c_str()) != 0","L\"HostStreamline\", 0, ini.c_str()) == 0");
        yield return("profile-read-order","L\"HostStreamline\", 0, ini.c_str()) != 0 ||\n            GetPrivateProfileIntW(L\"DLSSG\", L\"AddFrameGeneration\"","L\"AddFrameGeneration\", 0, ini.c_str()) != 0 ||\n            GetPrivateProfileIntW(L\"DLSSG\", L\"HostStreamline\"");
        yield return("latch-removed","static const bool wanted","const bool wanted");
        yield return("latch-mutable","static const bool wanted","static bool wanted");
        yield return("latch-capture","bool wanted = []","bool wanted = [&]");
        yield return("return-changed","return wanted;","return !wanted;");
        yield return("source-helper","return backend::Read()","return UnknownBackend()");
        yield return("unknown-effect","const auto ini = backend::Directory() / L\"MFGAdaUnlock.ini\";","UnknownEffect(); const auto ini = backend::Directory() / L\"MFGAdaUnlock.ini\";");
        yield return("condition-and","backend::Kind::DlssG &&","backend::Kind::DlssG ||");
        yield return("legacy-combination","L\"HostStreamline\", 0, ini.c_str()) != 0 ||","L\"HostStreamline\", 0, ini.c_str()) != 0 &&");
        yield return("build-branch","inline bool Wanted()","#if UNKNOWN_BUILD\ninline bool Wanted()");
        yield return("profile-macro","#pragma once","#pragma once\n#define GetPrivateProfileIntW OtherRead");
        yield return("call-order","if (!Wanted() || device == nullptr)","if (device == nullptr || !Wanted())");
    }
    private static void Negatives(){var baseline=new ReviewAnalysisSession(Files()).Observe(Wanted());foreach(var c in NegativeCases()){
        var source=Files();var text=source[Prefix+"sl_host.hpp"];Check(text.Contains(c.Before,StringComparison.Ordinal),"No-op fixture "+c.Name);source[Prefix+"sl_host.hpp"]=text.Replace(c.Before,c.After,StringComparison.Ordinal);var next=new ReviewAnalysisSession(source).Observe(Wanted());
        var local=Local(next) is null?"Unknown":Local(next)==Local(baseline)?"Same":"Changed";Check(!next.Closure.Complete,"Full compatibility authorized "+c.Name);Check(local!="Same"||next.Closure.Identity!=baseline.Closure.Identity,"Critical change missed "+c.Name);Results.Add(new{Corpus="NegativeActivation",c.Name,LocalDescriptor=local,FullBoundary="Unknown",Open=next.Closure.OpenCriticalLinks});}Save();}
    private static void Isolation(){var files=Files();var session=new ReviewAnalysisSession(files);var a=session.Observe(Wanted());var b=session.Observe(Wanted());Check(ReferenceEquals(a,b)&&session.ParseCount==1&&session.ObservationHits==1,"Activation reindexed source");
        files[Prefix+"sl_host.hpp"]="tampered";Check(session.Observe(Wanted()).Closure.Identity==a.Closure.Identity,"Mutable source leaked");
        var cert=new OwnerReviewCertificate("unapproved-activation-test",a.Island,ReviewBoundaryValidator.Epoch,a.Closure.Identity,ReviewApproval.Approved,[],[],["NoBinaryOrRuntimeAttestation"],[]);Check(new ReviewApplicabilityService(new PendingOwnerReviewVerifier()).Evaluate(a,cert).State==ReviewApplicability.PendingOwnerApproval,"Forged approval authenticated");
        var coordinator=new ShadowAnalysisCoordinator();var old=coordinator.Begin("A");_ =coordinator.Begin("B");_ =coordinator.Begin("A");Check(!coordinator.IsCurrent(old),"Old context current");Save();}
    internal static void Case(string input,string output){var watch=Stopwatch.StartNew();var session=new ReviewAnalysisSession(Read(input));var parsed=watch.Elapsed.TotalMilliseconds;var backend=session.Observe(Backend());var observation=session.Observe(Wanted());var elapsed=watch.Elapsed.TotalMilliseconds;watch.Restart();_ =session.Observe(Wanted());var warm=watch.Elapsed.TotalMilliseconds;
        var record=new{session.InputIdentity,BackendReady=backend.Closure.Complete,BackendIdentity=backend.Closure.Identity,BackendOwner="PendingOwnerApproval",ActivationState="NeedsBoundaryEvidence",observation.Closure.Complete,LocalIdentity=Local(observation),Open=observation.Closure.OpenCriticalLinks,Inventory=observation.Closure.Inventory,session.ParseCount,session.ObservationHits,ParseMs=parsed,TotalMs=elapsed,WarmMs=warm,ProductionPermissions=0};File.WriteAllText(output,JsonSerializer.Serialize(record,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine("Backend="+record.BackendReady+"; WantedLocal="+(record.LocalIdentity is not null)+"; "+record.ActivationState);}
}
