namespace DocPro.Data.Projects;

public sealed record SettingsGuardResult(IReadOnlyList<SettingsGuardMessage> Blocking, IReadOnlyList<SettingsGuardMessage> Warnings)
{
    public static SettingsGuardResult Clear { get; } = new([], []);

    public bool IsBlocked => Blocking.Count > 0;
}
