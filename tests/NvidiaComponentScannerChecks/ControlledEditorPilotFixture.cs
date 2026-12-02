using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RenoDXMfgUnlocker;

// Entire authority/eligibility adapter is in the test assembly. It is not shipped in the app.
// The only application addition is a deny-only constraint at the existing guarded Save boundary.
internal sealed class ControlledEditorPilotFixture:IDisposable,IPrelaunchAdditionalConstraint
{
    internal sealed record RowReceipt(string ParentEvidence,string ParentReleaseIdentity,string InputIdentity,
        string Origin,string ArtifactHash,string ArtifactArchitecture,string Version,string GameIdentity,string ExeHash,
        string ConfigPath,string File,string Section,string Key,string Type,string Default,ImmutableArray<string> Values,
        decimal? Minimum,decimal? Maximum,string DomainIdentity,string SourceContract,string AssumptionsIdentity,string Identity);
    private sealed record FixtureGrant(string Purpose,string Root,string Input,string Artifact,string Receipt,
        string Assumptions,bool FixtureBuildEnvelope,long Generation);
    private const string Purpose="phase6.4-isolated-fixture-assumptions-not-owner-approval";
    private static readonly byte[] GrantDomain=Encoding.UTF8.GetBytes("RenoDX Phase6.4 Test Assumption Grant v1\n");
    private readonly RSA testKey=RSA.Create(2048);
    private readonly string issuer="phase64-fixture-"+Guid.NewGuid().ToString("N");
    private readonly AdaptiveEvidenceStore official;
    private readonly string parentInput,parentRelease,parentEvidence;
    private readonly EvidenceSnapshot parent;
    private readonly string expectedArtifact,expectedExe;
    private readonly bool synthetic;
    private readonly Dictionary<string,ReviewAnalysisSession> sessions=[];
    private byte[]? grant,grantSignature;
    private long generation=1;
    internal readonly string Base=Path.Combine(Path.GetTempPath(),"RenoDX-phase64",Guid.NewGuid().ToString("N"));
    internal string Root=>Path.Combine(Base,"game");
    internal string Runtime=>Path.Combine(Root,"bin");
    internal string Exe=>Path.Combine(Runtime,"Fixture.exe");
    internal string Config=>Path.Combine(Runtime,"MFGAdaUnlock.ini");
    internal string Addon=>AddonTargetEvidence.AddonPath(Exe);
    internal Dictionary<string,string> Source {get;}
    internal string Key {get;}
    internal string Section {get;}
    internal string Version {get;}
    internal RowReceipt Receipt {get;}
    internal MfgSettingsCatalogStore Catalogs {get;}
    internal MfgDynamicSettingsCatalog Catalog {get;}
    internal MfgUnlockSettingsService Writer {get;}
    internal PrelaunchApplicationWorkflow Workflow {get;}
    internal BackupRestoreService Backups {get;}
    internal bool BuildKnown=true,SourceBindingKnown=true,ApprovalPresent=true,AssumptionsApproved=true,Running=false;
    public string Identity=>Id(new{Receipt=Receipt.Identity,generation,Grant=grant is null?"Missing":EvidencePolicy.Id(grant),Signature=grantSignature is null?"Missing":EvidencePolicy.Id(grantSignature),BuildKnown,SourceBindingKnown,ApprovalPresent,AssumptionsApproved});
    internal int ConstraintChecks {get;private set;}
    internal bool ProductionEligible=>false;
    internal int SourceAnalyses=>sessions.Count;
    internal const string InitialReadScope="NormalInitialRead;NoInterveningConfigMutation;NoGameOrUpstreamCodeExecution;FixtureOnlyNotFullStartupProof";
    private static string Id(object o)=>EvidencePolicy.Id(JsonSerializer.SerializeToUtf8Bytes(o));
    private static Dictionary<string,string> Project(EvidenceSnapshot snapshot)=>snapshot.Sources.Where(s=>MfgUpstreamSettingsAnalyzer.SafeSourcePath(s.Path)).ToDictionary(s=>s.Path,s=>s.Text,StringComparer.Ordinal);
    internal ControlledEditorPilotFixture(string key,bool newDeclaration=false,Action<Dictionary<string,string>>? mutateSource=null)
    {
        var dev=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../.."));
        official=new(Path.Combine(dev,"phase6_1/live-evidence"));
        var observed=official.Find("1.12.0");parent=observed.Snapshot??throw new SkipCheckException("Genuine authenticated official source cache required; no fabricated binding fallback");
        EvidencePolicy.Validate(parent);parentEvidence=observed.HistoricalIdentity??throw new InvalidDataException("Missing source object identity");
        Source=Project(parent);parentInput=AdaptiveSemanticAnalyzer.InputIdentity(Source);parentRelease=Id(parent.Binding);Version=parent.Binding.Version;synthetic=newDeclaration;
        if(newDeclaration){
            // A genuinely additional declaration and independent reader, not a renamed production key.
            var option=MfgUpstreamSettingsAnalyzer.OptionPath;var lines=Source[option].Split('\n');var template=lines.Single(l=>l.Contains("L\"FidelityFX\"",StringComparison.Ordinal));
            Source[option]=Source[option].Replace(template,template+"\n"+template.Replace("FidelityFX",key,StringComparison.Ordinal),StringComparison.Ordinal);
            Source[MfgUpstreamSettingsAnalyzer.Prefix+"phase64_fixture_scalar.hpp"]="namespace mfgunlock::phase64_fixture { inline bool ReadFixtureScalar() { const auto ini=backend::Directory()/L\"MFGAdaUnlock.ini\"; return GetPrivateProfileIntW(L\"Adapters\",L\""+key+"\",1,ini.c_str())!=0; } }";
        }
        mutateSource?.Invoke(Source);
        Key=key;var evidence=Analyze();var row=evidence.Settings.Single(r=>r.File=="MFGAdaUnlock.ini"&&r.Key==key);Section=row.Section;
        if(!row.SufficientSourceEvidence)throw new InvalidDataException("Source row lacks conditional proof: "+string.Join(';',row.Open));
        if(Directory.Exists(Base))throw new IOException("Fixture collision");Directory.CreateDirectory(Runtime);AssertFixture();
        File.Copy(Environment.ProcessPath!,Exe);File.Copy(Path.Combine(dev,"independent-1.12.0/renodx-mfgunlock.addon64"),Addon);
        var artifact=ArtifactIdentity.Read(Addon);if(artifact.Sha256!=parent.Binding.Artifact.Sha256||artifact.Size!=parent.Binding.Artifact.Size||artifact.Architecture!=parent.Binding.Artifact.Architecture)throw new InvalidDataException("Observed binary differs from genuine binding");
        expectedArtifact=artifact.Sha256;expectedExe=ArtifactIdentity.Read(Exe).Sha256;
        File.WriteAllText(Config,"; exact fixture original\r\n[Backend]\r\nSelected=DLSSG\r\n[DLSSG]\r\nXmxGenerator=0\r\n"+(Section=="DLSSG"?"":"["+Section+"]\r\n")+"Foreign=preserve\r\n",new UTF8Encoding(true));
        var game=GameContext.Create(Root,Exe);
        var assumptions=Id(new{Scope=InitialReadScope,SourceProperties=row.Properties,Constraints=row.Open,Build="FixtureInspectionArtifactOnly;OfficialBuildRemainsUnknown"});
        var body=new{parentEvidence,parentRelease,row.InputIdentity,Origin=newDeclaration?"SyntheticDerivedFromAuthenticatedParent;notOfficialReleaseSource":"AuthenticOfficialSource;syntheticExecutionTarget",Artifact=expectedArtifact,artifact.Architecture,Version,game.Identity,Exe=expectedExe,Config,Row=row,Assumptions=assumptions};
        Receipt=new(parentEvidence,parentRelease,row.InputIdentity,body.Origin,expectedArtifact,artifact.Architecture,Version,game.Identity,expectedExe,Config,row.File,row.Section,row.Key,row.WriterType,row.Default!,row.Values,row.Minimum,row.Maximum,row.DomainIdentity,row.SourceContractIdentity!,assumptions,Id(body));
        var entry=new MfgCatalogEntry(row.File,row.Section,row.Key,row.WriterType,row.Default!,Version,null,"Advanced","Isolated Phase64 test metadata; parent link is framework evidence, not synthetic declaration provenance.",MfgUpstreamSettingsAnalyzer.Evidence(parent.Binding.Commit,MfgUpstreamSettingsAnalyzer.OptionPath,1),true,row.Values.ToArray(),row.Minimum,row.Maximum);
        using var embedded=typeof(MfgDynamicSettingsCatalog).Assembly.GetManifestResourceStream("RenoDXMfgUnlocker.SettingsCatalog.reviewed-r2.json")!;using var json=JsonDocument.Parse(embedded);
        var entries=json.RootElement.GetProperty("Entries").Deserialize<MfgCatalogEntry[]>()!.Where(e=>!(e.File==row.File&&e.Key==row.Key)).Append(entry).ToArray();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Schema=1,Purpose=MfgDynamicSettingsCatalog.Purpose,KeyId=issuer,Revision=3,Entries=entries});
        var sig=testKey.SignData([..MfgDynamicSettingsCatalog.SignatureDomain,..bytes],HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        Catalogs=new(Path.Combine(Base,"catalogs"),new Dictionary<string,string>{{issuer,Convert.ToBase64String(testKey.ExportSubjectPublicKeyInfo())}});Catalog=Catalogs.Import(bytes,sig);
        // The production verifier must reject the fixture authority even though its local signature is valid.
        try{MfgDynamicSettingsCatalog.Verify(bytes,sig);throw new Exception("Fixture key trusted in production");}catch(InvalidDataException){}
        Writer=new(true,Catalog);Backups=new(Path.Combine(Base,"transactions"),new("Phase64 isolated fixture","bin/Fixture.exe"));
        Workflow=new(Catalogs,new(Path.Combine(Base,"approvals")),new(Path.Combine(Base,"evidence")),_=>Running);
        ApproveFixtureAssumptions();
    }
    private PrelaunchEligibilityEvidence Analyze(){var input=AdaptiveSemanticAnalyzer.InputIdentity(Source);if(!sessions.TryGetValue(input,out var session)){session=new(Source);sessions.Add(input,session);}return session.PrelaunchSettings();}
    private void AssertFixture(){var actual=Path.GetFullPath(Base);var allowed=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RenoDX-phase64"))+Path.DirectorySeparatorChar;
        if(!actual.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(Path.GetFileName(actual),"N",out _))throw new IOException("Nonfixture root rejected");EvidencePolicy.SafePath(Base);
    }
    internal void ApproveFixtureAssumptions(){grant=JsonSerializer.SerializeToUtf8Bytes(new FixtureGrant(Purpose,Base,Receipt.InputIdentity,expectedArtifact,Receipt.Identity,Receipt.AssumptionsIdentity,true,generation));grantSignature=testKey.SignData([..GrantDomain,..grant],HashAlgorithmName.SHA256,RSASignaturePadding.Pss);}
    internal void Revoke()=>generation++;
    public void Validate(PrelaunchTicket ticket,ImmutableArray<SettingsPlanEdit> edits)
    {
        ConstraintChecks++;AssertFixture();
        if(!SourceBindingKnown||!BuildKnown||!ApprovalPresent||!AssumptionsApproved||grant is null||grantSignature is null)throw new InvalidDataException("Pilot64.SourceBuildApprovalOrAssumptionsMissing");
        byte[] signed=[..GrantDomain,..grant];if(!testKey.VerifyData(signed,grantSignature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))throw new InvalidDataException("Pilot64.InvalidFixtureApproval");
        var approved=JsonSerializer.Deserialize<FixtureGrant>(grant)!;
        if(approved!=new FixtureGrant(Purpose,Base,Receipt.InputIdentity,expectedArtifact,Receipt.Identity,Receipt.AssumptionsIdentity,true,generation))throw new InvalidDataException("Pilot64.ApprovalScopeChanged");
        var artifact=ArtifactIdentity.Read(Addon);var bound=official.ApplicationBinding(Version,expectedArtifact).Match;
        if(bound is null||Id(bound.Binding)!=parentRelease||AdaptiveSemanticAnalyzer.InputIdentity(Project(bound))!=parentInput||official.Load(parentEvidence).Binding!=parent.Binding)throw new InvalidDataException("Pilot64.AuthenticParentBindingMissingOrChanged");
        if(artifact.Sha256!=expectedArtifact||artifact.Architecture!=Receipt.ArtifactArchitecture||ArtifactIdentity.Read(Exe).Sha256!=expectedExe)throw new InvalidDataException("Pilot64.ObservedArtifactChanged");
        if(AdaptiveSemanticAnalyzer.InputIdentity(Source)!=Receipt.InputIdentity||!synthetic&&Receipt.InputIdentity!=parentInput)throw new InvalidDataException("Pilot64.StaleSourceReceipt");
        var row=Analyze().Settings.Single(r=>r.File==Receipt.File&&r.Section==Receipt.Section&&r.Key==Receipt.Key);
        if(!row.SufficientSourceEvidence||row.SourceContractIdentity!=Receipt.SourceContract||row.DomainIdentity!=Receipt.DomainIdentity)throw new InvalidDataException("Pilot64.RowApplicabilityChanged");
        if(ticket.Game.Identity!=Receipt.GameIdentity||!ticket.Game.RuntimeExecutable.Equals(Exe,StringComparison.OrdinalIgnoreCase)||!ticket.Game.Root.Equals(Root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Pilot64.TargetChanged");
        foreach(var edit in edits){
            var path=Path.GetFullPath(edit.Snapshot.ConfigPath);EvidencePolicy.SafePath(path);
            if(path!=Receipt.ConfigPath||!Path.GetDirectoryName(path)!.Equals(Path.GetDirectoryName(ticket.Game.RuntimeExecutable),StringComparison.OrdinalIgnoreCase)||Path.GetFileName(path)!=Receipt.File||edit.Snapshot.AllowedRoot!=Root||edit.Writer.ConfigFileName!=Receipt.File)throw new InvalidDataException("Pilot64.ReaderAndWriterDirectoryMismatch");
            if(edit.Changes.Count!=1||!edit.Changes.ContainsKey(Receipt.Key))throw new InvalidDataException("Pilot64.RowScopeMismatch");
            var d=edit.Snapshot.Settings.Single(s=>s.Definition.Key==Receipt.Key).Definition.CatalogEntry??throw new InvalidDataException("Pilot64.MissingTypedWriter");
            if(d.File!=Receipt.File||d.Section!=Receipt.Section||d.Key!=Receipt.Key||d.Type!=Receipt.Type||d.Default!=Receipt.Default||!(d.Values??[]).SequenceEqual(Receipt.Values)||d.Minimum!=Receipt.Minimum||d.Maximum!=Receipt.Maximum)throw new InvalidDataException("Pilot64.WriterDomainMismatch");
        }
    }
    internal SettingsPlanEdit Edit(string value="0",string? config=null)=>new(Writer,Writer.Load(config??Config,Root,Version),new Dictionary<string,string>{{Key,value}}.ToImmutableDictionary());
    internal Task<PreparedSettingsSave> Preview(SettingsPlanEdit? edit=null)=>Workflow.PreviewSettingsAsync(Workflow.Context(GameContext.Create(Root,Exe)),[edit??Edit()],constraint:this);
    internal void TamperGrant(){grantSignature![0]^=1;}
    internal void WrongScopeGrant(){grant=JsonSerializer.SerializeToUtf8Bytes(new FixtureGrant(Purpose,Base,Receipt.InputIdentity,expectedArtifact,new string('F',64),Receipt.AssumptionsIdentity,true,generation));grantSignature=testKey.SignData([..GrantDomain,..grant],HashAlgorithmName.SHA256,RSASignaturePadding.Pss);}
    public void Dispose(){Workflow?.Invalidate();testKey.Dispose();AssertFixture();var full=Path.GetFullPath(Base);if(Directory.Exists(full))Directory.Delete(full,true);}
}
