using DocPro.Data.Cataloguing;
using DocPro.Data.Projects;
using DocPro.Data.Publishing;
using DocPro.Data.Storage;
using DocPro.Publishing;
using DocPro.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DocPro.Data.Tests;

/// <summary>Source first, published copy only when the source cannot serve the file.</summary>
public class DocumentFileContentReaderTests
{
    private readonly IProjectSettingsService settings = Substitute.For<IProjectSettingsService>();
    private readonly IDocumentStorageResolver storageResolver = Substitute.For<IDocumentStorageResolver>();
    private readonly IPublishingTargetResolver targetResolver = Substitute.For<IPublishingTargetResolver>();
    private readonly IDocumentStorage storage = Substitute.For<IDocumentStorage>();
    private readonly IPublishingTarget target = Substitute.For<IPublishingTarget>();

    public DocumentFileContentReaderTests()
    {
        settings.GetAsync("Storage", "Provider", Arg.Any<CancellationToken>()).Returns("Sftp");
        storageResolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(storage);
        targetResolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(target);
        target.DownloadMediaAsync("42", Arg.Any<CancellationToken>())
            .Returns(new MediaDownload([9, 9], "image/png"));
    }

    private DocumentFileContentReader CreateReader() =>
        new(settings, storageResolver, targetResolver, NullLogger<DocumentFileContentReader>.Instance);

    private static DocumentFile File(string provider = "Sftp", string? externalMediaId = "42") => new()
    {
        StorageProvider = provider,
        RelativePath = "box/page1.jpg",
        FileName = "page1.jpg",
        MimeType = "image/jpeg",
        ExternalMediaId = externalMediaId,
    };

    [Fact]
    public async Task OpenAsync_SourceReadable_ServesSourceAndDisposesStorage()
    {
        storage.OpenReadAsync("box/page1.jpg", Arg.Any<CancellationToken>()).Returns(new MemoryStream([1]));

        var content = await CreateReader().OpenAsync(File(), TestContext.Current.CancellationToken);

        Assert.NotNull(content);
        Assert.False(content.FromPublishingTarget);
        Assert.Equal("image/jpeg", content.ContentType);
        await storage.Received(1).DisposeAsync();
        await target.DidNotReceiveWithAnyArgs().DownloadMediaAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OpenAsync_SourceFails_FallsBackToPublishedOriginal()
    {
        storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("socket closed"));

        var content = await CreateReader().OpenAsync(File(), TestContext.Current.CancellationToken);

        Assert.NotNull(content);
        Assert.True(content.FromPublishingTarget);
        Assert.Equal("image/png", content.ContentType);
        await target.Received(1).DownloadMediaAsync("42", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenAsync_FileFromAnotherProvider_SkipsSourceAndUsesTarget()
    {
        var content = await CreateReader().OpenAsync(File(provider: "LocalDisk"), TestContext.Current.CancellationToken);

        Assert.NotNull(content);
        Assert.True(content.FromPublishingTarget);
        await storageResolver.DidNotReceiveWithAnyArgs().GetActiveAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OpenAsync_SourceFailsAndNeverPublished_ReturnsNull()
    {
        storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException());

        var content = await CreateReader().OpenAsync(File(externalMediaId: null), TestContext.Current.CancellationToken);

        Assert.Null(content);
    }

    [Fact]
    public async Task OpenAsync_SourceFailsAndPublishingDisabled_ReturnsNull()
    {
        storage.OpenReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException());
        targetResolver.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((IPublishingTarget?)null);

        var content = await CreateReader().OpenAsync(File(), TestContext.Current.CancellationToken);

        Assert.Null(content);
    }
}
