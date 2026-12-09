using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DocPro.Storage.Sftp;

/// <summary>
/// Logged-in SFTP sessions kept between requests. Every image the viewer shows is its own request,
/// and without this each one paid for a TCP connect, a key exchange and a login (keyboard-interactive
/// on Synology) before the first byte — long enough that paging on in the viewer cancelled most of
/// them. A storage takes an idle session here and gives it back when disposed.
/// </summary>
/// <remarks>
/// A session goes back only when nothing went wrong on it: a cancelled or failed transfer leaves
/// SSH.NET in a state nobody should inherit, so that session is closed instead (see
/// <see cref="SftpDocumentStorage"/>). One app instance, one pool — a singleton.
/// </remarks>
public sealed partial class SftpConnectionPool : IAsyncDisposable
{
    /// <summary>Long enough to carry someone paging through a record; short enough that a NAS
    /// with a session cap is not left holding connections nobody is using.</summary>
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Idle sessions kept per server. A viewer loads one page at a time, so a handful covers a few
    /// people at once; consumer NAS boxes cap concurrent sessions, and more would only crowd it.
    /// </summary>
    internal const int MaxIdlePerServer = 4;

    private readonly Func<SftpConnectionSettings, SftpConnection> connect;
    private readonly TimeProvider timeProvider;
    private readonly ITimer sweeper;
    private readonly Lock gate = new();
    private readonly Dictionary<SftpConnectionSettings, List<IdleConnection>> idle = [];
    private bool disposed;

    public SftpConnectionPool(TimeProvider timeProvider, ILogger<SftpConnectionPool>? logger = null)
        : this(CreateConnector(logger ?? NullLogger<SftpConnectionPool>.Instance), timeProvider)
    {
    }

    internal SftpConnectionPool(Func<SftpConnectionSettings, SftpConnection> connect, TimeProvider timeProvider)
    {
        this.connect = connect;
        this.timeProvider = timeProvider;
        var sweepEvery = IdleTimeout / 4;
        sweeper = timeProvider.CreateTimer(static pool => ((SftpConnectionPool)pool!).Sweep(), this, sweepEvery, sweepEvery);
    }

    /// <summary>A storage on an idle session for <paramref name="settings"/>, or on a new one that
    /// logs in on first use. Disposing the storage returns the session.</summary>
    public SftpDocumentStorage Open(SftpConnectionSettings settings, string remoteRootPath) =>
        new(Rent(settings), remoteRootPath, lease: new(this, settings));

    public async ValueTask DisposeAsync()
    {
        List<SftpConnection> remaining;
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            remaining = [.. idle.Values.SelectMany(list => list).Select(entry => entry.Connection)];
            idle.Clear();
        }

        await sweeper.DisposeAsync();
        await CloseAllAsync(remaining);
    }

    internal async ValueTask ReturnAsync(SftpConnectionSettings settings, SftpConnection connection)
    {
        lock (gate)
        {
            if (!disposed)
            {
                if (!idle.TryGetValue(settings, out var list))
                {
                    list = [];
                    idle.Add(settings, list);
                }

                if (list.Count < MaxIdlePerServer)
                {
                    list.Add(new IdleConnection(connection, timeProvider.GetUtcNow()));
                    return;
                }
            }
        }

        await connection.DisposeAsync();
    }

    private SftpConnection Rent(SftpConnectionSettings settings)
    {
        List<SftpConnection>? stale = null;
        lock (gate)
        {
            if (idle.TryGetValue(settings, out var list))
            {
                // Newest first: the sessions at the back stay warm, the ones at the front age out.
                while (list.Count > 0)
                {
                    var entry = list[^1];
                    list.RemoveAt(list.Count - 1);
                    if (entry.Connection.IsConnected && !IsExpired(entry))
                    {
                        CloseInBackground(stale);
                        return entry.Connection;
                    }

                    (stale ??= []).Add(entry.Connection);
                }
            }
        }

        CloseInBackground(stale);
        return connect(settings);
    }

    private void Sweep()
    {
        List<SftpConnection>? expired = null;
        lock (gate)
        {
            foreach (var list in idle.Values)
            {
                list.RemoveAll(entry =>
                {
                    if (!IsExpired(entry) && entry.Connection.IsConnected)
                    {
                        return false;
                    }

                    (expired ??= []).Add(entry.Connection);
                    return true;
                });
            }
        }

        CloseInBackground(expired);
    }

    private bool IsExpired(IdleConnection entry) => timeProvider.GetUtcNow() - entry.ReturnedAt >= IdleTimeout;

    /// <summary>Saying goodbye to a server can block on the network; neither a request waiting for
    /// its own session nor the sweep timer should wait for that.</summary>
    private static void CloseInBackground(List<SftpConnection>? connections)
    {
        if (connections is { Count: > 0 })
        {
            _ = Task.Run(() => CloseAllAsync(connections));
        }
    }

    private static async Task CloseAllAsync(List<SftpConnection> connections)
    {
        foreach (var connection in connections)
        {
#pragma warning disable CA1031 // A session already dead or half-closed fails its goodbye in any number
            // of SSH.NET ways; there is no one left to tell, and the rest still need closing.
            try
            {
                await connection.DisposeAsync();
            }
            catch (Exception)
            {
            }
#pragma warning restore CA1031
        }
    }

    private static Func<SftpConnectionSettings, SftpConnection> CreateConnector(ILogger logger) =>
        settings => SftpConnection.Create(settings, elapsed => Log.Connected(logger, settings.Host, settings.Port, (long)elapsed.TotalMilliseconds));

    private sealed record IdleConnection(SftpConnection Connection, DateTimeOffset ReturnedAt);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Logged in to SFTP server {Host}:{Port} in {ElapsedMilliseconds} ms.")]
        public static partial void Connected(ILogger logger, string host, int port, long elapsedMilliseconds);
    }
}
