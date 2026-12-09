namespace DocPro.DynamicForms;

/// <summary>The publishing target's value type for a mapped field (PLAN.md §6.4 step 5) — Omeka's <c>type</c> on a property value.</summary>
public enum PublishingValueType
{
    Literal,
    Uri,
    Resource,

    /// <summary>Backed by a controlled <see cref="Vocabulary"/> provisioned as a custom vocab on the target (<see cref="PublishingMapping.CustomVocabId"/>).</summary>
    CustomVocab,
}
