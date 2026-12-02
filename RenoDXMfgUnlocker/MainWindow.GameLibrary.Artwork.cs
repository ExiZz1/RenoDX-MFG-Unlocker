using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private sealed record ArtworkTile(LibraryGame Game, FrameworkElement Frame, Image Image, UIElement Fallback);
    private readonly List<ArtworkTile> artworkPending = [];
    private readonly Dictionary<string, ArtworkTile> artworkTiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> artworkEdits = new(StringComparer.OrdinalIgnoreCase);
    private LibraryArtworkService CustomArtwork => new(Path.Combine(localDataRoot, "GameArtwork"));
    private ScrollViewer? artworkViewport;
    private CancellationTokenSource? artworkView;
    private SteamLibraryArtwork? artworkService;
    private readonly LibraryArtworkRequests artworkRequests = new();
    private bool? artworkOnline;
    private int artworkGeneration;
    private DispatcherOperation? artworkQueue;
    private Button? cardsViewButton;
    private Button? listViewButton;
    private Button? artworkOptions;

    private void AddLibraryViewOptions(Panel actions)
    {
        cardsViewButton = LibraryButton("Cards", () => SetLibraryListMode(false), live: true);
        cardsViewButton.Name = "CardsView";
        listViewButton = LibraryButton("List", () => SetLibraryListMode(true), live: true);
        listViewButton.Name = "ListView";
        artworkOptions = LibraryMenu("Steam artwork", "preferences");
        artworkOptions.Name = "ArtworkOptions";
        actions.Children.Add(cardsViewButton);
        actions.Children.Add(listViewButton);
        actions.Children.Add(artworkOptions);
    }

    private void RefreshLibraryViewOptions()
    {
        void Select(Button button, bool active)
        {
            button.Background = SetupWizardView.Brush(active ? "#3B285A" : "#20222C");
            button.BorderBrush = SetupWizardView.Brush(active ? "#B58AF4" : "#343642");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, active ? LT("Selected") : "");
        }
        Select(cardsViewButton!, !LibraryListMode);
        Select(listViewButton!, LibraryListMode);
        var menu = artworkOptions!;
        menu.ToolTip = LT("Steam artwork");
        System.Windows.Automation.AutomationProperties.SetName(menu, LT("Steam artwork"));
        menu.ContextMenu.Items.Clear();
        LibraryMenuItem(menu.ContextMenu, "Download Steam artwork", () =>
            LibraryAction(() => applicationPreferences.SetSteamArtworkOnline(!applicationPreferences.SteamArtworkOnline)),
            applicationPreferences.SteamArtworkOnline, true);
    }

    private void AttachLibraryArtwork(ScrollViewer viewport)
    {
        artworkViewport = viewport;
        viewport.Loaded += (_, _) => QueueLibraryArtwork();
        viewport.ScrollChanged += (_, _) => QueueLibraryArtwork();
        viewport.IsVisibleChanged += (_, _) =>
        {
            if (!viewport.IsVisible) CancelArtworkView();
        };
        Closed += (_, _) => CancelArtworkView();
    }

    private void CancelArtworkView()
    {
        artworkView?.Cancel();
        artworkView?.Dispose();
        artworkView = null;
        artworkRequests.Clear();
    }

    private void RefreshArtworkView()
    {
        if (artworkOnline != applicationPreferences.SteamArtworkOnline)
        {
            CancelArtworkView();
            artworkOnline = applicationPreferences.SteamArtworkOnline;
        }
        artworkGeneration++;
        artworkPending.Clear();
        artworkTiles.Clear();
        artworkView ??= new CancellationTokenSource();
    }

    private Border LibraryIconTile(LibraryGame game, double size)
    {
        var tile = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(8),
            Background = SetupWizardView.Brush("#242030"), VerticalAlignment = VerticalAlignment.Center
        };
        var image = LibraryIcon(game);
        tile.Child = image is null ? LibraryGlyph("library", Math.Min(28, size - 10)) :
            new Image { Source = image, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                MaxHeight = size - 6, MaxWidth = size - 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        return tile;
    }

    private Border BuildLibraryCover(LibraryGame game, bool thumbnail = false)
    {
        var surface = new LibraryCoverFrame { Name = thumbnail ? "LibraryThumbnail" : "LibraryArtworkCover",
            CornerRadius = new CornerRadius(8), Background = SetupWizardView.Brush("#1D202B"),
            Margin = thumbnail ? new Thickness(0, 0, 9, 0) : new Thickness(0, 0, 0, 8), ClipToBounds = true };
        if (thumbnail)
        {
            surface.Width = 120;
            surface.Height = 68;
            surface.VerticalAlignment = VerticalAlignment.Center;
        }
        var layer = new Grid();
        var icon = LibraryIconTile(game, 48);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        layer.Children.Add(icon);
        surface.Child = layer;
        var picture = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        layer.Children.Add(picture);
        var tile = new ArtworkTile(game, surface, picture, icon);
        artworkTiles[game.Root] = tile;
        artworkPending.Add(tile);
        surface.SizeChanged += (_, _) => QueueLibraryArtwork();
        return surface;
    }

    private void QueueLibraryArtwork()
    {
        if (artworkViewport?.IsLoaded != true || artworkView is null || artworkPending.Count == 0 ||
            artworkQueue?.Status == DispatcherOperationStatus.Pending) return;
        artworkQueue = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            var viewport = artworkViewport!;
            if (!viewport.IsVisible || artworkView is null) return;
            foreach (var tile in artworkPending.ToArray())
            {
                if (!tile.Frame.IsVisible) continue;
                Rect bounds;
                try { bounds = tile.Frame.TransformToAncestor(viewport).TransformBounds(new Rect(tile.Frame.RenderSize)); }
                catch (InvalidOperationException) { continue; }
                if (bounds.Height <= 0 || bounds.Bottom < 0 || bounds.Top > viewport.ViewportHeight) continue;
                artworkPending.Remove(tile);
                _ = LoadLibraryArtworkAsync(tile, artworkGeneration, artworkView.Token);
            }
        }));
    }

    private void AddLibraryCoverActions(ContextMenu menu, LibraryGame game)
    {
        LibraryMenuItem(menu, "Set custom cover", () => _ = ChangeLibraryCoverAsync(game, reset: false));
        LibraryMenuItem(menu, "Restore automatic cover", () => _ = ChangeLibraryCoverAsync(game, reset: true));
    }

    private async Task ChangeLibraryCoverAsync(LibraryGame game, bool reset)
    {
        if (!artworkEdits.Add(game.Root)) return;
        try
        {
            var store = CustomArtwork;
            string? source = null;
            if (!reset)
            {
                var picker = new Microsoft.Win32.OpenFileDialog
                {
                    Title = LT("Set custom cover"), Filter = LT("PNG or JPEG image") + "|*.png;*.jpg;*.jpeg", CheckFileExists = true
                };
                if (ShowNativeDialog(picker, this) != true) return;
                source = picker.FileName;
            }
            await Task.Run(() =>
            {
                if (reset) store.Reset(game.Root);
                else store.Import(game.Root, source!);
            });
            if (!artworkTiles.TryGetValue(game.Root, out var tile) || artworkView is null) return;
            var updated = tile with { };
            artworkTiles[game.Root] = updated;
            artworkPending.Remove(tile);
            tile.Image.Source = null;
            tile.Image.Visibility = Visibility.Collapsed;
            tile.Fallback.Visibility = Visibility.Visible;
            artworkPending.Add(updated);
            QueueLibraryArtwork();
        }
        catch (Exception ex) when (GameLibrary.IsStorageError(ex))
        {
            ShowThemeDialog(LT("Game artwork"), LT("The cover could not be changed. Choose a valid PNG or JPEG image up to 4 MiB."), true);
        }
        finally { artworkEdits.Remove(game.Root); }
    }

    private async Task LoadLibraryArtworkAsync(ArtworkTile tile, int generation, CancellationToken token)
    {
        var candidate = detectedSteam.GetValueOrDefault(tile.Game.Root);
        var custom = CustomArtwork;
        artworkService ??= new SteamLibraryArtwork(Path.Combine(localDataRoot, "SteamArtwork"));
        var service = artworkService;
        var roots = librarySteamRoots;
        var online = applicationPreferences.SteamArtworkOnline;
        try
        {
            var picture = await custom.ResolveAsync(tile.Game.Root, async () =>
            {
                if (candidate is null || candidate != tile.Game.SteamId) return null;
                var id = await Task.Run(() => GameLibrary.ConfirmSteamInstallation(tile.Game.Root, candidate), token);
                if (id is null || token.IsCancellationRequested || generation != artworkGeneration) return null;
                return await artworkRequests.Get(id, () => Task.Run(() => service.GetAsync(id, roots, online, token), token));
            }, token);
            if (picture is null || token.IsCancellationRequested || generation != artworkGeneration ||
                !ReferenceEquals(artworkTiles.GetValueOrDefault(tile.Game.Root), tile)) return;
            tile.Image.Source = picture;
            tile.Image.Visibility = Visibility.Visible;
            tile.Fallback.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
    }
}
