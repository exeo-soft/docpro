using System.Text.Json.Serialization;

namespace DocPro.Data.Shortcuts;

/// <summary>
/// The keystroke that fires one of the entry screen's actions. As with
/// <see cref="Metadata.BasicFieldLayout"/> there is nothing here to add or delete: the action list
/// is code, so the admin only decides which keys reach it.
/// </summary>
public sealed class ShortcutBinding
{
    /// <summary>One of the <see cref="ShortcutCatalog"/> action keys. Settable so this round-trips
    /// through JSON; nothing ever changes it on an existing entry.</summary>
    public required string Action { get; set; }

    /// <summary>
    /// A <c>KeyboardEvent.code</c> — <c>KeyS</c>, <c>F2</c>, <c>ArrowRight</c>. The physical key,
    /// deliberately, not the character it produces: <c>KeyboardEvent.key</c> follows the keyboard
    /// layout, so a binding stored as "s" stops working the moment a cataloguer switches to Greek
    /// and that key starts reporting "σ". Null leaves the action unbound.
    /// </summary>
    public string? Code { get; set; }

    public bool Ctrl { get; set; }

    public bool Alt { get; set; }

    public bool Shift { get; set; }

    /// <summary>True when a key is actually assigned — an unbound action is a valid state.</summary>
    /// <remarks>Derived, so it is kept out of the stored JSON and out of what the browser is
    /// handed: a copy of a fact already in <see cref="Code"/> is a copy that can go stale.</remarks>
    [JsonIgnore]
    public bool IsBound => !string.IsNullOrEmpty(Code);

    /// <summary>
    /// What makes two bindings collide. Only the keystroke counts, not which action it points at,
    /// which is exactly the clash <see cref="ShortcutService"/> refuses to save.
    /// </summary>
    [JsonIgnore]
    public string Combination => IsBound
        ? $"{(Ctrl ? "Ctrl+" : null)}{(Alt ? "Alt+" : null)}{(Shift ? "Shift+" : null)}{Code}"
        : string.Empty;
}
