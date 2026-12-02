namespace RenoDXMfgUnlocker;

internal static class FeedbackLinks
{
    internal const string Repository = "https://github.com/ExiZz1/RenoDX-MFG-Unlocker";
    internal const string Discussions = Repository + "/discussions";
    private const string Issue = Repository + "/issues/new";

    internal static string BugReport(UiLocalization language)
    {
        var sections = new[] { "Software and addon versions", "Game and graphics API", "Steps to reproduce",
            "Expected result", "Actual result", "Optional redacted diagnostic report" };
        var body = string.Join("\n\n", sections.Select(key => "### " + language.Lookup(key) + "\n"))
            + "\n" + language.Lookup("Remove personal information before posting.");
        return Issue + "?title=" + Uri.EscapeDataString(language.Lookup("Bug report")) +
            "&body=" + Uri.EscapeDataString(body);
    }
}
