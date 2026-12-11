using System.IO;

internal static class HistoricalFixtures
{
    // Historical records remain read-only in their original development tree.
    internal static string Root => Path.GetFullPath(Environment.GetEnvironmentVariable("RENODX_HISTORICAL_FIXTURES")
        ?? Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
}
