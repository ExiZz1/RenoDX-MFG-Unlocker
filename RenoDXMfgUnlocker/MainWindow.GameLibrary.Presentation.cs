using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RenoDXMfgUnlocker;

internal sealed class GameLibraryCardGrid : Panel
{
    public GameLibraryCardGrid() => SetResourceReference(TextBlock.FontSizeProperty, "TypeBody");

    internal bool ListMode { get; set; }
    internal int Columns { get; private set; } = 1;

    protected override Size MeasureOverride(Size constraint)
    {
        var minimum = CardSlotWidth(268);
        Columns = !ListMode && double.IsFinite(constraint.Width)
            ? Math.Min(Math.Max(1, Children.Count), Math.Max(1, (int)(constraint.Width / minimum))) : 1;
        var available = SlotWidth(constraint.Width);
        var width = 0d;
        var height = 0d;
        for (var first = 0; first < Children.Count; first += Columns)
        {
            for (var i = first; i < Math.Min(first + Columns, Children.Count); i++)
            {
                Children[i].Measure(new Size(available, double.PositiveInfinity));
                width = Math.Max(width, Children[i].DesiredSize.Width);
            }
            height += RowHeight(first);
        }
        return new Size(double.IsInfinity(constraint.Width) ? width : constraint.Width, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var width = SlotWidth(size.Width);
        var top = 0d;
        for (var first = 0; first < Children.Count; first += Columns)
        {
            var height = RowHeight(first);
            for (var i = first; i < Math.Min(first + Columns, Children.Count); i++)
                Children[i].Arrange(new Rect((i - first) * width, top, width, height));
            top += height;
        }
        return size;
    }

    private double SlotWidth(double total) => ListMode || !double.IsFinite(total)
        ? total : Math.Min(total / Columns, CardSlotWidth(294));

    private double CardSlotWidth(double width)
    {
        var scale = Math.Max(1, TextBlock.GetFontSize(this) / 13d);
        var gap = TryFindResource("LibraryCardGap") is Thickness thickness ? thickness.Right : 8;
        return width * scale + gap;
    }

    private double RowHeight(int first)
    {
        var height = 0d;
        for (var i = first; i < Math.Min(first + Columns, Children.Count); i++)
            height = Math.Max(height, Children[i].DesiredSize.Height);
        return height;
    }
}

public partial class MainWindow
{
    private readonly List<(FrameworkElement Element, DependencyProperty Property, string Key)> libraryLabels = [];
    private readonly Dictionary<string, Button> libraryMenus = new();
    private readonly TextBlock[] libraryCounts = new TextBlock[3];
    private TextBlock? libraryCompleteness;
    private GameLibraryCardGrid? libraryCards;
    private TextBlock? libraryProgress;
    private TextBox? librarySearch;
    private Button? libraryCancel;
    private int libraryFilter;
    private int librarySort;
    private bool? navigationLibraryList;
    private ScrollViewer? libraryViewport;
    private bool LibraryListMode => navigationLibraryList ?? applicationPreferences.LibraryList;

    private void SetLibraryListMode(bool list) => LibraryAction(() =>
    {
        applicationPreferences.SetLibraryList(list);
        navigationLibraryList = null;
    });

    private UiLocalization LibraryLanguage => LocalizedPresentation.Language;
    private string LT(string key) => LibraryLanguage.Lookup(key);

    private TextBlock LibraryText(string value, int size = 13, bool literal = false)
    {
        var text = new TextBlock { Text = literal ? value : LT(value), TextWrapping = TextWrapping.Wrap }.WithType(size);
        LocalizedPresentation.SetPreserveOriginal(text, true);
        return text;
    }

    private void LocalizeLibraryChrome(FrameworkElement element, DependencyProperty property, string key)
    {
        LocalizedPresentation.SetPreserveOriginal(element, true);
        libraryLabels.Add((element, property, key));
        element.SetCurrentValue(property, LT(key));
    }

