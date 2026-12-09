namespace DocPro.DynamicForms;

/// <summary>
/// Why a field's value was refused. A kind rather than a message: the engine has no locale, and
/// the screen that shows the violation already knows how to name the field it belongs to.
/// </summary>
public enum FieldViolationKind
{
    /// <summary>Required, and left empty.</summary>
    Required,

    /// <summary>Longer than <see cref="FieldRules.MaxLength"/>.</summary>
    TooLong,

    /// <summary>Below <see cref="FieldRules.Minimum"/>.</summary>
    BelowMinimum,

    /// <summary>Above <see cref="FieldRules.Maximum"/>.</summary>
    AboveMaximum,

    /// <summary>Does not match <see cref="FieldRules.Pattern"/>.</summary>
    PatternMismatch,
}
