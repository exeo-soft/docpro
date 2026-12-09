namespace DocPro.Publishing;

/// <summary>
/// How the target should get its hands on a file's bytes (PLAN.md §7.2). Chosen by the caller,
/// not the target: it depends on where the file actually lives and on whether the deployment has
/// wired the two sides together, neither of which the publishing engine can see.
/// </summary>
public enum MediaIngestMode
{
    /// <summary>The bytes travel storage → app → target over HTTP. Always works, always the fallback.</summary>
    Multipart,

    /// <summary>The target reads the file off a filesystem it already has mounted. No bytes over HTTP.</summary>
    Sideload,

    /// <summary>The target downloads the file itself from a short-lived read-only URL. No bytes through the app.</summary>
    SignedUrl,
}
