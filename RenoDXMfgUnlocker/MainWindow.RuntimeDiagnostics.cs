using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace RenoDXMfgUnlocker;
public partial class MainWindow
{
    private CancellationTokenSource? diagnosticsRequest;
    private Action? resumeDiagnostics;
    private RuntimeDiagnosticsPanel? navigationDiagnosticsPanel;
    
    private void CancelDiagnostics()
    {
        var request = diagnosticsRequest;
        diagnosticsRequest = null;
        request?.Cancel();
    }

    private void ClearDiagnosticsPage()
    {
        CancelDiagnostics();
        resumeDiagnostics = null;
        navigationDiagnosticsPanel = null;
        DiagnosticsPage.Content = null;
    }

    private void RuntimeDiagnostics_Click(object sender, RoutedEventArgs e) => OpenDiagnosticsPage();

    private FrameworkElement BuildDiagnosticsPage(string root, string exe)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var heading = ToolText("Runtime Diagnostics · read-only", 24);
        grid.Children.Add(heading);
        var body=new StackPanel();var scroll=new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        scroll.Resources.Add(typeof(ScrollBar),FindResource("PremiumScrollBar"));var evidenceSurface = PageSurface(scroll);
        Grid.SetRow(evidenceSurface, 1);
        grid.Children.Add(evidenceSurface);
        var footer=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        var refresh=new Button {Content="Refresh evidence",Padding=new Thickness(14,8,14,8),Margin=new Thickness(0,0,8,0)};
        RuntimeDiagnosticReport? currentReport = null;
        var export = new Button { Content = "Export diagnostic report", IsEnabled = false, Padding = new Thickness(14,8,14,8), Margin = new Thickness(0,0,8,0) };
        export.Click += (_, _) =>
        {
            if (currentReport is null || !IsDisplayingPage()) return;
            var language = LocalizedPresentation.Language;
            var reportText = RuntimeDiagnosticsExport.Create(currentReport, language);
            var previewText = new TextBox { Text = reportText, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 260,
                MaxHeight = 430, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            LocalizedPresentation.SetPreserveOriginal(previewText, true);
            var previewBody = new StackPanel();
            previewBody.Children.Add(previewText);
            var save = new Button { Content = language.Lookup("Save diagnostic report"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,8,0,0) };
            var actions = new WrapPanel();
            actions.Children.Add(save);
            var copy = new Button { Content = language.Lookup("Copy redacted report"), Margin = new Thickness(8,8,0,0) };
            actions.Children.Add(copy);
            previewBody.Children.Add(actions);
            var copyStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,0) };
            previewBody.Children.Add(copyStatus);
            var preview = CreateInfoDialog(language.Lookup(RuntimeDiagnosticsExport.Review), previewBody, 680, 650, this);
            copy.Click += (_, _) =>
            {
                try { Clipboard.SetText(reportText); copyStatus.Text = language.Lookup("Redacted report copied."); }
                catch (System.Runtime.InteropServices.ExternalException) { copyStatus.Text = language.Lookup("Could not copy the report. Try again."); }
            };
            save.Click += (_, _) =>
            {
                var picker = new Microsoft.Win32.SaveFileDialog { FileName = "RenoDX-Diagnostics.txt", DefaultExt = ".txt", Filter = language.Lookup("Text file (*.txt)") + "|*.txt", OverwritePrompt = true,
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
                if (ShowNativeDialog(picker, preview) != true) return;
                try { File.WriteAllText(picker.FileName, reportText); preview.Close(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { ShowThemeDialog("Runtime diagnostics", language.Lookup("The diagnostic report could not be saved."), true); }
            };
            preview.ShowDialog();
        };
        footer.Children.Add(export);
        footer.Children.Add(refresh);
        var actionsSurface = PageSurface(footer, new Thickness(8, 0, 8, 8));
        actionsSurface.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(actionsSurface, 2);
        grid.Children.Add(actionsSurface);
        var panel = new RuntimeDiagnosticsPanel((title, text) => ShowComponentDetails(title, text, this),()=>{
            if(!IsDisplayingPage()||AnyFileOperationBusy||streamlineBusy||intelSdkBusy)return;
            manualDllMode=false;
            if(activeSetupWizard is not null) {
                ShowActiveSetupWizard(selectIntel:true);
                return;
            }
            setupWizardOpenIntel=true;
            SetupWizard_Click(this,new RoutedEventArgs());
        });
        panel.AttachViewport(scroll, body);
        navigationDiagnosticsPanel = panel;
        LocalizedPresentation.SetPreserveOriginal(panel.ExpertButton, true);
        panel.ExpertButton.SetBinding(ContentControl.ContentProperty, new Binding("MfgStrings[VerifiedProfileInspector]") { Source = this });
        panel.ExpertButton.Click += (_, _) => NvidiaInstallPreview_Click(this, new RoutedEventArgs());
        bool IsDisplayingPage() => DiagnosticsPage.Visibility == Visibility.Visible &&
            ReferenceEquals(DiagnosticsPage.Content, grid) && IsToolTarget(root, exe);

        async Task Load()
        {
            Dispatcher.VerifyAccess();
            if (AnyFileOperationBusy || !IsDisplayingPage()) return;
            CancelDiagnostics();
            using var request = new CancellationTokenSource();
            diagnosticsRequest = request;
            refresh.IsEnabled = export.IsEnabled = false;
            currentReport = null;
            body.Children.Clear();
            body.Children.Add(ToolText("Reading bounded log snapshots and current file inventory…"));

            RuntimeDiagnosticReport? report = null;
            string? error = null;
            // Creating the service can read GamesCombo. Only its WPF-free API runs on the worker.
            var backups = CreateBackupService(root);
            try
            {
                report = await Task.Run(() => CollectDiagnosticsAsync(root, exe, backups, request.Token), request.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) { error = ex.Message; }

            await Dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(diagnosticsRequest, request) || !IsDisplayingPage()) return;
                diagnosticsRequest = null;
                refresh.IsEnabled = true;
                body.Children.Clear();
                if (report is not null)
                {
                    var target = ToolText(exe);
                    LocalizedPresentation.SetPreserveOriginal(target, true);
                    body.Children.Add(target);
                    panel.Render(report);
                    body.Children.Add(panel);
                    currentReport = report;
                    export.IsEnabled = true;
                }
                else
                {
                    body.Children.Add(ToolText("Could not load runtime diagnostics. Refresh evidence to retry."));
                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        var details = ToolText(error);
                        LocalizedPresentation.SetPreserveOriginal(details, true);
                        body.Children.Add(new Expander { Header = "Technical Details", Content = details });
                    }
                }
                LocalizedPresentation.RefreshGeneratedItems(body);
            }).Task.ConfigureAwait(false);
        }

        refresh.Click += async (_, _) => await Load();
        resumeDiagnostics = () =>
        {
            if (currentReport is null && diagnosticsRequest is null) _ = Load();
        };
        return grid;
    }

    internal static RuntimeDiagnosticMessage DiagnosticTransactionChange(BackupRestoreFilePreview file)
    {
        var name = Path.GetFileName(file.RelativeTargetPath);
        return RecoveryDescription.IsConfig(file.RelativeTargetPath)
            ? new(RuntimeMessageSeverity.Information, "This configuration changed after the recorded save. Restore may be blocked.", name, file.Message)
            : new(RuntimeMessageSeverity.Warning, "A file differs from its verified installation transaction.", name, file.Message);
    }

    private static async Task<RuntimeDiagnosticReport> CollectDiagnosticsAsync(
        string root, string exe, BackupRestoreService backups, CancellationToken token)
    {
        DateTimeOffset? installed = null;
        var verified = false;
        var configurationVerified = false;
        RuntimeDiskComponent[] verifiedBackups = [];
        RuntimeDiagnosticMessage[] transactionMessages = [];
        try
        {
            token.ThrowIfCancellationRequested();
            var transactions = backups.ListTransactions(root);
            verifiedBackups = RuntimeDiagnosticsService.BackupInventory(transactions);
            var latest = transactions.Where(t => t.Status == "Completed" && t.ManifestVerified)
                .OrderByDescending(t => t.CreatedUtc).FirstOrDefault();
            if (latest is not null)
            {
                installed = latest.CreatedUtc;
                transactionMessages = latest.Files.Where(f => f.CurrentStatus == "Changed since transaction")
                    .Select(DiagnosticTransactionChange)
                    .ToArray();
                var matches = latest.Files.Count > 0 && latest.Files.All(f => f.CurrentStatus == "Matches installed SHA-256");
                verified = matches && latest.Files.Any(f => f.RelativeTargetPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
                configurationVerified = matches && latest.Files.Any(f => Path.GetFileName(f.RelativeTargetPath) is "ReShade.ini" or "MFGAdaUnlock.ini");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { }

        var report = await new RuntimeDiagnosticsService().InspectAsync(exe, root, installed, verified, token,
            configurationHashesVerified: configurationVerified).ConfigureAwait(false);
        return report with
        {
            DiskComponents = [.. report.DiskComponents ?? [], .. verifiedBackups],
            Messages = [.. report.Messages, .. transactionMessages]
        };
    }
}
