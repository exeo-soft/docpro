using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

/// <summary>
/// Guardrail-enforcing operations on <see cref="FormTemplate"/>/<see cref="FieldDefinition"/>
/// (PLAN.md §5). All structural edits (add/rename/retype/deprecate a field) only apply to the
/// current Draft template — Published templates are immutable snapshots.
/// <para>
/// Each document type has its own lineage of versions (<see cref="FormTemplate.DocumentTypeId"/>);
/// a <c>documentTypeId</c> of null addresses the instance-wide lineage that predates per-type forms.
/// </para>
/// </summary>
public interface IFormTemplateService
{
    Task<FormTemplate?> GetLatestPublishedAsync(int? documentTypeId = null, CancellationToken cancellationToken = default);

    Task<FormTemplate?> GetCurrentDraftAsync(int? documentTypeId = null, CancellationToken cancellationToken = default);

    /// <summary>The exact version a <c>Document.TemplateVersionId</c> is pinned to — may be older than the latest Published one.</summary>
    Task<FormTemplate?> GetByIdAsync(int templateId, CancellationToken cancellationToken = default);

    /// <summary>Returns the existing Draft, or opens a new one by cloning the latest Published template's fields forward.</summary>
    Task<FormTemplate> CreateOrOpenDraftAsync(int? documentTypeId = null, CancellationToken cancellationToken = default);

    /// <summary>Rejects a Key that fails <see cref="FieldKeyValidator"/> or that has ever been used before (PLAN.md §5.3).</summary>
    Task<FieldDefinition> AddFieldAsync(int draftTemplateId, FieldDefinition field, CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies <paramref name="configure"/> to the field, then saves. Only for label/group/flag
    /// edits — never set <see cref="FieldDefinition.Key"/>, <see cref="FieldDefinition.FieldType"/>,
    /// or <see cref="FieldDefinition.IsDeprecated"/> here; use <see cref="ChangeFieldTypeAsync"/>
    /// and <see cref="SetFieldDeprecatedAsync"/> instead, which carry their own guardrails.
    /// </summary>
    Task UpdateFieldAsync(int fieldId, Action<FieldDefinition> configure, CancellationToken cancellationToken = default);

    /// <summary>Rejected unless <see cref="FieldTypeCompatibility.CanChangeType"/> allows it.</summary>
    Task ChangeFieldTypeAsync(int fieldId, FieldType newType, CancellationToken cancellationToken = default);

    /// <summary>Toggles deprecation either way — reactivating a mistakenly-deprecated field is safe and non-destructive.</summary>
    Task SetFieldDeprecatedAsync(int fieldId, bool isDeprecated, CancellationToken cancellationToken = default);

    /// <summary>Swaps <see cref="FieldDefinition.DisplayOrder"/> between two fields of the same Draft template.</summary>
    Task SwapFieldDisplayOrderAsync(int fieldId, int otherFieldId, CancellationToken cancellationToken = default);

    /// <summary>Flips the Draft to Published. From then on the row is never mutated again.</summary>
    Task PublishAsync(int draftTemplateId, CancellationToken cancellationToken = default);
}
