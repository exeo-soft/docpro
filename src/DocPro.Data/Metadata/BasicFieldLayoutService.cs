using System.Text.Json;
using DocPro.Data.Projects;
using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

/// <summary>
/// Keeps the layout as one JSON setting rather than a table of its own: it is seven rows that only
/// ever change together, read once per entry screen, and a table would buy a migration and a join
/// for nothing.
/// </summary>
public sealed class BasicFieldLayoutService(IProjectSettingsService settings) : IBasicFieldLayoutService
{
    private const string SettingSection = "EntryForm";
    private const string SettingKey = "BasicFields";

    public async Task<IReadOnlyList<BasicFieldLayout>> GetAsync(CancellationToken cancellationToken = default)
    {
        var json = await settings.GetAsync(SettingSection, SettingKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return BasicFieldCatalog.CreateDefaults();
        }

        List<BasicFieldLayout>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<List<BasicFieldLayout>>(json, (JsonSerializerOptions?)null);
        }
        catch (JsonException)
        {
            // Hand-edited or written by an older shape of this class. The defaults are a working
            // screen; refusing to render the entry form over a bad setting is not.
            return BasicFieldCatalog.CreateDefaults();
        }

        return stored is null ? BasicFieldCatalog.CreateDefaults() : Normalize(stored);
    }

    public async Task SaveAsync(IReadOnlyList<BasicFieldLayout> layout, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(Normalize(layout), (JsonSerializerOptions?)null);

        // Not a secret: it is which boxes an operator sees, and marking it one would encrypt a
        // value every entry screen reads.
        await settings.SetAsync(SettingSection, SettingKey, json, isSecret: false, cancellationToken);
    }

    /// <summary>
    /// Reconciles whatever was stored with the catalogue, so the result is always every field
    /// exactly once with a span the grid can place: keys the code no longer knows are dropped, keys
    /// added since the layout was saved land at the end in their default shape, and a field that
    /// must not be hidden is visible whatever the setting says.
    /// </summary>
    private static List<BasicFieldLayout> Normalize(IEnumerable<BasicFieldLayout> layout)
    {
        var known = layout
            .Where(item => BasicFieldCatalog.Contains(item.Key))
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(item => item.DisplayOrder)
            .ToList();

        var defaults = BasicFieldCatalog.CreateDefaults();
        known.AddRange(defaults.Where(d => !known.Exists(item => string.Equals(item.Key, d.Key, StringComparison.Ordinal))));

        // Renumbered from the sorted order rather than trusted: nothing stops two stored entries
        // from sharing a DisplayOrder, and the admin screen moves fields by swapping these.
        for (var index = 0; index < known.Count; index++)
        {
            var item = known[index];
            item.DisplayOrder = index;
            item.ColumnSpan = Math.Clamp(item.ColumnSpan, 1, FieldDefinition.MaxColumnSpan);
            item.IsVisible = item.IsVisible || !BasicFieldCatalog.CanHide(item.Key);
        }

        return known;
    }
}
