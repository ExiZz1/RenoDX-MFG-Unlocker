namespace RenoDXMfgUnlocker;

internal static class InventoryPresentation
{
    // Keep background inventory/diagnostics independent of WPF static template initialization.
    private static UiLocalization language=UiLocalization.Current;
    internal static UiLocalization Language=>System.Threading.Volatile.Read(ref language);
    internal static void UseLanguage(UiLocalization value)=>System.Threading.Volatile.Write(ref language,value);
    internal static string Describe(FileObservation observation)
    {
        var l=Language;
        return ((observation.Role & ObservedFileRole.StandaloneCandidate) != 0 ? l.Format("Standalone candidate {0} · {1}",observation.Version,observation.Name)+"\n" : "")
            +string.Format(l.Culture,l.Lookup("Architecture: {0} · Origin: {1} · Module: {2}"),observation.Architecture,
            l.Lookup(observation.Provenance==ProvenanceState.OfficialReleaseBound?"Bound to an official release":"Observed locally; publisher not verified"),
            l.Lookup(observation.LoadedState==RuntimeActivity.CurrentSessionMatched?"Reported in a matching session":"Not attributed to a loaded module"));
    }
}
