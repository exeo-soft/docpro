namespace DocPro.Web.Components.Common;

/// <summary>
/// What a <see cref="GridAction"/> does. The kind picks the icon (and, for <see cref="Delete"/>,
/// the danger colour), so every grid shows the same glyph for the same verb.
/// </summary>
public enum GridActionKind
{
    Open,
    Edit,
    Delete,
    MoveUp,
    MoveDown,
    MoveUnder,
    Promote,
    Deprecate,
    Reactivate,
    Disable,
    Enable,
}
