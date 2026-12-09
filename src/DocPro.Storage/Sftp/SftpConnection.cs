using System.Diagnostics;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace DocPro.Storage.Sftp;

/// <summary>
/// One SSH session: the client, the authentication methods it logs in with, and the host-key
/// check. Outlives a single <see cref="SftpDocumentStorage"/> when it is pooled.
/// </summary>
internal sealed class SftpConnection(ISftpClient client) : IAsyncDisposable
{
    /// <summary>
    /// Under the two-minute idle timeout, so a NAS that drops quiet sessions never gets the chance,
    /// and a session that died anyway shows up as not connected before it is handed out.
    /// </summary>
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(30);

    private string? expectedFingerprint;
    // The public SftpClient(ConnectionInfo) constructor does not take ownership of these.
    private IDisposable[] authenticationMethods = [];
    private Action<TimeSpan>? connected;
    private Task? connecting;

    public ISftpClient Client => client;

    public bool IsConnected => client.IsConnected;

    /// <summary>
    /// The server's SHA256 host-key fingerprint as FileZilla/<c>ssh</c> print it (<c>SHA256:…</c>),
    /// once connected. Null for substituted clients and before the first operation.
    /// </summary>
    public string? ServerFingerprint { get; private set; }

    /// <summary>
    /// With <see cref="SftpConnectionSettings.ExpectedFingerprint"/> set, a server presenting any
    /// other host key is refused — that is the whole defence against someone answering in the
    /// server's place. Left blank, any key is accepted and <see cref="ServerFingerprint"/> shows
    /// what to pin. <paramref name="connected"/> hears how long each login took.
    /// </summary>
    public static SftpConnection Create(SftpConnectionSettings settings, Action<TimeSpan>? connected = null)
    {
        // Offering keyboard-interactive next to plain password is what FileZilla does silently:
        // many servers (Synology DSM among them) switch "password" off and ask for the same
        // password through a keyboard-interactive prompt instead.
        var keyboardInteractive = new KeyboardInteractiveAuthenticationMethod(settings.Username);
        keyboardInteractive.AuthenticationPrompt += (_, e) =>
        {
            foreach (var prompt in e.Prompts)
            {
                prompt.Response = settings.Password;
            }
        };

        var passwordMethod = new PasswordAuthenticationMethod(settings.Username, settings.Password);
        var client = new SftpClient(new ConnectionInfo(settings.Host, settings.Port, settings.Username, passwordMethod, keyboardInteractive))
        {
            KeepAliveInterval = KeepAliveInterval,
        };
        var expected = NormaliseFingerprint(settings.ExpectedFingerprint);
        var connection = new SftpConnection(client);

        client.HostKeyReceived += (_, e) =>
        {
            connection.ServerFingerprint = "SHA256:" + e.FingerPrintSHA256;
            e.CanTrust = expected is null || string.Equals(expected, e.FingerPrintSHA256, StringComparison.Ordinal);
        };

        connection.expectedFingerprint = expected;
        connection.authenticationMethods = [passwordMethod, keyboardInteractive];
        connection.connected = connected;
        return connection;
    }

    public async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (client.IsConnected)
        {
            return;
        }

        try
        {
            var started = Stopwatch.GetTimestamp();
            connecting = client.ConnectAsync(cancellationToken);
            await connecting;
            connected?.Invoke(Stopwatch.GetElapsedTime(started));
        }
        catch (SshConnectionException) when (expectedFingerprint is not null && ServerFingerprint is not null
            && !string.Equals(ServerFingerprint, "SHA256:" + expectedFingerprint, StringComparison.Ordinal))
        {
            // SSH.NET reports a refused host key as a bare "key exchange failed"; say which key it was.
            throw new InvalidOperationException(
                $"The server's host key {ServerFingerprint} does not match the configured fingerprint SHA256:{expectedFingerprint}.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        // The picker lets go of its storage when the dialog closes, which can be in the middle of
        // connecting to a slow server. Authentication runs inside that attempt and would reach for
        // methods disposed underneath it (SSH.NET then fails with a null "waitHandle"), so let the
        // attempt finish first. Its outcome belongs to the operation that started it.
        if (connecting is { IsCompleted: false } pending)
        {
            await pending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        if (client.IsConnected)
        {
            client.Disconnect();
        }

        client.Dispose();
        foreach (var method in authenticationMethods)
        {
            method.Dispose();
        }
    }

    /// <summary>Accepts the fingerprint as FileZilla shows it (<c>SHA256:abc…</c>), as <c>ssh</c>
    /// does, or bare; trailing base64 padding is dropped to match SSH.NET's form.</summary>
    private static string? NormaliseFingerprint(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return null;
        }

        var value = fingerprint.Trim();
        if (value.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
        {
            value = value["SHA256:".Length..];
        }

        return value.TrimEnd('=');
    }
}
