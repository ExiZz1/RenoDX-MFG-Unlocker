using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RenoDXMfgUnlocker;

internal enum InterfaceDensity { Compact, Normal, Spacious }

internal sealed record AppearanceSettings(string? Typeface, int Scale, InterfaceDensity Density)
{
    internal static readonly AppearanceSettings Default = new(null, 100, InterfaceDensity.Normal);
    internal static IReadOnlyList<int> Scales { get; } = Array.AsReadOnly(new[] { 90, 100, 110, 120, 130 });

    internal static AppearanceSettings Read(JsonElement? json)
    {
        if (json is not { ValueKind: JsonValueKind.Object } value) return Default;
        var font = value.TryGetProperty(nameof(Typeface), out var family) && family.ValueKind == JsonValueKind.String
            ? family.GetString() : null;
        var scale = value.TryGetProperty(nameof(Scale), out var number) && number.ValueKind == JsonValueKind.Number
            && number.TryGetInt32(out var percent) && Scales.Contains(percent) ? percent : Default.Scale;
        var density = value.TryGetProperty(nameof(Density), out var spacing) && spacing.ValueKind == JsonValueKind.String
            && Enum.TryParse<InterfaceDensity>(spacing.GetString(), false, out var mode) && Enum.GetName(mode) == spacing.GetString()
            ? mode : Default.Density;
        return new(font is { Length: > 0 and <= 128 } ? font : null, scale, density);
    }

    internal JsonElement ToJson() => JsonSerializer.SerializeToElement(new { Typeface, Scale, Density = Density.ToString() });
}

internal static class AppearanceResources
{
    private static readonly Lazy<IReadOnlyList<string>> installed = new(FindInstalledFonts);
    internal static IReadOnlyList<string> InstalledFonts => installed.Value;

    private static readonly (string Key, double Size)[] Sizes =
    [
        ("TypeCaption", 11), ("TypeSecondary", 12), ("TypeBody", 13),
        ("TypeValue", 14), ("TypeParameter", 15), ("TypeSection", 16),
        ("TypeHighlight", 18), ("TypeDialog", 20), ("TypePage", 24), ("TypeHero", 28)
    ];

    internal static string Role(double size) => size switch
    {
        <= 10 => "TypeCaption",
        <= 12 => "TypeSecondary",
        <= 13 => "TypeBody",
        <= 14 => "TypeValue",
        <= 15 => "TypeParameter",
        <= 16 => "TypeSection",
        <= 18 => "TypeHighlight",
        <= 21 => "TypeDialog",
        <= 25 => "TypePage",
        _ => "TypeHero"
    };

    internal static T WithType<T>(this T element, double size) where T : FrameworkElement
    {
        element.SetResourceReference(TextBlock.FontSizeProperty, Role(size));
        return element;
    }

    internal static AppearanceSettings Resolve(AppearanceSettings value) => value with
    {
        Typeface = value.Typeface is null ? null : InstalledFonts.FirstOrDefault(
            name => string.Equals(name, value.Typeface, StringComparison.OrdinalIgnoreCase)),
        Scale = AppearanceSettings.Scales.Contains(value.Scale) ? value.Scale : AppearanceSettings.Default.Scale,
        Density = Enum.IsDefined(value.Density) ? value.Density : AppearanceSettings.Default.Density
    };

    internal static FontFamily Family(string? typeface) => string.IsNullOrEmpty(typeface)
        ? new FontFamily("Segoe UI, Global User Interface")
        : new FontFamily($"{typeface}, Segoe UI, Global User Interface");

    internal static void Apply(ResourceDictionary resources, AppearanceSettings settings)
    {
        var value = Resolve(settings);
        resources["InterfaceFont"] = Family(value.Typeface);
        foreach (var (key, size) in Sizes)
            resources[key] = size * value.Scale / 100.0;

        var (card, gap, row, field) = value.Density switch
        {
            InterfaceDensity.Compact => (12, 7, 29d, new Thickness(8, 4, 8, 4)),
            InterfaceDensity.Spacious => (21, 15, 42d, new Thickness(12, 9, 12, 9)),
            _ => (16, 10, 34d, new Thickness(10, 6, 10, 6))
        };
        resources["DensityCardPadding"] = new Thickness(card);
        resources["DensityParameterPadding"] = new Thickness(card - 3);
        resources["DensitySectionGap"] = new Thickness(0, 0, 0, gap);
        resources["LibraryCardGap"] = new Thickness(0, 0, gap, gap);
        resources["DensityRowMargin"] = new Thickness(2, 2, 8, Math.Max(4, gap - 2));
        resources["DensityRowHeight"] = row;
        resources["DensityFieldPadding"] = field;
    }

    private static IReadOnlyList<string> FindInstalledFonts() => Fonts.SystemFontFamilies
        .Where(family => family.Source.Length <= 128 && !family.Source.Contains(',') && SupportsInterfaceText(family))
        .Select(family => family.Source)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();

    private static bool SupportsInterfaceText(FontFamily family)
    {
        try
        {
            // Fallback supplies glyphs for the other supported scripts. Exclude icon and display-only fonts.
            return new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)
                .TryGetGlyphTypeface(out var glyph) && !glyph.Symbol
                && "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789".All(c => glyph.CharacterToGlyphMap.ContainsKey(c));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException)
        {
            return false;
        }
    }
}

