using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using RenoDXMfgUnlocker;

internal static class Adaptive171Checks
{
    private static void Require(bool accepted, string message)
    {
        if (!accepted) throw new InvalidDataException(message);
    }

    private static EvidenceSnapshot Snapshot(string version)
    {
        var root = Environment.GetEnvironmentVariable("RENODX_TEST_STANDALONE_EVIDENCE")
            ?? throw new SkipCheckException("Official evidence cache required.");
        return new AdaptiveEvidenceStore(root).Find(version, MfgAssetKind.Standalone).Snapshot
            ?? throw new InvalidDataException("Missing verified observation " + version);
    }

    internal static void Autonomous()
    {
        foreach (var version in new[]{"1.12.2","1.13.0"})
        {
            var snapshot = Snapshot(version);
            var files = snapshot.Sources.ToDictionary(s => s.Path, s => s.Text);
            var session = new ReviewAnalysisSession(files);
            var reads = DirectPreferenceRead.Discover(session);
            var analysis = MfgUpstreamSettingsAnalyzer.Analyze(new(snapshot.Binding.Tag, snapshot.Binding.Commit,
                files.Where(f => MfgUpstreamSettingsAnalyzer.SafeSourcePath(f.Key)).ToDictionary()), default);
            var finding = analysis.Findings.Single(f => f.Id == "MFGAdaUnlock.ini|Adapters|FidelityFX");
            var metadata = finding.DeclaredMetadata ?? finding.Definition;
            var witness = reads.Single(r => r.Id == finding.Id);
            Require(witness.MatchesDeclaration(session) && witness.Default == "1" && metadata is {Type:"Boolean"} && metadata.Default == witness.Default, "Reader/declaration mismatch: " + finding.Reason);
            Console.WriteLine($"{version} {snapshot.Binding.Commit} {witness.Id} default={witness.Default} {witness.Reader} line {witness.Source.Line}");
            Console.WriteLine($"Parsed {analysis.ParsedCount}/{analysis.DeclarationCount}, FrameWarp metadata {analysis.Findings.Count(f=>f.Section=="FrameWarp" && f.DeclaredMetadata!=null)}");
            var texts = UpstreamPanelStrings.TryRead(files);
            Require(texts != null && finding.Label == texts["kFidelityfxInput_29f5"], "Wrong string ordinal");
            var modified = new Dictionary<string,string>(files);
            var original = files[UpstreamPanelStrings.KeysPath];
            modified[UpstreamPanelStrings.KeysPath] = original.Replace("kFidelityfxInput_29f5,", "// new, independent group\nkFidelityfxInput_29f5,");
            Require(UpstreamPanelStrings.TryRead(modified)?["kFidelityfxInput_29f5"] == finding.Label, "Comment shifted label");
            modified[UpstreamPanelStrings.KeysPath] = original.Replace("kFidelityfxInput_29f5,", "// spliced \\\nkFidelityfxInput_29f5,");
            Require(UpstreamPanelStrings.TryRead(modified) == null, "Spliced comment accepted");
            var backend = session.Observe(new("Hosted.Backend.PreferenceReader", BoundaryAdapter.BackendPreferenceReader,
                [new("ReadMode",StandaloneSettingsContract.Prefix+"backend_selection.hpp"),new("Effective",StandaloneSettingsContract.Prefix+"backend_selection.hpp")]));
            Console.WriteLine($"Backend closure={backend.Closure.Complete} {string.Join(",", backend.Closure.OpenCriticalLinks.Take(3))}");
            Require(backend.Closure.Complete, "Backend reader obligations incomplete");
            var storage = session.SettingsContracts();
            foreach(var m in storage.Mechanisms.Where(m=>m.Id.StartsWith("Storage.")))
                Console.WriteLine($"{m.Id} {m.State} {string.Join(",",m.Open.Take(2))}");
            var indexed = session.IndexedScalars();
            var warp = indexed.Reads.Where(r => r.Section=="FrameWarp").ToArray();
            Console.WriteLine($"Indexed reads {indexed.Reads.Length}, FrameWarp {warp.Length}, transfer rows {indexed.Rows.Length}, open {string.Join(",",indexed.Open.Take(3))}");
            // Later passes add an unmodelled loop to CurrentLook. Only the independent
            // enum-to-table read survives. Do not treat the whole transfer as proven.
            Require(indexed.Reads.Count(r => r.Section=="DLSS5" && r.Key=="Intensity")==1 &&
                indexed.Rows.All(r=>r.Key!="Intensity" && !r.AuthorizesWrite) &&
                indexed.Open.Any(reason => reason.StartsWith("Consumer:CurrentLook:")), "Unsafe look transfer or lost read");
            if (version == "1.13.0")
                Require(warp.Length == 8 && warp.Single(r=>r.Key=="Enabled").Ordinal==0 &&
                    warp.Single(r=>r.Key=="MaxLeadMs").Ordinal==5, "Incorrect indexed option mapping");
            var prelaunch = session.PrelaunchSettings();
            Require(session.ParseCount == 1 && ReferenceEquals(indexed,session.IndexedScalars()), "Reparsed shared session");
            if (version == "1.13.0")
            {
                Require(prelaunch.Settings.Count(s=>s.Section=="FrameWarp" &&
                    s.Open.Contains("IndexedConsumerFirstUseAndCacheOrderUnverified") && !s.SufficientSourceEvidence)==8,
                    "Indexed evidence lost or prematurely promoted");
                var member = warp[0].Consumer.File;
                var mutation = new Dictionary<string,string>(files);
                mutation[member] = mutation[member].Replace("kEnabled, kMaxDegrees", "kEnabled = 2, kMaxDegrees");
                var rejected = new ReviewAnalysisSession(mutation).IndexedScalars();
                Require(!rejected.Reads.Any(r=>r.Section=="FrameWarp") && rejected.Reads.Any(r=>r.Section=="DLSS5" && r.Key=="Intensity"),
                    "Changed index accepted or unrelated reader discarded");
            }
            Console.WriteLine($"Prelaunch {prelaunch.Settings.Count(s=>s.SufficientSourceEvidence)} / {prelaunch.Settings.Length}");
            foreach(var s in prelaunch.Settings.Where(s=>s.Key=="FidelityFX" || s.Section=="FrameWarp").Take(3))
                Console.WriteLine($"{s.Section}.{s.Key} {string.Join(",",s.Open.Take(5))}");
            var source = files[witness.Source.File];
            bool Found(string text) => DirectPreferenceRead.Discover(new ReviewAnalysisSession(
                new Dictionary<string,string>{{witness.Source.File, text}})).Any(r => r.Id == finding.Id && r.Default == witness.Default);
            Require(Found(source.Replace("const auto ini=", "const auto /* path */ configPath=").Replace("ini.c_str()", "configPath.c_str()")), "Equivalent rename");
            Require(!Found(source.Replace("L\"FidelityFX\",1", "L\"FidelityFX\",0")), "Changed default");
            Require(!Found(source.Replace("return GetPrivateProfileIntW", "Reset(); return GetPrivateProfileIntW")), "Added side effect");
        }
    }

