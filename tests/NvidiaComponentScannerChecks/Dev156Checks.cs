using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using RenoDXMfgUnlocker;

internal static class Dev156Checks
{
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev156 library persists distinct component and launch targets, deduplicates and protects saved data", Storage);
        yield return ("dev156 launcher validates Steam manifests and uses direct EXE without shell arguments", Targets);
        yield return ("dev156 launch handles draft cancellation, save failure, running games and operation locks", LaunchDecisions);
        yield return ("dev156 health reads component evidence without writes, handles conflicting recovery and stale targets", Health);
        yield return ("dev156 batch handles unavailable games, errors and cancellation without assigning the wrong result", Batch);
        yield return ("dev156 library uses shared selection and measures in eight languages at both window sizes", Layout);
    }

    private static void Assert(bool yes, string message)
    {
        if (!yes) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly string Root = Path.Combine(Path.GetTempPath(), "RenoDX-Dev156", Guid.NewGuid().ToString("N"));
        internal string Data => Path.Combine(Root, "User");
        internal string SteamApps => Path.Combine(Root, "steamapps");
        internal string Game => Path.Combine(SteamApps, "common", "Sample");
        internal string GameExe => Path.Combine(Game, "dx12", "Гра & sample.exe");
        internal string Launcher => Path.Combine(Game, "Launcher.exe");

        internal Fixture()
        {
            Directory.CreateDirectory(Data);
            Directory.CreateDirectory(Path.GetDirectoryName(GameExe)!);
            File.Copy(Environment.ProcessPath!, GameExe);
            File.Copy(Environment.ProcessPath!, Launcher);
        }
        internal void Manifest(string id, string directory = "Sample")
        {
            File.WriteAllText(Path.Combine(SteamApps, "appmanifest_730.acf"),
                $"\"AppState\" {{ \"appid\" \"{id}\" \"name\" \"Sample\" \"installdir\" \"{directory}\" \"buildid\" \"5\" }}");
        }
        internal Dictionary<string, string> GameFiles() => Directory.EnumerateFiles(Game, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        public void Dispose() => Directory.Delete(Root, true);
    }

    private static void Storage()
    {
        using var f = new Fixture();
        var library = new GameLibrary(f.Data);
        var local = new LibraryGame(f.Game, "Sample", Executable: f.GameExe, LaunchExecutable: f.Launcher, Api: ReShadeGraphicsApi.Direct3D12);
        library.Upsert(local);
        library.Upsert(local with { Root = Path.Combine(f.Game, ".") });
        library = new(f.Data);
        Assert(library.Entries.Count == 1 && library.Find(f.Game) == local, "Registration was lost or a normalized duplicate was admitted.");
        var gameBytes = f.GameFiles();
        library.MergeSteam([new(f.Game, "Steam Sample", "730"), new(f.Game, "Duplicate", "730")]);
        var steam = library.Find(f.Game)!;
        Assert(steam.Executable == f.GameExe && steam.SteamId == "730", "Steam discovery destroyed the component choice.");
        library.Remove(steam);
        library = new(f.Data);
        library.MergeSteam([steam]);
        Assert(library.Find(f.Game)?.Hidden == true && gameBytes.SequenceEqual(f.GameFiles()), "Removal touched the game or Steam rediscovery lost the exclusion.");
        var path = Path.Combine(f.Data, "game-library.dat");
        File.WriteAllText(path, "{ \"LaunchExecutable\": \"cmd.exe\" }");
        library = new(f.Data);
        Assert(library.LoadFailed && library.Entries.Count == 0, "Unauthenticated data entered the launch library.");
    }

    private static void Targets()
    {
        using var f = new Fixture();
        var manual = new LibraryGame(f.Game, "Sample", Executable: f.GameExe, LaunchExecutable: f.Launcher);
        var direct = LibraryLauncher.Resolve(manual, null);
        Assert(direct?.FileName == f.Launcher && direct.UseShellExecute == false && direct.Arguments == "" &&
            direct.ArgumentList.Count == 0 && direct.WorkingDirectory == f.Game, "Direct launch did not preserve the literal EXE path.");
        Assert(LibraryLauncher.Resolve(manual with { LaunchExecutable = f.GameExe }, null)?.FileName == f.GameExe,
            "A path containing Unicode, spaces and ampersand was not treated literally.");
        var outside = Path.Combine(f.Root, "outside.exe");
        File.Copy(Environment.ProcessPath!, outside);
        Assert(LibraryLauncher.Resolve(manual with { LaunchExecutable = outside }, null) is null, "An outside EXE was accepted.");
        var invalid = Path.Combine(f.Game, "not-pe.exe");
        File.WriteAllText(invalid, "not PE");
        Assert(LibraryLauncher.Resolve(manual with { LaunchExecutable = invalid }, null) is null, "A non-PE file was accepted.");

        f.Manifest("730");
        var steam = manual with { SteamId = "730" };
        Assert(GameLibrary.ConfirmSteamInstallation(f.Game, "730") == "730" &&
            LibraryLauncher.Resolve(steam, "730") is { UseShellExecute: true, FileName: "steam://run/730", Arguments: "" },
            "Confirmed Steam target did not use the client protocol.");
        foreach (var invalidId in new[] { "", "0", "0730", "730//-arg", "730?anything", "730 & calc", "７３０", "9999999999" })
            Assert(LibraryLauncher.Resolve(steam with { SteamId = invalidId }, invalidId) is null, "Invalid AppID reached the adapter.");
        f.Manifest("730", @"..\Other");
        Assert(GameLibrary.ConfirmSteamInstallation(f.Game, "730") is null, "Traversal was accepted in the Steam install folder.");
        f.Manifest("731");
        Assert(GameLibrary.ConfirmSteamInstallation(f.Game, "730") is null, "Conflicting Steam AppID was accepted.");
        File.Delete(f.GameExe);
        Assert(LibraryLauncher.Resolve(manual, null) is null, "A missing component target was accepted.");
    }

    private static void LaunchDecisions()
    {
        var calls = 0;
        var saves = 0;
        var blocked = false;
        var running = false;
        var valid = true;
        bool SaveSuccess = false;
        LaunchOutcome Run(LaunchChoice choice) => LibraryLauncher.RequestAsync(
            () => valid ? new ProcessStartInfo("fixture.exe") : null, () => blocked, () => running,
            () => choice, () => { saves++; return Task.FromResult(SaveSuccess); }, _ => calls++).GetAwaiter().GetResult();
        blocked = true;
        Assert(Run(LaunchChoice.WithoutSaving) == LaunchOutcome.Blocked && calls == 0, "Operation lock allowed launch.");
        blocked = false;
        running = true;
        Assert(Run(LaunchChoice.WithoutSaving) == LaunchOutcome.AlreadyRunning && calls == 0, "Running game allowed a duplicate.");
        running = false;
        Assert(Run(LaunchChoice.Cancel) == LaunchOutcome.Cancelled && saves == 0, "Cancel saved or launched.");
        Assert(Run(LaunchChoice.Save) == LaunchOutcome.SaveFailed && saves == 1 && calls == 0, "Failed save reached the launch adapter.");
        Assert(Run(LaunchChoice.WithoutSaving) == LaunchOutcome.Requested && saves == 1 && calls == 1, "Launch without save changed the draft.");
        SaveSuccess = true;
        Assert(Run(LaunchChoice.Save) == LaunchOutcome.Requested && saves == 2 && calls == 2, "Successful save did not call the adapter.");
        valid = false;
        Assert(Run(LaunchChoice.WithoutSaving) == LaunchOutcome.InvalidTarget && calls == 2, "Invalid target reached the adapter.");
    }

    private static void Health()
    {
        using var f = new Fixture();
        var path = Path.GetDirectoryName(f.GameExe)!;
        var addon = Path.Combine(path, "renodx-mfgunlock.addon64");
        var genuineIntel = Environment.GetEnvironmentVariable("RENODX_TEST_INTEL_CACHE");
        File.Copy(Environment.ProcessPath!, addon);
        File.WriteAllText(Path.Combine(path, "libxell.dll"), "different file");
        File.WriteAllText(Path.Combine(path, "dxgi.dll"), "unknown proxy contents");
        File.WriteAllText(Path.Combine(path, "save.ini"), "before");
        var backup = new BackupRestoreService(Path.Combine(f.Data, "Backup"));
        backup.ExecuteAsync(f.Game, [new(@"dx12\save.ini", [1, 2, 3])]).GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(path, "save.ini"), "external change");
        if (genuineIntel is not null && File.Exists(Path.Combine(genuineIntel, "libxess_fg.dll")))
            File.Copy(Path.Combine(genuineIntel, "libxess_fg.dll"), Path.Combine(path, "libxess_fg.dll"));
        var before = f.GameFiles();
        var target = new LibraryGame(f.Game, "Sample", Executable: f.GameExe, Api: ReShadeGraphicsApi.Direct3D12);
        var at = DateTimeOffset.UtcNow;
        var service = new GameHealthService(MfgDynamicSettingsCatalog.BuiltIn, _ => backup, () => at);
        var result = service.ScanAsync(target, null, default).GetAwaiter().GetResult();
        Assert(result.Available && result.AddonFound && !result.IsStale(target, at), "Local addon was not detected.");
        Assert(result.Findings.Any(row => row.Area == HealthArea.Intel && row.State == HealthState.Attention), "Different Intel bytes were not explained.");
        Assert(result.Findings.Any(row => row.Area == HealthArea.ReShade && row.State == HealthState.Attention) &&
            !result.Findings.Any(row => row.Area == HealthArea.ReShade && row.State == HealthState.Verified), "Unidentified proxy was presented as verified.");
        Assert(result.Findings.Any(row => row.Area == HealthArea.Recovery && row.State == HealthState.Conflict), "Restore conflict was not reported.");
        Assert(before.SequenceEqual(f.GameFiles()), "A health check changed game bytes.");
        Assert(result.IsStale(target, at.AddHours(24)) && result.IsStale(target with { Executable = f.Launcher }, at) &&
            result.IsStale(target with { Api = ReShadeGraphicsApi.Vulkan }, at), "Time or target changes did not invalidate evidence.");
        Assert(GameHealthService.CopiesUpdateAvailable(["canonical"], "1.8.5.0", new(1, 8, 6)) &&
            !GameHealthService.CopiesUpdateAvailable(["canonical", "duplicate"], "1.8.5", new(1, 8, 6)) &&
            !GameHealthService.CopiesUpdateAvailable(["canonical"], "unknown", new(1, 8, 6)), "Update status accepted insufficient evidence.");
    }

    private static void Batch()
    {
        using var f = new Fixture();
        var valid = new LibraryGame(f.Game, "Good", Executable: f.GameExe);
        var missing = valid with { Executable = Path.Combine(f.Game, "missing.exe"), Name = "Missing" };
        var failure = valid with { Name = "Unreadable" };
        var service = new GameHealthService(MfgDynamicSettingsCatalog.BuiltIn, _ => null);
        var results = new List<(string, bool)>();
        GameHealthService.ScanBatchAsync([failure, missing, valid], (entry, token) => entry == failure
            ? throw new IOException("Fixture failure") : service.ScanAsync(entry, null, token),
            (entry, report) => results.Add((entry.Name, report.Available)), default).GetAwaiter().GetResult();
        Assert(results.SequenceEqual(new[] { ("Unreadable", false), ("Missing", false), ("Good", true) }), "Results crossed targets or batch stopped after an error.");
        using var cancel = new CancellationTokenSource();
        results.Clear();
        try
        {
            GameHealthService.ScanBatchAsync([missing, valid], (entry, token) => service.ScanAsync(entry, null, token),
                (entry, report) => { results.Add((entry.Name, report.Available)); cancel.Cancel(); }, cancel.Token).GetAwaiter().GetResult();
            throw new InvalidOperationException("Batch ignored cancellation.");
        }
        catch (OperationCanceledException) { Assert(results.Count == 1, "Cancellation discarded or continued completed work."); }
    }

    private static void Layout() => WpfCheckHost.Run(() =>
    {
        using var f = new Fixture();
        var window = new MainWindow(f.Data);
        var language = LocalizedPresentation.Language;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            var library = (GameLibrary)typeof(MainWindow).GetField("gameLibrary", flags)!.GetValue(window)!;
            var registered = new LibraryGame(f.Game, "Sample game", Executable: f.GameExe, LaunchExecutable: f.Launcher);
            library.Upsert(registered);
            typeof(MainWindow).GetMethod("IntegrateDiscoveredGames", flags)!.Invoke(window, null);
            var root = (FrameworkElement)window.Content;
            var navigation = (Button)window.FindName("GameLibraryNavButton");
            navigation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var page = (ContentControl)window.FindName("GameLibraryPage");
            Assert(page.Visibility == Visibility.Visible, "Workspace navigation did not open the library.");
            Assert((bool)typeof(MainWindow).GetMethod("UseLibraryGame", flags)!.Invoke(window, [registered])! &&
                (string?)typeof(MainWindow).GetField("selectedExe", flags)!.GetValue(window) == f.GameExe,
                "Selecting a library game did not select the shared target.");
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                Assert(culture == "en-US" || language.Lookup("Game Library") != "Game Library", "Library label missing.");
                foreach (var percent in new[] { 100, 130 })
                foreach (var size in new[] { new Size(900, 650), new Size(1350, 800) })
                foreach (var collapsed in new[] { false, true })
                {
                    AppearanceResources.Apply(Application.Current.Resources, new("Tahoma", percent, InterfaceDensity.Normal));
                    typeof(MainWindow).GetField("shellCollapsedPreference", flags)!.SetValue(window, collapsed);
                    typeof(MainWindow).GetMethod("RenderShellNavigation", flags)!.Invoke(window, [size.Width]);
                    root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
                    var grid = (Grid)page.Content;
                    var scroll = grid.Children.OfType<ScrollViewer>().Single();
                    var launch = (Button)window.FindName("ShellLaunchGame");
                    Assert(scroll.ViewportHeight > 90 && scroll.ExtentWidth <= scroll.ViewportWidth + 1 &&
                        launch.ActualWidth > 40 && launch.IsEnabled, $"Library overflows or loses actions at {culture} {size} {percent}%.");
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