    private System.Windows.Shapes.Path LibraryGlyph(string key, double size = 17)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource("Icon_" + key),
            Style = (Style)FindResource("ShellOutline"),
            Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(Shape.StrokeProperty, "Purple");
        return icon;
    }

    private Button LibraryButton(string label, Action action, string? icon = null, bool primary = false, bool live = false)
    {
        var button = new Button { Padding = new Thickness(11, 7, 11, 7), Margin = new Thickness(0, 0, 6, 5) };
        LocalizedPresentation.SetPreserveOriginal(button, true);
        var face = new DockPanel();
        if (icon is not null)
        {
            var glyph = LibraryGlyph(icon);
            glyph.Margin = new Thickness(0, 0, 7, 0);
            face.Children.Add(glyph);
        }
        var caption = LibraryText(label);
        caption.VerticalAlignment = VerticalAlignment.Center;
        face.Children.Add(caption);
        button.Content = face;
        AutomationProperties.SetName(button, LT(label));
        if (live)
        {
            LocalizeLibraryChrome(caption, TextBlock.TextProperty, label);
            LocalizeLibraryChrome(button, AutomationProperties.NameProperty, label);
        }
        if (primary)
        {
            button.Background = SetupWizardView.Brush("#6944BD");
            button.BorderBrush = SetupWizardView.Brush("#9871E7");
        }
        button.Click += (_, _) => action();
        return button;
    }

    private Button LibraryMenu(string label, string icon)
    {
        var button = new Button
        {
            Content = LibraryGlyph(icon), MinWidth = 37, MinHeight = 37,
            Padding = new Thickness(7), Margin = new Thickness(6, 0, 0, 0), ToolTip = LT(label)
        };
        LocalizedPresentation.SetPreserveOriginal(button, true);
        AutomationProperties.SetName(button, LT(label));
        var menu = new ContextMenu { Style = (Style)FindResource("MfgRowContextMenu"), PlacementTarget = button };
        LocalizedPresentation.SetPreserveOriginal(menu, true);
        button.ContextMenu = menu;
        button.Click += (_, _) => menu.IsOpen = true;
        return button;
    }

    private void LibraryMenuItem(ContextMenu menu, string label, Action action, bool isChecked = false, bool checkable = false)
    {
        var item = new MenuItem
        {
            Header = LT(label), Style = (Style)FindResource("MfgRowMenuItem"),
            IsCheckable = checkable, IsChecked = isChecked
        };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private FrameworkElement BuildGameLibrary()
    {
        var page = new Grid();
        page.RowDefinitions.Add(new() { Height = GridLength.Auto });
        page.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var header = new StackPanel();
        var title = LibraryText("Game Library", 24);
        LocalizeLibraryChrome(title, TextBlock.TextProperty, "Game Library");
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 8);
        header.Children.Add(title);
        var counts = new UniformGrid { Columns = 3 };
        var stats = new[] { ("Registered games", "library"), ("Has addon", "components"), ("Updates available", "install") };
        for (var i = 0; i < stats.Length; i++)
        {
            var block = new DockPanel();
            var icon = LibraryGlyph(stats[i].Item2, 22);
            DockPanel.SetDock(icon, Dock.Right);
            icon.Margin = new Thickness(7, 0, 0, 0);
            block.Children.Add(icon);
            var values = new StackPanel();
            libraryCounts[i] = LibraryText("0", 24, literal: true);
            libraryCounts[i].FontWeight = FontWeights.SemiBold;
            values.Children.Add(libraryCounts[i]);
            var label = LibraryText(stats[i].Item1, 12);
            LocalizeLibraryChrome(label, TextBlock.TextProperty, stats[i].Item1);
            label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            values.Children.Add(label);
            block.Children.Add(values);
            var surface = PageSurface(block);
            surface.SetResourceReference(Border.PaddingProperty, "DensityParameterPadding");
            surface.Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0);
            counts.Children.Add(surface);
        }
        header.Children.Add(counts);
        libraryCompleteness = LibraryText("", 12, literal: true);
        libraryCompleteness.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        libraryCompleteness.Margin = new Thickness(0, 4, 0, 4);
        header.Children.Add(libraryCompleteness);

