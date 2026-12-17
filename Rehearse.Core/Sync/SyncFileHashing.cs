using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Rehearse.Sync;

public static class SyncFileHashing
{
    public static string ComputeSha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ComputeSha256Hex(string utf8Text)
    {
        var bytes = Encoding.UTF8.GetBytes(utf8Text);
        return ComputeSha256Hex(bytes);
    }

    public static async Task<string> ComputeFileSha256HexAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 65536,
            useAsync: true);

        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
