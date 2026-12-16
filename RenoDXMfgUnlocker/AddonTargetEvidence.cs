using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace RenoDXMfgUnlocker;

internal sealed record AddonTargetEvidence(string Root,string Executable,bool Exists,string Version,string Hash)
{
    internal string? HostCatalogId { get; init; }
    internal string? StandalonePath { get; init; }
    internal static string AddonPath(string executable) =>
        Path.Combine(Path.GetDirectoryName(executable)!,HostedStreamlineInstaller.AddonName);

    internal static AddonTargetEvidence Read(string root,string exe)
    {
        root=StreamlineStagingEvidenceService.Canonical(root);
        exe=Path.GetFullPath(exe);
        if(!StreamlineStagingEvidenceService.IsStrictChild(root,exe)||!File.Exists(exe))
            throw new InvalidDataException("The selected executable must exist inside the game root.");
        var path=AddonPath(exe);
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(exe)!,exe);
        StreamlineStagingEvidenceService.EnsureNoReparsePoints(root,path);
        try {
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length>100*1024*1024)throw new InvalidDataException("The addon is too large to inspect.");
            var version=TechnicalVersionDisplay.Format(FileVersionInfo.GetVersionInfo(path).FileVersion);
            var hash=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
            return new(root,exe,true,MfgSettingsCapabilityCatalog.TryStableVersion(version,out _)?version:"",hash);
        } catch(FileNotFoundException) {
            return new(root,exe,false,"","");
        }
    }

    internal bool MatchesTarget(string? root,string? exe) =>
        string.Equals(Root,root,StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Executable,exe,StringComparison.OrdinalIgnoreCase);

    internal bool IsCurrent()
    {
        try {
            var path=StandalonePath ?? AddonPath(Executable);
            if(!File.Exists(Executable))return false;
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Path.GetPathRoot(Executable)!,Executable);
            StreamlineStagingEvidenceService.EnsureNoReparsePoints(Root,path);
            if(!Exists)return !File.Exists(path)&&!Directory.Exists(path);
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            return file.Length<=100*1024*1024 && Convert.ToHexString(SHA256.HashData(file)).Equals(Hash,StringComparison.OrdinalIgnoreCase);
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}
