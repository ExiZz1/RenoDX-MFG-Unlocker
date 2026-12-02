using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private sealed record LibraryLocation(string Query, int Filter, int Sort, bool List, double Offset);
    private sealed record NavigationLocation(AppPage Page, string? Root, string? Exe, ReShadeGraphicsApi Api,
        MfgSection Section, MfgSettingsCategory Category, bool Intel, bool SdkPackages, string? RecoveryTransaction,
        string? DiagnosticsSection, LibraryLocation? Library)
    {
        // Selection and tabs belong to a page snapshot, not to the navigation timeline.
        internal static bool Same(NavigationLocation a, NavigationLocation b) => a.Page == b.Page;
    }

    private readonly PageHistory<NavigationLocation> pageHistory = new(NavigationLocation.Same);
    private AppPage activePage;
    private bool replayingNavigation;

    private static bool GamePage(AppPage page) => page is AppPage.Home or AppPage.Diagnostics or AppPage.Recovery
        or AppPage.MfgSettings or AppPage.NvidiaComponents or AppPage.AdvancedRuntime or AppPage.DllInstallation or AppPage.ReShade;

    private NavigationLocation CaptureNavigation()
    {
        var mfg = activePage == AppPage.MfgSettings;
        var sdk = activePage == AppPage.NvidiaComponents;
        return new(activePage, GamePage(activePage) ? selectedGameRoot : null, GamePage(activePage) ? selectedExe : null,
            ReShadeApi, mfg ? currentMfgSection : MfgSection.Parameters, mfg ? mfgCategory : MfgSettingsCategory.General,
            sdk && IntelSdkView.Visibility == Visibility.Visible, sdk && streamlineShowingPackages,
            activePage == AppPage.Recovery ? recoveryHistoryTransaction : null,
            activePage == AppPage.Diagnostics ? navigationDiagnosticsPanel?.Section : null,
            activePage == AppPage.Library && librarySearch is not null ? new(librarySearch.Text, libraryFilter, librarySort,
                LibraryListMode, libraryViewport?.VerticalOffset ?? 0) : null);
    }

    private void InitializePageHistory()
    {
        CommandBindings.Add(new CommandBinding(NavigationCommands.BrowseBack, (_, _) => MoveNavigation(-1),
            (_, e) => { e.CanExecute = CanMoveNavigation(-1); e.Handled = true; }));
        CommandBindings.Add(new CommandBinding(NavigationCommands.BrowseForward, (_, _) => MoveNavigation(1),
            (_, e) => { e.CanExecute = CanMoveNavigation(1); e.Handled = true; }));
        InputBindings.Add(new KeyBinding(NavigationCommands.BrowseBack, Key.Left, ModifierKeys.Alt));
        InputBindings.Add(new KeyBinding(NavigationCommands.BrowseForward, Key.Right, ModifierKeys.Alt));
        RecordNavigation();
    }

    private void RefreshNavigationLanguage()
    {
        var language = LocalizedPresentation.Language;
        ShellBackButton.ToolTip = language.Lookup("Back");
        ShellForwardButton.ToolTip = language.Lookup("Forward");
        AutomationProperties.SetName(ShellBackButton, (string)ShellBackButton.ToolTip);
        AutomationProperties.SetName(ShellForwardButton, (string)ShellForwardButton.ToolTip);
    }

    private void UpdateNavigationSnapshot()
    {
        if (!replayingNavigation) pageHistory.Update(CaptureNavigation());
    }

    private void RecordNavigation()
    {
        if (replayingNavigation) return;
        pageHistory.Visit(CaptureNavigation());
        CommandManager.InvalidateRequerySuggested();
    }

    private bool NavigationTargetAvailable(NavigationLocation location) =>
        location.Root is null || gameLibrary.Find(location.Root) is { Hidden: false } game &&
            (game.SteamId is null || !excludedSteamRoots.Contains(game.Root)) &&
            Directory.Exists(location.Root) &&
            (location.Exe is null || GameLibrary.ValidExecutable(location.Root, location.Exe));

    private bool NavigationBusy => replayingNavigation || AnyFileOperationBusy || libraryLaunching || manualDllBusy || intelSdkBusy || streamlineBusy;
    private bool CanMoveNavigation(int direction) => !NavigationBusy && pageHistory.CanMove(direction, NavigationTargetAvailable);

    private void MoveNavigation(int direction)
    {
        if (NavigationBusy) return;
        UpdateNavigationSnapshot();
        replayingNavigation = true;
        try { pageHistory.Move(direction, NavigationTargetAvailable, ApplyNavigation); }
        finally
        {
            replayingNavigation = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private bool ApplyNavigation(NavigationLocation location)
    {
        if (GamePage(location.Page) && (!SamePath(location.Root, selectedGameRoot) || location.Exe is not null && !SamePath(location.Exe, selectedExe)))
        {
            if (mfgSettingRows.Concat(xeMfgSettingRows).Any(row => row.HasPendingValue))
            {
                ShowThemeDialog("MFG Settings", "Save or discard pending settings before switching games.");
                return false;
            }
            if (location.Root is null) GamesCombo.SelectedItem = null;
            else
            {
                var game = VisibleLibraryGames().FirstOrDefault(candidate => SamePath(candidate.Root, location.Root));
                if (game is null || !UseLibraryGame(game with { Executable = location.Exe, Api = location.Api })) return false;
            }
        }

        switch (location.Page)
        {
            case AppPage.Library:
                GameLibraryPage.Content ??= BuildGameLibrary();
                if (location.Library is { } library)
                {
                    libraryFilter = library.Filter;
                    librarySort = library.Sort;
                    navigationLibraryList = library.List;
                    librarySearch!.Text = library.Query;
                }
                SetPage(AppPage.Library);
                RefreshLibrary();
                if (location.Library is { } view)
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                    {
                        if (activePage == AppPage.Library) libraryViewport?.ScrollToVerticalOffset(view.Offset);
                    }));
                break;
            case AppPage.Diagnostics:
                OpenDiagnosticsPage();
                if (location.DiagnosticsSection is { } section) navigationDiagnosticsPanel?.SelectSection(section);
                break;
            case AppPage.Recovery: OpenRecoveryPage(location.RecoveryTransaction); break;
            case AppPage.Preferences: OpenPreferencesPage(); break;
            case AppPage.MfgSettings:
                ShowMfgSection(location.Section);
                mfgCategory = location.Category;
                UpdateMfgCategoryPresentation();
                _ = OpenMfgSettingsAsync();
                break;
            case AppPage.NvidiaComponents:
                SetNvidiaSubpage(location.SdkPackages ? NvidiaSubpage.StreamlineSdks : NvidiaSubpage.Components);
                SetComponentsProvider(location.Intel);
                SetPage(location.Page);
                break;
            case AppPage.DllInstallation:
                SetPage(location.Page);
                if (DllInstallationPage.Content is null) SetupWizard_Click(this, new RoutedEventArgs());
                break;
            default: SetPage(location.Page); break;
        }
        return activePage == location.Page;
    }
}
