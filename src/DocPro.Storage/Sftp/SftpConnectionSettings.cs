namespace DocPro.Storage.Sftp;

/// <summary>
/// Everything a login depends on, and so the key the <see cref="SftpConnectionPool"/> files its
/// connections under: change any of it — a new password, a re-pinned host key — and no connection
/// made with the old values is handed out again. The root folder is not part of it; it only
/// shapes paths, and one login serves every folder the account can reach.
/// </summary>
public sealed record SftpConnectionSettings(string Host, int Port, string Username, string Password, string? ExpectedFingerprint)
{
    /// <summary>A record prints every property, and this one carries a password.</summary>
    public override string ToString() => $"{Username}@{Host}:{Port}";
}
