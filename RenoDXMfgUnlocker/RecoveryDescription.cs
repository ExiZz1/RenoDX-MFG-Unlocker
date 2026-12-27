using System.IO;

namespace RenoDXMfgUnlocker;

internal sealed record RecoveryConfigSnapshot(string Path, byte[] Before, byte[] After);
internal sealed record RecoverySettingChange(MfgUnlockSettingDefinition Definition, string Section, string Path, string? Before, string? After);

internal static class RecoveryDescription
{
    internal static bool IsConfig(string path) =>
        Path.GetFileName(path).Equals("ReShade.ini", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(path).Equals("MFGAdaUnlock.ini", StringComparison.OrdinalIgnoreCase);

    internal static string Operation(BackupTransactionInfo info)
    {
        if (!info.ManifestVerified || info.Files.Count == 0) return "Unknown operation";
        var paths = info.Files.Select(file => file.RelativeTargetPath).ToArray();
        if(paths.Any(p=>p.EndsWith("MFGUnlockHelper64.exe",StringComparison.OrdinalIgnoreCase)))return "MFG Unlock · Helper64 + DXVK";
        if (paths.All(IsConfig)) return "Configuration changes";
        if (paths.All(path => Path.GetFileName(path).Equals("renodx-mfgunlock.addon64", StringComparison.OrdinalIgnoreCase)))
            return info.Files.All(file => file.OriginalBackupVerified) ? "MFG Unlock update" : "MFG Unlock addon";
        if (paths.All(path => (Path.GetFileName(path).StartsWith("sl.", StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ||
                Path.GetFileName(path).Equals("nvngx_dlssg.dll", StringComparison.OrdinalIgnoreCase)) &&
            paths.Any(path => Path.GetFileName(path).Equals("sl.interposer.dll", StringComparison.OrdinalIgnoreCase)))
            return info.Files.All(file => file.OriginalBackupVerified) ? "NVIDIA Streamline update" : "NVIDIA Streamline";
        if (paths.Any(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))) return "Runtime components";
        return "File changes";
    }

    internal static string SettingSummary(RecoverySettingChange change, UiLocalization language)
    {
        string Value(string? raw)
        {
            if (raw is null) return language.Lookup("Not set");
            var choice = change.Definition.Choices.FirstOrDefault(item => item.Value == raw);
            return choice is null ? raw : language.Lookup(choice.Label);
        }
        return MfgSettingsDisplay.Label(change.Definition, language) + " — " + Value(change.Before) + " → " + Value(change.After);
    }

    internal static string Title(BackupTransactionInfo info, IReadOnlyList<RecoverySettingChange> changes, UiLocalization language)
    {
        if (!info.ManifestVerified || changes.Count == 0) return language.Lookup(Operation(info));
        var first = SettingSummary(changes[0], language);
        return changes.Count == 1 ? first : first + " · " + language.Format("{0} more verified settings", changes.Count - 1);
    }

    internal static MfgHistoryEntry? MatchHistory(IEnumerable<MfgHistoryEntry> history, string root, string? exe, BackupRestorePreview preview)
    {
        if (!preview.ManifestVerified || exe is null || !Guid.TryParseExact(preview.TransactionId, "N", out _) ||
            !MfgUserData.MatchesHistoryFiles(root, exe, preview.Files)) return null;
        var target = MfgUserData.HistoryTarget(exe);
        var matches = history.Where(entry => entry is not null && entry.Transaction == preview.TransactionId && entry.Target == target).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}
