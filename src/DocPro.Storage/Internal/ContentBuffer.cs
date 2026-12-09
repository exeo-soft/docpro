using System.Security.Cryptography;

namespace DocPro.Storage.Internal;

/// <summary>Buffers an upload once and computes size + checksum, shared by every provider's SaveAsync.</summary>
internal static class ContentBuffer
{
    public static async Task<(byte[] Bytes, StorageEntryMetadata Metadata)> ReadAllAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        var checksum = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return (bytes, new StorageEntryMetadata(bytes.LongLength, checksum));
    }
}
