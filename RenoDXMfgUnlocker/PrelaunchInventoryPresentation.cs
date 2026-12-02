namespace RenoDXMfgUnlocker;

internal static class PrelaunchInventoryPresentation
{
    internal static IEnumerable<(string Title,string Summary,string Details)> Copies(GameFileInventory inventory,UiLocalization language)
    {
        var duplicates=inventory.Files.Where(f=>f.Name.StartsWith("sl.",StringComparison.OrdinalIgnoreCase)).GroupBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var file in inventory.Files.Where(f=>(f.Role&(ObservedFileRole.RuntimeCandidate|ObservedFileRole.Addon))!=0)){
            var role=(file.Role&ObservedFileRole.HostedCandidate)!=0?RuntimeDiagnosticsService.HostedStreamlineFolder:(file.Role&ObservedFileRole.BackupCandidate)!=0?"Backup folder marker; provenance unverified":"Present on disk";
            var location=file.RelativePath; // Exact copy, never an absolute personal path or assumed active module.
            var summary=location+" · "+TechnicalVersionDisplay.Format(file.Version)+"\n"+InventoryPresentation.Describe(file)+"\n"+language.Lookup("Adaptive6.OwnershipUnknown")+" · "+language.Lookup(role);
            if(duplicates.Contains(file.Name))summary+="\n"+language.Lookup("Adaptive6.Duplicate");
            yield return (file.Name,summary,summary+"\nSHA-256: "+(file.Sha256??language.Lookup("Unknown")));
        }
    }
}
