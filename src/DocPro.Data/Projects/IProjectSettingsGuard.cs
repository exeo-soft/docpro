namespace DocPro.Data.Projects;

/// <summary>
/// What a settings change would break for the current project's existing records (spec §6.5).
/// Blocking results must stop the save; warnings are shown after it.
/// </summary>
public interface IProjectSettingsGuard
{
    Task<SettingsGuardResult> CheckPublishingAsync(string proposedBaseUrl, CancellationToken cancellationToken = default);

    Task<SettingsGuardResult> CheckStorageAsync(StorageLocation proposed, CancellationToken cancellationToken = default);
}