        var searchRow = new DockPanel { Margin = new Thickness(0, 3, 0, 4) };
        foreach (var (key, glyph) in new[] { ("Sort games", "sort"), ("Game status filter", "filter") })
        {
            var menu = LibraryMenu(key, glyph);
            DockPanel.SetDock(menu, Dock.Right);
            searchRow.Children.Add(menu);
            libraryMenus.Add(key, menu);
        }
        var searchUnit = new Grid();
        librarySearch = new TextBox { Name = "GameLibrarySearch", MaxLength = 120, Padding = new Thickness(35, 6, 10, 6) };
        LocalizeLibraryChrome(librarySearch, AutomationProperties.NameProperty, "Search games");
        searchUnit.Children.Add(librarySearch);
        var searchIcon = LibraryGlyph("search");
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(11, 0, 0, 0);
        searchIcon.IsHitTestVisible = false;
        searchUnit.Children.Add(searchIcon);
        var prompt = LibraryText("Search games");
        LocalizeLibraryChrome(prompt, TextBlock.TextProperty, "Search games");
        prompt.IsHitTestVisible = false;
        prompt.Margin = new Thickness(36, 0, 8, 0);
        prompt.VerticalAlignment = VerticalAlignment.Center;
        prompt.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        searchUnit.Children.Add(prompt);
        librarySearch.TextChanged += (_, _) =>
        {
            prompt.Visibility = librarySearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshLibrary();
        };
        searchRow.Children.Add(searchUnit);
        header.Children.Add(searchRow);

        var actions = new WrapPanel();
        actions.Children.Add(LibraryButton("Add game", AddManualLibraryGame, "add", live: true));
        actions.Children.Add(LibraryButton("Check all games", () => _ = RunLibraryChecksAsync(null), "diagnostics", live: true));
        libraryCancel = LibraryButton("Cancel", () => libraryScan?.Cancel(), live: true);
        libraryCancel.Visibility = Visibility.Collapsed;
        actions.Children.Add(libraryCancel);
        AddLibraryViewOptions(actions);
        header.Children.Add(actions);
        libraryProgress = LibraryText("", 12, literal: true);
        libraryProgress.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        header.Children.Add(libraryProgress);
        page.Children.Add(header);

        libraryCards = new GameLibraryCardGrid { Name = "GameLibraryCards", MaxWidth = 1680 };
        var scroll = new ScrollViewer { Content = libraryCards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        libraryViewport = scroll;
        AttachLibraryArtwork(scroll);
        Grid.SetRow(scroll, 1);
        page.Children.Add(scroll);
        EventHandler translated = (_, _) =>
        {
            if (Dispatcher.CheckAccess()) RefreshLibrary();
            else Dispatcher.BeginInvoke(new Action(RefreshLibrary));
        };
        LibraryLanguage.Changed += translated;
        Closed += (_, _) => { LibraryLanguage.Changed -= translated; libraryScan?.Cancel(); };
        return page;
    }

    private void RefreshLibraryMenus()
    {
        void Populate(string key, string[] options, int selected, Action<int> select)
        {
            var button = libraryMenus[key];
            var name = LT(key) + " · " + LT(options[selected]);
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
            button.ContextMenu.Items.Clear();
            for (var i = 0; i < options.Length; i++)
            {
                var index = i;
                LibraryMenuItem(button.ContextMenu, options[index], () => { select(index); RefreshLibrary(); }, selected == index, true);
            }
        }
        Populate("Game status filter", LibraryFilters, libraryFilter, value => libraryFilter = value);
        Populate("Sort games", LibrarySorts, librarySort, value => librarySort = value);
        libraryMenus["Game status filter"].BorderBrush = libraryFilter == 0 ? SetupWizardView.Brush("#343642") : SetupWizardView.Brush("#B58AF4");
        libraryMenus["Sort games"].BorderBrush = librarySort == 0 ? SetupWizardView.Brush("#343642") : SetupWizardView.Brush("#B58AF4");
    }

