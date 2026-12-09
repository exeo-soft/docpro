namespace DocPro.Data.Storage;

/// <summary>
/// The current project has no storage provider yet (spec §7) — a setup step, not a fault, so the
/// entry screen shows a message and, for administrators, a link to the project's storage page.
/// </summary>
public sealed class StorageNotConfiguredException : InvalidOperationException
{
    public StorageNotConfiguredException()
        : base("Storage is not configured for this project yet.")
    {
    }

    public StorageNotConfiguredException(string message)
        : base(message)
    {
    }

    public StorageNotConfiguredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
