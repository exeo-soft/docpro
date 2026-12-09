using DocPro.DynamicForms;

namespace DocPro.Data.Metadata;

/// <summary>
/// CRUD for controlled lists backing SingleSelect/MultiSelect fields (PLAN.md §4.1/§5.2). Terms
/// are never hard-deleted — only deactivated — consistent with how <see cref="FieldDefinition"/>
/// itself is only ever deprecated, never removed.
/// </summary>
public interface IVocabularyService
{
    Task<IReadOnlyList<Vocabulary>> ListAsync(CancellationToken cancellationToken = default);

    Task<Vocabulary> CreateAsync(string name, string? nameEn, string? externalId, CancellationToken cancellationToken = default);

    Task RenameAsync(int vocabularyId, string name, string? nameEn, string? externalId, CancellationToken cancellationToken = default);

    /// <summary>Only succeeds when nothing references the vocabulary — lets the FK constraint fail loudly otherwise.</summary>
    Task DeleteAsync(int vocabularyId, CancellationToken cancellationToken = default);

    /// <summary>The term's <see cref="VocabularyTerm.Code"/> is generated here and never changes afterwards.</summary>
    Task<VocabularyTerm> AddTermAsync(int vocabularyId, string valueEl, string? valueEn, CancellationToken cancellationToken = default);

    /// <summary>Relabels a term. Its code stays as it is, so records that chose it are unaffected.</summary>
    Task UpdateTermAsync(int termId, string valueEl, string? valueEn, CancellationToken cancellationToken = default);

    Task SetTermActiveAsync(int termId, bool isActive, CancellationToken cancellationToken = default);
}
