using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private MfgAssetKind homeAssetKind;
    private readonly MfgReleaseViewState[] homeReleaseViews = [new(MfgAssetKind.Addon), new(MfgAssetKind.Standalone),new(MfgAssetKind.Helper)];
    private MfgReleaseViewState HomeReleaseView => homeReleaseViews[(int)homeAssetKind];
    private bool changingHomeReleaseView, releasesLoading;
    private int standaloneRevision, homeAssetSelectionRevision;
    private StandaloneHomeObservation? standaloneHome;
    private readonly Dictionary<string, (string Executable, StandaloneFile[] Files)> libraryStandalone = new(StringComparer.OrdinalIgnoreCase);

    private sealed record StandaloneHomeObservation(StandaloneFile[] Files, ReleaseBinding? Official,
        ManagedStandalone? Managed, string? Conflict, bool Unsafe, StandaloneRestoreChoice? Recovery = null,string Detail="",string? Companion=null);

    private GameContext StandaloneGame()
    {
        var root = selectedGameRoot ?? throw new InvalidDataException("Select an accessible executable for this game.");
        var exe = selectedExe ?? throw new InvalidDataException("Select an accessible executable for this game.");
        var launcher = CurrentLibraryGame()?.LaunchExecutable;
        return GameContext.Create(root, exe, GameLibrary.ValidExecutable(root, launcher) ? launcher : null) with { SelectedApi = ReShadeApi };
    }

    private void HomeMode_Checked(object sender, RoutedEventArgs e)
    {
        if (HomeProxySlot is null || SearchBox is null || SceneSelect is null) return;
        if(IsLoaded&&HasCurrentExecutable())autoRoutePending=false;
        SceneSelect.IsChecked=false;ChooseVersion.IsChecked=false;
        homeAssetKind = ReferenceEquals(sender,HomeKitMode)?MfgAssetKind.Helper:ReferenceEquals(sender, HomeStandaloneMode) ? MfgAssetKind.Standalone : MfgAssetKind.Addon;
        SearchBox.Text = HomeReleaseView.Query;
        FilterReleases();
        RefreshStandaloneObservation();
    }

    private void HomeProxy_Changed(object sender, SelectionChangedEventArgs e) => RefreshStandaloneObservation();

    private async void RefreshStandaloneObservation()
    {
        homeInspection?.Cancel();
        using var inspection=new CancellationTokenSource();
        homeInspection=inspection;
        var revision = ++standaloneRevision;manualOfficial=false;kitInstalledApi=null;sceneSummary=null;selectedHostTag=null;
        standaloneHome = null;architecture=null;kitTransaction=null;kitStatus="";
        RenderStandaloneControls();
        if (HomeProxySlot?.SelectedItem is not string slot || !HasCurrentExecutable()){homeInspection=null;return;}
        try
        {
            var game = StandaloneGame();
            await Task.Delay(85,inspection.Token);
            if(revision!=standaloneRevision)return;
            var evidence = AdaptiveStore;
            var backup = CreateBackupService(game.Root);
            _ = InspectArchitecture(revision,game,backup);
            var found = await Task.Run(() =>
            {
                var target = Path.Combine(game.RuntimeDirectory, slot);
                var files = StandalonePlan.FoundBeside(game.RuntimeExecutable).ToArray();
                var selected = files.FirstOrDefault(f => SamePath(f.Path, target));
                inspection.Token.ThrowIfCancellationRequested();
                var binding = files.Length == 1 ? evidence.ApplicationBinding(files[0].Artifact.Version, files[0].Artifact.Sha256, MfgAssetKind.Standalone).Match?.Binding : null;
                var managed = selected is null ? null : backup.FindManagedStandalone(game, Path.GetRelativePath(game.Root, selected.Path).Replace('\\', '/'), selected.Artifact.Sha256);
                inspection.Token.ThrowIfCancellationRequested();
                var scan = StandalonePlan.InspectInstall(game,target);
                var conflict = scan.Blocker;
                if (conflict is null && (Directory.Exists(target) || File.Exists(target) && managed is null)) conflict = target;
                var recovery = managed is null ? null : StandaloneRestoreChoice.Read(backup.PreviewRestore(game.Root, managed.TransactionId),
                    Path.GetRelativePath(game.Root, target).Replace('\\', '/'));
                return new StandaloneHomeObservation(files, binding, managed, conflict, false, recovery,
                    conflict!=null && !files.Any(f=>SamePath(f.Path,conflict))?GameKit.ProxyHint(conflict):"",scan.Names.Length==0?null:scan.Names);
            });
            if (revision == standaloneRevision)
            {
                standaloneHome = found;

                libraryStandalone[game.Root] = (game.RuntimeExecutable, found.Files);
            }
        }
        catch(OperationCanceledException){return;}
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
        {
            if (revision == standaloneRevision) standaloneHome = new([], null, null, null, true);
        }
        if (revision == standaloneRevision)
        {
            homeInspection=null;
            CompleteRoute();
            RenderShellGameContextCore(requestInspection: false);
            if (GameLibraryPage.Visibility == Visibility.Visible) RefreshLibrary();
        }
    }

    private void RenderStandaloneControls()
    {
        if (HomeStandaloneOptions is null || HomeAssetStatus is null || InstallButton is null) return;
        var l = LocalizedPresentation.Language;
        var standalone = homeAssetKind == MfgAssetKind.Standalone;
        manualOfficial=standaloneHome is {Managed:null,Files.Length:1} checkedHome&&checkedHome.Conflict==checkedHome.Files[0].Path&&
            string.Equals(Path.GetFileName(checkedHome.Conflict),HomeProxySlot.SelectedItem as string,StringComparison.OrdinalIgnoreCase)&&
            allReleases.Count(r=>r.Asset.Kind==MfgAssetKind.Standalone&&!r.Asset.Prerelease&&
                r.Asset.Digest.Equals("sha256:"+checkedHome.Files[0].Artifact.Sha256,StringComparison.OrdinalIgnoreCase))==1;
        HomeStandaloneOptions.Visibility = standalone ? Visibility.Visible : Visibility.Collapsed;
        HomeRemoveAddon.Visibility = homeAssetKind==MfgAssetKind.Addon && HasCurrentExecutable() && File.Exists(AddonTargetEvidence.AddonPath(selectedExe!))
            ? Visibility.Visible : Visibility.Collapsed;
        HomeRemoveAddon.IsEnabled = !AnyFileOperationBusy;
        ReleaseSubhead.Text = l.Lookup(standalone ? "Published Standalone builds" : "All published addon builds");
        HomeAssetStatus.Text = standalone ? StandaloneDiskStatus(l) : l.Lookup(HasCurrentExecutable() && File.Exists(AddonTargetEvidence.AddonPath(selectedExe!))
            ? "Add-on file found beside EXE" : "No Add-on file found beside EXE");
        var slot = HomeProxySlot.SelectedItem as string;
        HomeGraphicsApi.IsEnabled = !AnyFileOperationBusy;
        HomeStandaloneTarget.Text = slot is not null && HasCurrentExecutable() ? Path.Combine(Path.GetDirectoryName(selectedExe!)!, slot) : "";
        HomeStandaloneTarget.ToolTip = HomeStandaloneTarget.Text;
        if (HasCurrentExecutable())
            InstallLocationText.Text = standalone ? HomeStandaloneTarget.Text : AddonTargetEvidence.AddonPath(selectedExe!);
        if (InstallPreviewStandaloneHint is not null)
        {
            InstallPreviewStandaloneHint.Visibility = standaloneHome is { Files.Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
            InstallPreviewStandaloneHint.Text = l.Lookup("Standalone is managed from Home. This page manages SDK components.");
        }
        HomeStandaloneWarning.Text = standaloneHome?.Unsafe == true ? l.Lookup("Proxy locations could not be checked safely.")
            : standaloneHome?.Conflict is {} conflict ? l.Format("Proxy or host conflict: {0}", Path.GetRelativePath(selectedGameRoot!, conflict))+standaloneHome.Detail
            : HasCurrentExecutable() && ReShadeApi == ReShadeGraphicsApi.Unknown ? l.Lookup("Select graphics API")
            : ReleasesList.SelectedItem is Release { Asset.Kind: MfgAssetKind.Standalone } selected &&
                (selected.Asset.Prerelease || !selected.Asset.Digest.StartsWith("sha256:", StringComparison.Ordinal) || !EvidencePolicy.Hash(selected.Asset.Digest[7..]))
                ? l.Lookup("Select a stable Standalone release with a verified digest.") : "";
        HomeStandaloneRestore.Visibility = standaloneHome?.Recovery is null ? Visibility.Collapsed : Visibility.Visible;
        HomeStandaloneRestore.Content = l.Lookup(standaloneHome?.Recovery?.Label ?? "Restore");
        HomeStandaloneRestore.IsEnabled = !AnyFileOperationBusy && standaloneHome?.Recovery is not null;
        InstallButton.Content = l.Lookup(!standalone ? "Install addon  →" : standaloneHome?.Managed is not null ? "Update Standalone" : "Install Standalone");
        var kit=homeAssetKind==MfgAssetKind.Helper;
        KitOptions.Visibility=kit?Visibility.Visible:Visibility.Collapsed;
        HomeGraphicsApi.Visibility=kit?Visibility.Collapsed:Visibility.Visible;
        if(kit){
            ReleaseSubhead.Text="MFGUnlock-Helper64 · DXVK x32";
            HomeAssetStatus.Text=kitStatus;
            KitRestore.IsEnabled=!AnyFileOperationBusy&&kitTransaction!=null;
            KitApi.IsEnabled=!AnyFileOperationBusy;
            InstallButton.Content="Helper64 + DXVK  ↓";
            if(HasCurrentExecutable())InstallLocationText.Text=Path.GetDirectoryName(selectedExe!);
        }
        HomeAssetStatus.Text=(architecture??"…")+" · "+HomeAssetStatus.Text;
        UpdateInstallButtonAvailability();
        if (standalone && (standaloneHome is null or { Unsafe: true } || standaloneHome.Conflict is not null&&!manualOfficial)) InstallButton.IsEnabled = false;
        RenderHomePlan(l);
    }

    private string StandaloneDiskStatus(UiLocalization l)
    {
        if (standaloneHome is null || standaloneHome.Unsafe) return l.Lookup("Not inspected");
        if (standaloneHome.Files.Length == 0) return l.Lookup("No Standalone file found beside EXE");
        if (standaloneHome.Files.Length > 1) return l.Lookup("Several Standalone candidates were found.");
        var file = standaloneHome.Files[0];
        return l.Format(standaloneHome.Managed is not null ? "Managed Standalone {0} · {1}" : standaloneHome.Official is not null
            ? "Official Standalone {0} · {1}" : "Standalone candidate {0} · {1}", file.Artifact.Version, Path.GetFileName(file.Path));
    }

    private static string StandaloneLibraryLabel(UiLocalization language, string version, string proxy) =>
        language.Format("Standalone {0} · {1}", version, proxy);

    private string? LibraryStandaloneLabel(LibraryGame game, GameHealthReport? report)
    {
        var language = LocalizedPresentation.Language;
        if (libraryStandalone.TryGetValue(game.Root, out var current) && SamePath(game.Executable, current.Executable))
            return current.Files.Length switch
            {
                0 => null,
                1 => StandaloneLibraryLabel(language, current.Files[0].Artifact.Version, Path.GetFileName(current.Files[0].Path)),
                _ => language.Lookup("Several Standalone candidates were found.")
            };
        var found = report?.Findings.Where(f => f.Area == HealthArea.Addon &&
            f.Message == "Standalone file found. Runtime loading is not verified.").ToArray();
        if (found is { Length: > 1 }) return language.Lookup("Several Standalone candidates were found.");
        var parts = found?.FirstOrDefault()?.Detail.Split(" · ", 2, StringSplitOptions.None);
        return parts is { Length: 2 } ? StandaloneLibraryLabel(language, parts[1], parts[0]) : null;
    }

    private async Task InstallStandaloneAsync(MfgReleaseAsset asset)
    {
        if (HomeProxySlot.SelectedItem is not string slot || !HasCurrentExecutable() || !InstallButton.IsEnabled) return;
        var revision = executableSelectionRevision;
        var options=Options;
        var manual=manualOfficial?standaloneHome?.Files.SingleOrDefault():null;
        var assetRevision = homeAssetSelectionRevision;
        var l = LocalizedPresentation.Language;
        addonInstallBusy = true;
        RenderStandaloneControls();
        try
        {
            var game = StandaloneGame();
            var backup = CreateBackupService(game.Root);
            bool ClosedCheck(string exe) => IsSelectedGameProcessRunning(exe, out _);
            bool Current() => Dispatcher.Invoke(() => revision == executableSelectionRevision && Options==options && assetRevision == homeAssetSelectionRevision && HomeProxySlot.SelectedItem as string == slot &&
                homeAssetKind == MfgAssetKind.Standalone && ReleasesList.SelectedItem is Release release && release.Asset == asset &&
                SamePath(selectedGameRoot, game.Root) && SamePath(selectedExe, game.RuntimeExecutable) && ReShadeApi == game.SelectedApi);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var store = AdaptiveStore;
            using var client = new OfficialAddonEvidenceClient(store);
            SetStatus(l.Lookup("Verifying Standalone release…"));
            var package = await client.PrepareStandaloneAsync(asset,true,timeout.Token,game.SelectedApi);
            if (!Current()) throw new IOException("The selected game, proxy, or file changed. Open a fresh Preview.");
            var oldAsset=manual==null?null:allReleases.Single(r=>r.Asset.Kind==MfgAssetKind.Standalone&&!r.Asset.Prerelease&&
                r.Asset.Digest.Equals("sha256:"+manual.Artifact.Sha256,StringComparison.OrdinalIgnoreCase)).Asset;
            var prior=oldAsset==null?null:(await client.PrepareStandaloneAsync(oldAsset,true,timeout.Token)).Binding;
            var preview = await Task.Run(() => StandalonePlan.InstallPreview(game,slot,package,backup,ClosedCheck,manual:prior), timeout.Token);
            using var retained=new SceneRuntime.ExistingFiles();
            var extras=options.Scene?await PrepareRuntime(game,package.Snapshot,false,options.Dlss,retained,timeout.Token):[];
            if (!Current()) throw new IOException("The selected game, proxy, or file changed. Open a fresh Preview.");
            if (extras.Length==0&&(preview.Current?.Sha256??prior?.Artifact.Sha256) == preview.AssetSha256) { SetStatus(l.Lookup("This Standalone build is already installed.")); return; }
            var consent=preview.ConfirmProxies(names=>ShowThemeConfirmation("Standalone · "+slot,l.Lookup(StandalonePlan.Warning)+"\n\n"+names));
            if (consent==null) return;
            if (!await ConfirmBundle(game,asset,[new(preview.RelativeTarget,package.Bytes,preview.Current!=null||prior!=null,preview.Current?.Sha256??prior?.Artifact.Sha256),..extras],"Standalone · "+preview.Target+
                (prior==null?"":"\n"+l.Lookup("Official manual installation. Updating saves the current file first."))+
                (package.Snapshot==null?"\n"+l.Lookup(StandaloneSettingsContract.Provenance):""))) return;
            await client.RevalidateStandaloneAsync(asset, package.Binding, timeout.Token);
            if(oldAsset!=null)await client.RevalidateStandaloneAsync(oldAsset,prior!,timeout.Token);
            var result = await Task.Run(() =>{
                if(package.Snapshot!=null&&store.Load(package.Identity).Binding.Artifact!=package.Binding.Artifact)throw new IOException("Adaptive6.Stale");
                return preview.CommitAssetAsync(package,backup,Current,ClosedCheck,timeout.Token,dependencies:extras,proxyConsent:consent);
            },timeout.Token);
            SetStatus(l.Lookup("Standalone installation completed."));
            Log("Standalone transaction: " + result.TransactionId);
            ResetReShadeScan();
        }
        catch (Exception ex)
        {
            SetStatus(l.Lookup("Standalone installation could not complete."));
            ShowThemeDialog(l.Lookup("Standalone installation could not complete."), KitError(ex,l), isError: true);
        }
        finally { addonInstallBusy = false; RefreshStandaloneObservation(); }
    }

    private void HomeStandaloneRestore_Click(object sender, RoutedEventArgs e)
    {
        if (!AnyFileOperationBusy && standaloneHome?.Recovery is { } recovery)
            OpenRecoveryPage(focusTransaction: recovery.TransactionId, standaloneChoice: recovery);
    }

    private bool switchingSettingsHost;
    private string? settingsHostExe;
    private async void AnalyzeStandaloneSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!HasCurrentExecutable() || !CatalogChangesAllowed()) return;
        var kind = MfgAssetKind.Standalone;
        var selectedContext = StandaloneGame();
        var game = selectedContext;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        catalogCheckCancellation = cancellation;
        mfgSettingsBusy = true;
        BeginSettingsSourceAnalysis(kind);
        UpdateMfgSettingsButtons();
        try
        {
            var store = AdaptiveStore;
            var token = cancellation.Token;
            var backup=CreateBackupService(game.Root);
            game=await Task.Run(()=>KitScope.Settings(selectedContext,backup),token);
            var file = await Task.Run(() =>
            {
                var files = StandalonePlan.FoundBeside(game.RuntimeExecutable).Take(2).ToArray();
                if (files.Length != 1) throw new InvalidDataException(files.Length == 0
                    ? StandaloneSettingsContract.Missing : StandaloneSettingsContract.Ambiguous);
                return files[0];
            }, token);
            var bound = await Task.Run(() => store.ApplicationBinding(file.Artifact.Version, file.Artifact.Sha256, kind).Match, token);
            if (bound is null)
            {
                var releases = allReleases.Where(r => r.Asset.Kind == kind && !r.Asset.Prerelease &&
                    MfgSettingsCapabilityCatalog.TryOfficialReleaseVersion(r.Tag, out var version) &&
                    EvidencePolicy.StableVersion(version.ToString()) == file.Artifact.Version).ToArray();
                if (releases.Length != 1) throw new InvalidDataException(StandaloneSettingsContract.Provenance);
                var asset = releases[0].Asset;
                if (!asset.Digest.Equals("sha256:" + file.Artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(StandaloneSettingsContract.Provenance);
                using var client = new OfficialAddonEvidenceClient(store);
                bound = (await client.BindAsync(file.Path, asset.Tag, asset.Name, token:token)).Snapshot;
                if (bound?.Binding.ReleaseId != asset.ReleaseId || bound.Binding.AssetId != asset.AssetId)
                    throw new InvalidDataException(StandaloneSettingsContract.Provenance);
            }
            if (bound.Binding.Artifact != file.Artifact) throw new InvalidDataException(StandaloneSettingsContract.Provenance);
            var snapshot = bound;
            var analysis = await Task.Run(() => MfgUpstreamSettingsAnalyzer.Analyze(new(snapshot.Binding.Tag,
                snapshot.Binding.Commit, snapshot.Sources.Where(s => MfgUpstreamSettingsAnalyzer.SafeSourcePath(s.Path)).ToDictionary(s => s.Path, s => s.Text)), token), token);
            var fileInfo = new FileInfo(file.Path);
            _ = fileInfo.LastWriteTimeUtc; // Bind the display to the same observation as the byte check.
            var eligibility = await Task.Run(() =>
            {
                if (StandaloneBinary.Read(file.Path) != file.Artifact) throw new InvalidDataException("Adaptive6.Stale");
                try
                {
                    if (!StandalonePlan.Supports(game.SelectedApi,snapshot)) throw new InvalidDataException(StandaloneSettingsContract.Api);
                    if (StandaloneSettingsContract.Observe(game) != file) throw new InvalidDataException("Adaptive6.Stale");
                    var verified = KitScope.Editors(game,snapshot,StandaloneSettingsContract.Review(snapshot,settingsCatalogStore.HostCatalog));
                    var settings = StandaloneSettingsContract.ReadSettings(game, file,
                        signedSettingsBaseline ?? MfgDynamicSettingsCatalog.ReviewedFallback(), verified);
                    if (!settings.Snapshot.IsSupportedAddonVersion) verified = StandaloneEditors.None;
                    return (Editors: verified, Extras: AdaptiveHostSettings.Additional(snapshot,settingsCatalogStore.HostCatalog), Reason: verified == StandaloneEditors.None ? StandaloneSettingsContract.Unreviewed : null);
                }
                catch (InvalidDataException ex) { return (Editors: StandaloneEditors.None, Extras: Array.Empty<MfgUnlockSettingDefinition>(), Reason: (string?)ex.Message); }
            }, token);
            token.ThrowIfCancellationRequested();
            if (!HasCurrentExecutable() || StandaloneGame() != selectedContext) return;
            PublishSettingsSource(kind, selectedContext, fileInfo, file.Artifact.Sha256, analysis, snapshot.Binding, eligibility.Editors, eligibility.Reason, eligibility.Extras);
            if (settingsStandalone.IsChecked == true) await LoadMfgSettingsAsync();
        }
        catch (OperationCanceledException)
        {
            if (HasCurrentExecutable() && StandaloneGame() == selectedContext)
                ReportSettingsSourceFailure(kind, "Catalog check cancelled or timed out. Existing settings were preserved.");
        }
        catch (Exception ex)
        {
            if (HasCurrentExecutable() && StandaloneGame() == selectedContext)
                ReportSettingsSourceFailure(kind, PrelaunchPresentation.Error(ex, LocalizedPresentation.Language), false);
        }
        finally { catalogCheckCancellation = null; mfgSettingsBusy = false; UpdateMfgSettingsButtons(); }
    }
    private async void SettingsHost_Checked(object sender, RoutedEventArgs e)
    {
        if (switchingSettingsHost || settingsStandalone is null || settingsAddon is null) return;
        if (AnyFileOperationBusy)
        {
            switchingSettingsHost = true;
            (sender == settingsStandalone ? settingsAddon : settingsStandalone).IsChecked = true;
            switchingSettingsHost = false;
            return;
        }
        InvalidatePrelaunchPlans();
        if (selectedExe is not null) mfgDrafts.Remove(selectedExe);
        mfgSettingsExePath = null;
        SelectSettingsSource(settingsStandalone.IsChecked == true ? MfgAssetKind.Standalone : MfgAssetKind.Addon);
        await LoadMfgSettingsAsync();
    }

    private async Task<bool> LoadForSettingsHostAsync(string root, string exe, int revision)
    {
        var selectedContext=StandaloneGame();
        var backup=CreateBackupService(root);
        var game=await Task.Run(()=>KitScope.Settings(selectedContext,backup));
        var candidates = await Task.Run(() => StandalonePlan.FoundBeside(game.RuntimeExecutable).ToArray());
        if (revision != mfgLoadRevision || !SamePath(exe, selectedExe)) return true;
        var folder = game.RuntimeDirectory;
        var addonExists = File.Exists(AddonTargetEvidence.AddonPath(exe));
        if (!SamePath(settingsHostExe, exe))
        {
            settingsHostExe = exe;
            switchingSettingsHost = true;
            (candidates.Length == 1 && !addonExists ? settingsStandalone : settingsAddon).IsChecked = true;
            switchingSettingsHost = false;
        }
        if (settingsAddon.IsChecked == true && addonExists && candidates.Length == 0) return false;
        var ini = Path.Combine(folder, "MFGAdaUnlock.ini");
        if (settingsAddon.IsChecked == true || candidates.Length != 1)
        {
            var ambiguous = candidates.Length > 1 || (candidates.Length > 0 && addonExists);
            SetMfgText(MfgSettingsStatusText, ambiguous ? StandaloneSettingsContract.Ambiguous : StandaloneSettingsContract.Missing);
            SetMfgText(MfgSettingsConfigText, settingsStandalone.IsChecked == true ? "MFGUnlock-Core.ini" : Path.Combine(folder, "ReShade.ini"));
            SetMfgText(XeMfgConfigText, ini);
            UpdateMfgSettingsButtons();
            return true;
        }
        var candidate = candidates[0];
        var store = AdaptiveStore;
        var baseline = signedSettingsBaseline ?? MfgDynamicSettingsCatalog.ReviewedFallback();
        var state = await Task.Run(() =>
        {
            var contracts = StandaloneEditors.None;
            MfgUnlockSettingDefinition[] extras = [];
            string? reason = null;
            try
            {
                var observed = StandaloneSettingsContract.Observe(game);
                if (observed != candidate) throw new InvalidDataException("Adaptive6.Stale");
                var bound = StandaloneSettingsContract.Bind(store, observed);
                if (!StandalonePlan.Supports(game.SelectedApi,bound)) throw new InvalidDataException(StandaloneSettingsContract.Api);
                contracts = KitScope.Editors(game,bound,StandaloneSettingsContract.Review(bound,settingsCatalogStore.HostCatalog));
                if (contracts!=StandaloneEditors.None) extras=AdaptiveHostSettings.Additional(bound,settingsCatalogStore.HostCatalog);
                if (contracts == StandaloneEditors.None) reason = StandaloneSettingsContract.Unreviewed;
            }
            catch (InvalidDataException ex) { reason = ex.Message; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
            { reason = StandaloneSettingsContract.Provenance; }
            var (writer, snapshot) = StandaloneSettingsContract.ReadSettings(game, candidate, baseline, contracts, extras);
            MfgUnlockSettingsSnapshot? core = null;
            var corePath = Path.Combine(folder, "MFGUnlock-Core.ini");
            try { core = new MfgUnlockSettingsService().ReadStandalone(corePath, root, candidate.Artifact.Version); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
            return (Writer: writer, Snapshot: snapshot, Core: core, Contracts: contracts, Reason: reason);
        });
        if (revision != mfgLoadRevision || !SamePath(exe, selectedExe) || StandaloneGame() != selectedContext) return true;
        var snapshot = state.Snapshot;
        if (snapshot.IsSupportedAddonVersion)
        {
            mfgSettingsSnapshot = snapshot;
            mfgSettingsExePath = exe;
            mfgSettingsAddonHash = candidate.Artifact.Sha256;
            prelaunchSourceMismatch = false;
            var draft = mfgDrafts.GetValueOrDefault(exe)?.FirstOrDefault(d =>
                d.AddonHash == candidate.Artifact.Sha256 && d.ContentHash == snapshot.ContentSha256 &&
                d.CatalogIdentity == state.Writer.ConfigFileName + "|" + snapshot.CatalogIdentity);
            foreach (var setting in snapshot.Settings.Where(s =>
                StandaloneSettingsContract.Supports(state.Contracts, s.Definition, state.Writer.SectionFor(s.Definition))))
            {
                var saved = setting.IsExplicitlySet ? setting.RawValue! : $"Not set · addon default {setting.EffectiveValue}";
                var proposed = setting.IsValid ? setting.EffectiveValue : null;
                if (setting.IsValid && draft?.Changes.TryGetValue(setting.Definition.EditId, out var value) == true) proposed = value;
                var definition = setting.Definition;
                var section = state.Writer.SectionFor(definition);
                xeMfgSettingRows.Add(new(definition, saved, proposed, true, QueueMfgEditUpdate)
                {
                    State = setting, Group = mfgSettingsGroups.For(state.Writer.ConfigFileName, definition),
                    Details = SettingDetails(definition, state.Writer.ConfigFileName, section),
                    HelpSections = HelpSections(definition, state.Writer.ConfigFileName, section)
                });
            }
        }
        mfgSettingsDocuments.Add(new(state.Writer, snapshot, xeMfgSettingRows));
        if (state.Core is { } core)
        {
            var observations = core.Settings.Where(s => s.IsExplicitlySet)
                .Select(s => new MfgUnknownSetting(MfgUnlockSettingsService.SectionName, s.Definition.Key, s.RawValue!))
                .Concat(core.UnknownSettings).ToArray();
            mfgSettingsDocuments.Add(new(new MfgUnlockSettingsService(), core with { UnknownSettings = observations }, mfgSettingRows));
        }
        foreach (var row in xeMfgSettingRows) row.IsFavorite = IsMfgFavorite(row);
        SetMfgText(MfgSettingsConfigText, Path.Combine(folder, "MFGUnlock-Core.ini"));
        SetMfgText(XeMfgConfigText, l => l.Format("{0} · {1}", snapshot.ConfigPath, l.Lookup(snapshot.ConfigExists ? "saved file found" : "file not found; defaults only")));
        SetMfgText(MfgSettingsStatusText, l => state.Reason is { } reason ? l.Lookup(reason) :
            IsSelectedGameProcessRunning(exe, out _) ? l.Lookup("Close the game before editing settings.") :
            l.Format("MFG Unlock {0} · saved configuration values only. Changes apply after restarting the game. Current runtime state cannot be read here.", candidate.Artifact.Version));
        LocalizedPresentation.RefreshGeneratedItems(MfgSettingsPage);
        UpdateMfgSettingsButtons();
        return true;
    }
}
