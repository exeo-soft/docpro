using DocPro.Storage.Sftp;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging;

namespace DocPro.Data.IntegrationTests;

/// <summary>
/// The pool against a real SSH server: a substituted client cannot show that a session SSH.NET
/// has finished a transfer on really does carry the next one, or that a cancelled transfer leaves
/// nothing behind for the request after it.
/// </summary>
public sealed class SftpConnectionPoolTests : IAsyncLifetime
{
    private const string User = "docpro";
    private const string Password = "docpro-test";

    private readonly IContainer _server = new ContainerBuilder("atmoz/sftp:alpine")
        .WithCommand($"{User}:{Password}:::scans")
        .WithPortBinding(22, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server listening on"))
        .Build();

    private readonly LoginCounter _logins = new();
    private SftpConnectionPool _pool = null!;
    private SftpConnectionSettings _settings = null!;

    public async ValueTask InitializeAsync()
    {
        await _server.StartAsync(TestContext.Current.CancellationToken);
        _settings = new SftpConnectionSettings(_server.Hostname, _server.GetMappedPublicPort(22), User, Password, ExpectedFingerprint: null);
        _pool = new SftpConnectionPool(TimeProvider.System, _logins);
    }

    public async ValueTask DisposeAsync()
    {
        await _pool.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Consecutive_requests_share_one_login()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var storage = _pool.Open(_settings, "/scans"))
        {
            await storage.SaveAsync("batch/page1.jpg", new MemoryStream([1, 2, 3]), ct);
        }

        for (var i = 0; i < 3; i++)
        {
            await using var storage = _pool.Open(_settings, "/scans");
            Assert.Equal(new byte[] { 1, 2, 3 }, await ReadAllAsync(storage, "batch/page1.jpg"));
        }

        Assert.Equal(1, _logins.Count);
    }

    /// <summary>What the viewer does on every page it moves past before the image arrived.</summary>
    [Fact]
    public async Task The_request_after_a_cancelled_download_gets_the_right_bytes()
    {
        var ct = TestContext.Current.CancellationToken;
        var large = Enumerable.Range(0, 32_000_000).Select(i => (byte)i).ToArray();
        await using (var storage = _pool.Open(_settings, "/scans"))
        {
            await storage.SaveAsync("batch/large.tif", new MemoryStream(large), ct);
            await storage.SaveAsync("batch/small.jpg", new MemoryStream([9, 8, 7]), ct);
        }

        await using (var storage = _pool.Open(_settings, "/scans"))
        {
            using var abort = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => storage.OpenReadAsync("batch/large.tif", abort.Token));
        }

        await using (var storage = _pool.Open(_settings, "/scans"))
        {
            Assert.Equal(new byte[] { 9, 8, 7 }, await ReadAllAsync(storage, "batch/small.jpg"));
        }

        Assert.Equal(2, _logins.Count);
    }

    private static async Task<byte[]> ReadAllAsync(SftpDocumentStorage storage, string path)
    {
        await using var stream = await storage.OpenReadAsync(path, TestContext.Current.CancellationToken);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, TestContext.Current.CancellationToken);
        return buffer.ToArray();
    }

    /// <summary>The pool logs once per login; that log line is the only outside view of one.</summary>
    private sealed class LoginCounter : ILogger<SftpConnectionPool>
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Interlocked.Increment(ref _count);
    }
}
