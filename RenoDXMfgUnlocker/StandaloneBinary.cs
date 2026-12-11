using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace RenoDXMfgUnlocker;

internal static class StandaloneBinary
{
    internal static ArtifactIdentity? Read(string path)
    {
        EvidencePolicy.SafePath(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(stream);
    }

    internal static ArtifactIdentity? Read(Stream stream)
    {
        if (stream.Length is < 4096 or > 100 * 1024 * 1024) return null;
        try
        {
            string? version;
            using (var pe = new PEReader(stream, PEStreamOptions.LeaveOpen))
                version = NativeX64(pe, dll: true) ? ExportedVersion(pe) : null;
            if (version is null) return null;
            stream.Position = 0;
            return new(Convert.ToHexString(SHA256.HashData(stream)), stream.Length, version, "Amd64", "NotChecked");
        }
        catch (Exception ex) when (ex is BadImageFormatException or ArgumentOutOfRangeException or OverflowException or InvalidDataException) { return null; }
    }

    internal static bool NativeX64(PEReader pe, bool dll) => pe.PEHeaders.PEHeader?.Magic == PEMagic.PE32Plus &&
        pe.PEHeaders.CoffHeader.Machine == Machine.Amd64 && pe.PEHeaders.CorHeader is null &&
        ((pe.PEHeaders.CoffHeader.Characteristics & Characteristics.Dll) != 0) == dll;

    // Read an exported constant as bounded PE data. No library is loaded or executed.
    internal static string? ExportedVersion(PEReader pe)
    {
        if (pe.PEHeaders.PEHeader?.ExportTableDirectory is not { Size: >= 40 } export) return null;
        var table = pe.GetSectionData(export.RelativeVirtualAddress).GetReader(0, 40);
        table.Offset = 20;
        var functions = table.ReadInt32();
        var count = table.ReadInt32();
        var functionRva = table.ReadInt32();
        var namesRva = table.ReadInt32();
        var ordinalsRva = table.ReadInt32();
        if (functions is < 1 or > 8192 || count is < 1 or > 8192) return null;
        var names = pe.GetSectionData(namesRva).GetReader(0, count * 4);
        var ordinals = pe.GetSectionData(ordinalsRva).GetReader(0, count * 2);
        string? found = null;
        for (var index = 0; index < count; index++)
        {
            var name = ReadAscii(pe, names.ReadInt32());
            var ordinal = ordinals.ReadUInt16();
            if (name != "MFGUnlockCoreVersion") continue;
            if (found is not null || ordinal >= functions) return null;
            var rva = pe.GetSectionData(functionRva).GetReader(ordinal * 4, 4).ReadInt32();
            if (rva <= 0 || (rva >= export.RelativeVirtualAddress && (long)rva < (long)export.RelativeVirtualAddress + export.Size)) return null;
            found = VersionText(ReadAscii(pe, rva));
            if (found is null && pe.GetSectionData(rva).Length >= sizeof(ulong))
            {
                // Some builds export a const char* rather than an inline array. Use the preferred
                // PE image base to resolve the stored pointer entirely within the on-disk image.
                var address = pe.GetSectionData(rva).GetReader(0, sizeof(ulong)).ReadUInt64();
                var image = pe.PEHeaders.PEHeader!;
                if (address > image.ImageBase && address - image.ImageBase < (ulong)image.SizeOfImage)
                    found = VersionText(ReadAscii(pe, checked((int)(address - image.ImageBase))));
            }
            if (found is null) return null;
        }
        return found;
    }

    private static string? VersionText(string? value) => MfgSettingsCapabilityCatalog.TryStableVersion(value, out var parsed) && parsed.Revision == 0
        ? EvidencePolicy.StableVersion(value!) : null;

    private static string? ReadAscii(PEReader pe, int rva)
    {
        if (rva <= 0) return null;
        var data = pe.GetSectionData(rva);
        var span = data.GetContent(0, Math.Min(data.Length, 64)).AsSpan();
        var end = span.IndexOf((byte)0);
        return end < 0 ? null : Encoding.ASCII.GetString(span[..end]);
    }
}
