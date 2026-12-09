namespace DocPro.Core;

/// <summary>
/// The file types a record's scans may be, and how to tell a genuine one from a renamed one.
/// </summary>
/// <remarks>
/// The extension is only what someone named the file; the first bytes are what it is. Every check
/// that matters — attaching a scan, publishing it to the public Omeka site, serving it to the
/// viewer — reads those bytes and compares them with what the extension promised. Signatures as
/// filesignature.org lists them, all at offset 0.
/// </remarks>
public static class ScanFileFormats
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();

    /// <summary>Some PDF writers put a UTF-8 byte-order mark first; Apache Tika accepts it, so do we.</summary>
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    /// <summary>How many leading bytes <see cref="HeaderMatches"/> needs: PNG's eight, or a PDF behind a BOM.</summary>
    public const int HeaderLength = 8;

    /// <summary>The extensions the file picker offers, in the order it lists them.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".jpg", ".jpeg", ".png", ".pdf"];

    /// <summary>The content type the extension promises, or <see langword="null"/> for anything that is not a scan type.</summary>
    public static string? MimeTypeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".pdf" => "application/pdf",
        _ => null,
    };

    /// <summary>
    /// Whether <paramref name="header"/> — the file's first bytes, <see cref="HeaderLength"/> of them
    /// or fewer for a shorter file — begins the way a <paramref name="mimeType"/> file must.
    /// </summary>
    public static bool HeaderMatches(string mimeType, ReadOnlySpan<byte> header) => mimeType switch
    {
        "image/png" => header.StartsWith(PngSignature),
        "image/jpeg" => header.StartsWith(JpegSignature),
        "application/pdf" => header.StartsWith(PdfSignature)
            || (header.StartsWith(Utf8Bom) && header[Utf8Bom.Length..].StartsWith(PdfSignature)),
        _ => false,
    };

    /// <summary>
    /// <see cref="HeaderMatches"/> for a stream about to be sent or served: reads the header from
    /// where the stream stands and puts it back there. A stream that cannot rewind is not vouched
    /// for — reading its header would consume what the caller still has to send.
    /// </summary>
    public static async Task<bool> StreamMatchesAsync(Stream stream, string mimeType, CancellationToken cancellationToken = default)
    {
        if (!stream.CanSeek)
        {
            return false;
        }

        var start = stream.Position;
        var header = new byte[HeaderLength];
        var read = await stream.ReadAtLeastAsync(header, HeaderLength, throwOnEndOfStream: false, cancellationToken);
        stream.Position = start;

        return HeaderMatches(mimeType, header.AsSpan(0, read));
    }
}
