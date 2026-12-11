using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using RenoDXMfgUnlocker;

internal static class PrivateRc2Checks
{
    private static string Source => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../RenoDXMfgUnlocker"));

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("private rc2 navigation retains bounded context and rejects blocked moves", Navigation);
        yield return ("private rc2 library favorites persist in order and follow unambiguous Steam moves", Favorites);
        yield return ("private rc2 component summary separates disk findings versions and package evidence", Components);
        yield return ("private rc2 release tag display handles aliases without broadening source and Hosted gates", Releases);
        yield return ("private rc2 feedback uses official browser links and an empty localized issue template", Feedback);
        yield return ("v170 RC offline guide routes through shell history and has eight localizations", Guide);
    }

    private sealed record Place(string Page, string? Root = null, int Scroll = 0);

    private static void Guide()
    {
        var xaml = XDocument.Load(Path.Combine(Source, "MainWindow.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Named(string name) => xaml.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
        var guide = Named("GuidePage");
        var navigation = Named("ShellGuideButton");
        Check(guide.Name.LocalName == "ScrollViewer" && !guide.Descendants().Any(e => e.Name.LocalName.Contains("WebView") || e.Name.LocalName == "WebBrowser"),
            "The guide is not an offline scrollable page");
        Check((string?)navigation.ElementsAfterSelf().First().Attribute(x + "Name") == "ShellCommunityButton" &&
            xaml.Descendants().Count(e => (string?)e.Attribute("Click") == "HomeHelp_Click") == 2, "Guide entry points diverged");
        var main = File.ReadAllText(Path.Combine(Source, "MainWindow.xaml.cs"));
        var shell = File.ReadAllText(Path.Combine(Source, "MainWindow.Shell.cs"));
        Check(main.Contains("HomeHelp_Click(object sender, RoutedEventArgs e) => SetPage(AppPage.Guide)") &&
            main.Contains("AppPage.Guide => GuidePage") && shell.Contains("AppPage.Guide => ShellGuideButton"), "Guide bypassed shell navigation");
        Check(main.Contains("https://github.com/mavismmg/MFGAdaUnlock-RenoDx/blob/main/docs/add-frame-generation.md") &&
            guide.Descendants().Any(e => (string?)e.Attribute("Click") == "SourceRepository_Click"), "Missing official references");
        var localizer = new UiLocalization();
        foreach (var culture in UiLocalization.Cultures)
            foreach (var entry in guide.Descendants().Attributes().Where(a => a.Name.LocalName is "Text" or "Content"))
                Check(localizer.GetCatalog(culture).ContainsKey(entry.Value), "Unlocalized guide entry: " + culture + " / " + entry.Value);
        var history = new PageHistory<Place>((a, b) => a.Page == b.Page);
        history.Visit(new("Home")); history.Visit(new("Guide"));
        Check(history.Move(-1, _ => true, p => p.Page == "Home") && history.Move(1, _ => true, p => p.Page == "Guide"), "Guide history did not round-trip");
    }

    private static void Navigation()
    {
        var history = new PageHistory<Place>((a, b) => a.Page == b.Page);
        Place? selected = null;
        bool Apply(Place p) { selected = p; return true; }
        bool Available(Place _) => true;
        history.Visit(new("Library"));
        Check(!history.CanMove(-1, Available) && !history.CanMove(1, Available), "Initial history has an enabled arrow");
        history.Update(new("Library", Scroll: 450));
        history.Visit(new("Home", "previous-game"));
        history.Update(new("Home", "game-a"));
        history.Visit(new("Diagnostics", "game-a"));
        history.Visit(new("Diagnostics", "game-a", 120));
        Check(!history.Move(-1, Available, _ => false), "A dirty editor consumed history");
        Check(history.Move(-1, Available, Apply) && selected is { Page: "Home", Root: "game-a" }, "Wrong details context");
        Check(history.Move(-1, Available, Apply) && selected is { Page: "Library", Scroll: 450 }, "Library scroll lost");
        Check(!history.CanMove(-1, Available) && history.Move(1, Available, Apply), "Back/Forward boundary is wrong");
        history.Update(new("Home", "game-a", 33));
        Check(history.Move(1, Available, Apply) && selected is { Page: "Diagnostics", Scroll: 120 },
            "An in-page context change erased Forward");
        Check(history.Move(-1, Available, Apply) && selected is { Page: "Home", Scroll: 33 },
            "History restored an obsolete in-page state");
        history.Visit(new("Settings", "game-b"));
        Check(!history.CanMove(1, Available), "Forward branch survived a new visit");
        Check(history.Move(-1, p => p.Root != "game-a", Apply) && selected is { Page: "Library" }, "Removed game was not skipped");
        var bounded = new PageHistory<Place>((a,b)=>a.Page==b.Page);
        for (var i = 0; i < 80; i++) bounded.Visit(new(i.ToString()));
        for (var i = 0; i < 47; i++) Check(bounded.Move(-1, Available, Apply), "A retained entry was lost");
        Check(!bounded.CanMove(-1, Available) && selected is { Page: "32" }, "History grew past its limit");

        var ui = File.ReadAllText(Path.Combine(Source,"MainWindow.PageHistory.cs"));
        Check(ui.Contains("Key.Left, ModifierKeys.Alt") && ui.Contains("Key.Right, ModifierKeys.Alt") &&
            ui.Contains("Any(row => row.HasPendingValue)") && ui.Contains("GameLibrary.ValidExecutable") &&
            ui.Contains("Same(NavigationLocation a, NavigationLocation b) => a.Page == b.Page"),
            "History integration lost a guard, shortcut or page-only identity");
    }

    private static void Favorites()
    {
        var presentation = File.ReadAllText(Path.Combine(Source, "MainWindow.GameLibrary.Presentation.cs"));
        Check(presentation.Contains("var favorite = BuildLibraryFavoriteButton(game);") &&
            presentation.Contains("heading.Children.Add(favorite);") &&
            presentation.Contains("gameLibrary.SetFavorite(game.Root, !current.Favorite)"),
            "The card no longer exposes the persisted favorite action directly");
        var root = Directory.CreateTempSubdirectory("RenoDX-favorites-");
        try
        {
            var library = new GameLibrary(root.FullName);
            var old = new LibraryGame(Path.Combine(root.FullName,"old-steam"), "Same name", "90001");
            var other = new LibraryGame(Path.Combine(root.FullName,"manual"), "Same name");
            library.Upsert(old);
            library.Upsert(other);
            library.SetFavorite(old.Root,true);
            library = new GameLibrary(root.FullName);
            Check(library.Find(old.Root)?.Favorite == true && library.Find(other.Root)?.Favorite == false, "Favorite persistence or identity is wrong");
            var ordered = GameLibrary.FavoritesFirst(new[] { other, new LibraryGame("unused", "First"), library.Find(old.Root)! }, game => game).ToArray();
            Check(ordered[0].Root == old.Root && ordered[1] == other, "Secondary sort was lost");
            var moved = old with { Root = Path.Combine(root.FullName,"new-steam") };
            library.MergeSteam([moved]);
            library.MergeSteam([moved]);
            Check(library.Find(moved.Root)?.Favorite == true && library.Find(old.Root)?.Favorite == false &&
                library.Entries.Count(entry => entry.Favorite) == 1, "Steam move created duplicate favorites");
            library.SetFavorite(moved.Root,false);
            Check(new GameLibrary(root.FullName).Find(moved.Root)?.Favorite == false, "Unfavorite was not saved");
            library.SetFavorite(moved.Root,true);
            library.Remove(moved);
            Check(new GameLibrary(root.FullName).Find(moved.Root) is { Hidden: true, Favorite: false }, "Removal kept a hidden favorite");
        }
        finally { root.Delete(true); }
    }

    private static void Components()
    {
        var root = Path.Combine(Path.GetTempPath(), "rc2-component-fixture");
        var target = Path.Combine(root, "game.exe");
        var addon = new AddonTargetEvidence(root, target, true, "1.12.1", new string('A',64));
        var intel = IntelRuntimeService.Assets.First();
        FileObservation File(string name, string location, string version, string? hash) =>
            new(Path.Combine(root,location,name), Path.Combine(location,name),name,version,"Amd64",null,hash,
                ProvenanceState.LocallyObserved,"NotChecked",ObservedFileRole.RuntimeCandidate,
                RuntimeActivity.NotObserved,LoaderPriority.Unknown,null,"Observed");
        var inventory = new GameFileInventory(new("fixture",root,target,null,null), DateTimeOffset.UtcNow,
            [File(intel.Name,"","1.3.1.78",intel.Sha256), File(intel.Name,"plugins","Unknown",null),
             File("sl.common.dll","MFGUnlock-Streamline","2.14.16.0",null)], [], false);
        var report = new GameHealthReport(target, ReShadeGraphicsApi.Direct3D12, DateTimeOffset.UtcNow, true,true,"1.12.1","","",
            [new(HealthArea.Intel,HealthState.Verified,intel.Name,intel.Version),
             new(HealthArea.Intel,HealthState.Missing,"libxess.dll"),
             new(HealthArea.Intel,HealthState.Attention,"This Intel file differs from the pinned package.","libxell.dll · 9.0.0.0"),
             new(HealthArea.Nvidia,HealthState.Unavailable,"This check could not read the required evidence.")])
            { AddonEvidence = addon, Inventory = inventory };
        var rows = LibraryComponentSummary.Describe(report);
        Check(rows.Count(row => row.Name == intel.Name) == 2 &&
            rows.Count(row => row.State == "Matches a verified package") == 1 &&
            rows.Any(row => row.Location.StartsWith("plugins") && row.Version == "" && row.State == "Found"),
            "A duplicate inherited package status or lost its unknown version");
        Check(rows.Any(row => row.Location.Contains("MFGUnlock-Streamline")) &&
            rows.Any(row => row.Detail == "The component scan is incomplete.") &&
            rows.Any(row => row.Name == "libxell.dll" && row.State == "Differs from the reference" && row.Version == "9.0.0.0") &&
            rows.Any(row => row.Name == "libxess.dll" && row.State == "Not found in the checked folder"),
            "Scoped file states were conflated");
        Check(rows.Count(row => row.State == "Could not verify") == 2 &&
            rows.All(row => row.Name != "nvngx_dlssnr.dll" && !row.State.Contains("Active")), "Claimed activity or an optional NR dependency");
        Check(rows.Single(row => row.State == "Differs from the reference").Section == LibraryComponentSection.Review &&
            rows.All(row => row.State != "Could not verify" || row.Section == LibraryComponentSection.Review) &&
            rows.Single(row => row.Name == "libxess.dll").Section == LibraryComponentSection.Missing &&
            rows.Where(row => row.Name == intel.Name).All(row => row.Section == LibraryComponentSection.Files),
            "Optional absences and warnings were not kept separate from observed files");

        var noAddon = report with { AddonFound = false, AddonEvidence = null, Inventory = null, AddonVersion = "",
            Findings = [new(HealthArea.Addon, HealthState.Missing, "MFG Unlock beside the selected executable"),
                new(HealthArea.Intel, HealthState.Missing, "libxess.dll"),
                new(HealthArea.Intel, HealthState.Missing, "libxess_fg.dll"),
                new(HealthArea.Intel, HealthState.Missing, "libxell.dll"),
                new(HealthArea.ReShade, HealthState.Missing, "ReShade files and proxy evidence")] };
        var missing = LibraryComponentSummary.Describe(noAddon);
        Check(missing.All(row => row.Section == LibraryComponentSection.Missing &&
            row.State == "Not found in the checked folder") &&
            missing.Select(row => LibraryComponentSummary.IntelPurpose(row.Name)).OfType<string>()
                .SequenceEqual(new[] { "Intel XeSS", "Intel XeMFG", "Intel XeLL" }),
            "An absent optional file implied a fault or conflated Intel runtimes");
        var concerns = LibraryComponentSummary.Describe(noAddon with { Findings =
            [.. Enumerable.Range(1, 6).Select(i => new HealthFinding(HealthArea.Settings, HealthState.Attention,
                "A saved setting has an unmet prerequisite.", $"Setting{i}")),
             new(HealthArea.ReShade, HealthState.Attention, "A proxy needs review before using ReShade Setup.", "dxgi.dll"),
             new(HealthArea.ReShade, HealthState.Attention, "A proxy needs review before using ReShade Setup.", "d3d12.dll"),
             new(HealthArea.Nvidia, HealthState.Attention, "Multiple runtime copies were found. The loaded copy is unknown."),
             new(HealthArea.Recovery, HealthState.Conflict, "A recovery transaction has a restore conflict.")] });
        Check(concerns.Any(row => row.State == "Conflict" && row.Detail == "A recovery transaction has a restore conflict.") &&
            concerns.Any(row => row.Detail == "Multiple runtime copies were found. The loaded copy is unknown.") &&
            concerns.Count(row => row.Detail == "A proxy needs review before using ReShade Setup.") == 2,
            "A critical finding or distinct proxy was lost in the compact presentation");
        ComponentDialogPresentation(noAddon);
    }

    private static void ComponentDialogPresentation(GameHealthReport report)
    {
        var library = File.ReadAllText(Path.Combine(Source, "MainWindow.GameLibrary.Presentation.cs"));
        var dialog = File.ReadAllText(Path.Combine(Source, "MainWindow.GameLibrary.Components.cs"));
        var afterConfirmation = dialog.IndexOf("if (dialog.ShowDialog() != true) return;", StringComparison.Ordinal);
        Check(library.Contains("() => ShowLibraryComponentStatus(game.Root)") &&
            !library.Contains("BuildLibraryComponentSummary") && !library.Contains("libraryComponentRoot") &&
            afterConfirmation >= 0 && afterConfirmation < dialog.IndexOf("ManageLibraryGame(target, HealthArea.Addon);", StringComparison.Ordinal) &&
            dialog.Contains("!SamePath(target.Executable, game.Executable) || target.Api != game.Api") &&
            dialog.Contains("Any(row => row.HasPendingValue)") && !dialog.Contains("SetPage(") && !dialog.Contains("RefreshLibrary("),
            "The dialog changed library layout or targeted diagnostics before explicit confirmation");

        WpfCheckHost.Run(() =>
        {
            var window = WpfCheckHost.CreateWindow();
            try
            {
                var build = typeof(MainWindow).GetMethod("BuildLibraryComponentStatus", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var executable = report.Executable ?? throw new InvalidOperationException("The fixture must have a target");
                var root = Path.GetDirectoryName(executable)!;
                var game = new LibraryGame(root, "Dialog game") { Executable = executable, Health = report };
                StackPanel Body(LibraryGame entry, LibraryCheckState state) => (StackPanel)build.Invoke(window, [entry, state])!;
                var body = Body(game, LibraryCheckState.Checked);
                var text = body.Children.OfType<TextBlock>().Select(block => block.Text).ToArray();
                var language = LocalizedPresentation.Language;
                Check(text[0] == game.Name && text[1].EndsWith(Path.GetFileName(executable), StringComparison.Ordinal) &&
                    text.Any(line => line == language.Lookup("A file not found may be optional. Disk findings do not confirm runtime loading or compatibility.")),
                    "The summary lost its game, selected EXE or disk-only scope");
                var missing = body.Children.OfType<Expander>().Single();
                Check(!missing.IsExpanded && ((TextBlock)missing.Header).Text.StartsWith(language.Lookup("Components not found")),
                    "Optional absences are no longer in a separate, neutral section");
                foreach (var state in new[] { LibraryCheckState.OutOfDate, LibraryCheckState.Unavailable, LibraryCheckState.NotChecked })
                    Check(Body(game, state).Children.OfType<Expander>().Count() == 0,
                        "A non-current report exposed current-looking disk findings");
                Check(Body(game with { Health = null }, LibraryCheckState.NotChecked).Children.OfType<Expander>().Count() == 0,
                    "An unscanned game exposed disk findings");
            }
            finally { window.Close(); }
        });
    }

    private static void Releases()
    {
        Check(MfgSettingsCapabilityCatalog.TryOfficialReleaseVersion("v1.13.0",out var a) &&
            MfgSettingsCapabilityCatalog.TryOfficialReleaseVersion("1.13.0.0",out var b) && a == b, "Aliases do not compare equally");
        Check(MfgSettingsCapabilityCatalog.TryOfficialReleaseVersion("v1.13.0.2",out var newer) &&
            GameHealthService.CopiesUpdateAvailable(["renodx-mfgunlock.addon64"],"1.13.0.1",newer) &&
            !GameHealthService.CopiesUpdateAvailable(["renodx-mfgunlock.addon64"],"1.13.0.3",newer),
            "Four-part comparison ignored revision");
        foreach (var tag in new[] {"1.13.0-beta","v01.13.0","1.13"," v1.13.0","1,13,0","vv1.13.0","v1.13.0.0.0"})
            Check(!MfgSettingsCapabilityCatalog.TryOfficialReleaseVersion(tag,out _), "Accepted ambiguous or malformed tag " + tag);
        Check(MfgUpstreamReleaseNotice.HasUnreviewedRelease("v1.13.0", "1.12.1") &&
            !MfgUpstreamReleaseNotice.HasUnreviewedRelease("v1.13.0", "1.13.0.0") &&
            !MfgSettingsCapabilityCatalog.TryStableVersion("v1.13.0",out _) &&
            !HostedStreamlineInstaller.ReviewedAddon("1.13.0",null), "A comparison alias became an authority");
    }

    private static void Feedback()
    {
        var language = new UiLocalization();
        var origin = new Uri(FeedbackLinks.Discussions);
        Check(origin.Host == "github.com" && origin.AbsolutePath == "/ExiZz1/RenoDX-MFG-Unlocker/discussions" &&
            origin.Query == "", "Discussion opens the wrong destination");
        var xaml = XDocument.Load(Path.Combine(Source,"MainWindow.xaml"));
        Check(xaml.Descendants().Count(e => e.Attribute("Click")?.Value == "FeedbackDiscussion_Click" && e.Attribute("Content")?.Value == "Leave feedback") == 1 &&
            xaml.Descendants().Count(e => e.Attribute("Click")?.Value == "FeedbackIssue_Click" && e.Attribute("Content")?.Value == "Report a problem") == 1,
            "Feedback card does not expose both actions");
        var shell = File.ReadAllText(Path.Combine(Source,"MainWindow.Shell.cs"));
        Check(shell.Contains("OpenExternalLink(FeedbackLinks.Discussions)") &&
            shell.Contains("OpenExternalLink(FeedbackLinks.BugReport(LocalizedPresentation.Language))"),
            "Feedback actions bypass the existing browser launcher");
        foreach (var culture in UiLocalization.Cultures)
        {
            language.SetCulture(culture,false);
            var url = FeedbackLinks.BugReport(language);
            var issue = new Uri(url);
            Check(EvidenceLinkPolicy.TryGetHttpUri(url,out _) && issue.Host == "github.com" &&
                issue.AbsolutePath == "/ExiZz1/RenoDX-MFG-Unlocker/issues/new", "Issue URL rejected or points elsewhere");
            var parameters = issue.Query[1..].Split('&');
            var body = Uri.UnescapeDataString(parameters[1]["body=".Length..]);
            Check(parameters is [_, _] && parameters[0].StartsWith("title=") && parameters[1].StartsWith("body=") &&
                body.Contains(language.Lookup("Steps to reproduce")) && body.Contains(language.Lookup("Optional redacted diagnostic report")) &&
                !body.Contains("C:\\") && body.Split('\n').Count(line => line.StartsWith("### ")) == 6 &&
                body.Split('\n').Count(line => line.Length > 0) == 7, "Issue template includes unexpected data");
            foreach(var key in new[] {"Back","Forward","Feedback","Leave feedback","Report a problem","Favorites only",
                         "Add game to favorites","Remove game from favorites","Component status","Not found in the checked folder",
                         "Could not verify","Matches a verified package","Differs from the reference","Version could not be determined",
                         "Minimize window","Close window","Components not found",
                         "A file not found may be optional. Disk findings do not confirm runtime loading or compatibility."})
                Check(language.GetCatalog(culture).ContainsKey(key), "Missing locale " + culture + " " + key);
        }
        Check(language.ValidateCatalogs().Count == 0, "Catalog integrity check failed");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
