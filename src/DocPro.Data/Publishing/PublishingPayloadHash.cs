using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>
/// Fingerprints the snapshot a sync would push, so an edit that changes nothing the target can see
/// costs nothing on the far side (PLAN.md §6.6). Not a security boundary — SHA-256 is used here
/// purely because it is the cheapest collision-free-enough thing to hand.
/// </summary>
internal static class PublishingPayloadHash
{
    /// <summary>
    /// Serialising the snapshot record is enough for a stable fingerprint: property order is fixed
    /// by the record's declaration, and every member is a string or a list of them.
    /// </summary>
    public static string Compute(DocumentPublishingSnapshot snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, (JsonSerializerOptions?)null);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}
