using System.Collections;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using RenoDXMfgUnlocker;

internal static class Dev159Checks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev159 Steam capsule fallback shares its in-flight image and updates the active layout", ArtworkSwitch);
        yield return ("dev159 library uses a 21:9 cover, 120 by 68 thumbnail and three component rows", CoverGeometry);
        yield return ("dev159 collapsed sidebar keeps icons and focus space through all appearance settings", Sidebar);
        yield return ("dev1510 custom artwork persists, wins on both layouts and resets without touching the original", CustomArtwork);
        yield return ("dev159 current shell evidence and completed library scans have separate meanings", Evidence);
    }

    private sealed class Fixture : IDisposable
    {
        internal string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RenoDX-Dev159", Guid.NewGuid().ToString("N"));
        internal string Data => System.IO.Path.Combine(Root, "Data");
        internal string Steam => System.IO.Path.Combine(Root, "Steam");
        internal string Game => System.IO.Path.Combine(Steam, "steamapps", "common", "Example");
        internal string Exe => System.IO.Path.Combine(Game, "game.exe");
        internal LibraryGame Entry => new(Game, "Example", "730", Exe);
        internal Fixture()
        {
            Directory.CreateDirectory(Game);
            File.Copy(Environment.ProcessPath!, Exe);
            File.WriteAllText(System.IO.Path.Combine(Steam, "steamapps", "appmanifest_730.acf"),
                """ "AppState" { "appid" "730" "name" "Example" "installdir" "Example" } """);
        }
        public void Dispose() => Directory.Delete(Root, true);
    }

    private static void Assert(bool okay, string message)
    {
        if (!okay) throw new InvalidOperationException(message);
    }

    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, Private)!.GetValue(window)!;
    private static object? Invoke(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var matchBelow in Find<T>(child)) yield return matchBelow;
    }

    private static ContentControl Open(MainWindow window, Fixture fixture)
    {
        Field<GameLibrary>(window, "gameLibrary").Upsert(fixture.Entry);
        Invoke(window, "IntegrateDiscoveredGames");
        Field<Dictionary<string, string>>(window, "detectedSteam").Add(fixture.Game, "730");
        ((Button)window.FindName("GameLibraryNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return (ContentControl)window.FindName("GameLibraryPage");
    }

    private static void Select(ContentControl page, string name) =>
        Find<Button>(page).Single(button => button.Name == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Measure(MainWindow window, double width, double height)
    {
        var layout = (FrameworkElement)window.Content;
        var size = new Size(width, height);
        layout.Measure(size);
        layout.Arrange(new Rect(size));
        layout.UpdateLayout();
    }

    private static byte[] MakeArtwork()
    {
        const int width = 231;
        const int height = 87;
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, new byte[width * height * 4], width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private sealed class ArtworkTransport(byte[] bytes) : HttpMessageHandler
    {
        internal int Requests;
        internal TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Requests);
            var url = request.RequestUri!;
            if (url.Host == "store.steampowered.com")
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                    {"730":{"success":true,"data":{"steam_appid":730,
                    "header_image":"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/730/header.jpg",
                    "capsule_image":"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/730/capsule_231x87.jpg"}}}
                    """)
                };
            if (url.AbsolutePath.EndsWith("header.jpg", StringComparison.Ordinal)) return new(HttpStatusCode.NotFound);
            Ready.TrySetResult();
            await Release.Task.WaitAsync(token).ConfigureAwait(false);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }
    }

    private static void Pump(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(2);
        }
        Assert(task.IsCompleted, "Artwork fixture timed out.");
        task.GetAwaiter().GetResult();
    }

    private static void ArtworkSwitch() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        new ApplicationPreferences(System.IO.Path.Combine(f.Data, "preferences.json")).SetSteamArtworkOnline(true);
        using var transport = new ArtworkTransport(MakeArtwork());
        using var http = new HttpClient(transport);
        var window = new MainWindow(f.Data);
        try
        {
            var cache = System.IO.Path.Combine(f.Data, "Art");
            typeof(MainWindow).GetField("artworkService", Private)!.SetValue(window, new SteamLibraryArtwork(cache, http));
            var page = Open(window, f);
            (Task Task, Image Picture) Start()
            {
                var tile = Field<IList>(window, "artworkPending")[0]!;
                var picture = (Image)tile.GetType().GetProperty("Image")!.GetValue(tile)!;
                var task = (Task)Invoke(window, "LoadLibraryArtworkAsync", tile, Field<int>(window, "artworkGeneration"),
                    Field<CancellationTokenSource>(window, "artworkView").Token)!;
                return (task, picture);
            }
            var card = Start();
            Pump(transport.Ready.Task);
            Select(page, "ListView");
            var thumbnail = Start();
            transport.Release.TrySetResult();
            Pump(Task.WhenAll(card.Task, thumbnail.Task));
            Assert(card.Picture.Source is null && thumbnail.Picture.Source is BitmapSource { PixelWidth: 231, PixelHeight: 87 } &&
                thumbnail.Picture.Visibility == Visibility.Visible && transport.Requests == 3,
                "The mode switch restarted the request or updated the detached card.");
            Select(page, "CardsView");
            var again = Start();
            Pump(again.Task);
            Assert(again.Picture.Source is BitmapSource { IsFrozen: true } && transport.Requests == 3, "Completed cover was not shared.");
            var restarted = new SteamLibraryArtwork(cache, http);
            Assert(restarted.GetAsync("730", [], false, default).GetAwaiter().GetResult() is not null && transport.Requests == 3,
                "The alternate artwork could not be reopened offline.");
        }
        finally { window.Close(); }
    });

    private static void CoverGeometry() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var window = new MainWindow(f.Data);
        try
        {
            var page = Open(window, f);
            Measure(window, 1350, 800);
            var cover = Find<LibraryCoverFrame>(page).Single();
            Assert(Math.Abs(cover.ActualWidth / cover.ActualHeight - 21d / 9) < .04 &&
                Find<Image>(cover).Any(image => image.Stretch == Stretch.UniformToFill), "Cover did not preserve proportions while filling its frame.");
            Assert(Find<StackPanel>(page).Single(panel => panel.Name == "LibraryComponentRows").Children.Count == 3,
                "Card did not render three component rows.");
            Select(page, "ListView");
            Measure(window, 900, 650);
            var thumb = Find<LibraryCoverFrame>(page).Single();
            Assert(thumb.ActualWidth == 120 && thumb.ActualHeight == 68 &&
                Find<Image>(thumb).Any(image => image.Stretch == Stretch.UniformToFill),
                "List did not render the shared horizontal thumbnail.");
        }
        finally { window.Close(); }
    });

    private static void CustomArtwork() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var custom = new LibraryArtworkService(System.IO.Path.Combine(f.Data, "GameArtwork"));
        var original = System.IO.Path.Combine(f.Root, "cover.png");
        var bytes = MakeArtwork();
        File.WriteAllBytes(original, bytes);
        var corrupt = System.IO.Path.Combine(f.Root, "broken.jpg");
        File.WriteAllBytes(corrupt, [1, 2, 3]);
        custom.Reset(f.Game); // An empty store is also resettable.
        custom.Import(f.Game, original);
        try
        {
            custom.Import(f.Game, corrupt);
            throw new Exception("Corrupt artwork accepted.");
        }
        catch (InvalidDataException) { }
        var win = new MainWindow(f.Data);
        using var transport = new ArtworkTransport(bytes);
        using var http = new HttpClient(transport);
        try
        {
            typeof(MainWindow).GetField("artworkService", Private)!.SetValue(win,
                new SteamLibraryArtwork(System.IO.Path.Combine(f.Data, "SteamArtwork"), http));
            var page = Open(win, f);
            Image LoadTile()
            {
                var tile = Field<IList>(win, "artworkPending")[0]!;
                var image = (Image)tile.GetType().GetProperty("Image")!.GetValue(tile)!;
                Pump((Task)Invoke(win, "LoadLibraryArtworkAsync", tile, Field<int>(win, "artworkGeneration"),
                    Field<CancellationTokenSource>(win, "artworkView").Token)!);
                return image;
            }
            Assert(LoadTile().Source is BitmapSource, "Custom cover not found after creating a new window.");
            Select(page, "ListView");
            var thumbnail = LoadTile();
            Assert(thumbnail.Source is BitmapSource { IsFrozen: true }, "List did not use the custom file.");
            Pump((Task)Invoke(win, "ChangeLibraryCoverAsync", f.Entry, true)!);
            Assert(ReferenceEquals(Find<Image>(page).First(image => ReferenceEquals(image, thumbnail)), thumbnail) &&
                thumbnail.Source is null && transport.Requests == 0, "Reset rebuilt List or used online transport.");
            Assert(!File.Exists(custom.CustomPath(f.Game)) && File.ReadAllBytes(original).SequenceEqual(bytes),
                "Reset touched the original cover.");
        }
        finally { win.Close(); }
    });

    private static void Sidebar() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var window = new MainWindow(f.Data);
        var language = LocalizedPresentation.Language;
        try
        {
            Open(window, f);
            var navigation = (StackPanel)window.FindName("ShellNavigation");
            var toggle = (Button)window.FindName("ShellToggleButton");
            typeof(MainWindow).GetField("shellCollapsedPreference", Private)!.SetValue(window, true);
            foreach (var culture in UiLocalization.Cultures)
            foreach (var scale in AppearanceSettings.Scales)
            foreach (var density in Enum.GetValues<InterfaceDensity>())
            {
                language.SetCulture(culture, false);
                AppearanceResources.Apply(Application.Current.Resources, new("Tahoma", scale, density));
                Invoke(window, "RenderShellNavigation", 900d);
                Measure(window, 900, 650);
                foreach (var button in navigation.Children.OfType<Button>().Append(toggle))
                {
                    var icon = Find<System.Windows.Shapes.Path>(button).Single();
                    var rect = icon.TransformToAncestor(button).TransformBounds(new Rect(icon.RenderSize));
                    Assert(rect.Width >= 16 && rect.Left >= 1 && rect.Right <= button.ActualWidth - 1 &&
                        Math.Abs(rect.Left + rect.Width / 2 - button.ActualWidth / 2) <= 1.1 &&
                        button.FocusVisualStyle is not null && button.ToolTip is string { Length: > 0 },
                        $"Icon, focus area or label was lost in {culture} at {scale}%.");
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

    private static void Evidence() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        File.WriteAllBytes(System.IO.Path.Combine(f.Game, "renodx-mfgunlock.addon64"), [1, 2, 3]);
        var window = new MainWindow(f.Data);
        try
        {
            Open(window, f);
            var library = Field<GameLibrary>(window, "gameLibrary");
            var game = f.Entry;
            var report = new GameHealthReport(f.Exe, game.Api, DateTimeOffset.UtcNow.AddSeconds(-1), true, true, "1.8.5", "6.8.0", "", []);
            library.Upsert(game with { Health = report });
            Assert((bool)Invoke(window, "UseLibraryGame", game)!, "Fixture game could not be selected.");
            Invoke(window, "RenderShellGameContext");
            Invoke(window, "RefreshLibrary");
            var addon = (TextBlock)window.FindName("ShellGameAddon");
            var api = (TextBlock)window.FindName("ShellGameApi");
            Assert(addon.Text == "File found · version unconfirmed" && api.ToolTip is string tip && tip.Contains("Library scan: ReShade 6.8.0"),
                "The shell trusted an unbound addon version or lost the separate ReShade report.");
            Invoke(window, "MarkLibraryGameChanged", game.Root, DateTimeOffset.UtcNow);
            Assert(!addon.Text.Contains("1.8.5") && Field<TextBlock>(window, "libraryCompleteness").Text == "Scanned: 1 of 1 · Current reports: 0",
                "Stale evidence was not separated from the completed scan count.");
        }
        finally { window.Close(); }
    });
}

