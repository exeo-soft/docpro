using System.Globalization;

namespace DocPro.Data.Shortcuts;

/// <summary>
/// Turns a stored binding into something worth showing a person. <c>KeyS</c> is the right thing to
/// store and the wrong thing to print on a settings screen.
/// <para>
/// Not localised, deliberately: these are the legends printed on the keys themselves, and a
/// keyboard does not translate. The modifier names are the same in both languages the app ships.
/// </para>
/// </summary>
public static class ShortcutKeyLabel
{
    /// <summary>The whole keystroke, e.g. <c>Ctrl + Shift + S</c>. Empty when nothing is bound.</summary>
    public static string For(ShortcutBinding binding)
    {
        if (!binding.IsBound)
        {
            return string.Empty;
        }

        var parts = new List<string>(4);
        if (binding.Ctrl)
        {
            parts.Add("Ctrl");
        }

        if (binding.Alt)
        {
            parts.Add("Alt");
        }

        if (binding.Shift)
        {
            parts.Add("Shift");
        }

        parts.Add(ForKey(binding.Code!));
        return string.Join(" + ", parts);
    }

    /// <summary>The legend for one physical key, from its <c>KeyboardEvent.code</c>.</summary>
    public static string ForKey(string code) => code switch
    {
        "ArrowLeft" => "←",
        "ArrowRight" => "→",
        "ArrowUp" => "↑",
        "ArrowDown" => "↓",
        "Equal" => "=",
        "Minus" => "-",
        "Comma" => ",",
        "Period" => ".",
        "Slash" => "/",
        "Backslash" => "\\",
        "Semicolon" => ";",
        "Quote" => "'",
        "BracketLeft" => "[",
        "BracketRight" => "]",
        "Backquote" => "`",
        "Space" => "Space",
        // KeyS -> S, Digit0 -> 0, NumpadAdd -> Num Add. Anything else — Enter, Escape, F2, Home,
        // Delete — already reads as what is written on the key.
        _ when code.StartsWith("Key", StringComparison.Ordinal) && code.Length > 3 => code[3..],
        _ when code.StartsWith("Digit", StringComparison.Ordinal) && code.Length > 5 => code[5..],
        _ when code.StartsWith("Numpad", StringComparison.Ordinal) && code.Length > 6 =>
            string.Create(CultureInfo.InvariantCulture, $"Num {code[6..]}"),
        _ => code,
    };
}
