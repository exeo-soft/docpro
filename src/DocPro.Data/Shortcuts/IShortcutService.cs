namespace DocPro.Data.Shortcuts;

/// <summary>Reads and writes the entry screen's key bindings, one set for the whole deployment.</summary>
public interface IShortcutService
{
    /// <summary>
    /// Every action in <see cref="ShortcutCatalog"/> exactly once, whatever is in storage — an
    /// instance that has never visited the admin screen gets the defaults.
    /// </summary>
    Task<IReadOnlyList<ShortcutBinding>> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>Stores the set.</summary>
    /// <exception cref="InvalidOperationException">Two actions share a keystroke, or one was given
    /// a keystroke the browser will never hand to the page.</exception>
    Task SaveAsync(IReadOnlyList<ShortcutBinding> bindings, CancellationToken cancellationToken = default);
}
