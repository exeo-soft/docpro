using DocPro.Core;

namespace DocPro.Storage.Tests;

/// <summary>
/// The first bytes of a file say what it is; the extension only says what someone named it.
/// Signatures as filesignature.org lists them (all at offset 0).
/// </summary>
public sealed class ScanFileFormatsTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    private static readonly byte[] Pdf = "%PDF-1.7"u8.ToArray();
    private static readonly byte[] PdfAfterBom = [0xEF, 0xBB, 0xBF, .. "%PDF-"u8];
    private static readonly byte[] Html = "<html><s"u8.ToArray();

    [Theory]
    [InlineData("page1.png", "image/png")]
    [InlineData("PAGE1.JPG", "image/jpeg")]
    [InlineData("page1.jpeg", "image/jpeg")]
    [InlineData("folder/scan.pdf", "application/pdf")]
    public void The_type_comes_from_the_extension(string fileName, string expected) =>
        Assert.Equal(expected, ScanFileFormats.MimeTypeFor(fileName));

    [Theory]
    [InlineData("page1.gif")]
    [InlineData("page1.svg")]
    [InlineData("page1.html")]
    [InlineData("page1")]
    public void Other_extensions_have_no_scan_type(string fileName) =>
        Assert.Null(ScanFileFormats.MimeTypeFor(fileName));

    public static TheoryData<string, byte[]> Genuine => new()
    {
        { "image/png", Png },
        { "image/jpeg", Jpeg },
        { "image/jpeg", [0xFF, 0xD8, 0xFF, 0xDB] },
        { "application/pdf", Pdf },
        { "application/pdf", PdfAfterBom },
    };

    [Theory]
    [MemberData(nameof(Genuine))]
    public void A_genuine_file_matches_its_type(string mimeType, byte[] header) =>
        Assert.True(ScanFileFormats.HeaderMatches(mimeType, header));

    public static TheoryData<string, byte[]> Impostors => new()
    {
        { "image/png", Html },
        { "image/png", Jpeg },
        { "image/jpeg", Png },
        { "application/pdf", Html },
        // PNG's signature is eight bytes for a reason: the first four alone are not enough.
        { "image/png", [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x00, 0x00] },
        // Too short to hold any signature at all — an empty or truncated file.
        { "image/jpeg", [0xFF, 0xD8] },
        { "application/pdf", [] },
    };

    [Theory]
    [MemberData(nameof(Impostors))]
    public void Anything_else_does_not(string mimeType, byte[] header) =>
        Assert.False(ScanFileFormats.HeaderMatches(mimeType, header));

    [Theory]
    [InlineData("image/svg+xml")]
    [InlineData("text/html")]
    [InlineData("application/octet-stream")]
    public void A_type_outside_the_scan_formats_never_matches(string mimeType) =>
        Assert.False(ScanFileFormats.HeaderMatches(mimeType, Png));

    [Fact]
    public void The_header_length_covers_the_longest_signature() =>
        Assert.True(ScanFileFormats.HeaderLength >= Math.Max(Png.Length, PdfAfterBom.Length));

    [Fact]
    public void The_extensions_are_the_four_scan_types() =>
        Assert.Equal([".jpg", ".jpeg", ".png", ".pdf"], ScanFileFormats.Extensions);

    [Fact]
    public async Task A_stream_is_checked_from_where_it_stands_and_left_there()
    {
        using var stream = new MemoryStream([.. Png, 1, 2, 3]);

        Assert.True(await ScanFileFormats.StreamMatchesAsync(stream, "image/png", TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task A_stream_with_the_wrong_bytes_does_not_match()
    {
        using var stream = new MemoryStream(Html);

        Assert.False(await ScanFileFormats.StreamMatchesAsync(stream, "image/png", TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position);
    }

    /// <summary>Its header could only be read by consuming it, and then there would be nothing left to send.</summary>
    [Fact]
    public async Task A_stream_that_cannot_rewind_is_not_vouched_for()
    {
        using var stream = new ForwardOnlyStream(Png);

        Assert.False(await ScanFileFormats.StreamMatchesAsync(stream, "image/png", TestContext.Current.CancellationToken));
    }

    private sealed class ForwardOnlyStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }
}
