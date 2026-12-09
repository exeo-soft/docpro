using DocPro.Storage.Sftp;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// SSH.NET's file stream cannot be substituted (sealed, private constructor), so the header read
/// is checked against a real SFTP server in a container — the reason this lives here, beside the
/// other Docker-backed tests, and not in DocPro.Storage.Tests.
/// </summary>
public sealed class SftpHeaderReadTests : IAsyncLifetime
{
    private const string User = "docpro";
    private const string Password = "docpro-test";

    private readonly IContainer _server = new ContainerBuilder("atmoz/sftp:alpine")
        .WithCommand($"{User}:{Password}:::scans")
        .WithPortBinding(22, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server listening on"))
        .Build();

    public async ValueTask InitializeAsync() => await _server.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await _server.DisposeAsync();

    [Fact]
    public async Task Only_the_first_bytes_are_returned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var storage = Connect();
        await storage.SaveAsync("batch/page1.png", new MemoryStream([.. Enumerable.Range(0, 200_000).Select(i => (byte)i)]), ct);

        var header = await storage.ReadHeaderAsync("batch/page1.png", 8, ct);

        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, header);
    }

    [Fact]
    public async Task A_shorter_file_is_returned_whole()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var storage = Connect();
        await storage.SaveAsync("batch/tiny.jpg", new MemoryStream([0xFF, 0xD8]), ct);

        Assert.Equal(new byte[] { 0xFF, 0xD8 }, await storage.ReadHeaderAsync("batch/tiny.jpg", 8, ct));
    }

    /// <summary>The picker checks a whole batch over one connection; a header read must leave it usable.</summary>
    [Fact]
    public async Task The_connection_stays_usable_after_a_header_read()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var storage = Connect();
        await storage.SaveAsync("batch/a.pdf", new MemoryStream("%PDF-1.7 aaaaaaaaaaaaaaaa"u8.ToArray()), ct);
        await storage.SaveAsync("batch/b.pdf", new MemoryStream("%PDF-1.4 bbbbbbbbbbbbbbbb"u8.ToArray()), ct);

        await storage.ReadHeaderAsync("batch/a.pdf", 8, ct);
        var second = await storage.ReadHeaderAsync("batch/b.pdf", 8, ct);

        Assert.Equal("%PDF-1.4"u8.ToArray(), second);
    }

    private SftpDocumentStorage Connect() =>
        SftpDocumentStorage.Create(new SftpConnectionSettings(_server.Hostname, _server.GetMappedPublicPort(22), User, Password, ExpectedFingerprint: null), "/scans");
}
