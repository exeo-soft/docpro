namespace DocPro.Publishing;

/// <summary>The publishing lifecycle (PLAN.md §6.2). <see cref="Disabled"/> means no target — everything publishing-related disappears from the UI, not just disabled buttons.</summary>
public enum PublishingState
{
    Disabled,
    Configured,

    /// <summary>The target's item sets, vocabularies and resource templates have been imported at least once — the precondition for <see cref="Active"/>.</summary>
    SchemaImported,
    Active,
}
