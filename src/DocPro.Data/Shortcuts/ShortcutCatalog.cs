namespace DocPro.Data.Shortcuts;

/// <summary>
/// The entry screen's keyboard-driven actions and the keys they ship on. The list is code, not
/// data: each action maps to a method the screen implements, so an action nobody wrote code for
/// would do nothing and one removed from here would leave an orphaned binding behind — which is
/// why an admin can rebind these but never add or delete one.
/// </summary>
public static class ShortcutCatalog
{
    public const string Save = "Save";
    public const string SaveAndNew = "SaveAndNew";
    public const string Publish = "Publish";
    public const string PublishAndNew = "PublishAndNew";
    public const string Copy = "Copy";
    public const string Paste = "Paste";
    public const string FocusTitle = "FocusTitle";
    public const string NextFile = "NextFile";
    public const string PreviousFile = "PreviousFile";
    public const string ZoomIn = "ZoomIn";
    public const string ZoomOut = "ZoomOut";
    public const string ZoomReset = "ZoomReset";

    /// <summary>Every action, grouped the way the admin screen lists them: the record first, then
    /// the clipboard, then moving around the scans.</summary>
    public static IReadOnlyList<string> Actions { get; } =
    [
        Save, SaveAndNew, Publish, PublishAndNew,
        Copy, Paste,
        FocusTitle, NextFile, PreviousFile, ZoomIn, ZoomOut, ZoomReset,
    ];

    public static bool Contains(string action) => Actions.Contains(action, StringComparer.Ordinal);

    /// <summary>
    /// Keystrokes the browser keeps for itself. A page cannot preventDefault its way out of a new
    /// tab or a reload, so allowing one to be bound here would produce a shortcut that silently
    /// never fires — better to refuse it at the point the admin types it.
    /// </summary>
    private static readonly HashSet<string> ReservedCombinations = new(StringComparer.Ordinal)
    {
        "Ctrl+KeyW", "Ctrl+KeyT", "Ctrl+KeyN", "Ctrl+Shift+KeyW", "Ctrl+Shift+KeyT", "Ctrl+Shift+KeyN",
        "Ctrl+Tab", "Ctrl+Shift+Tab", "F5", "Ctrl+F5", "F11", "F12", "Alt+F4",
    };

    public static bool IsReserved(ShortcutBinding binding) =>
        binding.IsBound && ReservedCombinations.Contains(binding.Combination);

    /// <summary>
    /// A fresh list every call, because the caller edits what it gets back.
    /// <para>
    /// Ctrl for what happens to the record, Alt for everything else. The four actions that arrived
    /// with the admin screen took Alt rather than the Ctrl+Shift the existing pair suggests:
    /// Ctrl+Shift+C, Ctrl+Shift+V and Ctrl+Shift+P all open developer tools and never reach the
    /// page. Alt was already the modifier for moving between scans, so it is not a new idea here.
    /// </para>
    /// </summary>
    public static IReadOnlyList<ShortcutBinding> CreateDefaults() =>
    [
        new() { Action = Save, Code = "KeyS", Ctrl = true },
        new() { Action = SaveAndNew, Code = "KeyN", Alt = true },
        new() { Action = Publish, Code = "KeyP", Alt = true },
        new() { Action = PublishAndNew, Code = "Enter", Ctrl = true },
        new() { Action = Copy, Code = "KeyC", Alt = true },
        new() { Action = Paste, Code = "KeyV", Alt = true },
        new() { Action = FocusTitle, Code = "F2" },
        new() { Action = NextFile, Code = "ArrowRight", Alt = true },
        new() { Action = PreviousFile, Code = "ArrowLeft", Alt = true },
        // Equal rather than a "+" character: this is the physical key, and unshifted it is "=",
        // which is the second half of what the old hard-coded handler accepted.
        new() { Action = ZoomIn, Code = "Equal", Ctrl = true },
        new() { Action = ZoomOut, Code = "Minus", Ctrl = true },
        new() { Action = ZoomReset, Code = "Digit0", Ctrl = true },
    ];
}
