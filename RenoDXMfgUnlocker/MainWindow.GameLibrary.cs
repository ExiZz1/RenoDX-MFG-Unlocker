using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private readonly GameLibrary gameLibrary;
    private readonly Dictionary<string, string> detectedSteam = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> excludedSteamRoots = new(StringComparer.OrdinalIgnoreCase);
    private string[] librarySteamRoots = [];
    private IEnumerable<LibraryGame> VisibleLibraryGames() => gameLibrary.Entries.Where(game =>
        !game.Hidden && (game.SteamId is null || !excludedSteamRoots.Contains(game.Root)));
    private string? librarySelectedExe;
    private Version? latestLibraryAddon;
    private DateTimeOffset latestLibraryAddonUtc;
    private CancellationTokenSource? libraryScan;
    private bool libraryLaunching;
    private readonly Dictionary<string, ImageSource?> libraryIcons = new(StringComparer.OrdinalIgnoreCase);
    private string? libraryMessage;
    private static readonly string[] LibraryFilters = ["All games", "Has addon", "Needs attention", "Updates available", "Not checked", "Unavailable", "Favorites only"];
    private static readonly string[] LibrarySorts = ["Name (A–Z)", "Name (Z–A)", "Most recently checked"];

    private void IntegrateDiscoveredGames()
    {
        detectedSteam.Clear();
        foreach (var game in games.Where(game => GameLibrary.ValidAppId(game.AppId)))
            detectedSteam.TryAdd(game.Path, game.AppId);
        try
        {
            gameLibrary.MergeSteam(games.Where(game => GameLibrary.ValidAppId(game.AppId))
                .Select(game => new LibraryGame(game.Path, game.Name, game.AppId)));
        }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { libraryMessage = "The saved game library could not be opened."; }

        foreach (var entry in gameLibrary.Entries)
        {
            var existing = games.FirstOrDefault(game => SamePath(game.Path, entry.Root));
            if (entry.Hidden || entry.SteamId is not null && excludedSteamRoots.Contains(entry.Root))
            {
                if (existing is not null) games.Remove(existing);
            }
            else if (existing is null)
                games.Add(new Game(entry.Name, entry.Root, "manual"));
        }
    }

    private static bool SamePath(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private LibraryGame WithCurrentLibraryTarget(LibraryGame game)
    {
        var selected = SamePath(selectedGameRoot, game.Root) && HasCurrentExecutable();
        var executable = selected ? selectedExe : game.Executable ?? applicationPreferences.ConfirmedExe(game.Root);
        var api = SamePath(executable, game.Executable) ? game.Api : ReShadeGraphicsApi.Unknown;
        return game with { Executable = executable, Api = api };
    }

    private void RememberLibraryApi()
    {
        // The picker is cleared during navigation. A concrete choice is evidence; a transient reset is not.
        if (replayingNavigation || ReShadeApi == ReShadeGraphicsApi.Unknown || selectedGameRoot is not { } root ||
            !HasCurrentExecutable() || gameLibrary.Find(root) is not { } game) return;
        if (SamePath(game.Executable, selectedExe) && game.Api == ReShadeApi) return;
        try { gameLibrary.Upsert(game with { Executable = selectedExe, Api = ReShadeApi }); }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { libraryMessage = "The game library could not be saved."; }
    }

    private void MarkLibraryGameChanged(string root, DateTimeOffset changed)
    {
        try { gameLibrary.MarkChanged(root, changed); }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { libraryMessage = "The game library could not be saved."; }
        if (GameLibraryPage.Visibility == Visibility.Visible) RefreshLibrary();
        if (SamePath(selectedGameRoot, root)) RenderShellGameContext();
    }

    private void SaveLibraryEntry(LibraryGame game)
    {
        try { gameLibrary.Upsert(game); }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex))
        {
            libraryMessage = "The game library could not be saved.";
            RefreshLibrary();
            throw;
        }
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (AnyFileOperationBusy) return;
        GameLibraryPage.Content ??= BuildGameLibrary();
        SetPage(AppPage.Library);
        RefreshLibrary();
    }

    private static Button AddLibraryButton(Panel panel, string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 5), Padding = new Thickness(12, 6, 12, 6) };
        button.Click += (_, _) => action();
        panel.Children.Add(button);
        return button;
    }

    private ImageSource? LibraryIcon(LibraryGame game)
    {
        if (game.Executable is not { } path || !GameLibrary.ValidExecutable(game.Root, path)) return null;
        if (libraryIcons.TryGetValue(path, out var cached)) return cached;
        ImageSource? image = null;
        var handles = new IntPtr[1];
        try
        {
            if (ExtractIconEx(path, 0, handles, IntPtr.Zero, 1) == 1 && handles[0] != IntPtr.Zero)
            {
                image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(handles[0], Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
            }
        }
        catch (Exception error) when (GameLibrary.IsStorageError(error) || error is Win32Exception or InvalidOperationException) { }
        finally { if (handles[0] != IntPtr.Zero) DestroyIcon(handles[0]); }
        if (libraryIcons.Count >= 256) libraryIcons.Clear();
        libraryIcons[path] = image;
        return image;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW")]
    private static extern uint ExtractIconEx(string path, int index, [Out] IntPtr[] large, IntPtr small, uint count);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    private static string ApiName(ReShadeGraphicsApi api) => api switch
    {
        ReShadeGraphicsApi.Direct3D11 => "Direct3D 11", ReShadeGraphicsApi.Direct3D12 => "Direct3D 12", ReShadeGraphicsApi.Vulkan => "Vulkan", _ => "Unknown API"
    };
    private void AddManualLibraryGame()
    {
        if (AnyFileOperationBusy || libraryLaunching) return;
        var picker = new OpenFileDialog { Title = "Select the game's executable", Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true };
        if (ShowNativeDialog(picker, this) != true) return;
        var existing = gameLibrary.Entries.Where(entry => StreamlineStagingEvidenceService.IsStrictChild(entry.Root, picker.FileName))
            .OrderByDescending(entry => entry.Root.Length).FirstOrDefault();
        var selectedRoot = existing?.Root;
        if (selectedRoot is null)
        {
            var folder = new OpenFolderDialog { Title = "Select the game folder", InitialDirectory = Path.GetDirectoryName(picker.FileName) };
            if (ShowNativeDialog(folder, this) != true) return;
            selectedRoot = folder.FolderName;
        }
        LibraryAction(() =>
        {
            var root = GameLibrary.SafeRoot(selectedRoot);
            if (!GameLibrary.ValidExecutable(root, picker.FileName, verifyPe: true))
                throw new InvalidDataException("Choose an existing Windows .exe file.");
            var added = existing ?? new LibraryGame(root, Path.GetFileNameWithoutExtension(picker.FileName));
            var registered = added with { Hidden = false, Executable = picker.FileName, Api = ReShadeGraphicsApi.Unknown,
                LaunchExecutable = added.SteamId is null ? added.LaunchExecutable ?? picker.FileName : null };
            SaveLibraryEntry(registered);
            if (!games.Any(game => SamePath(game.Path, root)))
                games.Add(new Game(registered.Name, root, detectedSteam.GetValueOrDefault(root) ?? "manual"));
        });
    }

    private void ChooseLibraryExecutable(LibraryGame game, bool launch)
    {
        if (AnyFileOperationBusy || libraryLaunching || !Directory.Exists(game.Root)) return;
        var picker = new OpenFileDialog
        {
            Title = launch ? "Choose launch executable" : "Choose component executable",
            Filter = "Windows executable (*.exe)|*.exe", CheckFileExists = true, InitialDirectory = game.Root
        };
        if (ShowNativeDialog(picker, this) != true) return;
        LibraryAction(() =>
        {
            if (!GameLibrary.ValidExecutable(game.Root, picker.FileName, verifyPe: true))
                throw new InvalidDataException("The executable must be inside the registered game folder.");
            var edited = launch ? game with { LaunchExecutable = picker.FileName }
                : game with { Executable = picker.FileName, Api = ReShadeGraphicsApi.Unknown };
            SaveLibraryEntry(edited);
            if (!launch && SamePath(selectedGameRoot, game.Root))
            {
                SetExe(picker.FileName);
                ReShadeView.ApiPicker.SelectedIndex = -1;
                RememberConfirmedExecutable();
            }
        });
    }

    private void RemoveLibraryGame(LibraryGame game)
    {
        if (AnyFileOperationBusy || libraryLaunching ||
            !ShowThemeConfirmation("Remove from game library", "Game files, backups and history are kept.")) return;
        LibraryAction(() =>
        {
            gameLibrary.Remove(game);
            var existing = games.FirstOrDefault(entry => SamePath(entry.Path, game.Root));
            if (existing is not null) games.Remove(existing);
        });
    }

    private void OpenLibraryFolder(LibraryGame game)
    {
        LibraryAction(() =>
        {
            if (!Directory.Exists(game.Root)) throw new DirectoryNotFoundException("The game folder is unavailable.");
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(game.Root)!, game.Root);
            using var process = Process.Start(new ProcessStartInfo(game.Root) { UseShellExecute = true });
        });
    }

    private void LibraryAction(Action work)
    {
        try { work(); RefreshLibrary(); }
        catch (Exception error) when (GameLibrary.IsStorageError(error) || error is Win32Exception)
        { ShowThemeDialog("Game Library", LocalizedPresentation.Language.Translate(error.Message), true); }
    }

    private bool UseLibraryGame(LibraryGame game)
    {
        if (AnyFileOperationBusy || !Directory.Exists(game.Root)) return false;
        var entry = games.FirstOrDefault(item => SamePath(item.Path, game.Root));
        if (entry is null) return false;
        if (GameLibrary.ValidExecutable(game.Root, game.Executable))
        {
            librarySelectedExe = game.Executable;
            try
            {
                if (!ReferenceEquals(GamesCombo.SelectedItem, entry)) GamesCombo.SelectedItem = entry;
                else if (!SamePath(selectedExe, game.Executable)) SetExe(game.Executable!);
                ReShadeView.ApiPicker.SelectedIndex = game.Api == ReShadeGraphicsApi.Unknown ? -1 : (int)game.Api - 1;
                if (!replayingNavigation) RememberConfirmedExecutable();
            }
            finally { librarySelectedExe = null; }
        }
        else GamesCombo.SelectedItem = entry;
        return SamePath(selectedGameRoot, game.Root);
    }

    private void ManageLibraryGame(LibraryGame game, HealthArea area)
    {
        if (!UseLibraryGame(game)) return;
        switch (area)
        {
            case HealthArea.Settings: MfgSettings_Click(this, new RoutedEventArgs()); break;
            case HealthArea.ReShade: ReShade_Click(this, new RoutedEventArgs()); break;
            case HealthArea.Recovery: OpenRecoveryPage(); break;
            case HealthArea.Intel:
                SetComponentsProvider(true);
                SetPage(AppPage.NvidiaComponents);
                break;
            case HealthArea.Nvidia:
                SetNvidiaSubpage(NvidiaSubpage.Components);
                SetPage(AppPage.NvidiaComponents);
                break;
            default: OpenDiagnosticsPage(); break;
        }
    }

    private BackupRestoreService? ReadLibraryRecovery(string root)
    {
        var path = BackupStoreForRoot(root);
        return Directory.Exists(path) ? new BackupRestoreService(path) : null;
    }

    private async Task RunLibraryChecksAsync(LibraryGame? one)
    {
        if (libraryScan is not null || AnyFileOperationBusy || libraryLaunching) return;
        using var request = new CancellationTokenSource();
        libraryScan = request;
        libraryCancel!.Visibility = Visibility.Visible;
        try
        {
            LoadSettingsCatalog();
            var service = new GameHealthService(mfgUnlockSettings.Catalog, ReadLibraryRecovery);
            var gamesToCheck = one is not null ? [WithCurrentLibraryTarget(one)] :
                VisibleLibraryGames().Select(WithCurrentLibraryTarget).ToArray();
            var latest = DateTimeOffset.UtcNow - latestLibraryAddonUtc < TimeSpan.FromHours(24) ? latestLibraryAddon : null;
            var count = 0;
            void Progress() => libraryProgress!.Text = LocalizedPresentation.Language.Format("Checked {0} of {1} games", count, gamesToCheck.Length);
            Progress();
            await GameHealthService.ScanBatchAsync(gamesToCheck,
                (entry, token) => Task.Run(() =>
                {
                    var executable = entry.Executable;
                    if (executable is null && Directory.Exists(entry.Root))
                        executable = GameExecutableSelection.Automatic(entry.Root, entry.SteamId ?? "manual",
                            ExecutableCandidatePolicy.Discover(entry.Root), confirmed: null);
                    token.ThrowIfCancellationRequested();
                    return service.ScanAsync(entry with { Executable = executable }, latest, token);
                }, token),
                (entry, result) =>
                {
                    // A result belongs to the captured target, never to the current selector.
                    var saved = gameLibrary.Find(entry.Root);
                    if (saved is not null && !saved.Hidden && saved.ChangedUtc == entry.ChangedUtc &&
                        SamePath(WithCurrentLibraryTarget(saved).Executable, entry.Executable)
                        && WithCurrentLibraryTarget(saved).Api == entry.Api
                        && (result.AddonEvidence is null || result.AddonEvidence.IsCurrent())
                        && (saved.Health is null || saved.Health.InspectionStartedUtc <= result.InspectionStartedUtc))
                    {
                        SaveLibraryEntry(saved with { Health = result, Executable = result.Executable, Api = result.Api });
                        if (SamePath(selectedGameRoot, entry.Root)) RenderShellGameContext();
                    }
                    count++;
                    RefreshLibrary();
                    Progress();
                }, request.Token);
            libraryMessage = null;
        }
        catch (OperationCanceledException) { libraryMessage = "Health check cancelled."; }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex)) { libraryMessage = "The game health check could not finish."; }
        finally
        {
            libraryScan = null;
            libraryCancel.Visibility = Visibility.Collapsed;
            if (libraryMessage is not null) RefreshLibrary();
        }
    }

    private bool LaunchBlocked() => AnyFileOperationBusy || manualDllBusy;

    private ProcessStartInfo? LibraryLaunchTarget(LibraryGame game) => LibraryLauncher.Resolve(game,
        GameLibrary.ConfirmSteamInstallation(game.Root, detectedSteam.GetValueOrDefault(game.Root)));

    private bool CanShowLibraryLaunch(LibraryGame game) => game.SteamId is { } id
        ? detectedSteam.GetValueOrDefault(game.Root) == id && LibraryLauncher.AvailableRoot(game.Root)
        : GameLibrary.ValidExecutable(game.Root, game.Executable) && GameLibrary.ValidExecutable(game.Root, game.LaunchExecutable);

    private static bool RunningInSteamFolder(string root)
    {
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName is { } executable &&
                        StreamlineStagingEvidenceService.IsStrictChild(root, executable))
                        return true;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        return false;
    }

    private LibraryGame? CurrentLibraryGame()
    {
        if (selectedGameRoot is not { } root || GamesCombo.SelectedItem is not Game selected) return null;
        var game = gameLibrary.Find(root) ?? new LibraryGame(root, selected.Name, detectedSteam.GetValueOrDefault(root), selectedExe);
        return WithCurrentLibraryTarget(game);
    }

    private async void ShellLaunchGame_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentLibraryGame() is not { } game) return;
        if (game.SteamId is null && game.LaunchExecutable is null)
        {
            OpenLibrary_Click(sender, e);
            ShowThemeDialog("Game Library", "Choose a launch executable in the game library.");
            return;
        }
        await LaunchLibraryGameAsync(game);
    }

    private async Task LaunchLibraryGameAsync(LibraryGame game)
    {
        if (libraryLaunching) return;
        libraryLaunching = true;
        try
        {
            var currentExe = game.Executable;
            var hasDraft = currentExe is not null && (SamePath(currentExe, mfgSettingsExePath)
                ? PendingMfgEdits().Length != 0 : mfgDrafts.ContainsKey(currentExe));
            async Task<bool> Save()
            {
                if (!UseLibraryGame(game) || !SamePath(selectedExe, currentExe)) return false;
                if (!SamePath(mfgSettingsExePath, selectedExe)) await LoadMfgSettingsAsync();
                return SamePath(currentExe, selectedExe) && SamePath(currentExe, mfgSettingsExePath) &&
                    PendingMfgEdits().Length != 0 && await SaveMfgSettingsAsync(confirm: false);
            }
            bool Running()
            {
                var targets = new[] { currentExe, game.LaunchExecutable }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
                return targets.Any(exe => IsSelectedGameProcessRunning(exe, out _)) ||
                    game.SteamId is not null && !GameLibrary.ValidExecutable(game.Root, currentExe) && RunningInSteamFolder(game.Root);
            }
            var outcome = await LibraryLauncher.RequestAsync(() => LibraryLaunchTarget(game),
                LaunchBlocked, Running, () => hasDraft ? ChooseLaunchAction() : LaunchChoice.WithoutSaving, Save, request =>
                {
                    using var process = Process.Start(request);
                });
            if (outcome == LaunchOutcome.Cancelled) return;
            var message = outcome switch
            {
                LaunchOutcome.Requested => "Launch request sent. The game and MFG activity are not confirmed.",
                LaunchOutcome.AlreadyRunning => "The selected game appears to be running.",
                LaunchOutcome.Blocked => "Finish the active operation before launching a game.",
                LaunchOutcome.SaveFailed => "Settings were not saved. The game was not launched.",
                _ => game.SteamId is not null ? "The Steam launch target could not be confirmed." :
                    "Choose an accessible component executable and a confirmed launch target."
            };
            libraryMessage = message;
            SetStatus(LocalizedPresentation.Language.Lookup(message));
            RefreshLibrary();
            if (outcome != LaunchOutcome.Requested) ShowThemeDialog("Game Library", message);
        }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex) || ex is Win32Exception)
        { ShowThemeDialog("Game Library", "The launch request failed. Check the game's launcher.", true); }
        finally { libraryLaunching = false; }
    }

    private LaunchChoice ChooseLaunchAction()
    {
        var choice = LaunchChoice.Cancel;
        var content = new StackPanel();
        content.Children.Add(ToolText("This game has unsaved MFG settings."));
        var actions = new WrapPanel();
        Window? dialog = null;
        void Add(string label, LaunchChoice result) => AddLibraryButton(actions, label, () => { choice = result; dialog!.Close(); });
        Add("Save and launch", LaunchChoice.Save);
        Add("Launch without saving", LaunchChoice.WithoutSaving);
        Add("Cancel", LaunchChoice.Cancel);
        content.Children.Add(actions);
        dialog = CreateInfoDialog("Launch game", content, 620);
        dialog.ShowDialog();
        return choice;
    }
}