    private void RefreshLibrary()
    {
        if (libraryCards is null) return;
        foreach (var (element, property, key) in libraryLabels) element.SetCurrentValue(property, LT(key));
        RefreshLibraryMenus();
        RefreshLibraryViewOptions();
        var culture = LibraryLanguage.Culture;
        var now = DateTimeOffset.UtcNow;
        var entries = VisibleLibraryGames().Select(WithCurrentLibraryTarget)
            .Select(game => (Game: game, State: GameHealthReport.State(game, now))).ToArray();
        static bool Finds(LibraryGame game, LibraryCheckState state, params HealthState[] states) =>
            state == LibraryCheckState.Checked && game.Health!.Findings.Any(f => states.Contains(f.State));

        var current = entries.Count(item => item.State == LibraryCheckState.Checked);
        var completed = entries.Count(item => item.Game.Health is not null);
        libraryCounts[0].Text = entries.Length.ToString(culture);
        libraryCounts[1].Text = entries.Count(item => item.State == LibraryCheckState.Checked && item.Game.Health!.AddonFound).ToString(culture);
        libraryCounts[2].Text = entries.Count(item => Finds(item.Game, item.State, HealthState.Update)).ToString(culture);
        libraryCompleteness!.Text = entries.Length == 0 ? "" :
            string.Format(culture, LT("Scanned: {0} of {1} · Current reports: {2}"), completed, entries.Length, current);
        libraryCompleteness.Visibility = entries.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (libraryScan is null) libraryProgress!.Text = libraryMessage is not null ? LibraryLanguage.Translate(libraryMessage) : "";

        RefreshArtworkView();
        var query = librarySearch!.Text.Trim();
        var filtered = entries.Where(item => culture.CompareInfo.IndexOf(item.Game.Name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
            .Where(item => libraryFilter switch
            {
                1 => item.State == LibraryCheckState.Checked && item.Game.Health!.AddonFound,
                2 => item.State == LibraryCheckState.Checked && LibraryNotice(item.Game.Health) is not null,
                3 => Finds(item.Game, item.State, HealthState.Update),
                4 => item.State is LibraryCheckState.NotChecked or LibraryCheckState.NeedsExecutable or LibraryCheckState.OutOfDate,
                5 => item.State == LibraryCheckState.Unavailable,
                6 => item.Game.Favorite,
                _ => true
            });
        var nameOrder = StringComparer.Create(culture, ignoreCase: true);
        var ordered = librarySort switch
        {
            1 => filtered.OrderByDescending(item => item.Game.Name, nameOrder),
            2 => filtered.OrderByDescending(item => item.Game.Health?.ScannedUtc).ThenBy(item => item.Game.Name, nameOrder),
            _ => filtered.OrderBy(item => item.Game.Name, nameOrder)
        };
        libraryCards.Children.Clear();
        libraryCards.ListMode = LibraryListMode;
        libraryCards.MaxWidth = libraryCards.ListMode ? 1680 : double.PositiveInfinity;
        foreach (var item in GameLibrary.FavoritesFirst(ordered, item => item.Game)) libraryCards.Children.Add(BuildLibraryCard(item.Game, item.State));
        if (libraryCards.Children.Count == 0)
            libraryCards.Children.Add(LibraryText(entries.Length == 0 ? "No games are registered." : "No games match the filters."));
        libraryCards.InvalidateMeasure();
        QueueLibraryArtwork();
    }

    private Border BuildLibraryCard(LibraryGame game, LibraryCheckState state)
    {
        var body = new StackPanel { Name = LibraryListMode ? "LibraryListRow" : "LibraryCoverCard" };
        var more = LibraryMenu("More actions", "more");
        var heading = new DockPanel();
        var listMode = LibraryListMode;
        var favorite = BuildLibraryFavoriteButton(game);
        DockPanel.SetDock(favorite, Dock.Right);
        heading.Children.Add(favorite);
        var identity = new StackPanel();
        var name = LibraryText(game.Name, 18, literal: true);
        name.FontWeight = FontWeights.SemiBold;
        identity.Children.Add(name);
        var platform = game.SteamId is null ? LT("Added manually") :
            detectedSteam.GetValueOrDefault(game.Root) == game.SteamId ? "Steam" : LT("Steam installation not confirmed");
        var target = game.Executable is null ? LT("Choose component executable") : System.IO.Path.GetFileName(game.Executable);
        var info = LibraryText(listMode ? platform + " · " + target : platform, 12, literal: true);
        info.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        if (!listMode)
        {
            name.SetResourceReference(TextBlock.FontSizeProperty, "TypeParameter");
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.SetBinding(MaxHeightProperty, new System.Windows.Data.Binding(nameof(TextBlock.FontSize))
            {
                Source = name, Converter = new CardTitleHeight()
            });
            name.ToolTip = game.Name;
            info.ToolTip = target;
        }
        identity.Children.Add(info);
        heading.Children.Add(identity);

        Panel components = listMode ? new UniformGrid { Columns = 3 } : new StackPanel { Name = "LibraryComponentRows" };
        components.Margin = listMode ? new Thickness(0, 0, 0, 4) : new Thickness(0, 8, 0, 6);
        components.Children.Add(ComponentCell("MFG Unlock", game, state, HealthArea.Addon, listMode));
        components.Children.Add(ComponentCell("ReShade", game, state, HealthArea.ReShade, listMode));
        components.Children.Add(ComponentCell("NVIDIA Streamline", game, state, HealthArea.Nvidia, listMode));

        Panel actions = listMode ? new WrapPanel() : new Grid();
        var play = LibraryButton("Launch", () => _ = LaunchLibraryGameAsync(game), "play", primary: true);
        play.Name = "LibraryLaunch";
        play.IsEnabled = CanShowLibraryLaunch(game) && !LaunchBlocked();
        actions.Children.Add(play);
        if (listMode)
            actions.Children.Add(LibraryButton("Manage", () => { if (UseLibraryGame(game)) SetPage(AppPage.Home); }));
        else
        {
            var actionGrid = (Grid)actions;
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition());
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            play.Margin = new Thickness(0, 0, 6, 0);
            play.MinHeight = 37;
            var manage = new Button
            {
                Content = LibraryGlyph("preferences"), ToolTip = LT("Manage"),
                Padding = new Thickness(0), Width = 37, MinHeight = 37
            };
            AutomationProperties.SetName(manage, LT("Manage"));
            manage.Click += (_, _) => { if (UseLibraryGame(game)) SetPage(AppPage.Home); };
            more.VerticalAlignment = VerticalAlignment.Stretch;
            more.Width = 37;
            more.Padding = new Thickness(0);
            Grid.SetColumn(manage, 1);
            Grid.SetColumn(more, 2);
            actions.Children.Add(manage);
            actions.Children.Add(more);
            actions.SizeChanged += (_, _) =>
            {
                manage.Width = more.Width = Math.Max(37, actions.ActualHeight);
            };
        }
        if (listMode)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(11, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(17, GridUnitType.Star) });
            row.Children.Add(BuildLibraryCover(game, thumbnail: true));
            heading.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(heading, 1);
            var right = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
            right.Children.Add(components);
            actions.Children.Add(more);
            right.Children.Add(actions);
            Grid.SetColumn(right, 2);
            row.Children.Add(heading);
            row.Children.Add(right);
            body.Children.Add(row);
        }
        else
        {
            body.Children.Add(BuildLibraryCover(game));
            body.Children.Add(heading);
            body.Children.Add(components);
        }
        if (state != LibraryCheckState.Checked)
        {
            var caption = LibraryText(CheckLabel(state), 12);
            caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            body.Children.Add(caption);
        }
        if (state == LibraryCheckState.Checked && LibraryNotice(game.Health) is { } notice)
            body.Children.Add(LibraryStatus(notice, notice == "Update available" ? HealthState.Update : HealthState.Attention));
        if (state == LibraryCheckState.Checked && game.Health is { } report)
        {
            var checkedOn = LibraryLanguage.Format("Checked on {0}", report.ScannedUtc.ToLocalTime().ToString("g", LibraryLanguage.Culture));
            name.ToolTip = listMode ? checkedOn : game.Name + "\n" + checkedOn;
        }
        LibraryMenuItem(more.ContextMenu, "Refresh game status", () => _ = RunLibraryChecksAsync(game));
        LibraryMenuItem(more.ContextMenu, "Component status", () => ShowLibraryComponentStatus(game.Root));
        LibraryMenuItem(more.ContextMenu, "Open diagnostics", () => ManageLibraryGame(game, HealthArea.Addon));
        if (state == LibraryCheckState.Checked && game.Health?.Findings.Any(f => f.Area == HealthArea.Recovery && f.State == HealthState.Conflict) == true)
            LibraryMenuItem(more.ContextMenu, "Backup & Recovery", () => ManageLibraryGame(game, HealthArea.Recovery));
        if (state == LibraryCheckState.Checked && game.Health?.Findings.Any(f => f.Area == HealthArea.ReShade && f.State == HealthState.Conflict) == true)
            LibraryMenuItem(more.ContextMenu, "ReShade", () => ManageLibraryGame(game, HealthArea.ReShade));
        AddLibraryCoverActions(more.ContextMenu, game);
        LibraryMenuItem(more.ContextMenu, "Open game folder", () => OpenLibraryFolder(game));
        LibraryMenuItem(more.ContextMenu, "Choose component executable", () => ChooseLibraryExecutable(game, false));
        if (game.SteamId is null) LibraryMenuItem(more.ContextMenu, "Choose launch executable", () => ChooseLibraryExecutable(game, true));
        LibraryMenuItem(more.ContextMenu, "Remove from game library", () => RemoveLibraryGame(game));
        FrameworkElement content = body;
        if (!listMode)
        {
            actions.Margin = new Thickness(0, 5, 0, 0);
            DockPanel.SetDock(actions, Dock.Bottom);
            var composition = new DockPanel();
            composition.Children.Add(actions);
            composition.Children.Add(body);
            content = composition;
        }
        var card = PageSurface(content);
        card.VerticalAlignment = listMode ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        card.SetResourceReference(Border.PaddingProperty, "DensityParameterPadding");
        card.SetResourceReference(MarginProperty, "LibraryCardGap");
        return card;
    }

    private Button BuildLibraryFavoriteButton(LibraryGame game)
    {
        var label = LT(game.Favorite ? "Remove game from favorites" : "Add game to favorites");
        var button = new Button
        {
            Style = (Style)FindResource("ShellIconButton"),
            Content = LibraryText(game.Favorite ? "★" : "☆", 18, literal: true),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = label
        };
        LocalizedPresentation.SetPreserveOriginal(button, true);
        AutomationProperties.SetName(button, label);
        if (game.Favorite) button.SetResourceReference(Control.ForegroundProperty, "Purple");
        button.Click += (_, _) => LibraryAction(() =>
        {
            if (gameLibrary.Find(game.Root) is { } current)
                gameLibrary.SetFavorite(game.Root, !current.Favorite);
        });
        return button;
    }

    private sealed class CardTitleHeight : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (double)value * 2.8;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    internal static string? LibraryNotice(GameHealthReport? report)
    {
        var findings = report?.Findings;
        if (findings?.Any(f => f.Area == HealthArea.Addon && f.State == HealthState.Update) == true)
            return "Update available";
        if (findings?.Any(f => f.Area == HealthArea.Settings && f.Message == "The configuration contains invalid values.") == true)
            return "Review MFG settings before saving.";
        return null;
    }

    private FrameworkElement ComponentCell(string title, LibraryGame game, LibraryCheckState state, HealthArea area, bool listMode)
    {
        var heading = LibraryText(title, 12);
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var panel = new StackPanel();
        var report = state == LibraryCheckState.Checked ? game.Health : null;
        var version = area switch
        {
            HealthArea.Addon => report?.AddonEvidence is { } proof && proof.MatchesTarget(game.Root,game.Executable) ? proof.Version : null,
            HealthArea.ReShade => report?.ReShadeVersion,
            _ => report?.StreamlineVersions
        };
        var findings = report?.Findings.Where(f => f.Area == area).ToArray() ?? [];
        var missing = findings.Any(f => f.State == HealthState.Missing);
        var known = !string.IsNullOrWhiteSpace(version) && version is not ("—" or "Unknown version" or "Unknown");
        var value = known ? version! : report is null ? "—" : LT(missing ? "Not detected" : "Not verified");
        if (area == HealthArea.Addon && LibraryStandaloneLabel(game, report) is { } standalone)
            value = known && game.Executable is { } exe && File.Exists(AddonTargetEvidence.AddonPath(exe)) ? value + " · " + standalone : standalone;
        var versionText = LibraryText(value, 13, literal: true);
        versionText.FontWeight = FontWeights.SemiBold;
        panel.Children.Add(versionText);
        if (listMode && known && findings.FirstOrDefault(f => f.State == HealthState.Update) is { } update)
            panel.Children.Add(LibraryStatus("Update available", HealthState.Update, update.Detail));
        else if (listMode && findings.Any(f => f.State == HealthState.Verified && f.Message == "ReShade Full Add-on binary verified on disk."))
            panel.Children.Add(LibraryStatus("Full Add-on verified", HealthState.Verified));
        if (listMode)
        {
            panel.Children.Insert(0, heading);
            panel.Margin = new Thickness(0, 0, 7, 0);
            return panel;
        }
        var row = new Grid();
        row.ColumnDefinitions.Add(new() { Width = new GridLength(5, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(6, GridUnitType.Star) });
        heading.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(heading);
        versionText.ToolTip = value;
        versionText.TextWrapping = TextWrapping.NoWrap;
        versionText.TextTrimming = TextTrimming.CharacterEllipsis;
        panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        foreach (var text in panel.Children.OfType<TextBlock>()) text.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(panel, 1);
        row.Children.Add(panel);
        var surface = PageSurface(row);
        surface.Background = SetupWizardView.Brush("#11131A");
        surface.SetResourceReference(Border.PaddingProperty, "DensityFieldPadding");
        surface.Margin = new Thickness(0, 0, 0, 3);
        return surface;
    }

    private static string CheckLabel(LibraryCheckState state) => state switch
    {
        LibraryCheckState.NeedsExecutable => "Choose component executable",
        LibraryCheckState.OutOfDate => "Check is out of date",
        LibraryCheckState.Unavailable => "Game files unavailable",
        LibraryCheckState.Checked => "Checked",
        _ => "Not checked"
    };

    private TextBlock LibraryStatus(string label, HealthState state, string suffix = "")
    {
        var status = LibraryText(LT(label) + (suffix.Length == 0 ? "" : " · " + suffix), 12, literal: true);
        status.Foreground = SetupWizardView.Brush(state switch
        {
            HealthState.Verified => "#91D9AC",
            HealthState.Update or HealthState.Attention => "#F0C681",
            HealthState.Conflict => "#F2A0A8",
            _ => "#B6B0C1"
        });
        status.FontWeight = FontWeights.SemiBold;
        return status;
    }

}
