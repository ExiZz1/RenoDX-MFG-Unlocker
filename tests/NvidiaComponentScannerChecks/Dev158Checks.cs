using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RenoDXMfgUnlocker;

internal static class Dev158Checks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev158 artwork loads local Steam cache first, skips corrupt assets, and defaults offline", LocalArtwork);
        yield return ("dev158 artwork uses bounded official transport, persists validated cache and refuses foreign sources", OnlineArtwork);
        yield return ("dev158 Steam launches without a component EXE and still respects operation locks", SteamLaunch);
        yield return ("dev158 library limits warnings to the affected maintenance operation", Notices);
        yield return ("dev158 view preferences and both localized layouts keep existing diagnostics navigation", Layout);
    }

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "RenoDX-Dev158", Guid.NewGuid().ToString("N"));
        internal string Steam => Path.Combine(Root, "Steam");
        internal string Cache => Path.Combine(Root, "Art");
        internal string Data => Path.Combine(Root, "Data");
        internal string Game => Path.Combine(Steam, "steamapps", "common", "Example");
        internal string Exe => Path.Combine(Game, "game.exe");
        internal Fixture()
        {
            Directory.CreateDirectory(Game);
            File.Copy(Environment.ProcessPath!, Exe);
            File.WriteAllText(Path.Combine(Steam, "steamapps", "appmanifest_730.acf"),
                """ "AppState" { "appid" "730" "name" "Sample" "installdir" "Example" } """);
        }
        public void Dispose() => Directory.Delete(Root, true);
    }

    private static void Assert(bool yes, string message)
    {
        if (!yes) throw new InvalidOperationException(message);
    }

    private static byte[] Png(int width = 300, int height = 130)
    {
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private sealed class Transport(byte[] png, string header = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/730/header.jpg") : HttpMessageHandler
    {
        internal List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            var content = uri.Host == "store.steampowered.com"
                ? (HttpContent)new StringContent(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
                    { ["730"] = new { success = true, data = new { steam_appid = 730, header_image = header } } }))
                : new ByteArrayContent(png);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private static void LocalArtwork() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var png = Png();
        var local = Path.Combine(f.Steam, "appcache", "librarycache");
        var flexible = Path.Combine(local, "730", new string('f', 40));
        Directory.CreateDirectory(flexible);
        var flat = Path.Combine(local, "730_header.jpg");
        File.WriteAllText(flat, "damaged");
        File.WriteAllBytes(Path.Combine(flexible, "library_hero.png"), png);
        using var handler = new Transport(png);
        using var http = new HttpClient(handler);
        var art = new SteamLibraryArtwork(f.Cache, http);
        Assert(art.GetAsync("730", [f.Steam], true, default).Result is { PixelWidth: 300, IsFrozen: true } &&
            handler.Requests.Count == 0, "Local Steam art did not take priority.");
        Assert(art.GetAsync("42", [f.Steam], false, default).Result is null && handler.Requests.Count == 0, "Offline mode sent a request.");
        Assert(SteamLibraryArtwork.Decode([.. png.Take(20)]) is null && SteamLibraryArtwork.Decode(Png(32, 32)) is null,
            "Corrupt or tiny images were accepted as covers.");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try { art.GetAsync("730", [f.Steam], true, cancel.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException("Cancelled artwork request still ran.");
    });

    private static void OnlineArtwork() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var png = Png();
        using var handler = new Transport(png);
        using var http = new HttpClient(handler);
        var art = new SteamLibraryArtwork(f.Cache, http);
        Assert(art.GetAsync("730", [], true, default).Result is { PixelWidth: 300 } &&
            handler.Requests.Count == 2 && handler.Requests[0].Query == "?appids=730&filters=basic", "Official metadata was not used.");
        Assert(art.GetAsync("730", [], false, default).Result is not null && handler.Requests.Count == 2 &&
            File.Exists(Path.Combine(f.Cache, "730.image")), "Validated cache could not be reused offline.");
        using var foreign = new Transport(png, "https://example.invalid/apps/730/header.jpg");
        using var client = new HttpClient(foreign);
        Assert(new SteamLibraryArtwork(Path.Combine(f.Root, "Other"), client).GetAsync("730", [], true, default).Result is null &&
            foreign.Requests.Count == 1, "Foreign asset source was fetched.");
        Assert(!SteamLibraryArtwork.AllowedImageUrl(new Uri("https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/731/header.jpg"), "730"),
            "An unrelated AppID was accepted.");
    });

    private static void SteamLaunch()
    {
        using var f = new Fixture();
        var game = new LibraryGame(f.Game, "Sample", SteamId: "730");
        var confirmed = GameLibrary.ConfirmSteamInstallation(f.Game, "730");
        Assert(LibraryLauncher.Resolve(game, confirmed) is { FileName: "steam://run/730", UseShellExecute: true }, "Missing component EXE blocked trusted Steam launch.");
        Assert(LibraryLauncher.Resolve(game, null) is null && LibraryLauncher.Resolve(game with { Root = Path.Combine(f.Game, "missing") }, confirmed) is null,
            "Steam availability or identity checks were skipped.");
        var invoked = false;
        var result = LibraryLauncher.RequestAsync(() => LibraryLauncher.Resolve(game, confirmed), () => true, () => false,
            () => LaunchChoice.WithoutSaving, () => Task.FromResult(false), _ => invoked = true).Result;
        Assert(!invoked && result == LaunchOutcome.Blocked, "Dangerous operation did not block launch.");
    }

    private static void Notices()
    {
        GameHealthReport Report(params HealthFinding[] findings) => new(null, ReShadeGraphicsApi.Unknown, DateTimeOffset.UtcNow, true, false, "", "", "", findings);
        Assert(MainWindow.LibraryNotice(Report(new(HealthArea.Intel, HealthState.Attention, "This Intel file differs from the pinned package."),
            new(HealthArea.Nvidia, HealthState.Attention, "Multiple runtime copies were found. The loaded copy is unknown."))) is null,
            "Informational inventory evidence became a general warning.");
        var recovery = new HealthFinding(HealthArea.Recovery, HealthState.Conflict, "A recovery transaction has a restore conflict.");
        var proxy = new HealthFinding(HealthArea.ReShade, HealthState.Conflict, "ReShade files and proxy evidence");
        var update = new HealthFinding(HealthArea.Addon, HealthState.Update, "Update available");
        Assert(MainWindow.LibraryNotice(Report(recovery, proxy)) is null, "Operation-only findings became general game warnings.");
        Assert(MainWindow.LibraryNotice(Report(recovery, proxy, update)) == "Update available",
            "An unrelated Restore or setup conflict hid the available addon update.");
    }

    private static IEnumerable<T> Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T target) yield return target;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach (var result in Find<T>(child)) yield return result;
    }

    private static void Layout() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var path = Path.Combine(f.Data, "preferences.json");
        var preference = new ApplicationPreferences(path);
        Assert(!preference.LibraryList && !preference.SteamArtworkOnline, "Network mode or list unexpectedly enabled.");
        preference.SetLibraryList(true);
        Assert(new ApplicationPreferences(path).LibraryList, "List mode was not persisted.");
        var window = new MainWindow(f.Data);
        var language = LocalizedPresentation.Language;
        object? Invoke(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
        void Open() => ((Button)window.FindName("GameLibraryNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            var library = (GameLibrary)typeof(MainWindow).GetField("gameLibrary", Private)!.GetValue(window)!;
            library.Upsert(new(f.Game, "Example", Executable: f.Exe, LaunchExecutable: f.Exe));
            Invoke("IntegrateDiscoveredGames");
            Open();
            var page = (ContentControl)window.FindName("GameLibraryPage");
            Assert(Find<StackPanel>(page).Any(p => p.Name == "LibraryListRow"), "Persisted list mode was not applied on opening.");
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                foreach (var mode in new[] { "CardsView", "ListView" })
                {
                    Find<Button>(page).Single(b => b.Name == mode).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    foreach (var width in new[] { 900, 1350 })
                    foreach (var scale in new[] { 90, 100, 130 })
                    {
                        AppearanceResources.Apply(Application.Current.Resources, new("Tahoma", scale, InterfaceDensity.Normal));
                        Invoke("RenderShellNavigation", (double)width);
                        var root = (FrameworkElement)window.Content;
                        var size = new Size(width, 650);
                        root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
                        var result = Find<StackPanel>(page).Single(p => p.Name is "LibraryListRow" or "LibraryCoverCard");
                        Assert(result.Name == (mode == "CardsView" ? "LibraryCoverCard" : "LibraryListRow") &&
                            Find<Button>(result.Name == "LibraryCoverCard" ? (DockPanel)result.Parent : result).Any(b => b.Name == "LibraryLaunch" && b.ActualWidth > 35), "A library mode lost its launch action.");
                        var scroll = ((Grid)page.Content).Children.OfType<ScrollViewer>().Single();
                        Assert(scroll.ViewportHeight > 85 && scroll.ExtentWidth <= scroll.ViewportWidth + 1, "Library mode overflowed.");
                    }
                }
            }
            var diagnostics = Find<Button>(page).Select(b => b.ContextMenu).OfType<ContextMenu>()
                .SelectMany(menu => menu.Items.OfType<MenuItem>()).Single(item => Equals(item.Header, language.Lookup("Open diagnostics")));
            diagnostics.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert(((ContentControl)window.FindName("DiagnosticsPage")).Visibility == Visibility.Visible, "The menu did not open the existing diagnostics page.");
        }
        finally
        {
            window.Close();
            AppearanceResources.Apply(Application.Current.Resources, AppearanceSettings.Default);
            language.SetCulture("en-US", false);
        }
    });
}

