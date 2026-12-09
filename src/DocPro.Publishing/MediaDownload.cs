namespace DocPro.Publishing;

/// <summary>
/// A file read back from the target (<see cref="IPublishingTarget.DownloadMediaAsync"/>). Buffered,
/// like the FTPS/SFTP storage reads: the HTTP response is gone by the time the caller streams it on.
/// </summary>
public sealed record MediaDownload(byte[] Content, string ContentType);
