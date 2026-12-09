using System.Globalization;
using DocPro.Data.Projects;
using DocPro.Storage;
using DocPro.Storage.FileSystem;
using DocPro.Storage.Ftps;
using DocPro.Storage.Sftp;
using FluentFTP;

namespace DocPro.Data.Storage;

/// <summary>
/// Composition glue: <see cref="DocPro.Storage"/> cannot depend on <see cref="DocPro.Data"/>
/// (engine boundary, PLAN.md §3.2), but provider config lives in the current project's settings,
/// which does. Reads settings fresh on every call; SFTP sessions are reused through
/// <see cref="SftpConnectionPool"/>, which keys them by those settings, so an edit is never served
/// by a session logged in under the old ones.
/// </summary>
public sealed class DocumentStorageResolver(IProjectSettingsService settings, SftpConnectionPool sftpPool) : IDocumentStorageResolver
{
    public Task<IDocumentStorage> GetActiveAsync(CancellationToken cancellationToken = default) =>
        ResolveAsync(pooled: true, cancellationToken);

    public Task<IDocumentStorage> GetActiveUnpooledAsync(CancellationToken cancellationToken = default) =>
        ResolveAsync(pooled: false, cancellationToken);

    private async Task<IDocumentStorage> ResolveAsync(bool pooled, CancellationToken cancellationToken)
    {
        var provider = await settings.GetAsync("Storage", "Provider", cancellationToken);

        return provider switch
        {
            "LocalDisk" or "Smb" => await CreateFileSystemAsync(cancellationToken),
            "Ftps" => await CreateFtpsAsync(cancellationToken),
            "Sftp" => await CreateSftpAsync(pooled, cancellationToken),
            null or "" => throw new StorageNotConfiguredException(),
            _ => throw new InvalidOperationException($"Unknown storage provider '{provider}'."),
        };
    }

    private async Task<IDocumentStorage> CreateFileSystemAsync(CancellationToken cancellationToken)
    {
        var rootPath = await settings.GetAsync("Storage", "RootPath", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:RootPath' is not configured.");

        return new FileSystemDocumentStorage(rootPath);
    }

    private async Task<IDocumentStorage> CreateFtpsAsync(CancellationToken cancellationToken)
    {
        var host = await settings.GetAsync("Storage", "FtpsHost", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:FtpsHost' is not configured.");
        var username = await settings.GetAsync("Storage", "FtpsUsername", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:FtpsUsername' is not configured.");
        var password = await settings.GetAsync("Storage", "FtpsPassword", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:FtpsPassword' is not configured.");
        var remoteRootPath = await settings.GetAsync("Storage", "FtpsRemoteRootPath", cancellationToken) ?? "/";
        var portRaw = await settings.GetAsync("Storage", "FtpsPort", cancellationToken);
        var allowUntrustedRaw = await settings.GetAsync("Storage", "FtpsAllowUntrustedCertificate", cancellationToken);
        var encryptionRaw = await settings.GetAsync("Storage", "FtpsEncryptionMode", cancellationToken);

        // Implicit servers (usually port 990) expect the TLS handshake first; an explicit client
        // waits for a plain-text greeting instead, and both sides sit there until the read timeout.
        var implicitTls = string.Equals(encryptionRaw, "Implicit", StringComparison.Ordinal);
        var port = int.TryParse(portRaw, CultureInfo.InvariantCulture, out var parsedPort) ? parsedPort : implicitTls ? 990 : 21;
        var client = new AsyncFtpClient(host, username, password, port);
        client.Config.EncryptionMode = implicitTls ? FtpEncryptionMode.Implicit : FtpEncryptionMode.Explicit;

        if (string.Equals(allowUntrustedRaw, "true", StringComparison.Ordinal))
        {
            client.ValidateCertificate += (_, e) => e.Accept = true;
        }

        return new FtpsDocumentStorage(client, remoteRootPath);
    }

    private async Task<IDocumentStorage> CreateSftpAsync(bool pooled, CancellationToken cancellationToken)
    {
        var host = await settings.GetAsync("Storage", "SftpHost", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:SftpHost' is not configured.");
        var username = await settings.GetAsync("Storage", "SftpUsername", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:SftpUsername' is not configured.");
        var password = await settings.GetAsync("Storage", "SftpPassword", cancellationToken)
            ?? throw new InvalidOperationException("'Storage:SftpPassword' is not configured.");
        var remoteRootPath = await settings.GetAsync("Storage", "SftpRemoteRootPath", cancellationToken) ?? "/";
        var portRaw = await settings.GetAsync("Storage", "SftpPort", cancellationToken);
        var fingerprint = await settings.GetAsync("Storage", "SftpHostKeyFingerprint", cancellationToken);

        var port = int.TryParse(portRaw, CultureInfo.InvariantCulture, out var parsedPort) ? parsedPort : 22;
        var connection = new SftpConnectionSettings(host, port, username, password, fingerprint);
        return pooled ? sftpPool.Open(connection, remoteRootPath) : SftpDocumentStorage.Create(connection, remoteRootPath);
    }
}
