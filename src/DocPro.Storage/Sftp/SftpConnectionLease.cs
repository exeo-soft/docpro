namespace DocPro.Storage.Sftp;

/// <summary>Where a pooled storage gives its session back.</summary>
internal sealed record SftpConnectionLease(SftpConnectionPool Pool, SftpConnectionSettings Settings);
