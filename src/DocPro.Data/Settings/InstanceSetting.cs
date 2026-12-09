namespace DocPro.Data.Settings;

/// <summary>
/// A single per-deployment setting (Omeka credentials, storage config, ...). PLAN.md §4.2.
/// Secret values are protected at rest by <see cref="InstanceSettingsService"/> — never
/// read <see cref="Value"/> directly when <see cref="IsSecret"/> is true.
/// </summary>
public class InstanceSetting
{
    public required string Section { get; init; }

    public required string Key { get; init; }

    public required string Value { get; set; }

    public bool IsSecret { get; set; }
}
