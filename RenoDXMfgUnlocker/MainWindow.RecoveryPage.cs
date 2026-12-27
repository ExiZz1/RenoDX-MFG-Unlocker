using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    internal static string RecoveryStatusText(bool manifestVerified, IReadOnlyList<BackupRestoreFilePreview> files, string status)
    {
        if (!manifestVerified) return "Manifest is NOT verified.";
        if (status != "Conflict / review") return status;
        if (files.Any(file => file.CurrentStatus == "Changed since transaction")) return "Changed since transaction";
        return files.FirstOrDefault(file => file.Action == "Blocked")?.CurrentStatus ?? status;
    }

    private static Brush RecoveryStatusBrush(string key) => SetupWizardView.Brush(key switch
    {
        "Restore available" => "#91D9AC",
        "Already Restored" => "#B6B0C1",
        "Verification needed" => "#F2A0A8",
        _ => "#F0C681"
    });

    private (string? Root, string? Exe) toolTarget;
    private string? recoveryHistoryTransaction;
    private Action? refreshRecoveryLanguage;
    private bool recoveryBusy;

    private bool IsToolTarget(string root, string? exe) =>
        string.Equals(selectedGameRoot, root, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(selectedExe, exe, StringComparison.OrdinalIgnoreCase);

    private void ResetToolPagesForTarget()
    {
        var target = (selectedGameRoot, selectedExe);
        if (target == toolTarget) return;
        toolTarget = target;
        ClearDiagnosticsPage();
        RecoveryPage.Content = null;
        recoveryHistoryTransaction = null;
        refreshRecoveryLanguage = null;
    }

    private void OpenPreferencesPage()
    {
        if (AnyFileOperationBusy) return;
        PreferencesContent.Content ??= BuildPreferencesContent();
        GetApplicationUpdateView().Refresh();
        SetPage(AppPage.Preferences);
    }

    private void OpenDiagnosticsPage()
    {
        if (AnyFileOperationBusy) return;
        ResetToolPagesForTarget();
        DiagnosticsPage.Content ??= selectedGameRoot is {} root && HasCurrentExecutable()
            ? BuildDiagnosticsPage(root, selectedExe!)
            : EmptyToolPage("Runtime Diagnostics", "Select a game and its EXE first. Diagnostics never starts a game.");
        SetPage(AppPage.Diagnostics);
        resumeDiagnostics?.Invoke();
    }

    private void OpenRecoveryPage(string? historyTransaction = null, string? focusTransaction = null, StandaloneRestoreChoice? standaloneChoice = null)
    {
        if (AnyFileOperationBusy) return;
        ResetToolPagesForTarget();
        if (RecoveryPage.Content is null || historyTransaction != recoveryHistoryTransaction || focusTransaction is not null)
        {
            LoadSettingsCatalog();
            recoveryHistoryTransaction = historyTransaction;
            refreshRecoveryLanguage = null;
            RecoveryPage.Content = selectedGameRoot is {} root
                ? BuildRecoveryPage(root, selectedExe, historyTransaction, CreateBackupService(root), focusTransaction, standaloneChoice)
                : EmptyToolPage("Backup & Recovery", "Select a game before reviewing its component transactions.");
        }
        SetPage(AppPage.Recovery);
    }

    private StackPanel EmptyToolPage(string title, string message)
    {
        var panel = new StackPanel();
        panel.Children.Add(ToolText(title, 23));
        var intro = new StackPanel();
        intro.Children.Add(ToolText(message));
        var choose = new Button { Content = "Select Game", HorizontalAlignment = HorizontalAlignment.Left };
        choose.Click += ShellChangeGame_Click;
        intro.Children.Add(choose);
        var surface = PageSurface(intro);
        surface.MaxWidth = 620;
        surface.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(surface);
        return panel;
    }

    private FrameworkElement BuildRecoveryPage(string root, string? exe, string? historyId, BackupRestoreService service, string? focusTransaction = null,
        StandaloneRestoreChoice? standaloneChoice = null)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(ToolText("Backup & Recovery", 23));
        var game = ToolText((GamesCombo.SelectedItem as Game)?.Name ?? Path.GetFileName(root));
        LocalizedPresentation.SetPreserveOriginal(game, true);
        title.Children.Add(game);
        grid.Children.Add(title);

        var panes = new Grid();
        panes.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        panes.ColumnDefinitions.Add(new() { Width = new(2, GridUnitType.Star) });
        panes.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        panes.RowDefinitions.Add(new() { Height = new(0) });
        Grid.SetRow(panes, 1);
        grid.Children.Add(panes);
        var master = new DockPanel();
        var listHeading = PageSectionHeading("Transactions", "Icon_history");
        DockPanel.SetDock(listHeading, Dock.Top);
        master.Children.Add(listHeading);
        var searchLabel = ToolText("Filter transactions");
        DockPanel.SetDock(searchLabel, Dock.Top);
        master.Children.Add(searchLabel);
        var search = new TextBox { MaxLength = 128, Margin = new Thickness(0, 4, 0, 6), Padding = new Thickness(8) };
        System.Windows.Automation.AutomationProperties.SetLabeledBy(search, searchLabel);
        var filter = new ComboBox { Style = (Style)FindResource("MfgDarkComboBox"), MinWidth = 128,
            MaxWidth = 180, Margin = new Thickness(7, 4, 0, 6) };
        var fields = new Grid();
        fields.ColumnDefinitions.Add(new());
        fields.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        fields.Children.Add(search);
        Grid.SetColumn(filter, 1);
        fields.Children.Add(filter);
        DockPanel.SetDock(fields, Dock.Top);
        master.Children.Add(fields);
        foreach (var state in new[] { "All", "Restore available", "Conflict / review", "Already Restored", "Verification needed" })
            filter.Items.Add(new ComboBoxItem { Content = state, Tag = state });
        filter.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(filter, LocalizedPresentation.Language.Lookup("Recovery status"));
        var list = new ListBox
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ItemContainerStyle = (Style)FindResource("RecoveryListItem")
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.SetResourceReference(StyleProperty,"RecoveryTransactionList");
        master.Children.Add(list);
        panes.Children.Add(PageSurface(master, new Thickness(11)));
        var detail = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var detailScroll = new ScrollViewer
        {
            Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var detailsBody = new DockPanel();
        var detailsHeading = PageSectionHeading("Transaction Details", "Icon_sources");
        DockPanel.SetDock(detailsHeading, Dock.Top);
        detailsBody.Children.Add(detailsHeading);
        detailsBody.Children.Add(detailScroll);
        var detailsSurface = PageSurface(detailsBody, new Thickness(11));
        panes.Children.Add(detailsSurface);

        void ArrangePanes(double width)
        {
            var wide = width >= 840;
            panes.ColumnDefinitions[1].Width = wide ? new(2, GridUnitType.Star) : new(0);
            panes.RowDefinitions[0].Height = wide ? new(1, GridUnitType.Star) : GridLength.Auto;
            panes.RowDefinitions[1].Height = wide ? new(0) : new(1, GridUnitType.Star);
            Grid.SetColumn(detailsSurface, wide ? 1 : 0);
            Grid.SetRow(detailsSurface, wide ? 0 : 1);
            detailsSurface.Margin = wide ? new(14, 0, 0, 0) : new(0, 8, 0, 0);
            list.MaxHeight = wide ? double.PositiveInfinity : 108;
        }
        ArrangePanes(0);
        panes.SizeChanged += (_, e) => { if (e.WidthChanged) ArrangePanes(e.NewSize.Width); };

        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var status = ToolText("Select a transaction to verify its manifest and preview recovery.");
        footer.Children.Add(status);
        var actions = new WrapPanel();
        footer.Children.Add(actions);
        var refresh = new Button { Content = "Refresh", Margin = new Thickness(0, 0, 8, 0) };
        var restore = new Button { Content = "Restore selected transaction", IsEnabled = false };
        actions.Children.Add(refresh);
        actions.Children.Add(restore);
        var footerSurface = PageSurface(footer, new Thickness(11, 0, 11, 7));
        footerSurface.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(footerSurface, 2);
        grid.Children.Add(footerSurface);

        IReadOnlyList<BackupTransactionInfo> records = [];
        Dictionary<string, IReadOnlyList<RecoverySettingChange>> summaries = new(StringComparer.Ordinal);

        string SettingsVersion() => mfgSettingsExePath == exe &&
            MfgSettingsCapabilityCatalog.TryStableVersion(mfgSettingsSnapshot?.AddonVersion, out _)
            ? mfgSettingsSnapshot!.AddonVersion : "1.8.0";

        (MfgUnlockSettingsService Main, MfgUnlockSettingsService Xe) CaptureSettingsReaders() =>
            (new(catalog: mfgUnlockSettings.Catalog), new(true, xeMfgSettings.Catalog));

        IReadOnlyList<RecoverySettingChange> ReadChanges(string id, string version,
            MfgUnlockSettingsService main, MfgUnlockSettingsService xe)
        {
            var result = new List<RecoverySettingChange>();
            foreach (var snapshot in service.ReadRecoveryConfigurations(root, id))
            {
                var editor = Path.GetFileName(snapshot.Path).Equals("MFGAdaUnlock.ini", StringComparison.OrdinalIgnoreCase)
                    ? xe : main;
                try { result.AddRange(editor.DescribeRecoveryChanges(snapshot, version)); }
                catch (System.Text.DecoderFallbackException) { }
            }
            return result;
        }
        BackupRestorePreview? preview = null;
        InstallationPlan? recoveryPlan = null;
        IReadOnlyList<RecoverySettingChange> changes = [];
        MfgHistoryEntry? history = null;
        BackupTransactionTarget? recordedTarget = null;
        ConfigMerge? selective=null;
        var selectionRevision = 0;
        var blockedByNewerSave = false;
        var operationError = "";
        var loading = false;
        bool IsCurrent() => IsToolTarget(root, exe) && (RecoveryPage.Content is null || ReferenceEquals(RecoveryPage.Content, grid));
        bool HistoryAllows(BackupRestorePreview data) => historyId is null ||
            exe is not null && MfgUserData.MatchesHistoryFiles(root, exe, data.Files);
        bool RecordedTargetMatches(BackupTransactionTarget? target) => target is null || exe is not null &&
            string.Equals(Path.GetRelativePath(root, exe).Replace('\\', '/'), target.RelativeExecutable, StringComparison.OrdinalIgnoreCase);

        void RenderDetails()
        {
            if (preview is not {} selected || list.SelectedItem is not ListBoxItem { Tag: BackupTransactionInfo info }) return;
            var language = LocalizedPresentation.Language;
            var homeChoice = selected.TransactionId == standaloneChoice?.TransactionId ? standaloneChoice : null;
            var choiceMatches = homeChoice is null || StandaloneRestoreChoice.Read(selected, homeChoice.RelativeTarget) == homeChoice;
            restore.Content = language.Lookup(homeChoice?.Label ?? "Restore selected transaction");
            var body = new StackPanel();
            var summary = new StackPanel();
            var heading = ToolText(RecoveryDescription.Title(info, changes, language), 17);
            LocalizedPresentation.SetPreserveOriginal(heading, true);
            summary.Children.Add(heading);
            summary.Children.Add(ToolText(info.CreatedUtc?.ToLocalTime().ToString("g", language.Culture) ?? language.Lookup("Unknown")));
            if (recordedTarget is not null || history is not null)
            {
                var target = ToolText(recordedTarget is not null
                    ? recordedTarget.Game + " · " + recordedTarget.RelativeExecutable
                    : history!.Game + " · " + exe);
                LocalizedPresentation.SetPreserveOriginal(target, true);
                summary.Children.Add(target);
            }
            else summary.Children.Add(ToolText("Original executable unavailable"));
            summary.Children.Add(ToolText(language.Format("Files: {0}", selected.Files.Count)));
            body.Children.Add(summary);

            var recovery = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            recovery.Children.Add(PageSectionHeading("Recovery status", "Icon_recovery"));
            var currentExecutable = exe is not null && HasCurrentExecutable();
            var runningReason = "";
            var running = currentExecutable && selected.CanRestore && IsSelectedGameProcessRunning(exe!, out runningReason);
            var recoveryState = selected.Status == "RolledBack" ? "Already Restored" : !selected.ManifestVerified ? "Verification needed" :
                selected.CanRestore && currentExecutable && !running && !blockedByNewerSave && HistoryAllows(selected) && RecordedTargetMatches(recordedTarget)
                    ? "Restore available" : "Conflict / review";
            var state = ToolText(RecoveryStatusText(selected.ManifestVerified, selected.Files, recoveryState));
            state.Foreground = RecoveryStatusBrush(recoveryState);
            recovery.Children.Add(state);
            recovery.Children.Add(ToolText(selected.ManifestVerified ? "Manifest HMAC verified." : "Manifest is NOT verified."));
            body.Children.Add(recovery);
            if(recoveryPlan is not null)body.Children.Add(ToolText(PrelaunchPresentation.Runtime(recoveryPlan,language)));
            if (selected.Files.Any(file => RecoveryDescription.IsConfig(file.RelativeTargetPath)))
            {
                body.Children.Add(PageSectionHeading("Configuration changes", "Icon_tune"));
                if(selective is {} edit){
                    body.Children.Add(ToolText(language.Lookup(edit.Conflict?"Changed again. Review these keys before restoring.":"Restore changed values only")+ "\n"+edit.Summary));
                }else body.Children.Add(ToolText("This restores whole configuration files from the selected save, including settings outside the history list."));
                if (changes.Count == 0) body.Children.Add(ToolText("Verified setting changes unavailable"));
                foreach (var change in changes)
                {
                    var text = RecoveryDescription.SettingSummary(change, language);
                    var row = ToolText(text);
                    LocalizedPresentation.SetPreserveOriginal(row, true);
                    var technical = ToolText(change.Path + " · [" + change.Section + "] " + change.Definition.Key + "\n" +
                        (change.Before ?? language.Lookup("Not set")) + " → " + (change.After ?? language.Lookup("Not set")));
                    LocalizedPresentation.SetPreserveOriginal(technical, true);
                    body.Children.Add(new Expander { Header = row, Content = technical, Margin = new Thickness(0, 3, 0, 3) });
                }
            }
            body.Children.Add(PageSectionHeading("Affected transaction files", "Icon_sources"));
            body.Children.Add(RestorePreviewContent(selected, root, this, scrollContent: false, showStatus: false));
            detail.Content = body;
            if(selective is {Conflict:false})restore.Content=language.Lookup("Restore changed values only");
            restore.IsEnabled = choiceMatches && !recoveryBusy && (selected.CanRestore||selective is {Conflict:false}) && HistoryAllows(selected) && RecordedTargetMatches(recordedTarget) && !blockedByNewerSave &&
                currentExecutable && !running;
            status.Text = operationError.Length > 0 ? operationError :
                blockedByNewerSave ? BackupRestoreService.NewerHistory : !HistoryAllows(selected) || !RecordedTargetMatches(recordedTarget)
                ? "Select the same game and close it before restoring files."
                : !currentExecutable ? "Select a game and its executable on Home first."
                : running ? runningReason : selective!=null?language.Lookup(selective.Conflict?"Changed again. Review these keys before restoring.":"Restore changed values only"):RestoreSummary(selected, language);
            LocalizedPresentation.RefreshGeneratedItems(body);
        }

        void RenderList(string? requestedId)
        {
            var language = LocalizedPresentation.Language;
            var query = search.Text.Trim();
            list.Items.Clear();
            foreach (var info in records)
            {
                var stateKey = info.Status == "RolledBack" ? "Already Restored" : !info.ManifestVerified ? "Verification needed" :
                    info.CanRestore ? "Restore available" : "Conflict / review";
                if (filter.SelectedItem is ComboBoxItem { Tag: string filterKey } && filterKey != "All" && filterKey != stateKey)
                    continue;
                var titleText = RecoveryDescription.Title(info, summaries.GetValueOrDefault(info.TransactionId) ?? [], language);
                var date = info.CreatedUtc?.ToLocalTime().ToString("g", language.Culture) ?? language.Lookup("Unknown");
                var state = language.Lookup(RecoveryStatusText(info.ManifestVerified, info.Files, stateKey));
                if (query.Length > 0 && !new[] { titleText, language.Lookup(RecoveryDescription.Operation(info)), date, state, info.TransactionId }
                    .Concat(info.Files.Select(file => file.RelativeTargetPath))
                    .Any(value => language.Culture.CompareInfo.IndexOf(value, query, System.Globalization.CompareOptions.IgnoreCase) >= 0))
                    continue;
                var caption = ToolText(titleText + "\n" + date + " · " + state + " · " + language.Format("Files: {0}", info.Files.Count));
                caption.Foreground = RecoveryStatusBrush(stateKey);
                LocalizedPresentation.SetPreserveOriginal(caption, true);
                var item = new ListBoxItem { Content = caption, Tag = info };
                list.Items.Add(item);
                if (info.TransactionId == requestedId) list.SelectedItem = item;
            }
            if (list.Items.Count == 0 && records.Count > 0) status.Text = language.Lookup("No match found");
        }

        async Task Load(string? selectedId = null)
        {
            if (loading) return;
            loading = true;
            refresh.IsEnabled = false;
            try
            {
                var version = SettingsVersion();
                var (main, xe) = CaptureSettingsReaders();
                var result = await Task.Run(() =>
                {
                    var transactions = service.ListTransactions(root)
                        .Where(info => historyId is null || info.TransactionId == historyId).ToArray();
                    var settings = new Dictionary<string, IReadOnlyList<RecoverySettingChange>>(StringComparer.Ordinal);
                    foreach (var info in transactions.Where(info => info.ManifestVerified &&
                        info.Files.Any(file => RecoveryDescription.IsConfig(file.RelativeTargetPath))))
                    {
                        try { settings[info.TransactionId] = ReadChanges(info.TransactionId, version, main, xe); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
                    }
                    return (transactions, settings);
                });
                if (!IsCurrent()) return;
                records = result.transactions;
                summaries = result.settings;
                status.Text = records.Count == 0 ? "No component transactions were found for this game." : "Select a transaction to verify its manifest and preview recovery.";
                RenderList(selectedId ?? historyId);
            }
            catch (DirectoryNotFoundException) { status.Text = "No component transactions were found for this game."; }
            catch (Exception ex) { status.Text = "Could not list transactions: " + ex.Message; }
            finally { loading = false; refresh.IsEnabled = true; }
        }

        list.SelectionChanged += async (_, _) =>
        {
            var revision = ++selectionRevision;
            preview = null;
            restore.IsEnabled = false;
            detail.Content = ToolText("Select a transaction to verify its manifest and preview recovery.");
            if (list.SelectedItem is not ListBoxItem { Tag: BackupTransactionInfo info }) return;
            try
            {
                var version = SettingsVersion();
                var (main, xe) = CaptureSettingsReaders();
                var data = await Task.Run(() =>
                {
                    var fresh = service.PreviewRestore(root, info.TransactionId);
                    var updates = fresh.ManifestVerified && fresh.Files.Any(file => RecoveryDescription.IsConfig(file.RelativeTargetPath))
                        ? ReadChanges(info.TransactionId, version, main, xe) : [];
                    var newer = fresh.ManifestVerified && fresh.Files.Any(file => RecoveryDescription.IsConfig(file.RelativeTargetPath)) &&
                        service.HasNewerOverlappingTransaction(root, fresh.TransactionId);
                    var target = fresh.ManifestVerified ? service.ReadRecoveryTarget(root, fresh.TransactionId) : null;
                    var merge=fresh.ManifestVerified&&!newer&&!fresh.CanRestore&&exe!=null&&target!=null&&fresh.Files.Any(f=>RecoveryDescription.IsConfig(f.RelativeTargetPath))
                        ?service.PreviewMerge(root,info.TransactionId,exe):null;
                    return (fresh, updates, newer, target,merge);
                });
                if (!IsCurrent() || revision != selectionRevision) return;
                preview = data.fresh;
                selective=data.merge;
                recoveryPlan=data.fresh.CanRestore&&exe is not null&&data.fresh.Files.Count<=AdaptiveInstallationPlanner.MaximumActions?await PrepareRestorePlanAsync(root,exe,service,info.TransactionId):null;
                if(!IsCurrent()||revision!=selectionRevision)return;
                changes = data.updates;
                blockedByNewerSave = data.newer;
                recordedTarget = data.target;
                history = RecoveryDescription.MatchHistory(ReadUserData<MfgHistoryEntry>("history"), root, exe, data.fresh);
                RenderDetails();
            }
            catch (Exception ex)
            {
                if (IsCurrent() && revision == selectionRevision) status.Text = "Restore preview failed; no files were changed: " + ex.Message;
            }
        };
        search.TextChanged += (_, _) => RenderList((list.SelectedItem as ListBoxItem)?.Tag is BackupTransactionInfo item ? item.TransactionId : null);
        filter.SelectionChanged += (_, _) => RenderList((list.SelectedItem as ListBoxItem)?.Tag is BackupTransactionInfo item ? item.TransactionId : null);
        refreshRecoveryLanguage = () =>
        {
            System.Windows.Automation.AutomationProperties.SetName(filter, LocalizedPresentation.Language.Lookup("Recovery status"));
            RenderList((list.SelectedItem as ListBoxItem)?.Tag is BackupTransactionInfo item ? item.TransactionId : null);
        };
        refresh.Click += async (_, _) =>
        {
            if (AnyFileOperationBusy) return;
            operationError = "";
            await Load((list.SelectedItem as ListBoxItem)?.Tag is BackupTransactionInfo item ? item.TransactionId : null);
        };
        restore.Click += async (_, _) =>
        {
            if (LanguageChangeBlocked || !IsCurrent() || exe is null || preview is not {} selected || !selected.CanRestore&&selective is not {Conflict:false} ||
                !HistoryAllows(selected) || !RecordedTargetMatches(recordedTarget) || blockedByNewerSave) return;
            recoveryBusy = true;
            operationError = "";
            var attempted = false;
            restore.IsEnabled = list.IsEnabled = search.IsEnabled = filter.IsEnabled = refresh.IsEnabled = false;
            try
            {
                var fresh = await Task.Run(() => service.PreviewRestore(root, selected.TransactionId));
                if(selective is {Conflict:false} edit&&edit.Transaction==selected.TransactionId){
                    var version=selectionRevision;
                    if(!fresh.ManifestVerified||fresh.CanRestore||!IsCurrent()||!HistoryAllows(fresh)||preview!=selected||
                       !ShowThemeConfirmation(LocalizedPresentation.Language.Lookup("Restore changed values only"),Path.Combine(root,edit.Target)+"\n\n"+edit.Summary,this))return;
                    attempted=true;
                    var merged=await Task.Run(()=>service.CommitMerge(root,exe,edit,()=>Dispatcher.Invoke(()=>IsCurrent()&&HasCurrentExecutable()&&selectionRevision==version)));
                    RefreshStandaloneObservation();
                    await Load(merged.TransactionId);
                    return;
                }
                var homeChoice = fresh.TransactionId == standaloneChoice?.TransactionId ? standaloneChoice : null;
                if (!fresh.CanRestore || !HistoryAllows(fresh) ||
                    homeChoice is not null && StandaloneRestoreChoice.Read(fresh, homeChoice.RelativeTarget) != homeChoice)
                {
                    preview = fresh;
                    RenderDetails();
                    return;
                }
                var configuration = fresh.Files.Any(file => RecoveryDescription.IsConfig(file.RelativeTargetPath));
                var warning = configuration
                    ? LocalizedPresentation.Language.Lookup("This restores whole configuration files from the selected save, including settings outside the history list.") + "\n\n"
                    : "";
                if (!ShowThemeConfirmation(homeChoice?.Label ?? "Confirm restore", warning + RestoreConfirmationText(root, fresh), this)) return;
                if (!IsCurrent() || !HasCurrentExecutable() || IsSelectedGameProcessRunning(exe, out _))
                    throw new IOException("Select the same game and close it before restoring files.");
                attempted = true;
                var contextRevision = standaloneRevision;
                var result = configuration
                    ? await service.RestoreSettingsHistoryAsync(root, selected.TransactionId)
                    : await service.RestoreWithContextAsync(root, selected.TransactionId,
                        () => Dispatcher.Invoke(() => contextRevision == standaloneRevision && IsCurrent() && HasCurrentExecutable()));
                Log("Restore transaction completed: " + result.TransactionId + " · " + result.Status);
                RequestAddonInspection();RefreshStandaloneObservation();
                await Load(selected.TransactionId);
            }
            catch (Exception ex)
            {
                operationError = "Restore stopped safely: " + ex.Message;
                await Load(selected.TransactionId);
                status.Text = operationError;
            }
            finally
            {
                recoveryBusy = false;
                list.IsEnabled = search.IsEnabled = filter.IsEnabled = refresh.IsEnabled = true;
                if (attempted)
                {
                    InvalidateInstallPreview();
                    invalidateSetupWizard?.Invoke();
                    InvalidateManualNvidia();
                    if (manualDllView is not null) RenderManualNvidia();
                    ClearDiagnosticsPage();
                    RenderShellGameContext();
                }
                RenderDetails();
            }
        };
        detail.Content = ToolText("Select a transaction to verify its manifest and preview recovery.");
        _ = Load(focusTransaction);
        return grid;
    }
}
