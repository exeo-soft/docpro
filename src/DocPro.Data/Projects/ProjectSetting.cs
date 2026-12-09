namespace DocPro.Data.Projects;

/// <summary>
/// One per-project setting — the project's half of what <see cref="Settings.InstanceSetting"/>
/// used to hold (Omeka, storage, basic field layout). Secret values are protected at rest by
/// <c>ProjectSettingsService</c>; never read <see cref="Value"/> directly when
/// <see cref="IsSecret"/> is true.
/// </summary>
public class ProjectSetting
{
    public required string Section { get; init; }

    public required string Key { get; init; }

    public required string Value { get; set; }

    public bool IsSecret { get; set; }
}
