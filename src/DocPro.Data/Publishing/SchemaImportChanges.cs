namespace DocPro.Data.Publishing;

/// <summary>What a schema import does to one kind of local row — by name, since that is what the admin recognises.</summary>
/// <param name="Updated">Renamed to follow the target, or brought back from retirement because the target lists it again.</param>
/// <param name="Retired">No longer listed by the target. Retired, never deleted (PLAN.md §6.5): existing records keep pointing at them.</param>
public sealed record SchemaImportChanges(
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Updated,
    IReadOnlyList<string> Retired)
{
    public static SchemaImportChanges None { get; } = new([], [], []);

    public bool HasChanges => Added.Count > 0 || Updated.Count > 0 || Retired.Count > 0;
}
