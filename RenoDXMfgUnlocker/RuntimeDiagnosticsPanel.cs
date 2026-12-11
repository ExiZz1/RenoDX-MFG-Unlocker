using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
namespace RenoDXMfgUnlocker;

/// <summary>Display grouping only; the diagnostic service remains the authority for activity/session judgments.</summary>
internal sealed class RuntimeDiagnosticsPanel(Action<string,string>? details=null,Action? intelSetup=null) : StackPanel
{
    private RuntimeDiagnosticReport? report;
    private string section="Overview",search="";
    internal string Section => section;

    internal void SelectSection(string value)
    {
        if (section == value) return;
        section = value;
        Render();
    }
    private Grid? logArea;
    private ScrollViewer? viewport;
    private FrameworkElement? viewportContent;

    internal void AttachViewport(ScrollViewer scroll, FrameworkElement content)
    {
        viewport = scroll;
        viewportContent = content;
        scroll.ScrollChanged += (_, _) => SizeLogArea();
    }

    private void SizeLogArea()
    {
        if (logArea is null || viewport is null || viewportContent is null ||
            viewport.ViewportHeight <= 0 || !viewportContent.IsAncestorOf(logArea)) return;
        var top = logArea.TranslatePoint(new Point(), viewportContent).Y;
        var height = Math.Max(210, viewport.ViewportHeight - top - 1);
        if (Math.Abs(logArea.Height - height) >= 1) logArea.Height = height;
    }
    internal Button ExpertButton {get;}=new(){Content="Verified Profile Inspector",Padding=new Thickness(12,8,12,8),HorizontalAlignment=HorizontalAlignment.Left};
    internal void Render(RuntimeDiagnosticReport value){report=value;Render();}
    internal static string Category(string text)=>text.StartsWith("Runtime detected on disk:",StringComparison.Ordinal)?"Files on disk":text.StartsWith("DLL installed:",StringComparison.Ordinal)?"Installation evidence":(text.StartsWith("Runtime loaded:",StringComparison.Ordinal)||text.StartsWith("Loaded modules:",StringComparison.Ordinal))?"Loaded modules":text.StartsWith("NVIDIA Dynamic MFG:",StringComparison.Ordinal)?"NVIDIA Dynamic MFG":text.StartsWith("Intel XeMFG:",StringComparison.Ordinal)?"Intel XeMFG":text.StartsWith("XMX:",StringComparison.Ordinal)?"XMX":text.StartsWith("Generation configuration:",StringComparison.Ordinal)?"Generation configuration":"Restart evidence";
    private static TextBlock Label(string text,int size=12)=>SetupWizardView.Label(text,size);
    private void Card(string title,string content,string? full=null)
    {
        var body=new StackPanel();var heading=Label(title,13);heading.FontWeight=FontWeights.SemiBold;heading.Foreground=SetupWizardView.Brush("#CDB4EF");body.Children.Add(heading);body.Children.Add(Label(content));
        if(full is not null&&details is not null){var button=new Button {Content="Details",Padding=new Thickness(10,6,10,6),HorizontalAlignment=HorizontalAlignment.Left};button.Click+=(_,_)=>details(title,full);body.Children.Add(button);}var card=SetupWizardView.Card(body,12);card.Margin=new Thickness(0,5,0,4);Children.Add(card);
    }
    private void Render()
    {
        if(ExpertButton.Parent is ContentControl parent)parent.Content=null;
        logArea = null;
        Children.Clear();var tabs=new WrapPanel();foreach(var name in new[]{"Overview","Installed Components","Session / Loaded Modules","Logs","Diagnostic messages"}){var button=new Button {Content=name, Margin=new Thickness(0,0,6,6),
                BorderBrush=SetupWizardView.Brush(name==section?"#A78BFA":"#00000000")};
            button.SetResourceReference(StyleProperty,"MfgSectionTab");
            button.Click+=(_,_)=>SelectSection(name);tabs.Children.Add(button);}Children.Add(tabs);
        if(report is null)return;
        if(section=="Overview"){
            var group=new UniformGrid {Columns=2};
            group.SizeChanged += (_, args) =>
            {
                if (args.WidthChanged) group.Columns = args.NewSize.Width >= 870 ? 3 : args.NewSize.Width >= 470 ? 2 : 1;
            };
            foreach(var status in report.Statuses){var body=new StackPanel();var title=Label(Category(status),13);title.Foreground=SetupWizardView.Brush("#CDB4EF");title.FontWeight=FontWeights.SemiBold;body.Children.Add(title);body.Children.Add(Label(status));var card=SetupWizardView.Card(body,12);card.Margin=new Thickness(0,4,8,4);group.Children.Add(card);}Children.Add(group);
            if (report.Statuses.Count == 0) Children.Add(Label("No diagnostics evidence was collected."));
            Children.Add(Label("Present on disk, installed files, loaded modules and active frame generation are separate evidence levels."));
            if(report.Logs is {Count:>0})Children.Add(Label("Latest log write · "+report.Logs.Max(l=>l.LastWriteUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz")));
            Children.Add(Label(RuntimeDiagnosticsService.LogLimits));
            var leading = report.Messages.OrderByDescending(message => message.Severity).FirstOrDefault();
            if (leading is not null) MessageCard(leading);
            Children.Add(new Expander {Header="Technical Details",Content=ExpertButton,Margin=new Thickness(0,12,0,0)});
        }else if(section=="Installed Components"){
            if(report.Inventory is {} inventory){
                var components=inventory with {Files=inventory.Files.Where(f=>RuntimeDiagnosticsService.IsComponentFile(f.Path)).ToArray()};
                foreach(var copy in PrelaunchInventoryPresentation.Copies(components,LocalizedPresentation.Language))Card(copy.Title,copy.Summary,copy.Details);
                LocalizedPresentation.RefreshGeneratedItems(this);return;
            }
            var disk=report.Evidence.Where(e=>e.StartsWith("Disk · ",StringComparison.Ordinal)).ToArray();
            foreach(var line in disk){var lines=line.Split('\n');var fields=lines[0].Split(" · ");var name=fields.Length>1?fields[1]:"Unknown";var version=TechnicalVersionDisplay.Format(fields.Length>2?fields[2]:"Unknown version");var location=lines.Length>1?SetupWizardView.ShortTarget(lines[1]):"Unknown";Card(name,version+" · "+location+"\nPresent on disk",RuntimeDiagnosticVersionDisplay.Evidence(line));}
            if(disk.Length==0)Children.Add(Label("No component inventory in this snapshot."));
        }else if(section=="Session / Loaded Modules"){
            var context="Unconfirmed evidence";var provenance="";
            foreach(var line in report.SessionEvidence??report.Evidence.Where(e=>!e.StartsWith("Disk · ",StringComparison.Ordinal)).ToArray()){
                if(line.StartsWith("Current process session matched",StringComparison.Ordinal)||line.StartsWith("Current process module observed",StringComparison.Ordinal)){context="Confirmed current session";provenance=line;}
                else if(line.StartsWith("Previous / unverified session",StringComparison.Ordinal)||line.StartsWith("ReShade recorded session",StringComparison.Ordinal)||line.StartsWith("Standalone log found.",StringComparison.Ordinal)){context="Historical / unconfirmed session";provenance=line;}
                Card(context,RuntimeDiagnosticVersionDisplay.Evidence(line.Split('\n')[0]),RuntimeDiagnosticVersionDisplay.Evidence(provenance+"\n\n"+line));
            }
        }else if(section=="Diagnostic messages"){
            if(report.Messages.Count==0)Children.Add(Label("No diagnostic messages in this snapshot."));
            foreach(var message in report.Messages.OrderByDescending(message => message.Severity)) MessageCard(message);
        }else RenderLogs();
        LocalizedPresentation.RefreshGeneratedItems(this);
    }
    private void MessageCard(RuntimeDiagnosticMessage message)
    {
        var (icon, color) = message.Severity switch
        {
            RuntimeMessageSeverity.Error => ("error", "#F2A0A8"),
            RuntimeMessageSeverity.Warning => ("alert", "#F0C681"),
            _ => ("info", "#BBA9DA")
        };
        var body = new StackPanel();
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(Outline(icon, color));
        var severity = Label(message.Severity.ToString(), 13);
        severity.Foreground = SetupWizardView.Brush(color);
        severity.FontWeight = FontWeights.SemiBold;
        heading.Children.Add(severity);
        body.Children.Add(heading);
        if (message.Component is { } component)
        {
            var name = Label(component);
            name.FontWeight = FontWeights.SemiBold;
            body.Children.Add(name);
        }
        if(message.IntelSetupRelevant && !message.CurrentSession)
            body.Children.Add(Label("Historical / unconfirmed session",11));
        body.Children.Add(Label(message.Summary));
        if(message.SourceLog is { } log && message.RecordedUtc is { } timestamp) {
            var language=LocalizedPresentation.Language;
            var context=Label(log+" · "+timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz")+
                (message.CurrentSession?" · "+language.Lookup("Confirmed current session"):""),11);
            LocalizedPresentation.SetPreserveOriginal(context,true);
            body.Children.Add(context);
        }
        if(message.IntelSetupRelevant && intelSetup is not null) {
            var setup=new Button { Content="Review Intel runtime installation",Padding=new Thickness(10,6,10,6),HorizontalAlignment=HorizontalAlignment.Left };
            setup.Click+=(_,_)=>intelSetup();
            body.Children.Add(setup);
        }
        if (message.Details is { } detailsText && detailsText != message.Summary)
        {
            var technical = Label(detailsText);
            LocalizedPresentation.SetPreserveOriginal(technical, true);
            body.Children.Add(new Expander { Header = "Technical Details", Content = technical, Margin = new Thickness(0, 5, 0, 0) });
        }
        var card = SetupWizardView.Card(body, 12);
        card.Margin = new Thickness(0, 5, 0, 4);
        Children.Add(card);
    }

    private static System.Windows.Shapes.Path Outline(string icon, string color)
    {
        var shape = new System.Windows.Shapes.Path
        {
            Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
            Stroke = SetupWizardView.Brush(color), Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        shape.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "Icon_" + icon);
        return shape;
    }

    internal static FontFamily LogFont(IEnumerable<FontFamily> installed) =>
        new(new[] { "Cascadia Mono", "Consolas", "Courier New" }
            .FirstOrDefault(family => installed.Any(font => font.Source.Equals(family, StringComparison.OrdinalIgnoreCase))) ?? "Global Monospace");

    internal static (int Log, int Index)? FindLog(IReadOnlyList<RuntimeLogInput> logs, string query, int current, int offset)
    {
        if (query.Length == 0 || logs.Count == 0) return null;
        for (var step = 0; step <= logs.Count; step++)
        {
            var log = (current + step) % logs.Count;
            var index = logs[log].Text.IndexOf(query, step == 0 ? offset : 0, StringComparison.OrdinalIgnoreCase);
            if (index >= 0) return (log, index);
        }
        return null;
    }

    private void RenderLogs()
    {
        var logs = report!.Logs ?? [];
        if (logs.Count == 0)
        {
            Children.Add(Label("No readable bounded log snapshots are available."));
            return;
        }

        var area = new Grid { Height = 300 };
        logArea = area;
        for (var i = 0; i < 3; i++) area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        area.Loaded += (_, _) => SizeLogArea();
        Children.Add(area);

        const string hint = "Search the logs…";
        var query = new TextBox { Text = search, ToolTip = hint, Padding = new Thickness(30, 5, 8, 5) };
        AutomationProperties.SetName(query, LocalizedPresentation.Language.Lookup(hint));
        var field = new Grid();
        field.Children.Add(query);
        var icon = Outline("search", "#BBA9DA");
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(9, 0, 0, 0);
        field.Children.Add(icon);
        var placeholder = Label(hint);
        placeholder.Margin = new Thickness(30, 0, 8, 0);
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Foreground = SetupWizardView.Brush("#B6B0C1");
        placeholder.IsHitTestVisible = false;
        field.Children.Add(placeholder);

        var next = new Button { Content = "Find next", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(next, Dock.Right);
        var toolbar = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
        toolbar.Children.Add(next);
        toolbar.Children.Add(field);
        area.Children.Add(toolbar);

        var selection = new ComboBox
        {
            ItemsSource = logs.Select(log => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(log.Path)) == "_storage_"
                ? "_storage_ / " + System.IO.Path.GetFileName(log.Path) : System.IO.Path.GetFileName(log.Path)).ToArray(),
            SelectedIndex = 0, Visibility = logs.Count > 1 ? Visibility.Visible : Visibility.Collapsed
        };
        selection.SetResourceReference(StyleProperty,"MfgDarkComboBox");
        AutomationProperties.SetName(selection, LocalizedPresentation.Language.Lookup("Logs"));
        LocalizedPresentation.SetPreserveOriginal(selection, true);
        Grid.SetRow(selection, 1);
        area.Children.Add(selection);

        var result = Label("");
        var source = Label("");
        LocalizedPresentation.SetPreserveOriginal(source, true);
        var logMetadata = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };
        logMetadata.Children.Add(source);
        logMetadata.Children.Add(result);
        Grid.SetRow(logMetadata, 2);
        area.Children.Add(logMetadata);

        var text = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, IsInactiveSelectionHighlightEnabled = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = LogFont(Fonts.SystemFontFamilies)
        };
        LocalizedPresentation.SetPreserveOriginal(text, true);
        Grid.SetRow(text, 3);
        area.Children.Add(text);
        var offset = 0;
        var revision = 0;
        void Display()
        {
            var index = Math.Max(0, selection.SelectedIndex);
            var log = logs[index];
            var language = LocalizedPresentation.Language;
            source.Text = log.Path + " · " + log.LastWriteUtc.ToLocalTime().ToString("g", language.Culture);
            if (!ReferenceEquals(text.Text, log.Text)) text.Text = log.Text;
            offset = 0;
        }
        selection.SelectionChanged += (_, _) => { revision++; Display(); };
        Display();
        void UpdateQuery()
        {
            search = query.Text;
            offset = 0;
            revision++;
            result.Text = "";
            placeholder.Visibility = search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            next.IsEnabled = search.Length > 0;
        }
        query.TextChanged += (_, _) => UpdateQuery();
        UpdateQuery();

        var searching = false;
        async Task Search()
        {
            if (searching || search.Length == 0) return;
            var start = Math.Max(0, selection.SelectedIndex);
            var requested = search;
            var requestedOffset = offset;
            var snapshot = revision;
            searching = true;
            try
            {
                var match = await Task.Run(() => FindLog(logs, requested, start, requestedOffset));
                if (!ReferenceEquals(logArea, area) || snapshot != revision) return;
                if (match is not { } found)
                {
                    result.Text = LocalizedPresentation.Language.Lookup("No match found");
                    return;
                }
                selection.SelectedIndex = found.Log;
                text.Select(found.Index, requested.Length);
                var line = text.GetLineIndexFromCharacterIndex(found.Index);
                if (line >= 0) text.ScrollToLine(line);
                offset = found.Index + requested.Length;
                result.Text = "";
            }
            finally { searching = false; }
        }
        next.Click += async (_, _) => await Search();
        query.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await Search();
        };
    }
}
