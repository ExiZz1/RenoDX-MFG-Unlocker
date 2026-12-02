using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace RenoDXMfgUnlocker;

/// <summary>Shares pending and decoded covers between views on the library's dispatcher.</summary>
internal sealed class LibraryArtworkRequests
{
    private readonly Dictionary<string, Task<BitmapSource?>> entries = new(StringComparer.Ordinal);

    internal Task<BitmapSource?> Get(string appId, Func<Task<BitmapSource?>> load)
    {
        if (entries.TryGetValue(appId, out var existing) &&
            (!existing.IsCompleted || existing.IsCompletedSuccessfully && existing.Result is not null))
            return existing;

        if (entries.Count >= 48)
        {
            foreach (var key in entries.Where(pair => pair.Value.IsCompleted).Select(pair => pair.Key).Take(12).ToArray())
                entries.Remove(key);
        }
        return entries[appId] = load();
    }

    internal void Clear() => entries.Clear();
}

internal sealed class LibraryCoverFrame : Border
{
    internal const double CardRatio = 21d / 9;

    protected override Size MeasureOverride(Size constraint)
    {
        if (!double.IsFinite(constraint.Width) || !double.IsNaN(Width))
            return base.MeasureOverride(constraint);
        var height = Math.Min(constraint.Height, constraint.Width / CardRatio);
        base.MeasureOverride(new Size(constraint.Width, height));
        return new Size(constraint.Width, height);
    }
}

