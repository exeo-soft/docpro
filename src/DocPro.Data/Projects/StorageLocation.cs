namespace DocPro.Data.Projects;

/// <summary>
/// Where a project's scans live, as far as the guard cares (spec §6.5). <see cref="RootPath"/> is
/// <c>RootPath</c> for LocalDisk/Smb and the remote root for FTPS/SFTP; host, port and user are
/// null for the file-system providers.
/// </summary>
public sealed record StorageLocation(
    string Provider,
    string? RootPath,
    string? Host,
    int? Port,
    string? Username,
    bool CredentialChanged = false);
