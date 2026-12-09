using System.Text.Json;
using DocPro.Data.Settings;

namespace DocPro.Data.Shortcuts;

/// <summary>
/// Keeps the bindings as one JSON setting rather than a table of their own, for the same reasons as
/// <see cref="Metadata.BasicFieldLayoutService"/>: a dozen rows that only ever change together,
/// read once per entry screen, where a table would buy a migration and a join for nothing.
/// </summary>
public sealed class ShortcutService(IInstanceSettingsService settings) : IShortcutService
{
    private const string SettingSection = "EntryForm";
    private const string SettingKey = "Shortcuts";

    public async Task<IReadOnlyList<ShortcutBinding>> GetAsync(CancellationToken cancellationToken = default)
    {
        var json = await settings.GetAsync(SettingSection, SettingKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return ShortcutCatalog.CreateDefaults();
        }

        List<ShortcutBinding>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<List<ShortcutBinding>>(json, (JsonSerializerOptions?)null);
        }
        catch (JsonException)
        {
            // Hand-edited or written by an older shape of this class. The defaults are a working
            // keyboard; refusing to render the entry screen over a bad setting is not.
            return ShortcutCatalog.CreateDefaults();
        }

        return stored is null ? ShortcutCatalog.CreateDefaults() : Normalize(stored);
    }

    public async Task SaveAsync(IReadOnlyList<ShortcutBinding> bindings, CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(bindings);

        // Checked on the way in rather than resolved on the way out: two actions on one keystroke
        // has no right answer, and picking one silently would leave the admin looking at a screen
        // that says something different from what the keyboard does.
        var clash = normalized
            .Where(binding => binding.IsBound)
            .GroupBy(binding => binding.Combination, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);

        if (clash is not null)
        {
            throw new InvalidOperationException(
                $"The keystroke {clash.Key} is assigned to more than one action: {string.Join(", ", clash.Select(b => b.Action))}.");
        }

        if (normalized.Find(ShortcutCatalog.IsReserved) is { } reserved)
        {
            throw new InvalidOperationException(
                $"The keystroke {reserved.Combination} is reserved by the browser and would never reach the page.");
        }

        var json = JsonSerializer.Serialize(normalized, (JsonSerializerOptions?)null);

        // Not a secret: it is which keys an operator presses, and marking it one would encrypt a
        // value every entry screen reads.
        await settings.SetAsync(SettingSection, SettingKey, json, isSecret: false, cancellationToken);
    }

    /// <summary>
    /// Reconciles whatever was stored with the catalogue, so the result is always every action
    /// exactly once: actions the code no longer has are dropped, actions added since the set was
    /// saved arrive on their default keys, and the order is the catalogue's rather than the file's.
    /// </summary>
    private static List<ShortcutBinding> Normalize(IEnumerable<ShortcutBinding> bindings)
    {
        var stored = bindings
            .Where(binding => ShortcutCatalog.Contains(binding.Action))
            .GroupBy(binding => binding.Action, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var defaults = ShortcutCatalog.CreateDefaults();

        return
        [
            .. defaults.Select(fallback => stored.TryGetValue(fallback.Action, out var binding)
                ? new ShortcutBinding
                {
                    Action = fallback.Action,
                    // Empty and null both mean unbound; storing one of them keeps the comparison
                    // in Combination from having to care which.
                    Code = string.IsNullOrWhiteSpace(binding.Code) ? null : binding.Code,
                    Ctrl = binding.Ctrl,
                    Alt = binding.Alt,
                    Shift = binding.Shift,
                }
                : fallback),
        ];
    }
}
