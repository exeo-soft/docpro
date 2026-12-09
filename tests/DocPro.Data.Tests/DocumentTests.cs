using DocPro.Data.Cataloguing;
using DocPro.Data.Metadata;
using DocPro.DynamicForms;

namespace DocPro.Data.Tests;

/// <summary>
/// The aggregate on its own — no database, no EF. Everything here is a rule the entry screen and
/// the publish gate used to keep their own copies of.
/// </summary>
public sealed class DocumentTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 21, 10, 0, 0, TimeSpan.Zero);

    private static readonly CustomFieldSpec AuthorField = new()
    {
        Key = "author",
        LabelEl = "Συγγραφέας",
        FieldType = FieldType.Text,
    };

    [Fact]
    public void CreateDraft_starts_unsaved_and_pinned_to_its_template_version()
    {
        var document = Draft();

        Assert.True(document.IsUnsaved);
        Assert.Equal(DocumentStatus.Draft, document.Status);
        Assert.Equal(7, document.TemplateVersionId);
        Assert.Equal(new DocumentClassification(1, 10, 2), document.Classification);
    }

    /// <summary>
    /// PLAN.md §6.5: a new record follows its document type onto that type's form, keeping what
    /// was already typed by key.
    /// </summary>
    [Fact]
    public void RepinTemplate_moves_an_unsaved_record_and_keeps_its_values()
    {
        var document = Draft();
        document.SetFieldValue(AuthorField, "Καβάφης");

        document.RepinTemplate(9);

        Assert.Equal(9, document.TemplateVersionId);
        Assert.Equal("Καβάφης", document.CustomData.GetValue(AuthorField));
    }

    /// <summary>
    /// The entry screen autosaves two seconds after the first keystroke, so a draft is usually in
    /// the database before its type is picked. Nothing has gone out under the old form yet.
    /// </summary>
    [Fact]
    public void RepinTemplate_moves_a_saved_draft_that_never_reached_the_target()
    {
        var document = Draft();
        AsIfWrittenByTheDatabase(document, id: 5);

        document.RepinTemplate(9);

        Assert.Equal(9, document.TemplateVersionId);
    }

    /// <summary>PLAN.md §5.1: once published, a record never changes what its fields mean.</summary>
    [Fact]
    public void RepinTemplate_refuses_a_published_record()
    {
        var document = Draft();
        AsIfWrittenByTheDatabase(document, id: 5);
        document.Publish(Schema(), Now);

        Assert.False(document.CanChangeTemplate);
        Assert.Throws<InvalidOperationException>(() => document.RepinTemplate(9));
        Assert.Equal(7, document.TemplateVersionId);
    }

    /// <summary>A re-queued sync would push the record under a form it was never published with.</summary>
    [Fact]
    public void RepinTemplate_refuses_a_draft_already_sent_to_the_target()
    {
        var document = Draft();
        AsIfWrittenByTheDatabase(document, id: 5);
        document.MarkSyncPending();

        Assert.Throws<InvalidOperationException>(() => document.RepinTemplate(9));
    }

    /// <summary>The save path is what carries a re-pin to the database.</summary>
    [Fact]
    public void CopyEditableStateFrom_carries_the_template_version_of_a_draft()
    {
        var tracked = Draft();
        AsIfWrittenByTheDatabase(tracked, id: 5);
        var onScreen = Draft();
        onScreen.RepinTemplate(9);

        tracked.CopyEditableStateFrom(onScreen);

        Assert.Equal(9, tracked.TemplateVersionId);
    }

    [Fact]
    public void Rename_reads_a_cleared_box_as_no_title()
    {
        var document = Draft(title: "Πρακτικό");

        document.Rename(title: null);

        Assert.Equal(string.Empty, document.Title);
    }

    [Fact]
    public void Reclassify_writes_all_three_columns_together()
    {
        var document = Draft();

        document.Reclassify(new DocumentClassification(3, SubCategoryId: null, 4));

        Assert.Equal(3, document.CategoryId);
        Assert.Null(document.SubCategoryId);
        Assert.Equal(4, document.DocumentTypeId);
    }

    [Fact]
    public void Validate_is_happy_with_a_record_that_has_its_required_fields()
    {
        var document = Draft(title: "Πρακτικό");

        Assert.Empty(document.Validate(Schema()));
    }

    /// <summary>
    /// The regression this aggregate exists for: the publish gate checked the admin-defined fields
    /// only, so a record with no title passed it while the entry screen was still refusing to let go.
    /// </summary>
    [Fact]
    public void Validate_reports_a_missing_built_in_field()
    {
        var document = Draft(title: "   ");

        var violations = document.Validate(Schema());

        var violation = Assert.Single(violations);
        Assert.Equal(BasicFieldCatalog.Title, violation.FieldKey);
        Assert.Equal(FieldViolationKind.Required, violation.Kind);
    }

    [Fact]
    public void Validate_reports_a_missing_admin_defined_field()
    {
        var document = Draft(title: "Πρακτικό");

        var violations = document.Validate(Schema(customRequired: true));

        Assert.Equal(["author"], violations.Select(v => v.FieldKey), StringComparer.Ordinal);
    }

    [Fact]
    public void Validate_reads_an_admin_defined_value_the_record_holds()
    {
        var document = Draft(title: "Πρακτικό");
        document.SetFieldValue(AuthorField, "Παπαδόπουλος");

        Assert.Empty(document.Validate(Schema(customRequired: true)));
    }

    /// <summary>
    /// A hidden field is never a violation: the operator would have nothing to click, and the
    /// record would be permanently unpublishable.
    /// </summary>
    [Fact]
    public void Validate_ignores_a_required_built_in_field_the_admin_hid()
    {
        var document = Draft(title: "");
        var schema = new FormSchema(7, [BuiltIn(BasicFieldCatalog.Title, required: true, visible: false)], []);

        Assert.Empty(document.Validate(schema));
    }

    [Fact]
    public void Publish_moves_a_complete_record_to_Published()
    {
        var document = Draft(title: "Πρακτικό");

        document.Publish(Schema(), Now);

        Assert.Equal(DocumentStatus.Published, document.Status);
        Assert.Equal(Now, document.ModifiedAt);
    }

    [Fact]
    public void Publish_refuses_an_incomplete_record_and_names_what_is_missing()
    {
        var document = Draft(title: "");

        var exception = Assert.Throws<DocumentValidationException>(() => document.Publish(Schema(customRequired: true), Now));

        Assert.Equal(DocumentStatus.Draft, document.Status);
        Assert.Equal([BasicFieldCatalog.Title, "author"], exception.Violations.Select(v => v.FieldKey), StringComparer.Ordinal);
        // The admin-defined field is named by its label; a built-in one has only its key here,
        // because its name is the host's resource and not the engine's business.
        Assert.Contains("Συγγραφέας", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveWarnings_flags_a_date_in_the_future()
    {
        var today = new DateOnly(2026, 9, 21);
        var document = Draft();
        document.SetDocumentationDate(today.AddDays(1));
        document.SetScanningDate(today);

        var warnings = document.SaveWarnings(today);

        Assert.Single(warnings);
        Assert.Contains("τεκμηρίωσης", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SaveWarnings_says_nothing_about_a_record_dated_today() =>
        Assert.Empty(Draft().SaveWarnings(new DateOnly(2026, 9, 21)));

    /// <summary>
    /// The screen's copy and the tracked copy: only what a cataloguer can type crosses over.
    /// Copying the status or the sync columns would let a screen that has been open for a minute
    /// write back over what the outbox worker did in the meantime.
    /// </summary>
    [Fact]
    public void CopyEditableStateFrom_takes_the_fields_and_leaves_the_bookkeeping()
    {
        var tracked = Draft(title: "παλιός");
        tracked.MarkSyncPending();
        tracked.Publish(Schema(), Now);

        var edited = Draft(title: "νέος");
        edited.Reclassify(new DocumentClassification(3, SubCategoryId: null, 4));
        edited.SetLanguage("ell");
        edited.SetDocumentationDate(new DateOnly(2026, 1, 2));
        edited.SetFieldValue(AuthorField, "Παπαδόπουλος");

        tracked.CopyEditableStateFrom(edited);

        Assert.Equal("νέος", tracked.Title);
        Assert.Equal(new DocumentClassification(3, SubCategoryId: null, 4), tracked.Classification);
        Assert.Equal("ell", tracked.Language);
        Assert.Equal(new DateOnly(2026, 1, 2), tracked.DocumentationDate);
        Assert.Equal("Παπαδόπουλος", tracked.CustomData.GetValue(AuthorField));

        Assert.Equal(DocumentStatus.Published, tracked.Status);
        Assert.Equal(SyncState.Pending, tracked.Sync.State);
    }

    /// <summary>The values are cloned, or the two copies would go on sharing one dictionary and
    /// EF's snapshot would compare equal to the very object it is snapshotting.</summary>
    [Fact]
    public void CopyEditableStateFrom_does_not_share_the_admin_defined_values()
    {
        var tracked = Draft();
        var edited = Draft();
        edited.SetFieldValue(AuthorField, "πρώτος");

        tracked.CopyEditableStateFrom(edited);
        edited.SetFieldValue(AuthorField, "δεύτερος");

        Assert.Equal("πρώτος", tracked.CustomData.GetValue(AuthorField));
    }

    /// <summary>
    /// What replaced re-reading the record after a save. The screen keeps every keystroke made
    /// while the save was in flight and takes over only what the database decided.
    /// </summary>
    [Fact]
    public void AcceptSaved_takes_the_identity_without_touching_the_fields()
    {
        var saved = Draft(title: "όπως γράφτηκε");
        saved.RecordCreation(Now, "maria");
        saved.RecordSyncOutcome("omeka-1", SyncState.Synced, "hash", Now);
        AsIfWrittenByTheDatabase(saved, id: 42);

        var onScreen = Draft(title: "όπως συνεχίζει να πληκτρολογείται");
        onScreen.AcceptSaved(saved);

        Assert.Equal(42, onScreen.Id);
        Assert.False(onScreen.IsUnsaved);
        Assert.Equal("maria", onScreen.CreatedBy);
        Assert.Equal("omeka-1", onScreen.Sync.ExternalItemId);
        Assert.NotSame(saved.Sync, onScreen.Sync);
        Assert.Equal("όπως συνεχίζει να πληκτρολογείται", onScreen.Title);
    }

    [Fact]
    public void ReplaceScans_puts_the_pages_in_order()
    {
        var document = Draft();

        document.ReplaceScans([Scan(2, "β.pdf"), Scan(1, "α.pdf")]);

        Assert.Equal(["α.pdf", "β.pdf"], document.Files.Select(f => f.FileName), StringComparer.Ordinal);
    }

    [Fact]
    public void ReplaceScans_drops_what_was_there_before()
    {
        var document = Draft();
        document.ReplaceScans([Scan(1, "α.pdf")]);

        document.ReplaceScans([]);

        Assert.Empty(document.Files);
    }

    [Fact]
    public void RecordSyncOutcome_stamps_the_time_only_when_the_push_landed()
    {
        var synced = Draft();
        synced.RecordSyncOutcome("omeka-1", SyncState.Synced, "hash", Now);
        Assert.Equal(Now, synced.Sync.LastSyncedAt);

        // Unpublish: nothing is out there any more, so a later re-publish must not skip itself
        // against a hash and a timestamp from the push before it.
        var unpublished = Draft();
        unpublished.RecordSyncOutcome(externalItemId: null, SyncState.NotSynced, payloadHash: null, Now);
        Assert.Null(unpublished.Sync.LastSyncedAt);
        Assert.Null(unpublished.Sync.LastSyncedPayloadHash);
    }

    [Fact]
    public void MarkSyncFailed_records_error_and_RecordSyncOutcome_clears_it()
    {
        var document = Draft();
        document.MarkSyncFailed("Omeka 503");
        Assert.Equal(SyncState.Failed, document.Sync.State);
        Assert.Equal("Omeka 503", document.Sync.LastError);

        document.RecordSyncOutcome("omeka-1", SyncState.Synced, "hash", Now);
        Assert.Equal(SyncState.Synced, document.Sync.State);
        Assert.Null(document.Sync.LastError);
    }

    [Fact]
    public void SoftDelete_hides_the_record_and_stamps_it()
    {
        var document = Draft();

        document.SoftDelete(Now);

        Assert.True(document.IsDeleted);
        Assert.Equal(Now, document.ModifiedAt);
    }

    private static Document Draft(string title = "Πρακτικό") =>
        Document.CreateDraft(title, new DocumentClassification(1, 10, 2), templateVersionId: 7);

    /// <summary>The three fields a record cannot do without, plus one admin-defined one.</summary>
    private static FormSchema Schema(bool customRequired = false) =>
        new(
            7,
            [
                BuiltIn(BasicFieldCatalog.Title, required: true, displayOrder: 0),
                BuiltIn(BasicFieldCatalog.Category, required: true, displayOrder: 1),
                BuiltIn(BasicFieldCatalog.DocumentType, required: true, displayOrder: 2),
                BuiltIn(BasicFieldCatalog.Language, required: false, displayOrder: 3),
            ],
            [AuthorField with { IsRequired = customRequired, DisplayOrder = 0 }]);

    private static BuiltInFieldSpec BuiltIn(string key, bool required, int displayOrder = 0, bool visible = true) =>
        new()
        {
            Key = key,
            IsRequired = required,
            IsVisible = visible,
            DisplayOrder = displayOrder,
        };

    /// <summary>
    /// The identity and the row version are the database's to assign and the aggregate has no
    /// setter for either, which is the point — reflection here rather than a test-only door in the
    /// production type.
    /// </summary>
    private static void AsIfWrittenByTheDatabase(Document document, int id) =>
        typeof(Document).GetProperty(nameof(Document.Id))!.SetValue(document, id);

    private static DocumentFile Scan(int sortOrder, string fileName) => new()
    {
        SortOrder = sortOrder,
        FileName = fileName,
        StorageProvider = "Local",
        RelativePath = fileName,
        MimeType = "application/pdf",
    };
}
