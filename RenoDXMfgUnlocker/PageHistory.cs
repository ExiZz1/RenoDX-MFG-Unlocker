namespace RenoDXMfgUnlocker;

internal sealed class PageHistory<T>(Func<T, T, bool> sameLocation) where T : class
{
    private const int Limit = 48;
    private readonly List<T> pages = [];
    private int index = -1;

    internal void Update(T snapshot)
    {
        if (index >= 0 && sameLocation(pages[index], snapshot)) pages[index] = snapshot;
    }

    internal void Visit(T snapshot)
    {
        if (index >= 0 && sameLocation(pages[index], snapshot))
        {
            pages[index] = snapshot;
            return;
        }
        pages.RemoveRange(index + 1, pages.Count - index - 1);
        pages.Add(snapshot);
        if (pages.Count > Limit) pages.RemoveAt(0);
        index = pages.Count - 1;
    }

    private int Find(int direction, Func<T, bool> available)
    {
        if (direction is not (-1 or 1) || index < 0) return -1;
        for (var candidate = index + direction; candidate >= 0 && candidate < pages.Count; candidate += direction)
            if (!sameLocation(pages[index], pages[candidate]) && available(pages[candidate])) return candidate;
        return -1;
    }

    internal bool CanMove(int direction, Func<T, bool> available) => Find(direction, available) >= 0;

    internal bool Move(int direction, Func<T, bool> available, Func<T, bool> apply)
    {
        var target = Find(direction, available);
        if (target < 0 || !apply(pages[target])) return false;
        index = target;
        return true;
    }
}