    internal static void Transaction()
    {
        var asset = Environment.GetEnvironmentVariable("RENODX_TEST_REAL_PROXY")
            ?? throw new SkipCheckException("Official Standalone binary required");
        using var fixture = new StandalonePhase1Checks.Fixture();
        var game = fixture.Game;
        var snapshot = Snapshot("1.13.0");
        fixture.Store.Put(snapshot);
        File.Copy(asset,Path.Combine(game.RuntimeDirectory,"dxgi.dll"));
        var file = StandaloneSettingsContract.Observe(game);
        var bound = StandaloneSettingsContract.Bind(fixture.Store,file);
        var editors = StandaloneSettingsContract.Review(bound);
        Console.WriteLine($"Autonomous groups: {editors}");
        Require(editors.HasFlag(StandaloneEditors.FidelityFx),"No direct reader activation");
        var ini = Path.Combine(game.RuntimeDirectory,"MFGAdaUnlock.ini");
        var others = new[]{"ReShade.ini","MFGUnlock-Core.ini"}.Select(n=>Path.Combine(game.RuntimeDirectory,n)).ToArray();
        foreach(var path in others) File.WriteAllText(path,"[Adapters]\r\nFidelityFX=1\r\n");
        File.WriteAllText(ini,"; preserve\r\n[Adapters]\r\nFidelityFX=1\r\n[Other]\r\nFidelityFX=1\r\n");
        var original=File.ReadAllBytes(ini);
        var (writer,loaded)=StandaloneSettingsContract.ReadSettings(game,file,MfgDynamicSettingsCatalog.ReviewedFallback(),editors);
        var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(game.Root,"..","catalog")),
            new(Path.Combine(game.Root,"..","approvals")),fixture.Store,_=>false);
        writer.SetAdaptive(AdaptiveHostSettings.Additional(bound));
        loaded=writer.Load(ini,game.Root,file.Artifact.Version);
        Console.WriteLine("Editors: " + string.Join(",",loaded.Settings.Select(s=>s.Definition.Key)));
        var changes=System.Collections.Immutable.ImmutableDictionary<string,string>.Empty.Add("FidelityFX","0");
        var plan=flow.PreviewSettingsAsync(flow.Context(game),[new(writer,loaded,changes)]).GetAwaiter().GetResult();
        Require(plan.Plans.Single().Actions.Single().TargetPath==ini && File.ReadAllBytes(ini).SequenceEqual(original),"Preview target");
        plan.Confirm(plan.Digest);
        var tx=flow.SaveAsync(plan,fixture.Backup).GetAwaiter().GetResult();
        var saved=writer.Load(ini,game.Root,file.Artifact.Version);
        Require(saved.Settings.Single(s=>s.Definition.Key=="FidelityFX").EffectiveValue=="0" &&
            File.ReadAllText(ini).Contains("[Other]\r\nFidelityFX=1") &&
            fixture.Backup.PreviewRestore(game.Root,tx.TransactionId).ManifestVerified,"Saved or HMAC mismatch");
        fixture.Backup.RestoreSettingsHistoryAsync(game.Root,tx.TransactionId).GetAwaiter().GetResult();
        Require(File.ReadAllBytes(ini).SequenceEqual(original) && others.All(p=>File.ReadAllText(p)=="[Adapters]\r\nFidelityFX=1\r\n"),"Restore/host isolation");
        Require(editors==StandaloneEditors.All,"Missing historical standalone editor");
        var extras=AdaptiveHostSettings.Additional(bound);
        Require(extras.Count(d=>d.Section=="FrameWarp")==13 && extras.Any(d=>d.Key=="WindowScale") &&
            extras.All(d=>d.Key is not ("Enabled" or "RuntimePath")), "Unexpected automatic domains");
        ExerciseSettings(fixture,writer,ini,original,file.Artifact.Version,true);
        var addon=Environment.GetEnvironmentVariable("RENODX_TEST_REAL_ADDON") ?? throw new SkipCheckException("Official Add-on required");
        using var second=new StandalonePhase1Checks.Fixture();
        var addonGame=second.Game;
        File.Copy(addon,AddonTargetEvidence.AddonPath(addonGame.RuntimeExecutable));
        var target=AddonTargetEvidence.Read(addonGame.Root,addonGame.RuntimeExecutable);
        var cache=new AdaptiveEvidenceStore(Environment.GetEnvironmentVariable("RENODX_TEST_STANDALONE_EVIDENCE")!);
        var verified=cache.ApplicationBinding(target.Version,target.Hash).Match ?? throw new InvalidDataException("Add-on binding");
        second.Store.Put(verified);
        var service=new MfgUnlockSettingsService(true,MfgDynamicSettingsCatalog.ReviewedFallback());
        service.SetAdaptive(AdaptiveHostSettings.Additional(verified));
        var config=Path.Combine(addonGame.RuntimeDirectory,"MFGAdaUnlock.ini");
        File.WriteAllBytes(config,original);
        ExerciseSettings(second,service,config,original,target.Version,false);
        var debug=service.DefinitionsFor(target.Version).Single(d=>d.AdaptiveIdentity=="MFGAdaUnlock.ini|FrameWarp|Debug");
        var alias=debug with { Section="Panel",CatalogEntry=debug.CatalogEntry! with {Section="Panel"},AdaptiveIdentity="MFGAdaUnlock.ini|Panel|Debug" };
        service.SetAdaptive([debug,alias]);
        File.WriteAllText(config,"[FrameWarp]\r\nDebug=0\r\nEnabled=0\r\n[Panel]\r\nDebug=1\r\n");
        var scoped=service.Load(config,addonGame.Root,target.Version);
        var scopedBytes=service.CreateUpdatedBytes(scoped,new Dictionary<string,string>{{debug.EditId,"1"},{alias.EditId,"0"}});
        Require(System.Text.Encoding.UTF8.GetString(scopedBytes)=="[FrameWarp]\r\nDebug=1\r\nEnabled=0\r\n[Panel]\r\nDebug=0\r\n","Ambiguous edit target");
        try { service.CreateUpdatedBytes(scoped,new Dictionary<string,string>{{"Debug","1"}}); throw new Exception("Unscoped editor accepted"); }
        catch(InvalidDataException){}
        var diagnostics=new RuntimeDiagnosticsService();
        RuntimeDiagnosticReport Report()=>diagnostics.InspectAsync(addonGame.RuntimeExecutable,addonGame.Root).GetAwaiter().GetResult();
        Require(Report().Messages.Any(m=>m.Summary=="Optional Frame Warp runtime not detected."),"Missing optional component");
        File.WriteAllText(Path.Combine(addonGame.RuntimeDirectory,"nvngx_latewarp.dll"),"not a runtime");
        Require(Report().Messages.Any(m=>m.Summary=="Frame Warp file found. Loading unverified." && m.Details!.StartsWith("Not checked")),"False runtime proof");
    }

    private static void ExerciseSettings(StandalonePhase1Checks.Fixture fixture,MfgUnlockSettingsService writer,
        string path,byte[] before,string version,bool standalone)
    {
        var game=fixture.Game;
        var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(game.Root,"..","catalog")),
            new(Path.Combine(game.Root,"..","approvals")),fixture.Store,_=>false);
        var initial=writer.Load(path,game.Root,version);
        var values=System.Collections.Immutable.ImmutableDictionary.CreateBuilder<string,string>();
        foreach(var state in initial.Settings.Where(s=>s.Definition.AdaptiveIdentity!=null))
        {
            var entry=state.Definition.CatalogEntry!;
            values.Add(state.Definition.EditId,entry.Type=="Boolean" ? entry.Default=="0"?"1":"0" : entry.Maximum!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        Require(values.Count==17 && new[]{"PerfOverlayKey","PerfOverlayScale","PerfOverlayOpacity"}.All(k=>values.ContainsKey("MFGAdaUnlock.ini|Overlay|"+k)), "Unexpected dynamic editors: "+string.Join(",",values.Keys));
        if (standalone)
        {
            values.Add("Selected","XeMFG");
            values.Add("XmxGenerator","0");
            foreach(var setting in initial.Settings.Where(s=>s.Definition.AdaptiveIdentity==null &&
                s.Definition.Key is not ("Selected" or "XmxGenerator")))
            {
                var definition=setting.Definition;
                values.Add(definition.Key,definition.Choices.FirstOrDefault(c=>c.Value!=setting.EffectiveValue)?.Value ?? "2");
            }
        }
        var changes=values.ToImmutable();
        var preview=flow.PreviewSettingsAsync(flow.Context(game),[new(writer,initial,changes)]).GetAwaiter().GetResult();
        Require(File.ReadAllBytes(path).SequenceEqual(before),"Preview wrote data");
        preview.Confirm(preview.Digest);
        var tx=flow.SaveAsync(preview,fixture.Backup).GetAwaiter().GetResult();
        var after=writer.Load(path,game.Root,version);
        foreach(var (key,value) in changes)
            Require(after.Settings.Single(s=>s.Definition.EditId==key).EffectiveValue==value,"Reload failed "+key);
        fixture.Backup.RestoreSettingsHistoryAsync(game.Root,tx.TransactionId).GetAwaiter().GetResult();
        Require(File.ReadAllBytes(path).SequenceEqual(before),"Byte restore mismatch");
        Console.WriteLine($"Standalone={standalone} verified {changes.Count} keys");
    }

    internal static void Fallback()
    {
        var snapshot = Snapshot("1.12.2");
        var binding = snapshot.Binding;
        var sources = snapshot.Sources.Where(s => s.Path.StartsWith(StandaloneSettingsContract.Prefix) && s.Path[StandaloneSettingsContract.Prefix.Length..] is "backend_selection.hpp" or "standalone/standalone_main.cpp" or "advanced_settings.hpp" or "xemfg/native_ffx.cpp" or "addon.cpp" or "xmx_generator.hpp" or "config_store.hpp").ToDictionary(s => s.Path, s => s.Sha256);
        var contract = new HostContract(binding.AssetName,binding.ReleaseId,binding.AssetId,binding.Tag,
            binding.Commit,binding.Artifact.Sha256,"D3D12",["FidelityFx","GenerationMethod"],sources);
        using var key = RSA.Create(2048);
        var keys = new Dictionary<string,string>{{"fixture",Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())}};
        var directory = Directory.CreateTempSubdirectory("RenoDX171-");
        try
        {
            var store = new MfgHostCatalogStore(directory.FullName, keys);
            byte[] Sign(byte[] bytes) => key.SignData((byte[])[..MfgHostCatalog.Domain,..bytes],
                HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            byte[] Pack(long revision) => JsonSerializer.SerializeToUtf8Bytes(
                new HostCatalogDocument(2,MfgHostCatalog.Purpose,"fixture",revision,[contract]));
            void Reject(Action operation)
            {
                try { operation(); }
                catch (InvalidDataException) { return; }
                throw new InvalidDataException("Unexpected acceptance");
            }
            var first = JsonSerializer.SerializeToUtf8Bytes(
                new HostCatalogDocument(2,MfgHostCatalog.Purpose,"fixture",1,[contract with {Groups=["GenerationMethod"]}]));
            var signed = Sign(first);
            Reject(() => MfgHostCatalog.Verify(first,signed));
            Reject(() => store.Import(Pack(2),signed));
            Reject(() => store.Import(first,key.SignData((byte[])[..MfgDynamicSettingsCatalog.SignatureDomain,..first],HashAlgorithmName.SHA256,RSASignaturePadding.Pss)));
            var initial = store.Import(first,signed);
            const ReShadeGraphicsApi api = ReShadeGraphicsApi.Direct3D12;
            Require(!initial.OwnerAuthenticated && initial.Observe(snapshot,api) ==
                StandaloneEditors.GenerationMethod, "Initial contract");
            var expanded=Pack(2);
            var active=store.Import(expanded,Sign(expanded));
            var real=Snapshot("1.13.0");
            var b=real.Binding;
            var files=real.Sources.Where(s=>s.Path.StartsWith(StandaloneSettingsContract.Prefix) &&
                s.Path[StandaloneSettingsContract.Prefix.Length..] is "addon.cpp" or "advanced_settings.hpp" or "backend_selection.hpp" or "config_store.hpp" or "addon_framewarp.inl" or "standalone/standalone_main.cpp").ToDictionary(s=>s.Path,s=>s.Sha256);
            var scalar=new MfgCatalogEntry("MFGAdaUnlock.ini","FrameWarp","MaxDegrees","Integer","10","1.7.0",null,
                "Advanced","Maximum angle in degrees.",$"https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/{b.Commit}/{StandaloneSettingsContract.Prefix}addon_framewarp.inl",true,Minimum:1,Maximum:30);
            byte[] Reviewed(MfgCatalogEntry value)=>JsonSerializer.SerializeToUtf8Bytes(
                new HostCatalogDocument(2,MfgHostCatalog.Purpose,"fixture",99,[new(b.AssetName,b.ReleaseId,b.AssetId,b.Tag,b.Commit,b.Artifact.Sha256,"D3D12",[],files,[value])]));
            var bytes=Reviewed(scalar);
            var reviewed=MfgHostCatalog.Verify(bytes,Sign(bytes),keys);
            Require(reviewed.Scalars(real).Single().AdaptiveIdentity=="MFGAdaUnlock.ini|FrameWarp|MaxDegrees" &&
                reviewed.Scalars(snapshot).Length==0 && !reviewed.OwnerAuthenticated,"Scalar scope");
            foreach(var bad in new[]{"Enabled","RuntimePath","TraceCsv"})
            {
                var unsafeBytes=Reviewed(scalar with {Key=bad});
                Reject(()=>MfgHostCatalog.Verify(unsafeBytes,Sign(unsafeBytes),keys));
            }
            Require(active.Observe(snapshot,api)==(StandaloneEditors.GenerationMethod|StandaloneEditors.FidelityFx) &&
                store.Applicable(snapshot).Groups==StandaloneEditors.None,"Revision expansion or authority separation");
            if(Environment.GetEnvironmentVariable("RENODX_ALPHA1_OFFICIAL_ASSET") is {} binary)
            {
                using var f=new StandalonePhase1Checks.Fixture();
                f.Store.Put(snapshot);
                File.Copy(binary,Path.Combine(f.Game.RuntimeDirectory,"dxgi.dll"));
                var host=StandaloneSettingsContract.Observe(f.Game);
                var ini=Path.Combine(f.Game.RuntimeDirectory,"MFGAdaUnlock.ini");
                File.WriteAllText(ini,"[Adapters]\r\nFidelityFX=1\r\n");
                var original=File.ReadAllBytes(ini);
                var (writer,loaded)=StandaloneSettingsContract.ReadSettings(f.Game,host,MfgDynamicSettingsCatalog.ReviewedFallback(),active.Observe(snapshot,api));
                var flow=new PrelaunchApplicationWorkflow(new(Path.Combine(directory.FullName,"catalog")),
                    new(Path.Combine(directory.FullName,"approvals")),f.Store,_=>false);
                var edits=System.Collections.Immutable.ImmutableDictionary<string,string>.Empty.Add("FidelityFX","0");
                var plan=flow.PreviewSettingsAsync(flow.Context(f.Game),[new(writer,loaded,edits)]).GetAwaiter().GetResult();
                plan.Confirm(plan.Digest);
                var tx=flow.SaveAsync(plan,f.Backup).GetAwaiter().GetResult();
                Require(writer.Load(ini,f.Game.Root,host.Artifact.Version).Settings.Single(s=>s.Definition.Key=="FidelityFX").EffectiveValue=="0","Catalog editor reload");
                f.Backup.RestoreSettingsHistoryAsync(f.Game.Root,tx.TransactionId).GetAwaiter().GetResult();
                Require(File.ReadAllBytes(ini).SequenceEqual(original),"Catalog restore");
                Console.WriteLine("V2 1 -> 2, new FidelityFX group; real 1.12.2 writer independently authorized and restored.");
            }
            sources[StandaloneSettingsContract.Prefix+"advanced_settings.hpp"] = new string('A',64);
            var second = Pack(3);
            store.Import(second,Sign(second));
            Reject(() => store.Import(first,signed));
            Reject(() => store.Import(second,Sign(second)));
            Require(store.Load()?.Observe(snapshot,api) == StandaloneEditors.GenerationMethod, "Group isolation or LKG");
            sources[StandaloneSettingsContract.Prefix+"standalone/standalone_main.cpp"] = new string('B',64);
            var third = Pack(4);
            Require(store.Import(third,Sign(third)).Observe(snapshot,api) == StandaloneEditors.None, "Shared host change");
            sources.Remove(StandaloneSettingsContract.Prefix+"backend_selection.hpp");
            var incomplete = Pack(5);
            Reject(() => store.Import(incomplete,Sign(incomplete)));
            Require(store.Load()?.Revision == 4, "Invalid import replaced the head");
        }
        finally { directory.Delete(true); }
    }
}
