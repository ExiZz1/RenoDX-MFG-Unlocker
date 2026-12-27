namespace RenoDXMfgUnlocker;

internal enum LibraryComponentSection { Files, Review, Missing }

internal sealed record LibraryComponentRow(string Name, string State, string Version = "", string Location = "",
    string Detail = "", string Evidence = "")
{
    internal LibraryComponentSection Section => State switch
    {
        "Found" or "Matches a verified package" => LibraryComponentSection.Files,
        "Not found in the checked folder" => LibraryComponentSection.Missing,
        _ => LibraryComponentSection.Review
    };
}

internal static class LibraryComponentSummary
{
    internal static bool Relevant(string name){
        var n=name.ToLowerInvariant();
        return StandalonePlan.HostSlots.Contains(n)||n.StartsWith("sl.")||n.StartsWith("nvngx_")||n.StartsWith("libxess")||
            n.StartsWith("libxell")||n.StartsWith("libxefg")||n.Contains("mfgunlock")||n.Contains("reshade")||
            n.Contains("latewarp")||n.Contains("framewarp")||n is "d3d9.dll" or "d3d11.dll" or "vulkan-1.dll" or "nvapi64.dll" or "dxvk.dll";
    }
    internal static LibraryComponentRow[] Describe(GameHealthReport report)
    {
        var rows = new List<LibraryComponentRow>();
        static string Version(string? value) => value is null or "" or "Unknown" or "Unknown version" or "—"
            ? "" : value;

        var findings = report.Findings;
        if (report.AddonFound)
            rows.Add(new("MFG Unlock", "Found", Version(report.AddonEvidence?.Version)));
        else if (findings.Any(f => f.Area == HealthArea.Addon && f.State == HealthState.Missing))
            rows.Add(new("MFG Unlock", "Not found in the checked folder"));
        else
            rows.Add(new("MFG Unlock", "Could not verify"));

        var reshade = findings.FirstOrDefault(f => f.Area == HealthArea.ReShade && f.State == HealthState.Verified);
        if (reshade is not null) rows.Add(new("ReShade", "Matches a verified package", Version(report.ReShadeVersion)));
        else if (Version(report.ReShadeVersion) is { Length: > 0 } reShadeVersion)
            rows.Add(new("ReShade", "Found", reShadeVersion));
        else if (findings.Any(f => f.Area == HealthArea.ReShade && f.State == HealthState.Missing))
            rows.Add(new("ReShade", "Not found in the checked folder"));

        if (report.Inventory is { } inventory)
        {
            foreach (var file in inventory.Files.Where(f => Relevant(f.Name) && f.ObservationStatus == "Observed" &&
                         (f.Role & (ObservedFileRole.RuntimeCandidate | ObservedFileRole.HostedCandidate)) != 0 &&
                         (f.Role & (ObservedFileRole.BackupCandidate | ObservedFileRole.ConfirmedBackup)) == 0).Take(24))
            {
                var match = IsBesideExe(inventory, file) && IntelRuntimeService.Assets.Any(asset =>
                    string.Equals(asset.Name, file.Name, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(asset.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase)) &&
                    findings.Any(f => f.Area == HealthArea.Intel && f.State == HealthState.Verified &&
                        string.Equals(f.Message, file.Name, StringComparison.OrdinalIgnoreCase));
                rows.Add(new(file.Name, match ? "Matches a verified package" : "Found", Version(file.Version), file.RelativePath));
            }
            if (!inventory.Complete) rows.Add(new("", "Could not verify", Detail: "The component scan is incomplete."));
        }

        foreach (var finding in findings.Where(f => f.Area is HealthArea.Intel or HealthArea.Nvidia))
        {
            if (finding.Area == HealthArea.Intel && finding.State == HealthState.Missing)
                rows.Add(new(finding.Message, "Not found in the checked folder"));
            else if (finding.Area == HealthArea.Intel && finding.State == HealthState.Attention && finding.Message == "This Intel file differs from the pinned package.")
            {
                var parts = finding.Detail.Split(" · ", 2);
                rows.Add(new(parts[0], "Differs from the reference", Version(parts.Length == 2 ? parts[1] : null)));
            }
            else if (finding.State is HealthState.Verified or HealthState.Detected && Relevant(finding.Message) && finding.Message.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                     !rows.Any(r => r.Name.Equals(finding.Message, StringComparison.OrdinalIgnoreCase)))
                rows.Add(new(finding.Message, finding.State == HealthState.Verified ? "Matches a verified package" : "Found", Version(finding.Detail)));
        }
        foreach (var finding in findings.Where(f =>
                     f.State is HealthState.Attention or HealthState.Conflict or HealthState.Unavailable &&
                     !(f.Area == HealthArea.Intel && f.Message == "This Intel file differs from the pinned package.")).Distinct())
            rows.Add(new("", finding.State switch
            {
                HealthState.Unavailable => "Could not verify",
                HealthState.Conflict => "Conflict",
                _ => ""
            }, Detail: finding.Message, Evidence: finding.Detail));
        return [..rows];
    }

    internal static string? IntelPurpose(string name) => name.ToLowerInvariant() switch
    {
        "libxess.dll" => "Intel XeSS",
        "libxess_fg.dll" => "Intel XeMFG",
        "libxell.dll" => "Intel XeLL",
        _ => null
    };

    private static bool IsBesideExe(GameFileInventory inventory, FileObservation file) =>
        string.Equals(System.IO.Path.GetDirectoryName(file.Path), inventory.Game.RuntimeDirectory, StringComparison.OrdinalIgnoreCase);
}
