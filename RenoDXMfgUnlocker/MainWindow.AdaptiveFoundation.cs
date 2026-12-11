using System.IO;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private readonly InventoryCoordinator adaptiveInventoryRequests=new();
    private readonly ShadowAnalysisCoordinator adaptiveDecisionRequests=new();
    private AdaptiveEvidenceStore AdaptiveStore=>new(Path.Combine(localDataRoot,"AdaptiveEvidence-v1"));
    private EvidenceObservation? adaptiveProvenance;
    private SemanticAnalysis? adaptiveSemantics;
    private System.Collections.Immutable.ImmutableArray<AdaptiveCapabilityDecision> adaptiveCapabilities=[];
    private void ResetAdaptiveContext(){InvalidatePrelaunchPlans();ClearSettingsSourceReports();adaptiveInventoryRequests.Invalidate();adaptiveDecisionRequests.Invalidate();adaptiveProvenance=null;adaptiveSemantics=null;adaptiveCapabilities=[];}
    private InventoryCoordinator.Request BeginAdaptiveInventory(string root,string exe)=>adaptiveInventoryRequests.Begin(GameContext.Create(root,exe));
    private bool PublishAdaptiveInventory(InventoryCoordinator.Request request,NvidiaComponentScanResult scan)
    {
        if(!SamePath(request.Context.Root,selectedGameRoot)||!SamePath(request.Context.RuntimeExecutable,selectedExe))return false;
        // Invalid or incomplete shadow data never changes legacy installation authority.
        return scan.Inventory is null ? !request.Token.IsCancellationRequested
            :adaptiveInventoryRequests.TryPublish(request,scan.Inventory);
    }
    private async Task CaptureAdaptiveProvenanceAsync(string root,string exe,UpstreamSourceSnapshot source,CancellationToken token)
    {
        var request=adaptiveDecisionRequests.Begin(root+"\0"+exe);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,request.Token);token=linked.Token;
        try {
            var installed=AddonTargetEvidence.Read(root,exe);
            if(EvidencePolicy.StableVersion(installed.Version)!=EvidencePolicy.StableVersion(source.Tag))return;
            using var client=new OfficialAddonEvidenceClient(AdaptiveStore);
            var result=await client.BindAsync(AddonTargetEvidence.AddonPath(exe),source.Tag,Path.GetFileName(AddonTargetEvidence.AddonPath(exe)),false,token);
            if(adaptiveDecisionRequests.IsCurrent(request)&&SamePath(root,selectedGameRoot)&&SamePath(exe,selectedExe)&&installed.IsCurrent())adaptiveProvenance=result;
            if(result.Snapshot is {} snapshot&&result.HistoricalIdentity is {} identity){
                var packet=await Task.Run(()=>{
                    EvidencePolicy.Validate(snapshot);var generation=AdaptiveStore.DevelopmentRulesGeneration();
                    var session=new ReviewAnalysisSession(snapshot.Sources.ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal),token);
                    var analysis=session.Semantics(token);var decisions=AdaptiveCapabilityEngine.FromBoundAnalysis(snapshot,analysis);
                    foreach(var active in AdaptiveStore.ActiveDevelopmentRules())if(active.Document is {} document)decisions=decisions.AddRange(ShadowRuleEngine.Evaluate(document,session,token).Decisions);
                    return (Analysis:analysis,Decisions:decisions,Generation:generation);
                },token);
                if(token.IsCancellationRequested)return;
                AdaptiveSemanticAnalyzer.PersistShadow(AdaptiveStore,identity,packet.Analysis);
                if(SamePath(root,selectedGameRoot)&&SamePath(exe,selectedExe)&&installed.IsCurrent())AdaptiveStore.PublishAtDevelopmentRulesGeneration(packet.Generation,()=>adaptiveDecisionRequests.TryPublish(request,packet.Generation,packet.Generation,()=>{adaptiveSemantics=packet.Analysis;adaptiveCapabilities=packet.Decisions;}));
            }
        }catch(Exception e)when(e is IOException or InvalidDataException or JsonException or System.Security.Cryptography.CryptographicException
            or OperationCanceledException or ArgumentException or System.ComponentModel.Win32Exception){
            // Optional evidence foundation in shadow mode cannot regress the existing source approval workflow.
        }
    }
}
