using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RenoDXMfgUnlocker;

internal static class Dev155Checks
{
    internal static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("dev155 appearance persistence honors legacy schema and isolates corrupt values", Persistence);
        yield return ("dev155 installed font eligibility, fallback, all scales and densities", Resources);
        yield return ("dev155 apply, discard and reset preserve pending MFG edits and shared updater", ApplyAndReset);
        yield return ("dev155 typography layout at 100 and 130 percent across eight locales", Layout);
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    private static T Named<T>(DependencyObject parent, string name) where T : FrameworkElement =>
        Logical(parent).OfType<T>().Single(item => item.Name == name);

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var item in Logical(child)) yield return item;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Click(MainWindow window, string name) => Click((Button)window.FindName(name));

    private static void Persistence()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RenoDX-Dev155", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "preferences.json");
        try
        {
            File.WriteAllText(path, """{"CheckUpdatesAtLaunch":true,"Executables":{},"Appearance":{"Scale":[],"Density":"40","Typeface":false}}""");
            var preferences = new ApplicationPreferences(path);
            Check(preferences.CheckUpdatesAtLaunch && preferences.Appearance == AppearanceSettings.Default,
                "Malformed appearance fields overrode defaults or discarded old preferences.");
            File.WriteAllText(path, """{"CheckUpdatesAtLaunch":true,"Executables":{},"Appearance":42}""");
            preferences = new ApplicationPreferences(path);
            Check(preferences.CheckUpdatesAtLaunch && preferences.Appearance == AppearanceSettings.Default,
                "An invalid appearance object broke existing preferences.");
            var executable = Path.Combine(directory, "fixture.exe");
            preferences.ConfirmExe(directory, executable);
            var chosen = new AppearanceSettings("Tahoma", 120, InterfaceDensity.Compact);
            preferences.SetAppearance(chosen);
            preferences = new ApplicationPreferences(path);
            Check(preferences.Appearance == chosen && preferences.ConfirmedExe(directory) == executable,
                "The choice or selected EXE was lost on reopen.");
            using (var snapshot = JsonDocument.Parse(File.ReadAllText(path)))
            {
                // v1.4.0 reads the same JSON with this two-field schema.
                var stable = snapshot.RootElement.Deserialize<StablePreferences>();
                Check(stable?.CheckUpdatesAtLaunch == true && stable.Executables[directory] == executable,
                    "Stable no longer reads its original preferences.");
            }
            preferences.SetAppearance(AppearanceSettings.Default);
            preferences = new ApplicationPreferences(path);
            Check(preferences.Appearance == AppearanceSettings.Default && preferences.CheckUpdatesAtLaunch &&
                preferences.ConfirmedExe(directory) == executable, "Reset altered non-appearance preferences.");
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed record StablePreferences(bool CheckUpdatesAtLaunch, Dictionary<string, string> Executables);

    private static void Resources() => WpfCheckHost.Run(() =>
    {
        var installed = AppearanceResources.InstalledFonts;
        Check(installed.Any(name => name == "Segoe UI") && !installed.Any(name => name is "Wingdings" or "Segoe MDL2 Assets"),
            "The font list omitted a standard font or admitted a symbol font.");
        var resources = new ResourceDictionary();
        var testFonts = new[] { "Segoe UI", "Tahoma", "Arial", "Inter", "Roboto", "Segoe UI Variable" }
            .Where(installed.Contains).ToArray();
        Check(testFonts.Length >= 2, "Fewer than two standard font fixtures are available.");
        Console.WriteLine("EVIDENCE dev155 installed and applied interface fonts: " + string.Join(", ", testFonts));
        foreach (var family in testFonts)
        {
            AppearanceResources.Apply(resources, new(family, 100, InterfaceDensity.Normal));
            var selected = (FontFamily)resources["InterfaceFont"];
            Check(selected.Source.StartsWith(family + ", Segoe UI", StringComparison.Ordinal), "Missing ordered glyph fallback.");
            var sample = new FormattedText("Привіт · Zażółć · Grüße · Français · Příliš · São", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(selected, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                13, Brushes.White, 1);
            Check(sample.Width > 150, "Multi-script sample did not measure.");
        }
        bool HasCyrillic(string family) => new Typeface(family).TryGetGlyphTypeface(out var face)
            && face.CharacterToGlyphMap.ContainsKey('Ж');
        var latinOnly = installed.FirstOrDefault(name => !HasCyrillic(name));
        if (latinOnly is not null)
        {
            AppearanceResources.Apply(resources, new(latinOnly, 100, InterfaceDensity.Normal));
            var selected = (FontFamily)resources["InterfaceFont"];
            var sample = new FormattedText("Ж", CultureInfo.GetCultureInfo("uk-UA"), FlowDirection.LeftToRight,
                new Typeface(selected, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                13, Brushes.White, 1);
            var rendering = new DrawingGroup();
            using (var context = rendering.Open()) context.DrawText(sample, new Point());
            static IEnumerable<GlyphRunDrawing> Runs(Drawing drawing) => drawing switch
            {
                GlyphRunDrawing run => [run],
                DrawingGroup group => group.Children.SelectMany(Runs),
                _ => []
            };
            Check(Runs(rendering).Any(run =>
                run.GlyphRun.GlyphTypeface.CharacterToGlyphMap.TryGetValue('Ж', out var glyph) &&
                run.GlyphRun.GlyphIndices.Contains(glyph) && glyph != 0), "The missing Cyrillic glyph was not substituted.");
            Console.WriteLine("EVIDENCE dev155 Cyrillic glyph fallback exercised with " + latinOnly);
        }
        foreach (var percent in AppearanceSettings.Scales)
        {
            var rows = new List<double>();
            foreach (var density in Enum.GetValues<InterfaceDensity>())
            {
                AppearanceResources.Apply(resources, new("Missing RenoDX fixture font", percent, density));
                Check(((FontFamily)resources["InterfaceFont"]).Source.StartsWith("Segoe UI", StringComparison.Ordinal), "Missing font did not fall back.");
                Check((double)resources["TypeBody"] == 13 * percent / 100.0 &&
                    (double)resources["TypePage"] == 24 * percent / 100.0, "A role was scaled incorrectly.");
                rows.Add((double)resources["DensityRowHeight"]);
            }
            Check(rows[0] < rows[1] && rows[1] < rows[2], "The density modes are not distinct.");
        }
    });

    private static void ApplyAndReset() => WpfCheckHost.Run(() =>
    {
        using var fixture = new Rc1SettingsChecks.Fixture();
        var window = fixture.Window;
        var previous = fixture.Hashes();
        fixture.Edit("Enabled", "0");
        var updater = typeof(MainWindow).GetMethod("GetApplicationUpdateView", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var shared = updater.Invoke(window, null);
        var scope = (FrameworkElement)window.FindName("PreferencesPage");

        Click(window, "ApplicationSettingsNavButton");
        var scale = Named<ComboBox>(scope, "AppearanceScale");
        var font = Named<ComboBox>(scope, "AppearanceFont");
        var preview = Named<Border>(scope, "AppearancePreview");
        var fallback = AppearanceResources.InstalledFonts.Contains("Tahoma") ? "Tahoma" : "Segoe UI";
        font.SelectedValue = fallback;
        scale.SelectedValue = 130;
        Check((double)preview.Resources["TypeBody"] == 16.9 && window.FontSize == 13, "The draft leaked out of the preview.");
        Click(Named<Button>(scope, "ApplyAppearance"));
        Check(window.FontSize == 16.9 && window.FontFamily.Source.StartsWith(fallback, StringComparison.Ordinal),
            "Apply did not change existing controls.");
        var filter = ((Button)window.FindName("MfgFilterButton")).ContextMenu;
        Check(filter.FontSize == 16.9 && filter.FontFamily.Source == window.FontFamily.Source, $"Context menu did not update ({filter.FontSize} / {filter.FontFamily.Source}, expected {window.FontSize} / {window.FontFamily.Source}).");
        scale.ApplyTemplate();
        var popup = (Popup)scale.Template.FindName("PART_Popup", scale);
        Check(popup.Child is Border popupPanel && TextBlock.GetFontFamily(popupPanel).Source == scale.FontFamily.Source,
            "ComboBox popup lost the active typography.");
        scale.SelectedValue = 90;
        Click(Named<Button>(scope, "DiscardAppearance"));
        Check(Equals(scale.SelectedValue, 130), "Discard failed to restore the applied scale.");
        Click(Named<Button>(scope, "ResetAppearance"));
        Check(window.FontSize == 13 && Equals(scale.SelectedValue, 100), "Reset did not apply defaults.");
        Check(fixture.Value("Enabled") == "0" && previous.All(pair => fixture.Hashes()[pair.Key] == pair.Value) &&
            ReferenceEquals(shared, updater.Invoke(window, null)), "Appearance applied game data or replaced the updater.");
    });

    private static void Layout() => WpfCheckHost.Run(() =>
    {
        var language = LocalizedPresentation.Language;
        try
        {
            foreach (var culture in UiLocalization.Cultures)
            {
                language.SetCulture(culture, false);
                Check(culture == "en-US" || language.Lookup("Apply appearance") != "Apply appearance", "Missing translated control.");
                using var fixture = new Rc1SettingsChecks.Fixture();
                var window = fixture.Window;
                fixture.Edit("Enabled", "0");
                var layout = (FrameworkElement)window.Content;
                var sidebar = typeof(MainWindow).GetMethod("RenderShellNavigation", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var collapsedField = typeof(MainWindow).GetField("shellCollapsedPreference", BindingFlags.Instance | BindingFlags.NonPublic)!;
                foreach (var percent in new[] { 100, 130 })
                foreach (var target in new[] { new Size(900, 650), new Size(1350, 800) })
                foreach (var collapse in new[] { false, true })
                {
                    var density = percent == 130 ? InterfaceDensity.Spacious : InterfaceDensity.Normal;
                    AppearanceResources.Apply(Application.Current.Resources, new("Tahoma", percent, density));
                    collapsedField.SetValue(window, collapse);
                    sidebar.Invoke(window, [target.Width]);
                    void Measure()
                    {
                        layout.Measure(target);
                        layout.Arrange(new Rect(target));
                        layout.UpdateLayout();
                    }
                    Click(window, "MfgSettingsNavButton");
                    Measure();
                    var save = (Button)window.FindName("MfgSettingsSaveButton");
                    var scroll = (ScrollViewer)window.FindName("MfgSettingsScroll");
                    Check(save.IsEnabled && save.ActualWidth > 40 && scroll.ViewportHeight > 70,
                        $"MFG actions or scroll area failed in {culture} at {target}, {percent}% (collapsed {collapse}, button {save.IsEnabled} / {save.ActualWidth}, viewport {scroll.ViewportHeight}).");
                    Click(window, "ApplicationSettingsNavButton");
                    Measure();
                    var preferences = (ScrollViewer)window.FindName("PreferencesPage");
                    var apply = Named<Button>(preferences, "ApplyAppearance");
                    Check(apply.ActualWidth >= 72 && apply.ActualHeight >= 28 &&
                        preferences.ExtentWidth <= preferences.ViewportWidth + 1, $"Appearance overflow in {culture} at {target}, {percent}% (collapsed {collapse}, button {save.IsEnabled} / {save.ActualWidth}, viewport {scroll.ViewportHeight}).");
                }
                Check(fixture.Value("Enabled") == "0", "Locale and font changes lost the MFG draft.");
            }
        }
        finally
        {
            AppearanceResources.Apply(Application.Current.Resources, AppearanceSettings.Default);
            language.SetCulture("en-US", false);
        }
    });
}

