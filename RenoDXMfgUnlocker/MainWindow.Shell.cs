using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private enum MfgSection { Parameters, Profiles, History, Sources }
    private bool? shellCollapsedPreference;
    private bool shellCollapsed;
    private MfgSection currentMfgSection;
    private const double SidebarCollapseWidth = 1080;

    private void InitializeShell()
    {
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) RenderShellNavigation(e.NewSize.Width);
        };
        ReShadeView.ApiPicker.SelectionChanged += (_, _) => RenderShellGameContext();
        EventHandler refreshLanguage = (_, _) =>
        {
            if (Dispatcher.CheckAccess()) RefreshShellLanguage();
            else Dispatcher.BeginInvoke(new Action(RefreshShellLanguage));
        };
        LocalizedPresentation.Language.Changed += refreshLanguage;
        Closed += (_, _) => LocalizedPresentation.Language.Changed -= refreshLanguage;
        RefreshShellLanguage();
        SetShellNavSelection(AppPage.Home);
        ShowMfgSection(MfgSection.Parameters);
        InitializePageHistory();
    }

    private void RefreshShellLanguage()
    {
        RenderShellNavigation(ActualWidth > 0 ? ActualWidth : Width);
        RefreshNavigationLanguage();
        RefreshWindowCommandLanguage();
        RenderShellGameContext();
        refreshRecoveryLanguage?.Invoke();
        foreach (var tab in MfgSectionNavigation.Children.OfType<Button>())
            AutomationProperties.SetName(tab, LocalizedPresentation.Language.Lookup((string)tab.Tag));
        if (currentMfgSection == MfgSection.History) PopulateMfgHistorySection();
    }

    private void RefreshWindowCommandLanguage()
    {
        SetLabel(MinimizeWindowButton, "Minimize window");
        SetLabel(MaximizeRestoreButton, WindowState == WindowState.Maximized ? "Restore window" : "Maximize");
        SetLabel(CloseWindowButton, "Close window");

        static void SetLabel(Button button, string key)
        {
            LocalizedPresentation.SetPreserveOriginal(button, true);
            var label = LocalizedPresentation.Language.Lookup(key);
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
        }
    }

    private void ShellToggle_Click(object sender, RoutedEventArgs e)
    {
        shellCollapsedPreference = !shellCollapsed;
        RenderShellNavigation(ActualWidth > 0 ? ActualWidth : Width);
    }

    private void RenderShellNavigation(double width)
    {
        shellCollapsed = shellCollapsedPreference ?? width < SidebarCollapseWidth;
        var columnWidth = shellCollapsed ? 66 : 190;
        ShellSidebarColumn.Width = new GridLength(columnWidth);
        ShellNavigation.MaxWidth = columnWidth - 17; // Sidebar border and DockPanel margins.
        ShellNavigationScroll.VerticalScrollBarVisibility = shellCollapsed ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
        ShellToggleButton.Padding = shellCollapsed ? new Thickness(7, 3, 7, 3) : new Thickness(10, 5, 10, 5);
        var language = LocalizedPresentation.Language;
        var toggleLabel = language.Lookup(shellCollapsed ? "Expand navigation" : "Collapse navigation");
        AutomationProperties.SetName(ShellToggleButton, toggleLabel);
        ShellToggleButton.ToolTip = toggleLabel;
        foreach (var child in ShellNavigation.Children)
        {
            if (child is TextBlock group)
                group.Visibility = shellCollapsed ? Visibility.Collapsed : Visibility.Visible;
            if (child is not Button { Content: Grid item, Tag: string label } button) continue;
            button.Padding = shellCollapsed ? new Thickness(7, 3, 7, 3) : new Thickness(10, 5, 10, 5);
            item.Children[1].Visibility = shellCollapsed ? Visibility.Collapsed : Visibility.Visible;
            item.HorizontalAlignment = shellCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            var display = language.Lookup(label);
            AutomationProperties.SetName(button, display);
            button.ToolTip = display;
        }
    }

    private void SetShellNavSelection(AppPage page)
    {
        var selected = page switch
        {
            AppPage.Home => HomeNavButton,
            AppPage.Library => GameLibraryNavButton,
            AppPage.ReShade => ReShadeNavButton,
            AppPage.DllInstallation => DllInstallationNavButton,
            AppPage.NvidiaComponents or AppPage.AdvancedRuntime => NvidiaComponentsNavButton,
            AppPage.MfgSettings => MfgSettingsNavButton,
            AppPage.Community => ShellCommunityButton,
            AppPage.Guide => ShellGuideButton,
            AppPage.Diagnostics => ShellDiagnosticsButton,
            AppPage.Recovery => ShellRecoveryButton,
            AppPage.Preferences => ApplicationSettingsNavButton,
            _ => AboutNavButton
        };
        foreach (var button in ShellNavigation.Children.OfType<Button>())
            SetShellSelection(button, ReferenceEquals(button, selected));
    }

    private void SetShellSelection(Button button, bool active)
    {
        button.Background = active ? (Brush)FindResource("ShellAccentSurface") : Brushes.Transparent;
        button.BorderBrush = active ? (Brush)FindResource("ShellAccentLine") : Brushes.Transparent;
    }

    private void RenderShellGameContext() => RenderShellGameContextCore(requestInspection:true);

    private void RenderShellGameContextCore(bool requestInspection)
    {
        if (ShellGameName is null || GamesCombo is null) return;
        var language = LocalizedPresentation.Language;
        var game = GamesCombo.SelectedItem as Game;
        var exe = HasCurrentExecutable() ? selectedExe : null;
        var libraryGame = CurrentLibraryGame();
        var libraryReport = libraryGame is not null && LibraryState(libraryGame) == LibraryCheckState.Checked
            ? libraryGame.Health : null;
        ShellLaunchGame.IsEnabled = libraryGame is not null && CanShowLibraryLaunch(libraryGame);
        var evidence=selectedAddonEvidence;
        var known=evidence is not null && evidence.MatchesTarget(selectedGameRoot,exe);
        if(requestInspection&&!known&&exe is not null)RequestAddonInspection();
        var addonFilePresent = exe is not null && File.Exists(AddonTargetEvidence.AddonPath(exe));

        ShellGameName.Text = game?.Name ?? language.Lookup("Not selected");
        ShellGameName.ToolTip=ShellGameName.Text;
        ShellGameExe.Text = exe is null ? language.Lookup("Not selected") : Path.GetFileName(exe);
        ShellGameExe.ToolTip = exe ?? ShellGameExe.Text;
        ShellGameApi.Text = exe is null ? language.Lookup("Not selected") : ReShadeApi switch
        {
            ReShadeGraphicsApi.Direct3D11 => "Direct3D 11",
            ReShadeGraphicsApi.Direct3D12 => "Direct3D 12",
            ReShadeGraphicsApi.Vulkan => "Vulkan",
            _ => language.Lookup("Not selected")
        };
        if(exe!=null&&homeAssetKind==MfgAssetKind.Helper)ShellGameApi.Text=kitInstalledApi??KitApi.SelectedItem as string??language.Lookup("Not selected");
        ShellGameApi.ToolTip = libraryReport is { ReShadeVersion.Length: > 0 } &&
            libraryReport.ReShadeVersion is not ("—" or "Unknown version")
            ? ShellGameApi.Text + " · " + language.Format("Library scan: {0}", "ReShade " + libraryReport.ReShadeVersion)
            : ShellGameApi.Text;
        ShellGameAddon.Text = !addonFilePresent
            ? language.Lookup(exe is null ? "Not inspected" : "Not found beside EXE")
            : !known||string.IsNullOrEmpty(evidence!.Version)
                ? language.Lookup("File found · version unconfirmed")
                : language.Format("Last inspected version {0}",evidence.Version);
        if(architecture=="x86"&&kitStatus.Length>0)ShellGameAddon.Text=kitTransaction!=null?"Helper64 · "+kitStatus:kitStatus;
        if (standaloneHome is { Files.Length: > 0 })
            ShellGameAddon.Text = (addonFilePresent ? ShellGameAddon.Text + " · " : "") +
                (standaloneHome.Files.Length == 1
                    ? StandaloneLibraryLabel(language, standaloneHome.Files[0].Artifact.Version, Path.GetFileName(standaloneHome.Files[0].Path))
                    : language.Lookup("Several Standalone candidates were found."));
        ShellGameAddon.ToolTip=ShellGameAddon.Text;
        RenderStandaloneControls();
        var source = language.Format("Catalog revision {0}", (signedSettingsBaseline ?? mfgUnlockSettings.Catalog).Revision);
        if (settingsCatalogError is not null) source += " · " + language.Lookup("Review Sources for details");
        MfgSourceSummary.Text = ShellGameAddon.Text + " · " + source;
    }

    private void ShellChangeGame_Click(object sender, RoutedEventArgs e)
    {
        if (AnyFileOperationBusy) return;
        SetPage(AppPage.Home);
        GamesCombo.Focus();
    }

    private void ShellDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (!AnyFileOperationBusy) RuntimeDiagnostics_Click(sender, e);
    }

    private void ShellCommunity_Click(object sender, RoutedEventArgs e) => SetPage(AppPage.Community);

    private void ShellSupportLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: "" }) OpenExternalLink(FeedbackLinks.Repository);
    }

    private void FeedbackDiscussion_Click(object sender, RoutedEventArgs e) =>
        OpenExternalLink(FeedbackLinks.Discussions);

    private void FeedbackIssue_Click(object sender, RoutedEventArgs e) =>
        OpenExternalLink(FeedbackLinks.BugReport(LocalizedPresentation.Language));

    private void MfgSection_Click(object sender, RoutedEventArgs e)
    {
        // Keep the current section reachable, including an in-progress source check's Cancel button.
        if (AnyFileOperationBusy) return;
        if (sender is Button { Tag: string key } && Enum.TryParse<MfgSection>(key, out var section))
            ShowMfgSection(section);
    }

    private void ShowMfgSection(MfgSection section)
    {
        currentMfgSection = section;
        static Visibility When(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
        MfgParameterToolbar.Visibility = MfgSettingsScroll.Visibility = When(section == MfgSection.Parameters);
        MfgProfilesSection.Visibility = When(section == MfgSection.Profiles);
        MfgHistorySection.Visibility = When(section == MfgSection.History);
        MfgSourcesSection.Visibility = When(section == MfgSection.Sources);
        MfgSettingsFooter.Visibility = When(section == MfgSection.Parameters);
        foreach (var button in MfgSectionNavigation.Children.OfType<Button>())
        {
            var isActive = string.Equals(button.Tag as string, section.ToString(), StringComparison.Ordinal);
            button.Background = Brushes.Transparent;
            button.BorderBrush = isActive ? (Brush)FindResource("Purple") : Brushes.Transparent;
            AutomationProperties.SetName(button, LocalizedPresentation.Language.Lookup((string)button.Tag));
        }
        if (section == MfgSection.Profiles) PopulateMfgProfileSection();
        if (section == MfgSection.History) PopulateMfgHistorySection();
        if (section == MfgSection.Sources) UpdateUpstreamPresentation();
    }
}
