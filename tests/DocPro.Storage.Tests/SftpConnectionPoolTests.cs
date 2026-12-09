using DocPro.Storage.Sftp;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace DocPro.Storage.Tests;

public sealed class SftpConnectionPoolTests : IAsyncDisposable
{
    private const string Root = "/remote/root";

    private static readonly SftpConnectionSettings Server = new("nas.local", 22, "scanner", "secret", ExpectedFingerprint: null);

    private readonly FakeTimeProvider time = new();
    private readonly List<ISftpClient> clients = [];
    private readonly SftpConnectionPool pool;

    public SftpConnectionPoolTests() =>
        pool = new SftpConnectionPool(_ => new SftpConnection(NewClient()), time);

    public ValueTask DisposeAsync() => pool.DisposeAsync();

    /// <summary>A client that is connected after ConnectAsync and stops being so on Disconnect.</summary>
    private ISftpClient NewClient()
    {
        var connected = false;
        var client = Substitute.For<ISftpClient>();
        client.IsConnected.Returns(_ => connected);
        client.ConnectAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            connected = true;
            return Task.CompletedTask;
        });
        client.When(c => c.Disconnect()).Do(_ => connected = false);
        clients.Add(client);
        return client;
    }

    private static async Task ReadAsync(SftpDocumentStorage storage)
    {
        await using var _ = await storage.OpenReadAsync("doc/page1.jpg", TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_released_connection_serves_the_next_request_without_logging_in_again()
    {
        await using (var first = pool.Open(Server, Root))
        {
            await ReadAsync(first);
        }

        await using (var second = pool.Open(Server, Root))
        {
            await ReadAsync(second);
        }

        var client = Assert.Single(clients);
        await client.Received(1).ConnectAsync(Arg.Any<CancellationToken>());
        client.DidNotReceive().Dispose();
    }

    [Fact]
    public async Task Different_settings_never_share_a_connection()
    {
        await using (var first = pool.Open(Server, Root))
        {
            await ReadAsync(first);
        }

        await using (var second = pool.Open(Server with { Password = "changed" }, Root))
        {
            await ReadAsync(second);
        }

        Assert.Equal(2, clients.Count);
    }

    /// <summary>
    /// The browser drops an image request whenever the viewer moves to another page; SSH.NET is
    /// then left mid-transfer, and that connection must not carry the next request.
    /// </summary>
    [Fact]
    public async Task A_connection_whose_download_was_cancelled_is_closed_instead_of_reused()
    {
        var first = pool.Open(Server, Root);
        clients[0].DownloadFileAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TaskCanceledException());

        await Assert.ThrowsAsync<TaskCanceledException>(() => ReadAsync(first));
        await first.DisposeAsync();

        await using (var second = pool.Open(Server, Root))
        {
            await ReadAsync(second);
        }

        Assert.Equal(2, clients.Count);
        clients[0].Received(1).Dispose();
    }

    [Fact]
    public async Task A_missing_file_does_not_cost_the_connection()
    {
        var first = pool.Open(Server, Root);
        clients[0].DownloadFileAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SftpPathNotFoundException("No such file"));

        await Assert.ThrowsAsync<SftpPathNotFoundException>(() => ReadAsync(first));
        await first.DisposeAsync();

        await using var second = pool.Open(Server, Root);

        Assert.Single(clients);
    }

    [Fact]
    public async Task An_idle_connection_is_closed_once_the_idle_timeout_passes()
    {
        await using (var storage = pool.Open(Server, Root))
        {
            await ReadAsync(storage);
        }

        time.Advance(SftpConnectionPool.IdleTimeout + SftpConnectionPool.IdleTimeout);
        await WaitForAsync(() => clients[0].ReceivedCalls().Any(c => string.Equals(c.GetMethodInfo().Name, nameof(IDisposable.Dispose), StringComparison.Ordinal)));

        await using var next = pool.Open(Server, Root);
        Assert.Equal(2, clients.Count);
    }

    [Fact]
    public async Task Only_a_few_idle_connections_are_kept_per_server()
    {
        var storages = Enumerable.Range(0, SftpConnectionPool.MaxIdlePerServer + 1).Select(_ => pool.Open(Server, Root)).ToList();
        foreach (var storage in storages)
        {
            await ReadAsync(storage);
        }

        foreach (var storage in storages)
        {
            await storage.DisposeAsync();
        }

        clients[^1].Received(1).Dispose();
        foreach (var kept in clients[..^1])
        {
            kept.DidNotReceive().Dispose();
        }
    }

    /// <summary>The picker can close mid-listing; the connection is still busy with that listing.</summary>
    [Fact]
    public async Task A_connection_still_in_use_when_released_is_not_handed_to_anyone_else()
    {
        var first = pool.Open(Server, Root);
        var downloading = new TaskCompletionSource();
        clients[0].DownloadFileAsync(Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(downloading.Task);

        var read = ReadAsync(first);
        await first.DisposeAsync();
        downloading.SetResult();
        await read;

        await using var second = pool.Open(Server, Root);
        Assert.Equal(2, clients.Count);
    }

    [Fact]
    public async Task A_connection_that_never_connected_is_not_kept()
    {
        await using (var _ = pool.Open(Server, Root))
        {
        }

        await using var second = pool.Open(Server, Root);
        Assert.Equal(2, clients.Count);
    }

    [Fact]
    public async Task Disposing_the_pool_closes_the_idle_connections()
    {
        await using (var storage = pool.Open(Server, Root))
        {
            await ReadAsync(storage);
        }

        await pool.DisposeAsync();

        clients[0].Received(1).Disconnect();
        clients[0].Received(1).Dispose();
    }

    [Fact]
    public void The_settings_never_print_the_password() =>
        Assert.DoesNotContain("secret", Server.ToString(), StringComparison.Ordinal);

    /// <summary>The sweep hands closing to the thread pool so a slow server never holds up the timer.</summary>
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }
}
