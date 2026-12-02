using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RenoDXMfgUnlocker;

internal static class Dev157Checks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev157 Steam discovery excludes explicit services and retains games without EXEs", SteamDiscovery);
        yield return ("dev157 library separates missing targets, unchecked games and stale evidence", States);
        yield return ("dev157 installs and restores invalidate existing evidence without changing the launch target", Mutations);
        yield return ("dev157 reselecting a game does not replace its recorded API with temporary picker state", TargetPersistence);
        yield return ("dev157 library localizes initial menus and lays out cards across eight languages", Layout);
    }

    private static void Assert(bool passes, string message)
    {
        if (!passes) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "RenoDX-Dev157", Guid.NewGuid().ToString("N"));
        internal string SteamApps => Path.Combine(Root, "steamapps");
        internal string Data => Path.Combine(Root, "data");
        internal string Game => Path.Combine(Root, "Fixture");
        internal string Exe => Path.Combine(Game, "fixture.exe");
        internal Fixture()
        {
            Directory.CreateDirectory(SteamApps);
            Directory.CreateDirectory(Game);
            File.Copy(Environment.ProcessPath!, Exe);
        }
        internal LibraryGame Entry(string name = "Fixture") => new(Game, name, Executable: Exe, LaunchExecutable: Exe, Api: ReShadeGraphicsApi.Direct3D12);
        internal string Manifest(string id, string extra = "")
        {
            var path = Path.Combine(SteamApps, "appmanifest_" + id + ".acf");
            File.WriteAllText(path, "\"AppState\" { \"appid\" \"" + id + "\" \"name\" \"Nom localisé\" \"installdir\" \"Example " + id + "\" " + extra + " }");
            return path;
        }
        public void Dispose() => Directory.Delete(Root, true);
    }

    private static GameHealthReport Report(LibraryGame game, DateTimeOffset checkedAt) =>
        new(game.Executable, game.Api, checkedAt, true, true, "1.8.5", "6.8.0", "2.14.16", [
            new(HealthArea.Addon, HealthState.Update, "A newer official MFG Unlock release is available.", "1.8.6"),
            new(HealthArea.ReShade, HealthState.Verified, "ReShade Full Add-on binary verified on disk."),
            new(HealthArea.Nvidia, HealthState.Detected, "sl.common.dll", "2.14.16"),
            new(HealthArea.Intel, HealthState.Attention, "This Intel file differs from the pinned package.", "libxell.dll"),
            new(HealthArea.Settings, HealthState.Attention, "A saved setting has an unmet prerequisite."),
            new(HealthArea.Recovery, HealthState.Conflict, "A recovery transaction has a restore conflict.")
        ]);

    private static void SteamDiscovery()
    {
        using var f = new Fixture();
        var ignored = new List<string>();
        Assert(GameLibrary.ReadSteamManifest(f.Manifest("228980")) is null, "The redistributable AppID entered discovery.");
        Assert(GameLibrary.ReadSteamManifest(f.Manifest("1002", "\"type\" \"tool\""), ignored.Add) is null && ignored.Count == 1,
            "A locally declared service type was ignored or not reported for the cached entry.");
        var game = GameLibrary.ReadSteamManifest(f.Manifest("730", "\"type\" \"game\" \"Other\" { \"type\" \"tool\" }"));
        Assert(game is { Game.SteamId: "730" } && game.Value.Game.Executable is null, "A game without an EXE or with a nested type was excluded.");
        var library = new GameLibrary(f.Data);
        library.Upsert(new(f.Game, "Cached service", "228980"));
        library = new GameLibrary(f.Data);
        Assert(library.Entries.Count == 0, "The cached dev.6 redistributable entered the library again.");
        library.Upsert(f.Entry());
        Assert(library.Entries.Single().SteamId is null, "Manual registration stopped working.");
    }

    private static void States()
    {
        using var f = new Fixture();
        var now = DateTimeOffset.UtcNow;
        var game = f.Entry();
        var report = Report(game, now.AddMinutes(-1));
        Assert(GameHealthReport.State(game, now) == LibraryCheckState.NotChecked, "New entry appeared checked.");
        Assert(GameHealthReport.State(game with { Executable = null }, now) == LibraryCheckState.NeedsExecutable, "Missing selection looked like an unavailable file.");
        Assert(GameHealthReport.State(game with { Executable = Path.Combine(f.Game, "missing.exe") }, now) == LibraryCheckState.Unavailable, "Absent file was reported as unchecked.");
        game = game with { Health = report };
        Assert(GameHealthReport.State(game, now) == LibraryCheckState.Checked, "Known same target looked stale.");
        Assert(GameHealthReport.State(game with { Api = ReShadeGraphicsApi.Vulkan }, now) == LibraryCheckState.OutOfDate &&
            GameHealthReport.State(game, now.AddDays(1)) == LibraryCheckState.OutOfDate, "Target or age did not invalidate evidence.");
        var other = Path.Combine(f.Game, "other.exe");
        File.Copy(f.Exe, other);
        Assert(GameHealthReport.State(game with { Executable = other }, now) == LibraryCheckState.OutOfDate, "A different available EXE did not invalidate evidence.");
    }

    private sealed class Observer(Action<DateTimeOffset> report) : IProgress<DateTimeOffset>
    {
        public void Report(DateTimeOffset value) => report(value);
    }

    private static void Mutations()
    {
        using var f = new Fixture();
        var root = f.Game;
        var game = f.Entry();
        var library = new GameLibrary(f.Data);
        library.Upsert(game with { Health = Report(game, DateTimeOffset.UtcNow.AddSeconds(-10)) });
        var config = Path.Combine(root, "ReShade.ini");
        File.WriteAllText(config, "original");
        var calls = 0;
        var observed = new Observer(when => { calls++; library.MarkChanged(root, when); });
        var service = new BackupRestoreService(Path.Combine(f.Data, "transactions"), null, observed);
        var result = service.ExecuteAsync(root, [new("ReShade.ini", [1, 2, 3])]).GetAwaiter().GetResult();
        var after = new GameLibrary(f.Data).Find(root)!;
        Assert(calls == 1 && GameHealthReport.State(after, DateTimeOffset.UtcNow) == LibraryCheckState.OutOfDate, "Committed transaction did not persist stale status.");
        Assert(after.LaunchExecutable == game.LaunchExecutable && after.Api == game.Api, "Invalidation changed launch or target facts.");
        library.Upsert(after with { Health = Report(after, after.ChangedUtc!.Value.AddTicks(1)) });
        service.RestoreAsync(root, result.TransactionId).GetAwaiter().GetResult();
        Assert(calls == 2 && File.ReadAllText(config) == "original" && GameHealthReport.State(library.Find(root)!, DateTimeOffset.UtcNow) == LibraryCheckState.OutOfDate,
            "Restore did not preserve original bytes and invalidate the report.");
        service.ListTransactions(root);
        Assert(calls == 2, "A read-only transaction listing invalidated the report.");
    }

    private static T Field<T>(MainWindow window, string field) => (T)typeof(MainWindow).GetField(field, Private)!.GetValue(window)!;
    private static object? Invoke(MainWindow window, string method, params object?[] args) =>
        typeof(MainWindow).GetMethod(method, Private)!.Invoke(window, args);

    private static void TargetPersistence() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var now = DateTimeOffset.UtcNow;
        var game = f.Entry("Counter-Strike 2 fixture");
        game = game with { Health = Report(game, now.AddMinutes(-1)) };
        var window = new MainWindow(f.Data);
        try
        {
            var library = Field<GameLibrary>(window, "gameLibrary");
            library.Upsert(game);
            Invoke(window, "IntegrateDiscoveredGames");
            Assert((bool)Invoke(window, "UseLibraryGame", game)!, "Shared selection failed.");
            var picker = ((ReShadeManagerView)window.FindName("ReShadeView")).ApiPicker;
            picker.SelectedIndex = -1;
            var projected = (LibraryGame)Invoke(window, "WithCurrentLibraryTarget", library.Find(game.Root))!;
            Assert(projected.Api == game.Api && !projected.Health!.IsStale(projected, DateTimeOffset.UtcNow),
                "A transient picker reset made the report stale.");
            picker.SelectedIndex = 2;
            var changed = library.Find(game.Root)!;
            Assert(changed.Api == ReShadeGraphicsApi.Vulkan && changed.Health!.IsStale(changed, DateTimeOffset.UtcNow),
                "An explicit API choice did not update the saved target.");
        }
        finally { window.Close(); }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var nested in Descendants<T>(child)) yield return nested;
    }

    private static void Layout() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var language = LocalizedPresentation.Language;
        var game = f.Entry("Counter-Strike 2");
        var secondRoot = Path.Combine(f.Root, "Other");
        Directory.CreateDirectory(secondRoot);
        var secondExe = Path.Combine(secondRoot, "launch.exe");
        File.Copy(f.Exe, secondExe);
        var library = new GameLibrary(f.Data);
        library.Upsert(game with { Health = Report(game, DateTimeOffset.UtcNow.AddSeconds(-1)) });
        library.Upsert(new(secondRoot, "Second game", Executable: secondExe, LaunchExecutable: secondExe));
        for (var i = 0; i < 5; i++)
        {
            var path = Path.Combine(f.Root, "More-" + i);
            Directory.CreateDirectory(path);
            library.Upsert(new(path, $"Synthetic game with a deliberately long title in the card grid — {i}"));
        }
        language.SetCulture("uk-UA", false);
        var window = new MainWindow(f.Data);
        try
        {
            Invoke(window, "IntegrateDiscoveredGames");
            var nav = (Button)window.FindName("GameLibraryNavButton");
            nav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menus = Field<Dictionary<string, Button>>(window, "libraryMenus");
            var panel = Field<GameLibraryCardGrid>(window, "libraryCards");
            var content = (FrameworkElement)window.Content;
            var page = (ContentControl)window.FindName("GameLibraryPage");
            Assert(Equals(((MenuItem)menus["Game status filter"].ContextMenu.Items[0]).Header, "Усі ігри"), "Ukrainian initial filter label remained English.");
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                Assert(Equals(((MenuItem)menus["Sort games"].ContextMenu.Items[0]).Header, language.Lookup("Name (A–Z)")),
                    "Active sort option remained in a different language.");
                foreach (var scale in new[] { 90, 100, 130 })
                foreach (var density in Enum.GetValues<InterfaceDensity>())
                foreach (var size in new[] { new Size(900, 650), new Size(1350, 800), new Size(1920, 1080) })
                foreach (var collapsed in new[] { false, true })
                {
                    var font = density == InterfaceDensity.Normal ? null : "Tahoma";
                    AppearanceResources.Apply(Application.Current.Resources, new(font, scale, density));
                    typeof(MainWindow).GetField("shellCollapsedPreference", Private)!.SetValue(window, collapsed);
                    Invoke(window, "RenderShellNavigation", size.Width);
                    void Measure()
                    {
                        content.Measure(size);
                        content.Arrange(new Rect(size));
                        content.UpdateLayout();
                    }
                    Measure();
                    var scroll = ((Grid)page.Content).Children.OfType<ScrollViewer>().Single();
                    var minimumColumns = size.Width switch { 900 => scale == 130 ? 1 : 2, 1350 => 3, _ => 4 };
                    Assert(panel.Columns >= minimumColumns, $"Too few columns at {culture}, {size}, {scale}% ({panel.Columns}).");
                    if (density == InterfaceDensity.Normal && scale == 100 && !collapsed && size.Width <= 1350)
                        Assert(panel.Columns == (size.Width == 900 ? 2 : 3), "Standard layout missed the requested column count.");
                    if (culture == "en-US" && density == InterfaceDensity.Normal && scale == 100)
                        Console.WriteLine($"EVIDENCE dev1510 {size.Width:0} × {size.Height:0} DIP, sidebar {(collapsed ? "collapsed" : "expanded")}: {panel.Columns} columns, viewport {scroll.ViewportWidth:0} DIP.");
                    var cards = panel.Children.OfType<Border>().ToArray();
                    Assert(cards[0].ActualWidth <= 294 * Math.Max(1, scale / 100d) + 1, "Cards exceeded their width cap.");
                    Assert(cards.Take(panel.Columns).All(card => Math.Abs(card.ActualHeight - cards[0].ActualHeight) < 1),
                        "Cards in the same row have unequal heights.");
                    Assert(Descendants<TextBlock>(cards[2]).Any(text => text.ToolTip is string title &&
                        title.Contains("deliberately long title", StringComparison.Ordinal)), "The full card title is not available.");
                    Assert(scroll.ViewportHeight > 80 && scroll.ExtentWidth <= scroll.ViewportWidth + 1,
                        $"Library overflowed at {culture}, {size}, {scale}%.");
                    Assert(!Descendants<Expander>(panel).Any(), "The library duplicated the technical report.");
                    Assert(Descendants<Button>(panel).Any(button => button.ContextMenu?.Items.OfType<MenuItem>()
                        .Any(item => Equals(item.Header, language.Lookup("Open diagnostics"))) == true),
                        "The diagnostic action was not correctly localized.");
                }
            }
        }
        finally
        {
            window.Close();
            AppearanceResources.Apply(Application.Current.Resources, AppearanceSettings.Default);
            language.SetCulture("en-US", false);
        }
    });
}

