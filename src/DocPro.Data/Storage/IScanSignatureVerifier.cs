namespace DocPro.Data.Storage;

/// <summary>Checks scans on the active storage against the signature their extension promises.</summary>
public interface IScanSignatureVerifier
{
    /// <summary>
    /// The paths, in the order given, whose first bytes are not what their extension says — or whose
    /// extension is not a scan type at all. A storage failure (server down, file gone) is thrown, not
    /// reported as a mismatch: that is a different problem with a different fix.
    /// </summary>
    Task<IReadOnlyList<string>> FindMismatchesAsync(IReadOnlyList<string> relativePaths, CancellationToken cancellationToken = default);
}
