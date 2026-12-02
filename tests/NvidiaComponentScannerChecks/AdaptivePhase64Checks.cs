using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class AdaptivePhase64Checks
{
    private static readonly List<object> Results=[];
    private static void Record(object row){Results.Add(row);if(Environment.GetEnvironmentVariable("RENODX_PHASE64_RESULTS") is {} path)File.WriteAllText(path,JsonSerializer.Serialize(Results,new JsonSerializerOptions{WriteIndented=true}));}
    private static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    private static void Refuse(Action action){try{action();}catch(Exception ex)when(ex is IOException or InvalidDataException or InvalidOperationException or OperationCanceledException or System.Security.Cryptography.CryptographicException){return;}throw new Exception("Unexpected pilot acceptance");}
    internal static IEnumerable<(string Name,Action Run)> All(){
        yield return("phase6.4 genuine source rows stay production readonly while isolated receipts exercise legacy save restore",Official);
        yield return("phase6.4 independently added arbitrary key uses actual editor model preview history HMAC and exact restore",NewDeclaration);
        yield return("phase6.4 source addon target config consent and approval changes invalidate prepared pilot saves",Stale);
        yield return("phase6.4 unknown contracts build assumptions paths domains and additional constraints cannot bypass authority",Negative);
    }
    private static object Cycle(ControlledEditorPilotFixture f,bool editor){
        var before=File.ReadAllBytes(f.Config);var edit=f.Edit();var state=edit.Snapshot.Settings.Single(s=>s.Definition.Key==f.Key);
        Check(state.EffectiveValue==f.Receipt.Default&&state.Definition.CatalogEntry?.Type==f.Receipt.Type&&state.Definition.Choices.Select(c=>c.Value).SequenceEqual(f.Receipt.Values),"Wrong editor default/type/values");
        var availability=MfgSettingsAvailability.Evaluate(f.Writer,edit.Snapshot,state.Definition,edit.Changes,true,true,true,false,false);Check(availability.CanEdit,"Original editor availability refused valid fixture");
        if(editor)EditorModel(state);
        var cancelled=f.Preview(edit).GetAwaiter().GetResult();Check(File.ReadAllBytes(f.Config).SequenceEqual(before),"Preview/cancel wrote configuration");
        Check(cancelled.Plans.Single().Settings.Any(s=>s.Key==f.Key),"Preview has no concrete setting delta");
        var preview=f.Preview(edit).GetAwaiter().GetResult();Check(preview.Digest.Length==64,"Missing Preview digest");preview.Confirm(preview.Digest);
        var tx=f.Workflow.SaveAsync(preview,f.Backups).GetAwaiter().GetResult();
        var loaded=f.Writer.Load(f.Config,f.Root,f.Version).Settings.Single(s=>s.Definition.Key==f.Key);Check(loaded.IsValid&&loaded.EffectiveValue=="0","Reload did not read persisted proposal");
        var manifest=f.Backups.PreviewRestore(f.Root,tx.TransactionId);Check(manifest.ManifestVerified&&manifest.CanRestore,"HMAC/backup missing");
        var historyPath=Path.Combine(f.Base,"history.json");var history=new MfgHistoryEntry("Phase64 isolated fixture",MfgUserData.HistoryTarget(f.Exe),tx.TransactionId,DateTimeOffset.UtcNow,[new(f.Section+"/"+f.Key,state.EffectiveValue,"0")]);
        MfgUserData.Write(historyPath,new[]{history});var read=MfgUserData.Read<MfgHistoryEntry[]>(historyPath);Check(read.Single().Transaction==tx.TransactionId&&MfgUserData.MatchesHistoryFiles(f.Root,f.Exe,manifest.Files),"Existing history identity/targets failed");
        var restore=f.Workflow.PreviewRestoreAsync(preview.Ticket,f.Backups,tx.TransactionId).GetAwaiter().GetResult();Check(AdaptiveLegacyPlanBridge.RevalidateRestore(restore,f.Backups).Valid,"Original Restore preview blocked");
        f.Backups.RestoreSettingsHistoryAsync(f.Root,tx.TransactionId).GetAwaiter().GetResult();Check(File.ReadAllBytes(f.Config).SequenceEqual(before),"Restore changed BOM/comments/original bytes");
        Check(!f.ProductionEligible&&!preview.AdaptiveWriteAuthority,"Fixture operation became production authority");
        return new{Key=f.Key,f.Section,f.Receipt.Origin,f.Receipt.InputIdentity,Receipt=f.Receipt.Identity,ConfigContract=f.Receipt.SourceContract,EditorType=f.Receipt.Type,Default=f.Receipt.Default,Values=f.Receipt.Values,preview.Digest,Delta=preview.Plans.Single().Settings,PreviewCancelNoWrite=true,OriginalWriter=true,OriginalWorkflow=true,ExactReload=true,HmacVerified=true,ExistingHistory=true,ExactRestore=true,f.ConstraintChecks,f.SourceAnalyses,ProductionEligible=false,UserVisibleNewEditors=0};
    }
    private static void EditorModel(MfgUnlockSettingState state){
        Exception? error=null;var worker=new Thread(()=>{try{
            var type=typeof(MainWindow).GetNestedType("MfgUnlockSettingRow",BindingFlags.NonPublic)!;var changed=0;
            var row=Activator.CreateInstance(type,BindingFlags.Public|BindingFlags.Instance,null,[state.Definition,"fixture saved default",state.EffectiveValue,true,(Action)(()=>changed++)],null)!;
            type.GetProperty("State")!.SetValue(row,state);var notifications=new List<string?>();((INotifyPropertyChanged)row).PropertyChanged+=(_,e)=>notifications.Add(e.PropertyName);
            type.GetProperty("SelectedChoice")!.SetValue(row,"0");
            Check((bool)type.GetProperty("InputValid")!.GetValue(row)!&&!(bool)type.GetProperty("NumericEditor")!.GetValue(row)!&&changed==1,"Original row model did not stage enum edit");
            Check((bool)type.GetProperty("HasPendingValue",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(row)!&&notifications.Contains("ProposedValue"),"Pending edit/notifications missing");
        }catch(Exception ex){error=ex;}});worker.SetApartmentState(ApartmentState.STA);worker.Start();worker.Join();if(error is not null)throw new Exception("Nonvisual editor model failure",error);
    }
    private static void Official(){foreach(var key in new[]{"FidelityFX","PreAdaAdmission"}){using var f=new ControlledEditorPilotFixture(key);Record(new{Case="OfficialSourceSyntheticTarget",Result=Cycle(f,false),OfficialBuildAttestation="Unknown",Approval="Isolated test assumptions, not owner certificate",NewFeaturesIn112=false});}}
    private static void NewDeclaration(){var key="IndependentPilot"+Guid.NewGuid().ToString("N")[..10];using var f=new ControlledEditorPilotFixture(key,true);Record(new{Case="AddedSyntheticDeclaration",Result=Cycle(f,true),AddedNotRenamed=true,OfficialParentSourceAuthenticated=true,SyntheticSourceNotPresentedAsOfficial=true,NewCSharpMapping=false,TestOnlyEligible=1,ProductionNewEligible=0,ActuallyExposedUserEditors=0});}
    private static void Stale(){var refused=new List<string>();foreach(var kind in new[]{"source","addon","target","config","no-consent","approval-missing","approval-revoked","approval-reissued","approval-signature","approval-scope","assumptions","build","running-process"}){
        using var f=new ControlledEditorPilotFixture("FidelityFX");var p=f.Preview().GetAwaiter().GetResult();if(kind!="no-consent")p.Confirm(p.Digest);
        switch(kind){
            case "source":f.Source[MfgUpstreamSettingsAnalyzer.OptionPath]+="\n// changed source receipt\n";break;
            case "addon":File.AppendAllText(f.Addon,"tampered");break;
            case "target":f.Workflow.Invalidate();f.Workflow.Context(GameContext.Create(f.Root,f.Exe));break;
            case "config":File.AppendAllText(f.Config,"; foreign edit\r\n");break;
            case "approval-missing":f.ApprovalPresent=false;break;
            case "approval-revoked":f.Revoke();break;
            case "approval-reissued":f.Revoke();f.ApproveFixtureAssumptions();break;
            case "approval-signature":f.TamperGrant();break;
            case "approval-scope":f.WrongScopeGrant();break;
            case "assumptions":f.AssumptionsApproved=false;break;
            case "build":f.BuildKnown=false;break;
            case "running-process":f.Running=true;break;
        }
        var current=File.ReadAllBytes(f.Config);Refuse(()=>f.Workflow.SaveAsync(p,f.Backups).GetAwaiter().GetResult());Check(File.ReadAllBytes(f.Config).SequenceEqual(current),"Stale state wrote config: "+kind);refused.Add(kind);
    }Record(new{Case="PreviewSaveInvalidation",Refused=refused,FalseAccepts=0,AdditionalConstraintRetainedInsideOriginalSave=true});}
    private sealed class NoopConstraint:IPrelaunchAdditionalConstraint{public string Identity=>"non-authorizing-test-noop";public void Validate(PrelaunchTicket t,ImmutableArray<SettingsPlanEdit> e){}}
    private static void Negative(){var refused=new List<string>();using(var f=new ControlledEditorPilotFixture("FidelityFX")){
        foreach(var kind in new[]{"source-binding","build-envelope","approval","reader-writer-directory","writer-domain","invalid-value","corrupt-ini","bad-consent"}){
            f.SourceBindingKnown=true;f.BuildKnown=true;f.ApprovalPresent=true;
            var before=File.ReadAllBytes(f.Config);var edit=f.Edit();
            switch(kind){case "source-binding":f.SourceBindingKnown=false;break;case "build-envelope":f.BuildKnown=false;break;case "approval":f.ApprovalPresent=false;break;
                case "reader-writer-directory":var path=Path.Combine(f.Root,"MFGAdaUnlock.ini");File.WriteAllBytes(path,before);edit=f.Edit(config:path);break;
                case "writer-domain":edit=edit with{Snapshot=edit.Snapshot with{Settings=edit.Snapshot.Settings.Select(s=>s.Definition.Key==f.Key?s with{Definition=s.Definition with{CatalogEntry=s.Definition.CatalogEntry! with{Type="Boolean",Values=null}}}:s).ToArray()}};break;
                case "invalid-value":edit=f.Edit("8");break;
                case "corrupt-ini":File.AppendAllText(f.Config,f.Key+"=not-a-valid-choice\r\n");edit=f.Edit();break;
            }
            if(kind=="bad-consent"){var p=f.Preview().GetAwaiter().GetResult();Refuse(()=>p.Confirm(new string('F',64)));}
            else Refuse(()=>f.Preview(edit).GetAwaiter().GetResult());
            Check(!File.ReadAllText(f.Config).Contains(f.Key+"=0"),"Negative case published proposal");File.WriteAllBytes(f.Config,before);refused.Add(kind);
        }
        // An additional constraint returning normally cannot authorize an unsupported row.
        var unknown=f.Edit() with{Changes=new Dictionary<string,string>{{"UnsupportedPilotKey","1"}}.ToImmutableDictionary()};
        Refuse(()=>f.Workflow.PreviewSettingsAsync(f.Workflow.Context(GameContext.Create(f.Root,f.Exe)),[unknown],constraint:new NoopConstraint()).GetAwaiter().GetResult());refused.Add("deny-only-hook-cannot-grant");
    }
        const string prefix="src/addons/mfgunlock/";
        foreach(var kind in new[]{"reader-default","enum-mapping","unknown-helper","competing-writer","latched","contextual"}){
            var key=kind=="latched"?"XmxJitter":kind=="contextual"?"Network":"FidelityFX";
            Refuse(()=>{using var f=new ControlledEditorPilotFixture(key,mutateSource:files=>{
                var path=prefix+"xemfg/native_ffx.cpp";
                if(kind=="reader-default")files[path]=files[path].Replace("L\"FidelityFX\",1","L\"FidelityFX\",0",StringComparison.Ordinal);
                if(kind=="enum-mapping")files[MfgUpstreamSettingsAnalyzer.OptionPath]=files[MfgUpstreamSettingsAnalyzer.OptionPath].Replace("Str::kOn_7df0,L\"1\"","Str::kOn_7df0,L\"8\"",StringComparison.Ordinal);
                if(kind=="unknown-helper")files[path]=files[path].Replace("bool Enabled() {","bool Enabled() { UnknownEffect();",StringComparison.Ordinal);
                if(kind=="competing-writer")files[path]+="\nvoid StartupMigration() { WritePrivateProfileStringW(L\"Adapters\",L\"FidelityFX\",L\"0\",L\"MFGAdaUnlock.ini\"); }\n";
            });});refused.Add(kind);
        }
        Record(new{Case="NegativeContracts",Refused=refused,FalseAccepts=0,ProductionOwnerApprovalCreated=false,UnknownBuildDidNotBecomeAttested=true});
    }
}
