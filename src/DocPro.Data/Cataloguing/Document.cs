using DocPro.Data.Metadata;
using DocPro.DynamicForms;

namespace DocPro.Data.Cataloguing;

/// <summary>
/// A catalogued record — the aggregate the whole of cataloguing turns on, and the same class EF maps.
/// <para>
/// <see cref="TemplateVersionId"/> pins the record to the <c>FormTemplate</c> that was Published
/// when it was created — later field changes never alter what an already-catalogued record means.
/// </para>
/// </summary>
public class Document
{
    private readonly List<DocumentFile> _files = [];

    /// <summary>For EF only. A record that exists always has a classification and a template
    /// version, which is what <see cref="CreateDraft"/> is for.</summary>
    private Document()
    {
    }

    /// <summary>
    /// A new record, in memory. Nothing is persisted here and no id is assigned — opening the entry
    /// screen and walking away must not leave an empty Draft behind, so the insert waits for the
    /// first real change (<see cref="IDocumentService.AddAsync"/>).
    /// </summary>
    public static Document CreateDraft(string title, DocumentClassification classification, int templateVersionId) =>
        new()
        {
            Title = title,
            CategoryId = classification.CategoryId,
            SubCategoryId = classification.SubCategoryId,
            DocumentTypeId = classification.DocumentTypeId,
            Status = DocumentStatus.Draft,
            TemplateVersionId = templateVersionId,
        };

