using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

public sealed partial class BackupRestoreService
{
    private const string TargetFile = "target-v1.json";
    private const int TargetSizeLimit = 8 * 1024;
    private sealed record TargetRecord(int Version, string Id, string RootHash, BackupTransactionTarget Target, string? Hmac = null);

    private void TryRecordTarget(string directory, TransactionManifest manifest)
    {
        if (!ValidTarget(recordedTarget)) return;
        try
        {
            var record = new TargetRecord(1, manifest.TransactionId, manifest.AllowedRootSha256, recordedTarget!);
            var path = Path.Combine(directory, TargetFile);
            EnsureNoReparsePoints(directory, path, includeLeaf: true);
            var signed = record with { Hmac = Convert.ToHexString(TargetHmac(record)) };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(signed, JsonOptions);
            if (bytes.Length <= TargetSizeLimit) AtomicWrite(path, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException)
        {
            // Target metadata supports the presentation. A completed file transaction remains valid without it.
        }
    }

    internal BackupTransactionTarget? ReadRecoveryTarget(string root, string transactionId)
    {
        var (directory, manifest) = ReadBoundManifest(ValidateRoot(root), transactionId);
        var path = Path.Combine(directory, TargetFile);
        try
        {
            EnsureNoReparsePoints(directory, path, includeLeaf: true);
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            var bytes = reader.ReadBytes(TargetSizeLimit + 1);
            if (bytes.Length > TargetSizeLimit) return null;
            var record = JsonSerializer.Deserialize<TargetRecord>(bytes, JsonOptions);
            if (record is not { Version: 1, Hmac.Length: 64 } ||
                record.Id != manifest.TransactionId || record.RootHash != manifest.AllowedRootSha256 || !ValidTarget(record.Target))
                return null;
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(record.Hmac), TargetHmac(record))
                ? record.Target : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or FormatException or CryptographicException)
        {
            return null;
        }
    }

    private byte[] TargetHmac(TargetRecord record)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(record with { Hmac = null }, JsonOptions);
        var domain = "RenoDX.BackupRestore.Target.v1\0"u8.ToArray();
        byte[] payload = [..domain, ..bytes];
        return HMACSHA256.HashData(GetManifestKey(create: false), payload);
    }

    private static bool ValidTarget(BackupTransactionTarget? target)
    {
        if (target?.Game is not { Length: > 0 and <= 256 } || target.Game.Any(char.IsControl) ||
            target.RelativeExecutable is not { Length: > 0 and <= 768 } ||
            !target.RelativeExecutable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        try { return NormalizeRelative(target.RelativeExecutable) == target.RelativeExecutable; }
        catch (InvalidDataException) { return false; }
    }
}
