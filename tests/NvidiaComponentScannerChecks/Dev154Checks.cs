using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using RenoDXMfgUnlocker;

internal static class Dev154Checks
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev154 MFG segments and language cards measure across eight locales", Composition);
        yield return ("dev154 quick filters keep global query and selected filter count", Filters);
        yield return ("dev154 badge startup and preferences share one update controller", IntegratedUpdates);
        yield return ("dev154 updater cancels isolated downloads and locks navigation only for installation", CancelAndNavigate);
    }

    private static void Assert(bool require, string message)
    {
        if (!require) throw new InvalidOperationException(message);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var item in Find<T>(child)) yield return item;
    }

    private static void Click(MainWindow window, string name) => Click((Button)window.FindName(name));
    private static void Click(Button control) => control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Pump(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(12))
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(2);
        }
        Assert(task.IsCompleted, "Fixture operation timed out.");
        task.GetAwaiter().GetResult();
    }

    private static void Composition() => WpfCheckHost.Run(() =>
    {
        var language = LocalizedPresentation.Language;
        try
        {
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                using var fixture = new Rc1SettingsChecks.Fixture();
                var window = fixture.Window;
                fixture.Edit("Enabled", "0");
                var layout = (FrameworkElement)window.Content;
                var segments = (UniformGrid)window.FindName("MfgCategorySegments");
                var sidebar = typeof(MainWindow).GetMethod("RenderShellNavigation", PrivateInstance)!;
                var collapsedField = typeof(MainWindow).GetField("shellCollapsedPreference", PrivateInstance)!;
                foreach (var target in new[] { new Size(900, 650), new Size(1350, 800) })
                foreach (var collapsed in new[] { true, false })
                {
                    collapsedField.SetValue(window, collapsed);
                    sidebar.Invoke(window, [target.Width]);
                    Click(window, "MfgSettingsNavButton");
                    layout.Measure(target);
                    layout.Arrange(new Rect(target));
                    layout.UpdateLayout();
                    var buttons = segments.Children.OfType<Button>().ToArray();
                    Assert(buttons.Length == 3 && segments.Columns == 3, "MFG segmented control has the wrong number of columns.");
                    Assert(segments.ActualWidth >= ((FrameworkElement)window.FindName("MfgParameterToolbar")).ActualWidth - 12,
                        "The segmented control does not span the toolbar.");
                    Assert(buttons.Max(b => b.ActualWidth) - buttons.Min(b => b.ActualWidth) <= 1.1 &&
                        buttons.Min(b => b.ActualHeight) >= 54, "MFG segments are unequal or too short.");
                    foreach (var button in buttons)
                    {
                        Assert(button.Content is StackPanel { Orientation: Orientation.Vertical } option &&
                            option.Children[0] is System.Windows.Shapes.Path && option.Children[1] is TextBlock label &&
                            label.Text == language.Lookup((string)button.Tag), "An MFG segment lacks a localized label below its icon.");
                    }

                    Click(window, "ApplicationSettingsNavButton");
                    layout.Measure(target);
                    layout.Arrange(new Rect(target));
                    layout.UpdateLayout();
                    var preferences = (ScrollViewer)window.FindName("PreferencesPage");
                    var languages = Find<UniformGrid>(preferences).Single(grid => grid.Children.Count == 8);
                    Assert(languages.Columns == (target.Width == 900 ? 2 : 4) &&
                        languages.Children.OfType<Button>().All(b => b.ActualWidth > 105),
                        $"Language layout failed in {culture} at {target}.");
                    Assert(preferences.ExtentWidth <= preferences.ViewportWidth + 1, "Preferences overflowed the viewport.");
                }
            }
        }
        finally { language.SetCulture("en-US", false); }
    });

    private static void Filters() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var filter = ((Button)window.FindName("MfgFilterButton")).ContextMenu;
        var count = (TextBlock)window.FindName("MfgSearchCount");
        var query = (TextBox)window.FindName("MfgSearchBox");
        var modes = filter.Items.OfType<MenuItem>().Where(item => item.Tag is MfgSettingFilter).ToArray();
        Assert(modes.Length == Enum.GetValues<MfgSettingFilter>().Length, "A filter option is missing.");
        var pending = modes.Single(item => Equals(item.Tag, MfgSettingFilter.Pending));
        pending.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        query.Text = "Enabled";
        Click(window, "MfgFavoritesButton");
        Click(window, "MfgFavoritesButton");
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert(pending.IsChecked && query.Text == "Enabled" && filter.Items.OfType<MenuItem>().First().Header.ToString()!.Contains(count.Text),
            "Toggling favorites lost the previous mode, INI query or result count.");
        Click(window, "MfgSearchClearButton");
        Assert(query.Text == "" && modes.Single(item => Equals(item.Tag, MfgSettingFilter.All)).IsChecked,
            "Clear did not reset the search and filters.");
    });

    private sealed class Transport : HttpMessageHandler
    {
        internal string Tag = "v1.4.0";
        internal bool Offline;
        internal bool WithSignatures;
        internal int Checks;
        internal int Downloads;
        private const long Size = 3;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.Host != "api.github.com")
            {
                Downloads++;
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("The fixture download must be cancelled.");
            }
            Checks++;
            if (Offline) return new(HttpStatusCode.ServiceUnavailable);
            var name = "RenoDX_MFG_Unlocker_" + Tag + "_Windows_x64.zip";
            object Asset(string asset, int id, string? digest) => new
            {
                id, state = "uploaded", name = asset, size = Size, digest,
                browser_download_url = $"{ApplicationUpdateService.WebRoot}/releases/download/{Tag}/{asset}",
                url = $"{ApplicationUpdateService.ApiRoot}/releases/assets/{id}"
            };
            var assets = new List<object> { Asset(name, 1, "sha256:" + Convert.ToHexString(SHA256.HashData(new byte[] { 1, 2, 3 }))) };
            if (WithSignatures)
            {
                assets.Add(Asset(name + ".update.json", 2, null));
                assets.Add(Asset(name + ".sig", 3, null));
            }
            var json = JsonSerializer.Serialize(new[]
            {
                new { id = 1, tag_name = Tag, draft = false, prerelease = false, name = Tag, body = "Fixture release notes",
                    published_at = "2026-11-01T12:00:00Z", html_url = ApplicationUpdateService.WebRoot + "/releases/tag/" + Tag,
                    url = ApplicationUpdateService.ApiRoot + "/releases/1", assets }
            });
            return new(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    private static void IntegratedUpdates() => WpfCheckHost.Run(() =>
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        using var service = new ApplicationUpdateService(http);
        var window = WpfCheckHost.CreateWindow();
        try
        {
            typeof(MainWindow).GetField("applicationUpdates", PrivateInstance)!.SetValue(window, service);
            var startup = typeof(MainWindow).GetMethod("CheckApplicationUpdatesAtLaunchAsync", PrivateInstance)!;
            Pump((Task)startup.Invoke(window, null)!);
            Click(window, "ApplicationUpdateBadge");
            var stage = (ScrollViewer)window.FindName("PreferencesPage");
            var view = Find<ApplicationUpdateView>(stage).Single();
            var bringIntoView = 0;
            view.RequestBringIntoView += (_, _) => bringIntoView++;
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert(stage.Visibility == Visibility.Visible && transport.Checks == 1 &&
                !view.DownloadButton.IsEnabled && !view.InstallButton.IsEnabled &&
                view.VersionText.Text.Contains("Last successful check", StringComparison.Ordinal) && bringIntoView == 1,
                "Startup and badge did not share the older Stable result.");
            var versionText = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            var installed = ApplicationVersion.Parse(versionText)!;
            transport.Tag = FormattableString.Invariant($"v{installed.Major}.{installed.Minor}.{installed.Patch + 1}");
            Pump(view.CheckAsync(true));
            Assert(view.DownloadButton.IsEnabled && view.Notes.Text.Contains("Fixture release notes", StringComparison.Ordinal),
                "Newer eligible release did not enable the integrated download.");
            transport.Offline = true;
            Pump(view.CheckAsync(true));
            Assert(!view.DownloadButton.IsEnabled && !view.InstallButton.IsEnabled &&
                view.VersionText.Text.Contains(transport.Tag, StringComparison.Ordinal) &&
                view.Status.Text.Contains("Update check failed", StringComparison.Ordinal),
                "A failed recheck lost the last result or left an unsafe action enabled.");
        }
        finally { window.Close(); }
    });

    private static void CancelAndNavigate() => WpfCheckHost.Run(() =>
    {
        using var transport = new Transport { Tag = "v1.5.0", WithSignatures = true };
        using var http = new HttpClient(transport);
        using var service = new ApplicationUpdateService(http);
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RenoDX-Dev154", Guid.NewGuid().ToString("N"));
        var view = new ApplicationUpdateView(service, "1.5.0-dev.4", directory, _ => { }, _ => { },
            signingReady: () => true, install: (_, _, _, _, _) => throw new InvalidOperationException("Installation must not run."));
        var window = WpfCheckHost.CreateWindow();
        try
        {
            typeof(MainWindow).GetField("applicationUpdateView", PrivateInstance)!.SetValue(window, view);
            Click(window, "ApplicationSettingsNavButton");
            Pump(view.CheckAsync());
            var download = view.DownloadAsync();
            Assert(view.Busy && !view.Installing && !view.CheckButton.IsEnabled && view.CancelButton.IsEnabled, "Manual download did not take its operation lock.");
            Click(window, "HomeNavButton");
            Assert(((FrameworkElement)window.FindName("HomePage")).Visibility == Visibility.Visible, "Manual download incorrectly blocked navigation.");
            Click(window, "ApplicationSettingsNavButton");
            var preferences = (ScrollViewer)window.FindName("PreferencesPage");
            Assert(Find<ApplicationUpdateView>(preferences).Single() == view, "Navigation replaced the active updater.");
            var checksBeforeAppearance = transport.Checks;
            var downloadsBeforeAppearance = transport.Downloads;
            Find<ComboBox>(preferences).Single(box => box.Name == "AppearanceScale").SelectedValue = 120;
            Click(Find<Button>(preferences).Single(button => button.Name == "ApplyAppearance"));
            Assert(window.FontSize == 15.6 && view.Busy && !download.IsCompleted && view.CancelButton.IsEnabled &&
                transport.Checks == checksBeforeAppearance && transport.Downloads == downloadsBeforeAppearance,
                $"Appearance interrupted or restarted the active download (checks {checksBeforeAppearance}/{transport.Checks}, downloads {downloadsBeforeAppearance}/{transport.Downloads}).");
            Click(view.CancelButton);
            Pump(download);

            var install = view.DownloadAndInstallAsync();
            Assert(view.Installing && view.CancelButton.IsEnabled, "Installation did not take its cancellable lock.");
            Click(window, "HomeNavButton");
            Assert(((FrameworkElement)window.FindName("PreferencesPage")).Visibility == Visibility.Visible, "Navigation escaped the installation lock.");
            Click(view.CancelButton);
            Pump(install);
            Assert(!view.Busy && !view.Installing && view.CheckButton.IsEnabled &&
                (!Directory.Exists(directory) || !Directory.EnumerateFiles(directory).Any()),
                "Cancellation left the view locked or partial files in the download directory.");
        }
        finally { window.Close(); }
    });
}