    public int Id { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public int CategoryId { get; private set; }

    public int? SubCategoryId { get; private set; }

    public int DocumentTypeId { get; private set; }

    /// <summary>The three classification columns read as the one value they are.</summary>
    public DocumentClassification Classification => new(CategoryId, SubCategoryId, DocumentTypeId);

    public DateOnly? DocumentationDate { get; private set; }

    public DateOnly? ScanningDate { get; private set; }

    public string? Language { get; private set; }

    public DocumentStatus Status { get; private set; }

    public int TemplateVersionId { get; private set; }

    /// <summary>Where the record stands with the publishing target.</summary>
    public DocumentSyncStatus Sync { get; private set; } = new();

    /// <summary>Admin-defined field values. Stored as one JSON column — see <see cref="CustomFieldValues"/>.</summary>
    public CustomFieldValues CustomData { get; private set; } = new();

    public bool IsDeleted { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset ModifiedAt { get; private set; }

    public string? ModifiedBy { get; private set; }

    /// <summary>The record's scans, in page order. Read-only: the service hands the current list back through <see cref="ReplaceScans"/>.</summary>
    public IReadOnlyList<DocumentFile> Files => _files;

    /// <summary>A record the screen is holding in memory only — never inserted, so it has no id.</summary>
    public bool IsUnsaved => Id == 0;

    public void Rename(string? title) => Title = title ?? string.Empty;

    public void Reclassify(DocumentClassification classification)
    {
        CategoryId = classification.CategoryId;
        SubCategoryId = classification.SubCategoryId;
        DocumentTypeId = classification.DocumentTypeId;
    }

    public bool CanChangeTemplate =>
        IsUnsaved || (Status == DocumentStatus.Draft && Sync.State == SyncState.NotSynced && Sync.ExternalItemId is null);

    public void RepinTemplate(int templateVersionId)
    {
        if (templateVersionId == TemplateVersionId)
        {
            return;
        }

        if (!CanChangeTemplate)
        {
            throw new InvalidOperationException("Μια δημοσιευμένη καταχώρηση δεν αλλάζει πρότυπο πεδίων.");
        }

        TemplateVersionId = templateVersionId;
    }

    public void SetDocumentationDate(DateOnly? date) => DocumentationDate = date;

    public void SetScanningDate(DateOnly? date) => ScanningDate = date;

    public void SetLanguage(string? language) => Language = language;

    public void SetFieldValue(CustomFieldSpec field, object? value) => CustomData.Set(field, value);

    public void ReplaceFieldValues(CustomFieldValues values) => CustomData = values.Clone();

    public IReadOnlyList<FieldViolation> Validate(FormSchema schema) => schema.Validate(new FieldValues(this, schema));

    public IReadOnlyList<string> SaveWarnings(DateOnly today)
    {
        var warnings = new List<string>();

        if (DocumentationDate is { } documentationDate && documentationDate > today)
        {
            warnings.Add("Η ημερομηνία τεκμηρίωσης είναι στο μέλλον.");
        }

        if (ScanningDate is { } scanningDate && scanningDate > today)
        {
            warnings.Add("Η ημερομηνία ψηφιοποίησης είναι στο μέλλον.");
        }

        return warnings;
    }

    /// <summary>
    /// Publishes the record locally, validating every required field first.
    /// </summary>
    /// <exception cref="DocumentValidationException">A required field is empty.</exception>
    public void Publish(FormSchema schema, DateTimeOffset now)
    {
        var violations = Validate(schema);
        if (violations.Count > 0)
        {
            throw new DocumentValidationException(violations, schema);
        }

        Status = DocumentStatus.Published;
        ModifiedAt = now;
    }

    public void SoftDelete(DateTimeOffset now)
    {
        IsDeleted = true;
        ModifiedAt = now;
    }

    public void RecordCreation(DateTimeOffset now, string? createdBy)
    {
        CreatedAt = now;
        CreatedBy = createdBy;
        ModifiedAt = now;
        ModifiedBy = createdBy;
    }

    public void RecordModification(DateTimeOffset now, string? modifiedBy)
    {
        ModifiedAt = now;
        ModifiedBy = modifiedBy;
    }

    public void MarkSyncPending() => Sync.MarkPending();

    public void MarkSyncFailed(string? errorMessage = null) => Sync.MarkFailed(errorMessage);

    public void MarkNotPublishable(string? reason = null) => Sync.MarkNotPublishable(reason);

    public void RecordSyncOutcome(string? externalItemId, SyncState syncState, string? payloadHash, DateTimeOffset now, string? errorMessage = null) =>
        Sync.RecordOutcome(externalItemId, syncState, payloadHash, now, errorMessage);

    public void CopyEditableStateFrom(Document other)
    {
        Rename(other.Title);
        Reclassify(other.Classification);
        DocumentationDate = other.DocumentationDate;
        ScanningDate = other.ScanningDate;
        Language = other.Language;
        RepinTemplate(other.TemplateVersionId);
        CustomData = other.CustomData.Clone();
    }

    public void AcceptSaved(Document saved)
    {
        Id = saved.Id;
        Status = saved.Status;
        Sync.CopyFrom(saved.Sync);
        CreatedAt = saved.CreatedAt;
        CreatedBy = saved.CreatedBy;
        ModifiedAt = saved.ModifiedAt;
        ModifiedBy = saved.ModifiedBy;
    }

    public void ReplaceScans(IEnumerable<DocumentFile> scans)
    {
        _files.Clear();
        _files.AddRange(scans.OrderBy(f => f.SortOrder));
    }

    private sealed class FieldValues(Document document, FormSchema schema) : IFieldValueSource
    {
        public bool HasValue(string fieldKey) => fieldKey switch
        {
            BasicFieldCatalog.Title => !string.IsNullOrWhiteSpace(document.Title),
            BasicFieldCatalog.Category => document.CategoryId != 0,
            BasicFieldCatalog.SubCategory => document.SubCategoryId is not null,
            BasicFieldCatalog.DocumentType => document.DocumentTypeId != 0,
            BasicFieldCatalog.DocumentationDate => document.DocumentationDate is not null,
            BasicFieldCatalog.ScanningDate => document.ScanningDate is not null,
            BasicFieldCatalog.Language => !string.IsNullOrWhiteSpace(document.Language),
            _ => document.CustomData.HasValue(fieldKey),
        };

        public object? GetValue(string fieldKey) => fieldKey switch
        {
            BasicFieldCatalog.Title => document.Title,
            BasicFieldCatalog.Category => document.CategoryId == 0 ? null : document.CategoryId,
            BasicFieldCatalog.SubCategory => document.SubCategoryId,
            BasicFieldCatalog.DocumentType => document.DocumentTypeId == 0 ? null : document.DocumentTypeId,
            BasicFieldCatalog.DocumentationDate => document.DocumentationDate,
            BasicFieldCatalog.ScanningDate => document.ScanningDate,
            BasicFieldCatalog.Language => document.Language,
            _ => schema.FindCustomField(fieldKey) is { } field ? document.CustomData.GetValue(field) : null,
        };
    }
}
