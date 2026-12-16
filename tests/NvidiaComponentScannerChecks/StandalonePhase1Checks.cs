using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RenoDXMfgUnlocker;

internal static class StandalonePhase1Checks
{
    internal static (string Name, Action Run)[] All() =>
    [
        ("rc4 actual Standalone Witcher configuration verified editors and Restore", StandaloneSettings),
        ("rc5 Standalone reuses four protected Add-on editors with scoped denial and Restore", SharedXeMfgSettings),
        ("rc5 fix1 Intel Wizard previews verified Standalone host and restores pinned runtime", StandaloneIntel),
        ("v170 Standalone diagnostics separates disk files from passive Core log and saved XMX", StandaloneDiagnostics),
        ("rc3 separate MFG source results mode draft and profile isolation", SettingsPresentation),
        ("alpha1 fix1 removal requires unchanged managed Add-on and closed game", AddonRemoval),
        ("alpha1 release kinds and ambiguous asset rejection", ReleaseKinds),
        ("alpha1 official Standalone PE version and ReShade separation", RealAsset),
        ("alpha1 independent binary bindings and retained Add-on approval", Evidence),
        ("alpha1 install update rollback and byte-exact Restore", Transactions),
        ("phase2 standalone action agrees with authenticated recovery", Transactions),
        ("phase2 pinned 1.12.2 declarations and INI key counts", Phase2Pinned),
        ("alpha1 rejects unsafe slots stale previews and host conflicts", Blocked),
        ("alpha1 isolated Home views localization and read-only settings", Presentation)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void StandaloneDiagnostics()
    {
        using var fixture=new Fixture();
        var game=fixture.Game;
        var proxy=Path.Combine(game.RuntimeDirectory,"dxgi.dll");
        File.WriteAllBytes(proxy,Pe("1.12.2"));
        foreach(var name in new[] {"audio.ini","dlc.ini","engine.ini","freecamera.ini","gameplay.ini"})
            File.WriteAllText(Path.Combine(game.RuntimeDirectory,name),"[Game]\nx=1");
        File.WriteAllText(Path.Combine(game.RuntimeDirectory,"MFGAdaUnlock.ini"),"[Backend]\nSelected=DLSSG\n[DLSSG]\nXmxGenerator=1");
        var core=Path.Combine(game.RuntimeDirectory,"MFGUnlock-Core.log");
        // The official Standalone core still produces this inherited initialization header.
        File.WriteAllText(core,$"18:35:17:465 [ 1224] | INFO  | Initializing crosire's ReShade version '1.12.2.0' (64-bit) loaded from '{proxy}' into '{game.RuntimeExecutable}' (0x1234) ...\n"
            +"18:35:18:000 [ 1224] | INFO  | [MFG Unlock] mfgunlock: xmx fixture runtime observation\n");
        var report=new RuntimeDiagnosticsService().InspectAsync(game.RuntimeExecutable,game.Root).GetAwaiter().GetResult();
        Check(report.Inventory!.Files.Any(file=>Path.GetFileName(file.Path)=="audio.ini"),"Fixture did not exercise the broad inventory.");
        Check(report.SessionEvidence is { } session && session.Any(line=>line.StartsWith("Recorded XMX evidence")) &&
            !session.Any(line=>line.Contains(".ini",StringComparison.OrdinalIgnoreCase)) &&
            report.Statuses.Any(line=>line.StartsWith("Generation configuration: XeMFG DLSS-G · saved preference only")) &&
            report.Statuses.Any(line=>line.StartsWith("XMX: Not verified")) &&
            !report.Messages.Any(message=>message.Summary=="No ReShade log was found."),
            "Standalone logs, saved config or session evidence were misclassified.");
        File.AppendAllText(core,"mfgunlock standalone: dormant\n");
        report=new RuntimeDiagnosticsService().InspectAsync(game.RuntimeExecutable,game.Root).GetAwaiter().GetResult();
        Check(report.Messages.Any(message=>message.Summary.Contains("dormant mode")&&!message.CurrentSession) &&
            !report.SessionEvidence!.Any(line=>line.StartsWith("Recorded XMX evidence")), "Dormant Core log conferred runtime evidence.");
    }

    private static EvidenceSnapshot OfficialStandalone(Fixture fixture, string proxy)
    {
        var standalone=StandaloneSettingsContract.Observe(fixture.Game);
        if(Environment.GetEnvironmentVariable("RENODX_TEST_STANDALONE_EVIDENCE") is { } cache)
        {
            var stored=StandaloneSettingsContract.Bind(new AdaptiveEvidenceStore(cache),standalone);
            fixture.Store.Put(stored);
            return stored;
        }
        using var client=new OfficialAddonEvidenceClient(fixture.Store);
        var result=client.BindAsync(proxy,"1.12.2",MfgReleaseAsset.StandaloneName).GetAwaiter().GetResult();
        Check(result.Snapshot is not null&&!result.Offline,"Official binding failed: "+result.Status);
        return result.Snapshot!;
    }

    private static void StandaloneIntel()
    {
        var binaryPath=Environment.GetEnvironmentVariable("RENODX_ALPHA1_OFFICIAL_ASSET") ?? throw new SkipCheckException("Official Standalone fixture required.");
        var evidencePath=Environment.GetEnvironmentVariable("RENODX_TEST_STANDALONE_EVIDENCE") ?? throw new SkipCheckException("Verified Standalone evidence required.");
        var cachePath=Environment.GetEnvironmentVariable("RENODX_TEST_INTEL_CACHE") ?? throw new IntelFixtureUnavailableException();
        using var fixture=new Fixture();
        var game=fixture.Game;
        var proxy=Path.Combine(game.RuntimeDirectory,"dxgi.dll");
        var root=Path.Combine(game.Root,"..","intel-cache");
        var cache=Path.Combine(root,IntelRuntimeService.Commit);
        Directory.CreateDirectory(cache);
        foreach(var asset in IntelRuntimeService.Assets) File.Copy(Path.Combine(cachePath,asset.Name),Path.Combine(cache,asset.Name));
        var package=new VerifiedIntelRuntime(cache);
        var running=false;
        string OldVersion(string file)=>Path.GetFileName(file)=="libxess_fg.dll"?"1.2.2.118":"1.2.1.13";
        var service=new IntelRuntimeService(root,null,OldVersion,_=>running,fixture.Store);
        IntelInstallPlan Preview(GameContext? context=null, IntelIntegration integration=IntelIntegration.D3D12) =>
            service.PreviewAsync(package,context??game,game.RuntimeDirectory,true,integration).GetAwaiter().GetResult();
        File.WriteAllBytes(proxy,Pe(null));
        Reject(()=>Preview());
        File.Copy(binaryPath,proxy,true);
        Reject(()=>Preview()); // A recognizable binary alone has no authority.
        var file=StandaloneSettingsContract.Observe(game);
        var bound=StandaloneSettingsContract.Bind(new AdaptiveEvidenceStore(evidencePath),file);
        fixture.Store.Put(bound);
        Check(StandaloneSettingsContract.HasReviewedIntelLoader(bound),"Official loader and Intel catalog were not verified.");
        var altered=bound with { Sources=bound.Sources.Where(s=>!s.Path.EndsWith("/dependency_catalog.json",StringComparison.Ordinal)).ToArray() };
        Check(!StandaloneSettingsContract.HasReviewedIntelLoader(altered),"Missing dependency contract was accepted.");
        File.WriteAllText(Path.Combine(game.RuntimeDirectory,"libxess_fg.dll"),"original 1.2.2.118");
        File.WriteAllText(Path.Combine(game.RuntimeDirectory,"libxell.dll"),"original 1.2.1.13");
        var oldBytes=Directory.EnumerateFiles(game.RuntimeDirectory).ToDictionary(path=>path,File.ReadAllBytes);
        Reject(()=>Preview(game with { SelectedApi=ReShadeGraphicsApi.Unknown }));
        Reject(()=>Preview(game with { SelectedApi=ReShadeGraphicsApi.Vulkan },IntelIntegration.VulkanExperimental));
        running=true;
        Reject(()=>Preview());
        running=false;
        var addon=AddonTargetEvidence.AddonPath(game.RuntimeExecutable);
        File.WriteAllText(addon,"second host");
        Reject(()=>Preview());
        File.Delete(addon);
        var legacy=Preview();
        Check(legacy.HostPath==proxy && legacy.StandaloneBinding?.AssetId==bound.Binding.AssetId &&
            legacy.Entries.Count(row=>row.Action=="Replace existing")==2,"Standalone Preview lost the runtime pair or host binding.");
        var input=new PlanInput(AdaptivePreparationOperation.IntelRuntimeUpdate,legacy.Inventory,
            new(1,0,0,0,"Unknown","Unknown","NoProductionRules","NoProductionRules"),
            new(SourceCompatibility.Unknown,ProvenanceState.Unknown,EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Unknown,
                EvidenceSatisfaction.Unknown,EvidenceSatisfaction.Satisfied,RuntimeActivity.NotObserved),null,null,[],[],[]);
        var projected=AdaptiveLegacyPlanBridge.Intel(AdaptiveLegacyPlanBridge.WithIntelPackage(input,package),legacy);
        Check(projected.WatchedFiles.Any(stamp=>stamp.Path==proxy) && projected.ReleaseBinding==bound.Binding &&
            projected.Actions.All(action=>Path.GetDirectoryName(action.TargetPath)==game.RuntimeDirectory),"Installation Plan omitted verified host or widened the destination.");
        var moved=Path.Combine(game.RuntimeDirectory,"winmm.dll");
        File.Move(proxy,moved);
        Reject(()=>service.InstallAsync(package,legacy,true,fixture.Backup).GetAwaiter().GetResult());
        File.Move(moved,proxy);
        running=true;
        Reject(()=>service.InstallAsync(package,legacy,true,fixture.Backup).GetAwaiter().GetResult());
        running=false;
        Check(oldBytes.All(entry=>File.ReadAllBytes(entry.Key).SequenceEqual(entry.Value)),"A refused operation changed the target.");
        var installed=service.InstallAsync(package,legacy,true,fixture.Backup).GetAwaiter().GetResult()!;
        Check(Preview().Entries.All(row=>!row.IsSelected),"Installed pinned runtime did not revalidate.");
        fixture.Backup.RestoreAsync(game.Root,installed.TransactionId).GetAwaiter().GetResult();
        Check(oldBytes.All(entry=>File.ReadAllBytes(entry.Key).SequenceEqual(entry.Value)) &&
            Directory.EnumerateFiles(game.RuntimeDirectory).Count()==oldBytes.Count,"Restore did not recover exact original bytes and layout.");
        Check(new UiLocalization().ValidateCatalogs().Count==0,"Localization catalog mismatch.");
    }

    private static void SettingsPresentation() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        object? Call(string name, params object?[] values) =>
            typeof(MainWindow).GetMethod(name, privateInstance)!.Invoke(window, values);
        T Named<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        var before = fixture.Hashes();
        fixture.Edit("Enabled", "0");
        var workflow = (PrelaunchApplicationWorkflow)typeof(MainWindow).GetProperty("Prelaunch", privateInstance)!.GetValue(window)!;
        var game = (GameContext)Call("StandaloneGame")!;
        var ticket = workflow.Context(game);
        Named<RadioButton>("settingsStandalone").IsChecked = true;
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (fixture.Rows.Any() && DateTime.UtcNow < deadline)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Check(!workflow.IsCurrent(ticket) && fixture.Edits().Length == 0, "A mode switch kept the other host's draft or Preview.");

        var addon = new FileInfo(Path.Combine(fixture.Root, MfgReleaseAsset.AddonName));
        var proxy = new FileInfo(Path.Combine(fixture.Root, "dxgi.dll"));
        File.WriteAllBytes(proxy.FullName, Pe("9.8.7"));
        ReleaseBinding Binding(MfgAssetKind kind, string tag, FileInfo file) =>
            new(EvidencePolicy.Repository, tag, tag, 1, 2, kind == MfgAssetKind.Addon ? MfgReleaseAsset.AddonName : MfgReleaseAsset.StandaloneName,
                "", new(new string('F',64), file.Length, tag, "Amd64", "NotChecked"), new string('a',40), new string('b',40),
                ProvenanceState.OfficialReleaseBound, BuildEvidenceState.Unknown, DateTimeOffset.UtcNow);
        UpstreamSettingsAnalysis Findings(string tag, string key) =>
            new(new(tag, new string('a',40), []),
                [new("MFGAdaUnlock.ini","Fixture",key,key,"", "src/addons/mfgunlock/fixture.hpp", 1, null, "")], true);
        Named<Button>("MfgSourcesSectionButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Call("PublishSettingsSource",MfgAssetKind.Addon,game,addon,new string('A',64), Findings("1.10.1","AddonFinding"),
            Binding(MfgAssetKind.Addon,"1.10.1",addon), StandaloneEditors.None, null, null);
        Call("PublishSettingsSource",MfgAssetKind.Standalone,game,proxy,new string('B',64), Findings("9.8.7","StandaloneFinding"),
            Binding(MfgAssetKind.Standalone,"9.8.7",proxy), StandaloneEditors.GenerationMethod, null, null);
        Named<RadioButton>("SourceReadOnlyTab").IsChecked = true;
        Named<RadioButton>("SourcesAddonMode").IsChecked = true;
        Check(Named<TextBox>("SourceList").Text.Contains("AddonFinding") &&
            !Named<TextBox>("UpstreamSettingsDetails").Text.Contains("StandaloneFinding"), "Wrong Add-on source result.");
        Named<RadioButton>("SourcesStandaloneMode").IsChecked = true;
        Check(Named<TextBox>("SourceList").Text.Contains("StandaloneFinding") &&
            !Named<TextBox>("UpstreamSettingsDetails").Text.Contains("AddonFinding"), "Standalone shows the Add-on source result.");
        Named<TextBox>("SourceSearch").Text = "StandaloneFinding";
        Check(Named<TextBox>("SourceList").Text.Contains("StandaloneFinding") && !Named<TextBox>("SourceList").Text.Contains("ForceBorderless"),
            "Source filter did not scope the selected list.");
        Named<TextBox>("SourceSearch").Clear();
        Named<RadioButton>("SourceEditingTab").IsChecked = true;
        var editList = Named<TextBox>("SourceList").Text;
        Check(editList.Contains("Selected") && editList.Contains("XmxGenerator") &&
            !editList.Contains("StandaloneFinding") && !editList.Contains("ForceBorderless"), "Unverified keys entered the editable list.");
        File.AppendAllText(proxy.FullName,"tampered");
        Call("UpdateUpstreamPresentation");
        Check(Named<TextBox>("UpstreamSettingsDetails").Text.Length == 0, "A changed host retained its previous source details.");
        Check(before.All(item => fixture.Hashes()[item.Key] == item.Value), "MFG views wrote a configuration.");
        var profile = new MfgUserProfile(1,"Fixture",[new("MFGAdaUnlock.ini","Backend","Selected","XeMFG")]);
        var standalone = profile with { Host = "Standalone" };
        Check(profile.AppliesTo(false) && !profile.AppliesTo(true) && standalone.AppliesTo(true) && !standalone.AppliesTo(false),
            "Profile can cross host boundaries.");
        Check(LocalizedPresentation.Language.ValidateCatalogs().Count == 0, "The eight localization catalogs differ.");
    });

    private static void StandaloneSettings()
    {
        var path = Environment.GetEnvironmentVariable("RENODX_ALPHA1_OFFICIAL_ASSET") ?? throw new SkipCheckException("Official Standalone fixture required.");
        using var fixture = new Fixture();
        var game = fixture.Game;
        var proxy = Path.Combine(game.RuntimeDirectory, "dxgi.dll");
        File.Copy(path, proxy);
        var official=OfficialStandalone(fixture,proxy);
        var config = Path.Combine(game.RuntimeDirectory, "MFGAdaUnlock.ini");
        var reshade = Path.Combine(game.RuntimeDirectory, "ReShade.ini");
        var core = Path.Combine(game.RuntimeDirectory, "MFGUnlock-Core.ini");
        var sourceFolder = Path.GetDirectoryName(path)!;
        foreach (var target in new[] { config, reshade, core })
            File.Copy(Path.Combine(sourceFolder, Path.GetFileName(target)), target);
        var untouchedReShade = File.ReadAllBytes(reshade);
        var untouchedCore = File.ReadAllBytes(core);
        var original = File.ReadAllBytes(config);
        var running = false;
        var verified = StandaloneSettingsContract.Review(official);
        Check(verified == StandaloneEditors.All,
            $"Release contracts recognized: {verified}.");
        var catalog = MfgDynamicSettingsCatalog.ReviewedFallback();
        var writer = MfgUnlockSettingsService.ForStandalone(catalog, verified);
        WpfCheckHost.Run(() =>
        {
            var data = Path.Combine(game.Root, "..", "desktop-test");
            new AdaptiveEvidenceStore(Path.Combine(data, "AdaptiveEvidence-v1")).Put(official);
            var window = new MainWindow(data);
            try
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var type = typeof(MainWindow);
                type.GetField("selectedExe",flags)!.SetValue(window,game.RuntimeExecutable);
                type.GetField("selectedGameRoot",flags)!.SetValue(window,game.Root);
                type.GetField("mfgCategory",flags)!.SetValue(window,MfgSettingsCategory.Other);
                ((ComboBox)window.FindName("HomeGraphicsApi")).SelectedIndex = 1;
                var load = (Task)type.GetMethod("LoadMfgSettingsAsync",flags)!.Invoke(window,null)!;
                var limit = DateTime.UtcNow.AddSeconds(12);
                while (!load.IsCompleted && DateTime.UtcNow < limit)
                    Dispatcher.CurrentDispatcher.Invoke(() => { },DispatcherPriority.ApplicationIdle);
                Check(load.IsCompleted, "Parameters did not reload.");
                load.GetAwaiter().GetResult();
                type.GetMethod("UpdateMfgSearchPresentation",flags)!.Invoke(window,null);
                var modes = (StackPanel)window.FindName("GenerationModePanel");
                Check(modes.Visibility == Visibility.Visible && modes.Children[0] is WrapPanel buttons &&
                    buttons.Children.OfType<Button>().Count(b => b.IsEnabled) == 3 &&
                    ((Border)modes.Children[1]).Tag is GenerationMethodPresentation { SavedXmx: true, SelectedXmx: true },
                    $"Witcher XMX method is missing, disabled or misread in Other. {modes.Visibility} {modes.Children.Count} {((TextBlock)window.FindName("MfgSettingsStatusText")).Text} {string.Join(",",modes.Children.OfType<WrapPanel>().SelectMany(p=>p.Children.OfType<Button>()).Select(b=>b.IsEnabled))}");
            }
            finally { window.Close(); }
        });
        var flow = new PrelaunchApplicationWorkflow(new(Path.Combine(game.Root,"..","catalog")),
            new(Path.Combine(game.Root,"..","approvals")), fixture.Store, _ => running);
        ImmutableDictionary<string,string> Method(string backend, string xmx) =>
            ImmutableDictionary<string,string>.Empty.Add("Selected", backend).Add("XmxGenerator", xmx);
        PreparedSettingsSave Preview(string target = "", ImmutableDictionary<string,string>? changes = null, string version = "1.12.2") =>
            flow.PreviewSettingsAsync(flow.Context(game), [new(writer, writer.Load(target.Length == 0 ? config : target, game.Root, version),
                changes ?? Method("XeMFG", "0"))]).GetAwaiter().GetResult();
        BackupTransactionResult Commit(PreparedSettingsSave plan)
        {
            plan.Confirm(plan.Digest);
            return flow.SaveAsync(plan,fixture.Backup).GetAwaiter().GetResult();
        }
        running = true;
        Reject(() => Preview());
        running = false;
        Reject(() => Preview(reshade));
        Reject(() => Preview(core));
        Reject(() => Preview(changes: Method("XeMFG", "1")));
        Reject(() => Preview(changes: Method("XeMFG", "0").Remove("XmxGenerator")));
        Reject(() => Preview(changes: ImmutableDictionary<string,string>.Empty.Add("UIStabilization","1")));
        var stale = Preview();
        File.AppendAllText(config, "; changed");
        Reject(() => Commit(stale));
        File.WriteAllBytes(config,original);
        var pending = Preview();
        pending.Confirm(pending.Digest);
        flow.Invalidate(); // Switching hosts revokes the existing ticket and consent.
        Reject(() => flow.SaveAsync(pending,fixture.Backup).GetAwaiter().GetResult());
        var competing = Path.Combine(game.RuntimeDirectory,"winmm.dll");
        File.WriteAllText(competing,"foreign proxy");
        Reject(() => Preview());
        File.Delete(competing);
        var startBeforeCommit = Preview();
        running = true;
        Reject(() => Commit(startBeforeCommit));
        running = false;
        Check(File.ReadAllBytes(config).SequenceEqual(original), "Refused operations changed the INI.");

        foreach (var (backend, xmx) in new[] { ("XeMFG","0"), ("DLSSG","0"), ("DLSSG","1"), ("DLSSG","0"), ("XeMFG","0"), ("DLSSG","1") })
        {
            var before = File.ReadAllBytes(config);
            var preview = Preview(changes: Method(backend, xmx));
            Check(preview.Plans.Length == 1 && preview.Plans[0].Settings.Length == 2 &&
                preview.Plans[0].Actions.Single().TargetPath == config && File.ReadAllBytes(config).SequenceEqual(before),
                "Method Preview did not bind both keys to the same INI.");
            var transaction = Commit(preview);
            var saved = writer.Load(config, game.Root, "1.12.2").Settings;
            Check(saved.Single(s => s.Definition.Key == "Selected").EffectiveValue == backend &&
                saved.Single(s => s.Definition.Key == "XmxGenerator").EffectiveValue == xmx &&
                fixture.Backup.PreviewRestore(game.Root, transaction.TransactionId).ManifestVerified,
                "Method was not saved atomically, left stale XMX, or emitted an invalid backup manifest.");
            fixture.Backup.RestoreSettingsHistoryAsync(game.Root,transaction.TransactionId).GetAwaiter().GetResult();
            Check(File.ReadAllBytes(config).SequenceEqual(before), "Method Restore did not recover exact bytes.");
            File.WriteAllText(config, $"; transition\r\n[Adapters]\r\nFidelityFX=1\r\n[Backend]\r\nSelected={backend}\r\n[DLSSG]\r\nXmxGenerator={xmx}\r\n");
        }
        File.WriteAllBytes(config,original);
        var tx = Commit(Preview(changes: ImmutableDictionary<string,string>.Empty.Add("FidelityFX","0")));
        Check(File.ReadAllText(config).Contains("FidelityFX=0",StringComparison.Ordinal), "FidelityFX was not saved.");
        fixture.Backup.RestoreSettingsHistoryAsync(game.Root,tx.TransactionId).GetAwaiter().GetResult();
        Check(File.ReadAllBytes(config).SequenceEqual(original), "Standalone settings Restore did not recover exact bytes.");
        foreach (var (key, fallback, proposed) in new[] { ("ForceBorderless","0","1"), ("Window","1","0"),
            ("WindowKey","36","113"), ("WindowModifier","2","1") })
        {
            Check(writer.Load(config, game.Root, "1.12.2").Settings.Single(s => s.Definition.Key == key).EffectiveValue == fallback,
                "Wrong documented default for " + key);
            var plan = Preview(changes: ImmutableDictionary<string,string>.Empty.Add(key,proposed));
            Check(plan.Plans.Single().Settings.Single().Key == key, "Wrong Preview for " + key);
            var saved = Commit(plan);
            Check(writer.Load(config, game.Root, "1.12.2").Settings.Single(s => s.Definition.Key == key).EffectiveValue == proposed,
                "Reload did not reflect Save for " + key);
            fixture.Backup.RestoreSettingsHistoryAsync(game.Root,saved.TransactionId).GetAwaiter().GetResult();
            Check(File.ReadAllBytes(config).SequenceEqual(original), "Restore changed original bytes for " + key);
        }
        Check(File.ReadAllBytes(reshade).SequenceEqual(untouchedReShade) && File.ReadAllBytes(core).SequenceEqual(untouchedCore),
            "Standalone touched another configuration.");
        using var future = new Fixture();
        foreach (var (version, changed) in new[] { ("9.8.7", false), ("9.8.8", true) })
        {
            var fixtureBytes = Pe(version);
            var futureArtifact = StandaloneBinary.Read(new MemoryStream(fixtureBytes, false))!;
            var sources = official.Sources;
            if (changed)
                sources = sources.Select(source =>
                {
                    if (source.Path != StandaloneSettingsContract.Prefix + "config_store.hpp") return source;
                    var text = source.Text.Replace("inline bool Save", "inline bool OtherSave", StringComparison.Ordinal);
                    Check(text != source.Text, "The mutation did not change the pinned storage contract.");
                    var bytes = Encoding.UTF8.GetBytes(text);
                    return source with { Text = text, GitSha1 = EvidencePolicy.GitBlob(bytes), Sha256 = EvidencePolicy.Id(bytes) };
                }).ToArray();
            var snapshot = official with { Sources = sources, Binding = official.Binding with
            {
                Version = version, Tag = version, ReleaseId = changed ? 842 : 841, AssetId = changed ? 992 : 991,
                AssetUrl = EvidencePolicy.AssetUrl(version, MfgReleaseAsset.StandaloneName), Artifact = futureArtifact,
                Commit = new string(changed ? 'd' : 'c', 40), Tree = new string(changed ? 'a' : 'b', 40)
            } };
            future.Store.Put(snapshot);
            var futureConfig = Path.Combine(future.Game.RuntimeDirectory, "MFGAdaUnlock.ini");
            File.WriteAllBytes(Path.Combine(future.Game.RuntimeDirectory, "dxgi.dll"), fixtureBytes);
            File.WriteAllBytes(futureConfig, original);
            var futureFlow = new PrelaunchApplicationWorkflow(new(Path.Combine(future.Game.Root,"..","catalog")),
                new(Path.Combine(future.Game.Root,"..","approvals")), future.Store, _ => false);
            PreparedSettingsSave Prepare() => futureFlow.PreviewSettingsAsync(futureFlow.Context(future.Game),
                [new(writer, writer.Load(futureConfig, future.Game.Root, version), Method("XeMFG", "0"))]).GetAwaiter().GetResult();
            if (changed)
            {
                Check(StandaloneSettingsContract.Review(snapshot) == (StandaloneEditors.All & ~(StandaloneEditors.GenerationMethod | StandaloneEditors.Panel)),
                    "Independent editors were lost after an unrelated change.");
                Reject(() => Prepare());
                Check(File.ReadAllBytes(futureConfig).SequenceEqual(original), "The changed contract wrote to the INI.");
            }
            else
            {
                var accepted = Prepare();
                accepted.Confirm(accepted.Digest);
                var futureTx = futureFlow.SaveAsync(accepted,future.Backup).GetAwaiter().GetResult();
                future.Backup.RestoreSettingsHistoryAsync(future.Game.Root,futureTx.TransactionId).GetAwaiter().GetResult();
                Check(File.ReadAllBytes(futureConfig).SequenceEqual(original), "Compatible future version failed Restore.");
            }
        }
    }

    private static void SharedXeMfgSettings()
    {
        var path = Environment.GetEnvironmentVariable("RENODX_ALPHA1_OFFICIAL_ASSET") ?? throw new SkipCheckException("Official Standalone fixture required.");
        using var fixture = new Fixture();
        var game = fixture.Game;
        var proxy = Path.Combine(game.RuntimeDirectory, "dxgi.dll");
        File.Copy(path, proxy);
        using var client = new OfficialAddonEvidenceClient(fixture.Store);
        var binary = StandaloneSettingsContract.Observe(game);
        var bound = Environment.GetEnvironmentVariable("RENODX_TEST_STANDALONE_EVIDENCE") is { } cache
            ? StandaloneSettingsContract.Bind(new AdaptiveEvidenceStore(cache), binary)
            : client.BindAsync(proxy, "1.12.2", MfgReleaseAsset.StandaloneName).GetAwaiter().GetResult().Snapshot
                ?? throw new InvalidDataException("Official Standalone provenance was not verified.");
        fixture.Store.Put(bound);
        var target = Path.Combine(game.RuntimeDirectory, "MFGAdaUnlock.ini");
        var foreign = new[] { "ReShade.ini", "MFGUnlock-Core.ini" }.ToDictionary(
            name => Path.Combine(game.RuntimeDirectory, name), name => File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path)!, name)));
        foreach (var copy in foreign) File.WriteAllBytes(copy.Key, copy.Value);
        var original = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path)!, "MFGAdaUnlock.ini"));
        File.WriteAllBytes(target, original);
        var catalog = MfgDynamicSettingsCatalog.ReviewedFallback();
        var editor = StandaloneSettingsContract.ReadSettings(game, StandaloneSettingsContract.Observe(game), catalog, StandaloneSettingsContract.Review(bound)).Writer;
        var addon = new MfgUnlockSettingsService(true, catalog);
        var flow = new PrelaunchApplicationWorkflow(new(Path.Combine(game.Root,"..","catalog")),
            new(Path.Combine(game.Root,"..","approvals")), fixture.Store, _ => false);
        PreparedSettingsSave Preview(string key, string proposed, MfgUnlockSettingsService? writer = null, string? config = null,
            PrelaunchApplicationWorkflow? workflow = null, string version = "1.12.2")
        {
            writer ??= editor;
            workflow ??= flow;
            return workflow.PreviewSettingsAsync(workflow.Context(game), [new(writer, writer.Load(config ?? target, game.Root, version),
                ImmutableDictionary<string,string>.Empty.Add(key, proposed))]).GetAwaiter().GetResult();
        }
        foreach (var (key, fallback, proposed) in new[] { ("InvertedDepth","-1","1"), ("JitteredMotion","-1","0"),
            ("XeFGNativeLatency","0","16"), ("RetainNativeOutput","-1","1") })
        {
            var before = editor.Load(target,game.Root,"1.12.2").Settings.Single(s => s.Definition.Key == key);
            Check(before.EffectiveValue == fallback &&
                JsonSerializer.Serialize(before.Definition) == JsonSerializer.Serialize(addon.DefinitionsFor("1.12.2").Single(d => d.Key == key)),
                "The Add-on descriptor or default was not preserved for " + key);
            var plan = Preview(key, proposed);
            Check(plan.Plans.Single().Actions.Single().TargetPath == target && plan.Plans.Single().Settings.Single().Key == key &&
                File.ReadAllBytes(target).SequenceEqual(original), "Preview did not target the approved INI and key.");
            plan.Confirm(plan.Digest);
            var saved = flow.SaveAsync(plan,fixture.Backup).GetAwaiter().GetResult();
            Check(editor.Load(target,game.Root,"1.12.2").Settings.Single(s => s.Definition.Key == key).EffectiveValue == proposed,
                "Reload did not see the saved setting " + key);
            fixture.Backup.RestoreSettingsHistoryAsync(game.Root,saved.TransactionId).GetAwaiter().GetResult();
            Check(File.ReadAllBytes(target).SequenceEqual(original), "Restore was not byte-exact for " + key);
        }
        Reject(() => Preview("XeFGNativeLatency","17"));
        Reject(() => Preview("RetainNativeOutput","2"));
        Reject(() => Preview("XeFGNativeBuffers","10"));
        Reject(() => Preview("InvertedDepth","0", config: foreign.Keys.First()));
        Reject(() => Preview("InvertedDepth","0", writer: addon));
        Check(foreign.All(copy => File.ReadAllBytes(copy.Key).SequenceEqual(copy.Value)), "A foreign INI was modified.");

        var latencyReader = bound.Sources.Single(source => source.Path.EndsWith("/native_controls.cpp", StringComparison.Ordinal));
        var altered = latencyReader.Text.Replace("L\"XeFGNativeLatency\",0", "L\"XeFGNativeLatency\",1", StringComparison.Ordinal);
        Check(altered != latencyReader.Text, "The negative fixture did not alter the default.");
        var bytes = Encoding.UTF8.GetBytes(altered);
        var changed = bound with { Sources = bound.Sources.Select(source => source == latencyReader
            ? source with { Text = altered, GitSha1 = EvidencePolicy.GitBlob(bytes), Sha256 = EvidencePolicy.Id(bytes) } : source).ToArray() };
        Check(StandaloneSettingsContract.Review(changed) == (StandaloneEditors.All & ~StandaloneEditors.NativeLatency),
            "Changing latency semantics did not invalidate just the dependent editor.");
    }

    private static void AddonRemoval()
    {
        using var fixture = new Fixture();
        var game = fixture.Game;
        var service = new BackupRestoreService(Path.Combine(game.Root, "..", "removal-backup"),
            new BackupTransactionTarget("Fixture", StandalonePlan.RelativeExe(game)));
        var addon = AddonTargetEvidence.AddonPath(game.RuntimeExecutable);
        var proxy = Path.Combine(game.RuntimeDirectory, "dxgi.dll");
        var ini = Path.Combine(game.RuntimeDirectory, "MFGAdaUnlock.ini");
        File.WriteAllText(ini, "keep configuration");
        File.WriteAllBytes(proxy, Pe("9.8.7"));
        var bytes = Pe("9.8.7");
        bytes[0x250] = (byte)'X'; // Native DLL without the Standalone export.
        File.WriteAllBytes(addon, bytes);
        Check(service.PreviewAddonRemoval(game.Root, game.RuntimeExecutable, _ => false) is null, "Manual file acquired ownership.");
        File.Delete(addon);
        var install = service.ExecuteAsync(game.Root, [new(Path.GetRelativePath(game.Root, addon), bytes)]).GetAwaiter().GetResult();
        var preview = service.PreviewAddonRemoval(game.Root, game.RuntimeExecutable, _ => false) ?? throw new Exception("Managed installation was not found.");
        Check(Path.GetFullPath(preview.Target) == addon && preview.TransactionId == install.TransactionId, "Preview resolved the wrong target.");
        Reject(() => service.PreviewAddonRemoval(game.Root, game.RuntimeExecutable, _ => true));
        Reject(() => service.RemoveAddonAsync(preview, () => true, _ => true).GetAwaiter().GetResult());
        Reject(() => service.RemoveAddonAsync(preview, () => false, _ => false).GetAwaiter().GetResult());
        File.AppendAllText(addon, "edited");
        Reject(() => service.RemoveAddonAsync(preview, () => true, _ => false).GetAwaiter().GetResult());
        Check(File.Exists(addon), "Changed Add-on was removed.");
        File.WriteAllBytes(addon, bytes);
        service.RemoveAddonAsync(preview, () => true, _ => false).GetAwaiter().GetResult();
        Check(!File.Exists(addon) && File.ReadAllBytes(proxy).SequenceEqual(Pe("9.8.7")) &&
            File.ReadAllText(ini) == "keep configuration", "Removal touched an unrelated file.");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or OperationCanceledException) { return; }
        throw new Exception("Operation was accepted.");
    }

    private static void ReleaseKinds()
    {
        object Asset(string name, int id) => new { name, id, size = 4096, browser_download_url = EvidencePolicy.AssetUrl("9.8.7", name), digest = "sha256:" + new string('A', 64) };
        MfgAssetKind[] Kinds(params object[] assets)
        {
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(new { tag_name = "9.8.7", id = 42, draft = false, prerelease = false,
                html_url = $"https://github.com/{EvidencePolicy.Repository}/releases/tag/9.8.7", assets }));
            return MfgReleaseAsset.Classify(json.RootElement).Select(a => a.Kind).ToArray();
        }
        var addon = Asset(MfgReleaseAsset.AddonName, 1);
        var core = Asset(MfgReleaseAsset.StandaloneName, 2);
        Check(Kinds(addon).SequenceEqual([MfgAssetKind.Addon]) && Kinds(core).SequenceEqual([MfgAssetKind.Standalone]), "Single-asset releases were lost.");
        Check(Kinds(addon, core).SequenceEqual([MfgAssetKind.Addon, MfgAssetKind.Standalone]), "Dual-asset releases were not separated.");
        Check(Kinds(addon, core, Asset("MFGUNLOCK-STANDALONE.DLL", 3)).SequenceEqual([MfgAssetKind.Addon]), "Ambiguous or misnamed asset was accepted.");
        var left = new MfgReleaseViewState(MfgAssetKind.Addon) { Query = "9.8", SelectedAssetIdentity = 1 };
        var right = new MfgReleaseViewState(MfgAssetKind.Standalone) { Query = "CORE", SelectedAssetIdentity = 2 };
        var entry = new MfgReleaseAsset(MfgAssetKind.Standalone, "9.8.7", MfgReleaseAsset.StandaloneName, 42, 2, "", 4096, "", false);
        Check(right.Includes(entry, "Core release") && !left.Includes(entry, "Core release") && left.SelectedAssetIdentity == 1 && right.SelectedAssetIdentity == 2,
            "Home switches shared selection or search state between incompatible assets.");
    }

    private static void RealAsset()
    {
        if (Environment.GetEnvironmentVariable("RENODX_ALPHA1_OFFICIAL_ASSET") is not { Length: > 0 } path)
            throw new SkipCheckException("Supply the Phase 0 verified Standalone DLL through RENODX_ALPHA1_OFFICIAL_ASSET.");
        using var fixture = new Fixture();
        var copy = Path.Combine(fixture.Game.RuntimeDirectory, "version.dll");
        File.Copy(path, copy);
        var artifact = StandaloneBinary.Read(copy);
        Check(artifact is { Version: "1.12.2", Architecture: "Amd64", Sha256: "477D04FF2D4A8281A7FF708F01404CC31A3FEE4B72F25E09862D00CA12EDF2B4" }, "Renamed official PE identity did not match Phase 0.");
        var report = new ReShadeDetectionService().Scan(fixture.Game.Root, fixture.Game.RuntimeExecutable, fixture.Game.SelectedApi);
        Check(report.Files.Single() is { IsReShade: false, Kind: ReShadeProxyKind.StandaloneCandidate, BlocksGuidedSetup: true }, "Standalone was mistaken for stock ReShade.");
        if (Environment.GetEnvironmentVariable("RENODX_ALPHA1_LIVE") == "1")
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var github = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            github.DefaultRequestHeaders.UserAgent.ParseAdd("RenoDX-Alpha1-NonVisualChecks/1.7.0");
            using var release = JsonDocument.Parse(github.GetStringAsync("https://api.github.com/repos/" + EvidencePolicy.Repository + "/releases/tags/1.12.2", timeout.Token).GetAwaiter().GetResult());
            var selected = MfgReleaseAsset.Classify(release.RootElement).Single(a => a.Kind == MfgAssetKind.Standalone);
            using var client = new OfficialAddonEvidenceClient(fixture.Store, github);
            var verified = client.DownloadStandaloneAsync(selected, timeout.Token).GetAwaiter().GetResult();
            Check(verified.Snapshot.Binding.Artifact == artifact && verified.Snapshot.Binding.Commit == "e045990d2d67f20a29c6ab35701cfda17c10e951",
                "Live asset/source binding differs from the accepted Phase 0 snapshot.");
            client.RevalidateStandaloneAsync(selected, verified.Snapshot.Binding, timeout.Token).GetAwaiter().GetResult();
            File.Delete(copy);
            var plan = StandalonePlan.Preview(fixture.Game, "version.dll", verified.Identity, verified.Snapshot, fixture.Backup, _ => false);
            var transaction = fixture.Commit(plan, verified.Bytes);
            Check(StandaloneBinary.Read(plan.Target) == artifact, "Real official asset did not survive the isolated transaction.");
            fixture.Backup.RestoreAsync(fixture.Game.Root, transaction.TransactionId).GetAwaiter().GetResult();
            Check(!File.Exists(plan.Target), "The official asset was not removed by its authenticated Restore.");
        }
    }

    private static void Evidence()
    {
        using var fixture = new Fixture();
        var first = fixture.Bind("9.8.7");
        var existingAddon = first.Snapshot with { Binding = first.Snapshot.Binding with { AssetName = MfgReleaseAsset.AddonName,
            AssetUrl = EvidencePolicy.AssetUrl("9.8.7", MfgReleaseAsset.AddonName), AssetId = 111,
            Artifact = first.Snapshot.Binding.Artifact with { Sha256 = new string('B', 64) } } };
        var legacyId = fixture.Store.Put(existingAddon);
        fixture.Store.SaveConsent(new(legacyId, "SourceSettingsReview", "fixture", DateTimeOffset.UtcNow));
        Check(fixture.Store.Find("9.8.7").HistoricalIdentity == legacyId && fixture.Store.Find("9.8.7", MfgAssetKind.Standalone).HistoricalIdentity == first.Id,
            "Separate official assets collided in the cache.");
        Check(fixture.Store.ApplicationBinding("9.8.7", first.Snapshot.Binding.Artifact.Sha256).Match is null, "Standalone binary inherited Add-on evidence.");
        Check(fixture.Store.Load(legacyId).Binding.AssetName == MfgReleaseAsset.AddonName, "Existing Add-on receipt became unreadable.");
        Reject(() => fixture.Store.Put(first.Snapshot with { Binding = first.Snapshot.Binding with { AssetId = 222 } }));
        Check(fixture.Store.Find("9.8.7", MfgAssetKind.Standalone).HistoricalIdentity == first.Id, "Substitution displaced original evidence.");
    }

    private static void Transactions()
    {
        using var fixture = new Fixture();
        var first = fixture.Bind("9.8.7");
        var firstPlan = fixture.Preview(first);
        var installed = fixture.Commit(firstPlan, first.Bytes);
        var originalRemoval = StandaloneRestoreChoice.Read(fixture.Backup.PreviewRestore(fixture.Game.Root, installed.TransactionId), firstPlan.RelativeTarget);
        Check(originalRemoval is { Label: "Remove Standalone" } && originalRemoval.TransactionId == installed.TransactionId,
            "A new slot did not advertise removal for the same transaction.");
        Check(File.ReadAllBytes(firstPlan.Target).SequenceEqual(first.Bytes), "Install did not preserve official bytes.");
        var second = fixture.Bind("9.8.8");
        var secondPlan = fixture.Preview(second);
        Check(secondPlan.Current?.TransactionId == installed.TransactionId, "Managed receipt was not detected.");
        Reject(() => fixture.Commit(secondPlan, second.Bytes, fail: _ => throw new IOException("Fixture failure after write")));
        Check(File.ReadAllBytes(firstPlan.Target).SequenceEqual(first.Bytes), "Rollback did not restore original bytes.");
        var updated = fixture.Commit(fixture.Preview(second), second.Bytes);
        var updatePreview = fixture.Backup.PreviewRestore(fixture.Game.Root, updated.TransactionId);
        Check(StandaloneRestoreChoice.Read(updatePreview, firstPlan.RelativeTarget) is { Label: "Restore previous file" } &&
            StandaloneRestoreChoice.Read(updatePreview, "winmm.dll") is null &&
            StandaloneRestoreChoice.Read(updatePreview with { ManifestVerified = false }, firstPlan.RelativeTarget) is null,
            "Recovery label did not agree with the intended authenticated slot.");
        Check(File.ReadAllBytes(firstPlan.Target).SequenceEqual(second.Bytes), "Managed update was not applied.");
        Reject(() => fixture.Backup.RestoreAsync(fixture.Game.Root, installed.TransactionId).GetAwaiter().GetResult());
        fixture.Backup.RestoreAsync(fixture.Game.Root, updated.TransactionId).GetAwaiter().GetResult();
        Check(File.ReadAllBytes(firstPlan.Target).SequenceEqual(first.Bytes), "Restore did not restore the previous version byte-for-byte.");
        fixture.Backup.RestoreAsync(fixture.Game.Root, installed.TransactionId).GetAwaiter().GetResult();
        Check(!File.Exists(firstPlan.Target), "Restore did not undo the original installation.");
    }

    private static void Phase2Pinned()
    {
        using var client = new MfgUpstreamSettingsClient();
        var snapshot = client.FetchAsync("1.12.2").GetAwaiter().GetResult();
        Check(snapshot.Commit == "e045990d2d67f20a29c6ab35701cfda17c10e951", "The pinned upstream commit changed.");
        var analysis = MfgUpstreamSettingsAnalyzer.Analyze(snapshot);
        Check(analysis.DeclarationCount == 91 && analysis.ParsedCount == 91 &&
            MfgUpstreamSettingsPresentation.UniqueIniKeyCount(analysis) == 151 && !analysis.CanReview && analysis.Editable.Count == 0,
            "Discovery counts or write eligibility differ from the accepted pinned snapshot.");
        var status = MfgUpstreamSettingsPresentation.StatusKey(analysis, 0);
        foreach (var culture in UiLocalization.Cultures)
            Check(UiLocalization.Current.GetCatalog(culture).ContainsKey(status), "Missing status localization: " + culture);
    }

    private static void Blocked()
    {
        using var fixture = new Fixture();
        var release = fixture.Bind("9.8.7");
        var plan = fixture.Preview(release);
        Reject(() => fixture.Preview(release, "d3d12.dll"));
        Reject(() => fixture.Preview(release, "../dxgi.dll"));
        Reject(() => fixture.Commit(plan, release.Bytes, context: () => false));
        var contextReads = 0;
        Reject(() => fixture.Commit(plan, release.Bytes, context: () => ++contextReads < 3));
        var processReads = 0;
        Reject(() => fixture.Commit(plan, release.Bytes, running: _ => ++processReads >= 2));
        var changed = release.Bytes.ToArray(); changed[^1] = 0xC1;
        Reject(() => fixture.Commit(plan, changed));
        File.WriteAllBytes(plan.Target, release.Bytes);
        Reject(() => fixture.Preview(release));
        Check(File.ReadAllBytes(plan.Target).SequenceEqual(release.Bytes), "Manual official DLL was touched.");
        File.Delete(plan.Target);
        var conflict = Path.Combine(fixture.Game.RuntimeDirectory, "version.dll");
        File.WriteAllText(conflict, "foreign proxy");
        Reject(() => fixture.Commit(plan, release.Bytes));
        File.Delete(conflict);
        var link = Path.Combine(fixture.Game.RuntimeDirectory, "winmm.dll");
        var destination = Path.Combine(fixture.Game.Root, "link-destination");
        Directory.CreateDirectory(destination);
        using (var makeLink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "/c", "mklink", "/J", link, destination }
        })!)
        {
            makeLink.WaitForExit();
            Check(makeLink.ExitCode == 0, "Could not set up the standalone junction fixture.");
        }
        try { Reject(() => fixture.Preview(release, "winmm.dll")); }
        finally { Directory.Delete(link); }
        Check(!Directory.EnumerateFileSystemEntries(destination).Any(), "Reparse target was modified.");
        File.WriteAllText(Path.Combine(fixture.Game.RuntimeDirectory, MfgReleaseAsset.AddonName), "addon");
        Reject(() => fixture.Preview(release));
        File.Delete(Path.Combine(fixture.Game.RuntimeDirectory, MfgReleaseAsset.AddonName));
        var installed = fixture.Commit(fixture.Preview(release), release.Bytes);
        File.WriteAllBytes(plan.Target, changed);
        Reject(() => fixture.Preview(fixture.Bind("9.8.8")));
        Reject(() => fixture.Backup.RestoreAsync(fixture.Game.Root, installed.TransactionId).GetAwaiter().GetResult());
        Check(File.ReadAllBytes(plan.Target).SequenceEqual(changed), "Changed file was overwritten.");
    }

    private static void Presentation()
    {
        using var fixture = new Fixture();
        var localizer = new UiLocalization();
        foreach (var culture in UiLocalization.Cultures)
        {
            localizer.SetCulture(culture, false);
            var resources = localizer.GetCatalog(culture);
            Check(resources.ContainsKey("Published Standalone builds") && resources.ContainsKey("Update Standalone") &&
                localizer.Format("Proxy or host conflict: {0}", "version.dll").Contains("version.dll"), "Incomplete localization for " + culture);
        }
        var app = typeof(MfgUnlockSettingsService).Assembly;
        using var resourcesStream = app.GetManifestResourceStream(app.GetName().Name + ".g.resources")!;
        using var resourcesReader = new System.Resources.ResourceReader(resourcesStream);
        var resourcesEnumerator = resourcesReader.GetEnumerator();
        var homeCompiled = false;
        while (resourcesEnumerator.MoveNext()) if (resourcesEnumerator.Key is "mainwindow.baml") homeCompiled = true;
        Check(homeCompiled, "MainWindow XAML was not built.");
        var ini = Path.Combine(fixture.Game.RuntimeDirectory, "MFGUnlock-Core.ini");
        File.WriteAllText(ini, "[RenoDX.MFGUnlock]\nDlssFrameGenerationPreset=2\n");
        var service = new MfgUnlockSettingsService();
        var view = service.ReadStandalone(ini, fixture.Game.Root, "1.12.2");
        Check(view.ConfigExists && !view.IsSupportedAddonVersion && view.UnknownSettings.Any(s => s.Key == "DlssFrameGenerationPreset"), "Core settings did not remain read-only.");
        Reject(() => service.CreateUpdatedBytes(view, new Dictionary<string, string>()));
        var diagnostic = RuntimeDiagnosticsService.Analyze(fixture.Game.RuntimeExecutable, "", new(null, null, ""),
            [new(Path.Combine(fixture.Game.RuntimeDirectory, "MFGUnlock-Core.log"), "00:00:00:000 [ 1] INFO | mfgunlock standalone: dormant", DateTimeOffset.UtcNow)], DateTimeOffset.UtcNow);
        Check(diagnostic.Messages?.Any(m => m.Summary == "Standalone log reports dormant mode. Session is unverified." && !m.CurrentSession) == true,
            "Dormant report conferred session or activation authority.");
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "renodx-alpha1-" + Guid.NewGuid().ToString("N"));
        internal Fixture()
        {
            var game = Path.Combine(root, "game");
            var exe = Path.Combine(game, "nested", "fixture-" + Guid.NewGuid().ToString("N") + ".exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllBytes(exe, Pe(null));
            Game = GameContext.Create(game, exe) with { SelectedApi = ReShadeGraphicsApi.Direct3D12 };
            Backup = new(Path.Combine(root, "backup"));
            Store = new(Path.Combine(root, "evidence"));
        }
        internal GameContext Game { get; }
        internal BackupRestoreService Backup { get; }
        internal AdaptiveEvidenceStore Store { get; }
        internal (byte[] Bytes, EvidenceSnapshot Snapshot, string Id) Bind(string version)
        {
            var bytes = Pe(version);
            var artifact = StandaloneBinary.Read(new MemoryStream(bytes, false)) ?? throw new Exception("Fixture PE invalid.");
            var source = Encoding.UTF8.GetBytes("constexpr bool fixture = true;");
            var blob = new SourceBlobIdentity("src/addons/mfgunlock/fixture.hpp", EvidencePolicy.GitBlob(source), EvidencePolicy.Id(source), Encoding.UTF8.GetString(source));
            var bind = new ReleaseBinding(EvidencePolicy.Repository, version, version, 71, 72, MfgReleaseAsset.StandaloneName,
                EvidencePolicy.AssetUrl(version, MfgReleaseAsset.StandaloneName), artifact, new string('a', 40), new string('b', 40),
                ProvenanceState.OfficialReleaseBound, BuildEvidenceState.Unknown, DateTimeOffset.UtcNow);
            var snapshot = new EvidenceSnapshot(1, bind, [blob]);
            return (bytes, snapshot, Store.Put(snapshot));
        }
        internal StandalonePlan Preview((byte[] Bytes, EvidenceSnapshot Snapshot, string Id) release, string slot = "dxgi.dll") =>
            StandalonePlan.Preview(Game, slot, release.Id, release.Snapshot, Backup, _ => false);
        internal BackupTransactionResult Commit(StandalonePlan preview, byte[] bytes, Func<bool>? context = null, Func<string, bool>? running = null, Action<int>? fail = null) =>
            preview.CommitAsync(bytes, Store, Backup, context ?? (() => true), running ?? (_ => false), afterApply: fail).GetAwaiter().GetResult();
        public void Dispose() => Directory.Delete(root, true);
    }

    // Minimal on-disk PE metadata fixture. It has no executable section or entry point.
    private static byte[] Pe(string? version)
    {
        var data = new byte[4096];
        void Word(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
        void Dword(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
        Word(0, 0x5A4D); Dword(0x3C, 0x80); Dword(0x80, 0x4550);
        Word(0x84, 0x8664); Word(0x86, 1); Word(0x94, 240); Word(0x96, version is null ? (ushort)2 : (ushort)0x2002);
        Word(0x98, 0x20B); Dword(0x98 + 32, 0x1000); Dword(0x98 + 36, 0x200);
        Dword(0x98 + 56, 0x2000); Dword(0x98 + 60, 0x200); Dword(0x98 + 108, 16);
        Encoding.ASCII.GetBytes(".rdata").CopyTo(data, 0x188);
        Dword(0x190, 0x200); Dword(0x194, 0x1000); Dword(0x198, 0x200); Dword(0x19C, 0x200);
        if (version is null) return data;
        Dword(0x98 + 112, 0x1000); Dword(0x98 + 116, 0x40);
        Dword(0x214, 1); Dword(0x218, 1); Dword(0x21C, 0x1040); Dword(0x220, 0x1044); Dword(0x224, 0x1048);
        Dword(0x240, 0x1080); Dword(0x244, 0x1050);
        Encoding.ASCII.GetBytes("MFGUnlockCoreVersion").CopyTo(data, 0x250);
        Encoding.ASCII.GetBytes(version).CopyTo(data, 0x280);
        return data;
    }
}
