using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private void ShowLibraryComponentStatus(string root)
    {
        var stored = VisibleLibraryGames().FirstOrDefault(game => SamePath(game.Root, root));
        if (stored is null) return;
        var game = WithCurrentLibraryTarget(stored);
        var state = LibraryState(game);
        var dialog = CreateInfoDialog("Component status", BuildLibraryComponentStatus(game, state), 640, 660,
            primaryAction: "Open diagnostics", primaryActionEnabled: GameLibrary.ValidExecutable(game.Root, game.Executable));
        if (dialog.ShowDialog() != true) return;

        var current = VisibleLibraryGames().FirstOrDefault(candidate => SamePath(candidate.Root, root));
        if (current is null) return;
        var target = WithCurrentLibraryTarget(current);
        if (!SamePath(target.Executable, game.Executable) || target.Api != game.Api ||
            !GameLibrary.ValidExecutable(target.Root, target.Executable))
        {
            ShowThemeDialog("Component status", "Check is out of date");
            return;
        }

        if (SamePath(selectedGameRoot, target.Root) && SamePath(selectedExe, target.Executable) && ReShadeApi == target.Api)
        {
            OpenDiagnosticsPage();
            return;
        }
        if (mfgSettingRows.Concat(xeMfgSettingRows).Any(row => row.HasPendingValue))
        {
            ShowThemeDialog("MFG Settings", "Save or discard pending settings before switching games.");
            return;
        }
        ManageLibraryGame(target, HealthArea.Addon);
    }

    private FrameworkElement BuildLibraryComponentStatus(LibraryGame game, LibraryCheckState state)
    {
        var panel = new StackPanel();
        var name = LibraryText(game.Name, 18, literal: true);
        name.FontWeight = FontWeights.SemiBold;
        panel.Children.Add(name);
        if (game.Executable is { } exe)
            AddCaption(LT("Selected EXE") + " · " + Path.GetRelativePath(game.Root, exe));
        if(game.Executable!=null&&diskHosts.TryGetValue(game.Executable,out var installed)){
            AddCaption(installed.Label);
            if(installed.Sdk.Length>0)AddCaption(LT("On disk")+" · "+installed.Sdk);
        }
        if (game.Health is { } checkedReport)
        {
            var time = checkedReport.ScannedUtc.ToLocalTime().ToString("g", LibraryLanguage.Culture);
            AddCaption(LibraryLanguage.Format("Checked on {0}", time));
        }
        if (state != LibraryCheckState.Checked || game.Health is not { } report)
        {
            panel.Children.Add(LibraryText(CheckLabel(state)));
            return panel;
        }

        var summary = new UniformGrid { Columns = 3, Margin = new Thickness(0, 7, 0, 0) };
        summary.Children.Add(ComponentCell("MFG Unlock", game, state, HealthArea.Addon, listMode: true));
        summary.Children.Add(ComponentCell("ReShade", game, state, HealthArea.ReShade, listMode: true));
        summary.Children.Add(ComponentCell("NVIDIA Streamline", game, state, HealthArea.Nvidia, listMode: true));
        panel.Children.Add(PageSurface(summary, new Thickness(10)));

        var groups = LibraryComponentSummary.Describe(report).Skip(1).ToLookup(row => row.Section);
        AddCaption(LT("A file not found may be optional. Disk findings do not confirm runtime loading or compatibility."));
        AddSection("Needs review", groups[LibraryComponentSection.Review].OrderByDescending(row => row.State == "Conflict"), highlight: true);
        AddSection("Files on disk", groups[LibraryComponentSection.Files], highlight: false);
        AddSection("Components not found", groups[LibraryComponentSection.Missing], highlight: false);
        if(report.Inventory is {} inv){
            var list=new Expander{Header=LT("Details")+" · DLL",Foreground=name.Foreground,Margin=new Thickness(0,10,0,0)};
            list.Expanded+=(_,_)=>list.Content??=LibraryText(string.Join("\n",inv.Files.Where(f=>f.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)).Select(f=>f.RelativePath)),12,literal:true);
            panel.Children.Add(list);
        }
        return panel;

        void AddCaption(string value)
        {
            var caption = LibraryText(value, 12, literal: true);
            caption.Margin = new Thickness(0, 4, 0, 4);
            caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            panel.Children.Add(caption);
        }

        void AddSection(string label, IEnumerable<LibraryComponentRow> entries, bool highlight)
        {
            var items = entries.ToArray();
            if (items.Length == 0) return;
            var header = LibraryText(LT(label) + " · " + items.Length.ToString(LibraryLanguage.Culture), 13, literal: true);
            header.FontWeight = FontWeights.SemiBold;
            if (highlight) header.Foreground = SetupWizardView.Brush("#F0C681");

            var content = new StackPanel { Margin = new Thickness(8, 2, 0, 2) };
            foreach (var row in items)
            {
                var heading = row.Name.Length > 0 ? row.Name : LT(row.Detail);
                var entry = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                var title = LibraryText(heading, 13, literal: true);
                title.FontWeight = FontWeights.SemiBold;
                entry.Children.Add(title);
                var info = new List<string>();
                if (LibraryComponentSummary.IntelPurpose(row.Name) is { } purpose) info.Add(LT(purpose));
                if (row.State.Length > 0) info.Add(LT(row.State));
                if (row.Version.Length > 0) info.Add(row.Version);
                else if (row.Section == LibraryComponentSection.Files) info.Add(LT("Version could not be determined"));
                if (info.Count > 0)
                {
                    var status = LibraryText(string.Join(" · ", info), 12, literal: true);
                    status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                    if (row.State == "Conflict") status.Foreground = SetupWizardView.Brush("#F2A0A8");
                    entry.Children.Add(status);
                }
                if (row.Location.Length > 0) entry.Children.Add(LibraryText(row.Location, 12, literal: true));
                if (row.Evidence.Length > 0) entry.Children.Add(LibraryText(row.Evidence, 12, literal: true));
                content.Children.Add(entry);
            }
            panel.Children.Add(new Expander { Header = header, Content = content, IsExpanded = highlight,
                Margin = new Thickness(0, 5, 0, 0) });
        }
    }
}
