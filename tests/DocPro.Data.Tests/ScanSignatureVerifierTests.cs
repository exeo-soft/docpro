using DocPro.Data.Publishing;
using DocPro.Data.Storage;
using DocPro.Storage;
using NSubstitute;

namespace DocPro.Data.Tests;

/// <summary>
/// A scan is attached by reference and later published to the public Omeka site, so a file whose
/// bytes are not what its extension claims must be caught before it is attached.
/// </summary>
public class ScanSignatureVerifierTests
{
    private readonly IDocumentStorageResolver storageResolver = Substitute.For<IDocumentStorageResolver>();
    private readonly IDocumentStorage storage = Substitute.For<IDocumentStorage>();

    public ScanSignatureVerifierTests()
    {
        storageResolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(storage);
        Header("box/page1.jpg", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46]);
        Header("box/page2.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Header("box/scan.pdf", "%PDF-1.7"u8.ToArray());
        Header("box/renamed.pdf", "<html><b"u8.ToArray());
        Header("box/empty.jpg", []);
    }

    private void Header(string path, byte[] bytes) =>
        storage.ReadHeaderAsync(path, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(bytes);

    private ScanSignatureVerifier CreateVerifier() => new(storageResolver);

    [Fact]
    public async Task Genuine_scans_pass()
    {
        var mismatched = await CreateVerifier().FindMismatchesAsync(
            ["box/page1.jpg", "box/page2.png", "box/scan.pdf"], TestContext.Current.CancellationToken);

        Assert.Empty(mismatched);
    }

    [Fact]
    public async Task A_file_whose_bytes_contradict_its_extension_is_reported()
    {
        var mismatched = await CreateVerifier().FindMismatchesAsync(
            ["box/page1.jpg", "box/renamed.pdf", "box/empty.jpg"], TestContext.Current.CancellationToken);

        Assert.Equal(["box/renamed.pdf", "box/empty.jpg"], mismatched);
    }

    [Fact]
    public async Task An_extension_outside_the_scan_types_is_reported_without_reading_it()
    {
        var mismatched = await CreateVerifier().FindMismatchesAsync(["box/notes.html"], TestContext.Current.CancellationToken);

        Assert.Equal(["box/notes.html"], mismatched);
        await storage.DidNotReceive().ReadHeaderAsync("box/notes.html", Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Only the signature is needed; FTPS and SFTP would otherwise fetch every page in full.</summary>
    [Fact]
    public async Task Only_the_header_is_read()
    {
        await CreateVerifier().FindMismatchesAsync(["box/scan.pdf"], TestContext.Current.CancellationToken);

        await storage.Received(1).ReadHeaderAsync("box/scan.pdf", DocPro.Core.ScanFileFormats.HeaderLength, Arg.Any<CancellationToken>());
        await storage.DidNotReceive().OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>One connection for the whole batch, closed afterwards — for FTPS/SFTP that is a login.</summary>
    [Fact]
    public async Task The_storage_is_resolved_once_and_disposed()
    {
        await CreateVerifier().FindMismatchesAsync(["box/page1.jpg", "box/page2.png"], TestContext.Current.CancellationToken);

        await storageResolver.Received(1).GetActiveAsync(Arg.Any<CancellationToken>());
        await storage.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task Nothing_to_check_opens_no_storage()
    {
        var mismatched = await CreateVerifier().FindMismatchesAsync([], TestContext.Current.CancellationToken);

        Assert.Empty(mismatched);
        await storageResolver.DidNotReceive().GetActiveAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Publishing reads the whole file anyway to upload it, so its first bytes are checked on the way
    /// — this also covers scans attached before the attach-time check existed, or swapped on the
    /// share since.
    /// </summary>
    [Fact]
    public async Task Publishing_hands_on_a_genuine_scan_from_its_first_byte()
    {
        var ct = TestContext.Current.CancellationToken;
        storage.OpenReadAsync("box/scan.pdf", Arg.Any<CancellationToken>()).Returns(new MemoryStream("%PDF-1.7 rest"u8.ToArray()));

        await using var stream = await MediaIngestSnapshotBuilder.OpenVerifiedAsync(storage, PublishedFile("box/scan.pdf", "application/pdf"), ct);

        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task Publishing_refuses_a_scan_whose_bytes_contradict_its_type()
    {
        var ct = TestContext.Current.CancellationToken;
        storage.OpenReadAsync("box/renamed.pdf", Arg.Any<CancellationToken>()).Returns(new MemoryStream("<html><body>"u8.ToArray()));

        var error = await Assert.ThrowsAsync<InvalidDataException>(
            () => MediaIngestSnapshotBuilder.OpenVerifiedAsync(storage, PublishedFile("box/renamed.pdf", "application/pdf"), ct));

        Assert.Contains("renamed.pdf", error.Message, StringComparison.Ordinal);
    }

    private static DocPro.Data.Cataloguing.DocumentFile PublishedFile(string path, string mimeType) => new()
    {
        StorageProvider = "Sftp",
        RelativePath = path,
        FileName = Path.GetFileName(path),
        MimeType = mimeType,
    };
}
