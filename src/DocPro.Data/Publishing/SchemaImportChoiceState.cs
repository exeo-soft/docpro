namespace DocPro.Data.Publishing;

/// <summary>Where one thing the target offers stands locally — what the selection screen marks and pre-checks (PLAN.md §6.5).</summary>
public enum SchemaImportChoiceState
{
    /// <summary>Never imported. Unchecked by default.</summary>
    New,

    /// <summary>Imported and in use. Checked by default; unchecking it retires it.</summary>
    Imported,

    /// <summary>Imported once, then retired — by the admin leaving it out, or by the target dropping it. Unchecked by default.</summary>
    Retired,
}
