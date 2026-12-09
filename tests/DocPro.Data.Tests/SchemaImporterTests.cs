using DocPro.Data.Cataloguing;
using DocPro.Data.Publishing;
using DocPro.DynamicForms;
using DocPro.Publishing;

namespace DocPro.Data.Tests;

/// <summary>
/// The rules of the schema import (PLAN.md §6.5): the target is the source of truth, matching is
/// by external id then by name, and nothing is ever deleted — only retired or deprecated.
/// </summary>
public sealed class SchemaImporterTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 24, 12, 0, 0, TimeSpan.Zero);

    private static SchemaImportLocalState Local(
        List<Category>? categories = null,
        List<Vocabulary>? vocabularies = null,
        List<DocumentType>? documentTypes = null,
        Dictionary<int, FormTemplate>? latestPublishedByType = null,
        Dictionary<int, FormTemplate>? draftsByType = null,
        List<PublishingMapping>? mappings = null,
        HashSet<string>? fieldKeysEverUsed = null) => new()
        {
            Categories = categories ?? [],
            Vocabularies = vocabularies ?? [],
            DocumentTypes = documentTypes ?? [],
            LatestPublishedByType = latestPublishedByType ?? [],
            DraftsByType = draftsByType ?? [],
            Mappings = mappings ?? [],
            FieldKeysEverUsed = fieldKeysEverUsed ?? new HashSet<string>(StringComparer.Ordinal),
        };

    private static PublishingSchema Schema(
        IReadOnlyList<PublishingItemSetOption>? itemSets = null,
        IReadOnlyList<PublishingVocabularyOption>? vocabularies = null,
        IReadOnlyList<PublishingTemplateOption>? templates = null) =>
        new(itemSets ?? [], vocabularies ?? [], templates ?? []);

    private static PublishingPropertyOption Property(string term, string propertyId, string label, bool isRequired = false, params string[] dataTypes) =>
        new(term, propertyId, label) { IsRequired = isRequired, DataTypes = dataTypes };

    private static PublishingTemplateOption Template(string externalId, string label, params PublishingPropertyOption[] properties) =>
        new(externalId, label, properties);

    /// <summary>Every item set, vocab, template and field checked — these rules are about matching, not choosing.</summary>
    private static SchemaImportPlan PlanAll(SchemaImportLocalState local, PublishingSchema schema, DateTimeOffset now) =>
        SchemaImporter.Plan(local, schema, Everything(schema), now);

    private static SchemaImportSelection Everything(PublishingSchema schema) => new(
        schema.ItemSets.Select(itemSet => itemSet.ExternalId).ToHashSet(StringComparer.Ordinal),
        schema.Vocabularies.Select(vocabulary => vocabulary.ExternalId).ToHashSet(StringComparer.Ordinal),
        schema.Templates.ToDictionary(
            template => template.ExternalId,
            IReadOnlySet<string> (template) => template.Properties.Select(property => property.Term).ToHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal));

    private static SchemaImportSelection Selection(
        string[]? itemSets = null,
        string[]? vocabularies = null,
        Dictionary<string, string[]>? templates = null) => new(
        (itemSets ?? []).ToHashSet(StringComparer.Ordinal),
        (vocabularies ?? []).ToHashSet(StringComparer.Ordinal),
        (templates ?? []).ToDictionary(
            pair => pair.Key,
            IReadOnlySet<string> (pair) => pair.Value.ToHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal));

    [Fact]
    public void An_item_set_linked_by_id_follows_the_targets_name()
    {
        var category = new Category { Id = 1, Name = "Παλιό όνομα", ExternalItemSetId = "301" };

        var plan = PlanAll(Local(categories: [category]), Schema(itemSets: [new("301", "Πρακτικά")]), Now);

        Assert.Equal("Πρακτικά", category.Name);
        Assert.Equal(["Πρακτικά"], plan.Categories.Updated);
        Assert.Empty(plan.NewCategories);
    }

    [Fact]
    public void An_unlinked_category_with_the_same_name_is_linked_rather_than_duplicated()
    {
        var category = new Category { Id = 1, Name = "πρακτικά " };

        var plan = PlanAll(Local(categories: [category]), Schema(itemSets: [new("301", "Πρακτικά")]), Now);

        Assert.Equal("301", category.ExternalItemSetId);
        Assert.Empty(plan.NewCategories);
    }

    [Fact]
    public void A_new_item_set_becomes_a_top_level_category()
    {
        var plan = PlanAll(Local(), Schema(itemSets: [new("301", "Πρακτικά")]), Now);

        var category = Assert.Single(plan.NewCategories);
        Assert.Equal("Πρακτικά", category.Name);
        Assert.Equal("301", category.ExternalItemSetId);
        Assert.Equal(["Πρακτικά"], plan.Categories.Added);
    }

    /// <summary>The hierarchy is DocPro's own; an item set the admin put under a category stays there.</summary>
    [Fact]
    public void An_item_set_linked_to_a_sub_category_stays_a_sub_category_and_comes_back_from_retirement()
    {
        var subCategory = new SubCategory { Id = 10, CategoryId = 1, Name = "Αποφάσεις", ExternalItemSetId = "302", IsRetired = true };
        var category = new Category { Id = 1, Name = "Πρακτικά", ExternalItemSetId = "301", SubCategories = [subCategory] };

        var plan = PlanAll(
            Local(categories: [category]),
            Schema(itemSets: [new("301", "Πρακτικά"), new("302", "Αποφάσεις")]),
            Now);

        Assert.False(subCategory.IsRetired);
        Assert.Empty(plan.NewCategories);
        Assert.Equal(["Αποφάσεις"], plan.Categories.Updated);
    }

    [Fact]
    public void Categories_the_target_no_longer_lists_are_retired_not_deleted()
    {
        var linked = new Category { Id = 1, Name = "Καταργημένο", ExternalItemSetId = "999" };
        var local = new Category { Id = 2, Name = "Μόνο τοπικό" };

        var plan = PlanAll(Local(categories: [linked, local]), Schema(), Now);

        Assert.True(linked.IsRetired);
        Assert.False(local.IsRetired);
        Assert.Equal(["Καταργημένο"], plan.Categories.Retired);
    }

    /// <summary>A category the admin made locally is not the target's to retire — a template-only import leaves it live.</summary>
    [Fact]
    public void Local_categories_and_sub_categories_survive_an_import_that_selects_no_item_sets()
    {
        var subCategory = new SubCategory { Id = 10, CategoryId = 1, Name = "Τοπική υποκατηγορία" };
        var category = new Category { Id = 1, Name = "Τοπική κατηγορία", SubCategories = [subCategory] };

        var plan = SchemaImporter.Plan(
            Local(categories: [category]),
            Schema(),
            new SchemaImportSelection(new HashSet<string>(), new HashSet<string>(), new Dictionary<string, IReadOnlySet<string>>()),
            Now);

        Assert.False(category.IsRetired);
        Assert.False(subCategory.IsRetired);
        Assert.Empty(plan.Categories.Retired);
        Assert.DoesNotContain(plan.Warnings, warning => warning.Contains("κατηγορία", StringComparison.Ordinal));
    }

    [Fact]
    public void Vocabulary_terms_are_synced_by_value_and_a_missing_term_is_deactivated()
    {
        var kept = new VocabularyTerm { Id = 1, Code = "anglika", ValueEl = "Αγγλικά", SortOrder = 1 };
        var dropped = new VocabularyTerm { Id = 2, Code = "gallika", ValueEl = "Γαλλικά", SortOrder = 2 };
        var vocabulary = new Vocabulary { Id = 5, Name = "Γλώσσες", ExternalId = "7", Terms = [kept, dropped] };

        var plan = PlanAll(
            Local(vocabularies: [vocabulary]),
            Schema(vocabularies: [new("7", "Γλώσσες", ["Ελληνικά", "Αγγλικά"])]),
            Now);

        Assert.False(dropped.IsActive);
        Assert.Equal(2, kept.SortOrder);
        var added = Assert.Single(vocabulary.Terms, term => term.Id == 0);
        Assert.Equal("Ελληνικά", added.ValueEl);
        Assert.Equal("ellinika", added.Code);
        Assert.Equal(1, added.SortOrder);
        Assert.Equal(["Γλώσσες"], plan.Vocabularies.Updated);
    }

    /// <summary>An empty list from the target means "not a text list", not "every term was removed".</summary>
    [Fact]
    public void A_vocabulary_with_no_literal_terms_leaves_local_terms_alone_and_warns()
    {
        var term = new VocabularyTerm { Id = 1, Code = "anglika", ValueEl = "Αγγλικά", SortOrder = 1 };
        var vocabulary = new Vocabulary { Id = 5, Name = "Γλώσσες", ExternalId = "7", Terms = [term] };

        var plan = PlanAll(Local(vocabularies: [vocabulary]), Schema(vocabularies: [new("7", "Γλώσσες", [])]), Now);

        Assert.True(term.IsActive);
        Assert.Single(plan.Warnings, warning => warning.Contains("«Γλώσσες»", StringComparison.Ordinal));
    }

    [Fact]
    public void A_new_template_becomes_a_document_type_with_its_own_published_form()
    {
        var plan = PlanAll(
            Local(),
            Schema(
                vocabularies: [new("7", "Γλώσσες", ["Ελληνικά"])],
                templates:
                [
                    Template("5", "Πρακτικό",
                        Property("dcterms:title", "1", "Title", true, "literal"),
                        Property("dcterms:description", "4", "Περίληψη"),
                        Property("dcterms:language", "12", "Γλώσσα", true, "customvocab:7"),
                        Property("dcterms:date", "7", "Ημερομηνία", false, "numeric:timestamp"),
                        Property("dcterms:relation", "13", "Σύνδεσμος", false, "uri"),
                        Property("foaf:name", "200", "Όνομα")),
                ]),
            Now);

        var type = Assert.Single(plan.NewDocumentTypes);
        Assert.Equal("5", type.ExternalTemplateId);
        var pending = Assert.Single(plan.NewTemplates);
        Assert.Same(type, pending.DocumentType);
        Assert.Equal(FormTemplateState.Published, pending.Template.State);
        Assert.Equal(1, pending.Template.Version);
        Assert.Equal("5", pending.Template.SourceTemplateExternalId);

        var fields = pending.Template.Fields;
        Assert.Equal(["dcterms_description", "dcterms_language_cv7", "dcterms_date_date", "dcterms_relation_uri", "foaf_name"], fields.Select(f => f.Key), StringComparer.Ordinal);
        Assert.Equal(FieldType.MultilineText, fields[0].FieldType);
        Assert.Equal(FieldDefinition.MaxColumnSpan, fields[0].ColumnSpan);
        Assert.Equal(FieldType.SingleSelect, fields[1].FieldType);
        Assert.True(fields[1].IsRequired);
        Assert.Equal(FieldType.Date, fields[2].FieldType);
        Assert.Equal(FieldType.Text, fields[3].FieldType);
        Assert.Same(plan.NewVocabularies.Single(), Assert.Single(pending.VocabularyBindings).Vocabulary);

        Assert.Equal(5, plan.FieldsImported);
        var languageMapping = Assert.Single(plan.NewMappings, m => string.Equals(m.SourceKey, "dcterms_language_cv7", StringComparison.Ordinal));
        Assert.Equal(PublishingValueType.CustomVocab, languageMapping.ValueType);
        Assert.Equal("7", languageMapping.CustomVocabId);
        Assert.Equal(PublishingValueType.Uri, plan.NewMappings.Single(m => string.Equals(m.SourceKey, "dcterms_relation_uri", StringComparison.Ordinal)).ValueType);
        // Not Dublin Core and imported all the same: in Omeka S every vocabulary works alike.
        Assert.Equal("foaf:name", plan.NewMappings.Single(m => string.Equals(m.SourceKey, "foaf_name", StringComparison.Ordinal)).TargetTerm);
    }

    /// <summary>A URI- or item-backed list has no terms to offer a select field, so the field stays text.</summary>
    [Fact]
    public void A_property_bound_to_a_vocabulary_without_literal_terms_is_imported_as_text()
    {
        var plan = PlanAll(
            Local(),
            Schema(
                vocabularies: [new("8", "Θέματα", [])],
                templates: [Template("5", "Πρακτικό", Property("dcterms:subject", "3", "Θέμα", false, "customvocab:8"))]),
            Now);

        var field = Assert.Single(Assert.Single(plan.NewTemplates).Template.Fields);
        Assert.Equal("dcterms_subject", field.Key);
        Assert.Equal(FieldType.Text, field.FieldType);
        Assert.Null(field.VocabularyId);
    }

    [Fact]
    public void Re_importing_an_unchanged_template_creates_no_new_version()
    {
        var type = new DocumentType { Id = 3, Name = "Πρακτικό", ExternalTemplateId = "5" };
        var previous = new FormTemplate
        {
            Id = 20,
            Name = "Πρακτικό",
            Version = 1,
            State = FormTemplateState.Published,
            DocumentTypeId = 3,
            SourceTemplateExternalId = "5",
            Fields = [new FieldDefinition { Key = "dcterms_description", LabelEl = "Περίληψη", FieldType = FieldType.MultilineText, DisplayOrder = 1, ColumnSpan = 4 }],
        };
        var mapping = new PublishingMapping { SourceKey = "dcterms_description", TargetTerm = "dcterms:description", TargetPropertyId = "4" };

        var plan = PlanAll(
            Local(documentTypes: [type], latestPublishedByType: new() { [3] = previous }, mappings: [mapping], fieldKeysEverUsed: ["dcterms_description"]),
            Schema(templates: [Template("5", "Πρακτικό", Property("dcterms:description", "4", "Περίληψη"))]),
            Now);

        Assert.Empty(plan.NewTemplates);
        Assert.Empty(plan.WrittenMappings);
        Assert.False(plan.ToReport(0, 0).HasChanges);
    }

    /// <summary>
    /// The target owns which fields exist and their labels; the admin owns the layout. A field the
    /// template dropped is kept deprecated so records holding a value keep it, and a field the
    /// admin added locally is kept as it was.
    /// </summary>
    [Fact]
    public void A_changed_template_keeps_the_admins_layout_deprecates_dropped_fields_and_keeps_local_extras()
    {
        var type = new DocumentType { Id = 3, Name = "Πρακτικό", ExternalTemplateId = "5" };
        var previous = new FormTemplate
        {
            Id = 20,
            Name = "Πρακτικό",
            Version = 2,
            State = FormTemplateState.Published,
            DocumentTypeId = 3,
            SourceTemplateExternalId = "5",
            Fields =
            [
                new FieldDefinition { Key = "dcterms_description", LabelEl = "Περιγραφή", LabelEn = "Summary", FieldType = FieldType.MultilineText, DisplayOrder = 1, ColumnSpan = 3, GroupName = "Βασικά", IsSearchable = true },
                new FieldDefinition { Key = "dcterms_creator", LabelEl = "Δημιουργός", FieldType = FieldType.Text, DisplayOrder = 2, IsRequired = true },
                new FieldDefinition { Key = "internal_note", LabelEl = "Σημείωση", FieldType = FieldType.Text, DisplayOrder = 3 },
            ],
        };
        var draft = new FormTemplate { Id = 21, Name = "Πρακτικό", Version = 3, State = FormTemplateState.Draft, DocumentTypeId = 3 };
        List<PublishingMapping> mappings =
        [
            new() { SourceKey = "dcterms_description", TargetTerm = "dcterms:description", TargetPropertyId = "4", Language = "el", MultiValueStrategy = MultiValueStrategy.Joined },
            new() { SourceKey = "dcterms_creator", TargetTerm = "dcterms:creator", TargetPropertyId = "2" },
        ];

        var plan = PlanAll(
            Local(
                documentTypes: [type],
                latestPublishedByType: new() { [3] = previous },
                draftsByType: new() { [3] = draft },
                mappings: mappings,
                fieldKeysEverUsed: ["dcterms_description", "dcterms_creator", "internal_note"]),
            Schema(templates: [Template("5", "Πρακτικό", Property("dcterms:description", "4", "Περίληψη", isRequired: true))]),
            Now);

        var template = Assert.Single(plan.NewTemplates).Template;
        Assert.Equal(3, template.Version);
        Assert.Same(draft, Assert.Single(plan.DraftsToDiscard));

        var description = template.Fields[0];
        Assert.Equal("Περίληψη", description.LabelEl);
        Assert.True(description.IsRequired);
        Assert.Equal("Summary", description.LabelEn);
        Assert.Equal(3, description.ColumnSpan);
        Assert.Equal("Βασικά", description.GroupName);
        Assert.True(description.IsSearchable);

        var creator = template.Fields.Single(f => string.Equals(f.Key, "dcterms_creator", StringComparison.Ordinal));
        Assert.True(creator.IsDeprecated);
        Assert.False(creator.IsRequired);
        Assert.False(template.Fields.Single(f => string.Equals(f.Key, "internal_note", StringComparison.Ordinal)).IsDeprecated);
        Assert.Equal([1, 2, 3], template.Fields.Select(f => f.DisplayOrder));

        Assert.Equal("el", mappings[0].Language);
        Assert.Equal(MultiValueStrategy.Joined, mappings[0].MultiValueStrategy);
        Assert.Equal(1, plan.FieldsImported);
    }

    /// <summary>A key some unrelated field already used is never reused for something else.</summary>
    [Fact]
    public void A_derived_key_already_used_by_an_unrelated_field_gets_a_numeric_suffix()
    {
        var plan = PlanAll(
            Local(fieldKeysEverUsed: ["dcterms_subject"]),
            Schema(templates: [Template("5", "Πρακτικό", Property("dcterms:subject", "3", "Θέμα"))]),
            Now);

        Assert.Equal("dcterms_subject_2", Assert.Single(Assert.Single(plan.NewTemplates).Template.Fields).Key);
    }

    [Fact]
    public void Two_templates_using_the_same_term_share_one_field_key_and_one_mapping()
    {
        var plan = PlanAll(
            Local(),
            Schema(templates:
            [
                Template("5", "Πρακτικό", Property("dcterms:subject", "3", "Θέμα")),
                Template("6", "Εγκύκλιος", Property("dcterms:subject", "3", "Θέμα")),
            ]),
            Now);

        Assert.All(plan.NewTemplates, pending => Assert.Equal("dcterms_subject", Assert.Single(pending.Template.Fields).Key));
        Assert.Single(plan.NewMappings);
    }

    [Fact]
    public void A_document_type_the_target_no_longer_defines_is_retired()
    {
        var type = new DocumentType { Id = 3, Name = "Παλιός τύπος", ExternalTemplateId = "99" };

        var plan = PlanAll(Local(documentTypes: [type]), Schema(), Now);

        Assert.True(type.IsRetired);
        Assert.Equal(["Παλιός τύπος"], plan.DocumentTypes.Retired);
    }

    [Fact]
    public void BindGeneratedIds_points_new_forms_and_select_fields_at_their_saved_rows()
    {
        var plan = PlanAll(
            Local(),
            Schema(
                vocabularies: [new("7", "Γλώσσες", ["Ελληνικά"])],
                templates: [Template("5", "Πρακτικό", Property("dcterms:language", "12", "Γλώσσα", false, "customvocab:7"))]),
            Now);
        var pending = Assert.Single(plan.NewTemplates);

        // Stand-ins for what the first save does: the ids are init-only, so swap in saved copies.
        var savedType = new DocumentType { Id = 42, Name = pending.DocumentType.Name };
        var savedVocabulary = new Vocabulary { Id = 9, Name = "Γλώσσες" };
        plan.NewTemplates[0] = pending with
        {
            DocumentType = savedType,
            VocabularyBindings = [(pending.VocabularyBindings[0].Field, savedVocabulary)],
        };

        plan.BindGeneratedIds();

        Assert.Equal(42, pending.Template.DocumentTypeId);
        Assert.Equal(9, pending.Template.Fields[0].VocabularyId);
    }

    /// <summary>What the admin checks is what gets imported: an unchecked item set or template is not.</summary>
    [Fact]
    public void Only_the_checked_item_sets_and_templates_are_imported()
    {
        var schema = Schema(
            itemSets: [new("301", "Πρακτικά"), new("302", "Αλληλογραφία")],
            templates: [Template("5", "Πρακτικό"), Template("6", "Επιστολή")]);

        var plan = SchemaImporter.Plan(Local(), schema, Selection(itemSets: ["301"], templates: new(StringComparer.Ordinal) { ["5"] = [] }), Now);

        Assert.Equal(["Πρακτικά"], plan.NewCategories.Select(c => c.Name), StringComparer.Ordinal);
        Assert.Equal(["Πρακτικό"], plan.NewDocumentTypes.Select(t => t.Name), StringComparer.Ordinal);
    }

    /// <summary>Unchecking something imported earlier retires it, as if the target had dropped it.</summary>
    [Fact]
    public void Unchecking_an_imported_item_set_or_template_retires_it()
    {
        var category = new Category { Id = 1, Name = "Πρακτικά", ExternalItemSetId = "301" };
        var type = new DocumentType { Id = 3, Name = "Πρακτικό", ExternalTemplateId = "5" };

        var plan = SchemaImporter.Plan(
            Local(categories: [category], documentTypes: [type]),
            Schema(itemSets: [new("301", "Πρακτικά")], templates: [Template("5", "Πρακτικό")]),
            Selection(),
            Now);

        Assert.True(category.IsRetired);
        Assert.True(type.IsRetired);
        Assert.Equal(["Πρακτικά"], plan.Categories.Retired);
        Assert.Equal(["Πρακτικό"], plan.DocumentTypes.Retired);
    }

    /// <summary>
    /// Required by the target means required: it comes with its template, checked or not. An
    /// unchecked optional field stays out, whatever its vocabulary.
    /// </summary>
    [Fact]
    public void Required_fields_come_with_their_template_and_unchecked_optional_ones_do_not()
    {
        var schema = Schema(templates:
        [
            Template("5", "Πρακτικό",
                Property("dcterms:identifier", "10", "Αριθμός", true, "literal"),
                Property("dcterms:description", "4", "Περίληψη"),
                Property("bibo:pages", "300", "Σελίδες")),
        ]);

        var plan = SchemaImporter.Plan(Local(), schema, Selection(templates: new(StringComparer.Ordinal) { ["5"] = ["bibo:pages"] }), Now);

        var fields = Assert.Single(plan.NewTemplates).Template.Fields;
        Assert.Equal(["dcterms_identifier", "bibo_pages"], fields.Select(f => f.Key), StringComparer.Ordinal);
        Assert.True(fields[0].IsRequired);
    }

    /// <summary>An imported field the admin unchecks goes the way of one the target dropped: deprecated, values kept.</summary>
    [Fact]
    public void Unchecking_an_imported_field_deprecates_it_in_a_new_version()
    {
        var type = new DocumentType { Id = 3, Name = "Πρακτικό", ExternalTemplateId = "5" };
        var previous = new FormTemplate
        {
            Id = 20,
            Name = "Πρακτικό",
            Version = 1,
            State = FormTemplateState.Published,
            DocumentTypeId = 3,
            SourceTemplateExternalId = "5",
            Fields = [new FieldDefinition { Key = "dcterms_description", LabelEl = "Περίληψη", FieldType = FieldType.MultilineText, DisplayOrder = 1, ColumnSpan = 4 }],
        };
        var mapping = new PublishingMapping { SourceKey = "dcterms_description", TargetTerm = "dcterms:description", TargetPropertyId = "4" };

        var plan = SchemaImporter.Plan(
            Local(documentTypes: [type], latestPublishedByType: new() { [3] = previous }, mappings: [mapping], fieldKeysEverUsed: ["dcterms_description"]),
            Schema(templates: [Template("5", "Πρακτικό", Property("dcterms:description", "4", "Περίληψη"))]),
            Selection(templates: new(StringComparer.Ordinal) { ["5"] = [] }),
            Now);

        var field = Assert.Single(Assert.Single(plan.NewTemplates).Template.Fields);
        Assert.Equal("dcterms_description", field.Key);
        Assert.True(field.IsDeprecated);
    }

    /// <summary>A select field without its vocab would have nothing to offer, so a checked field brings it along.</summary>
    [Fact]
    public void A_checked_field_brings_its_vocabulary_even_when_the_vocabulary_is_unchecked()
    {
        var schema = Schema(
            vocabularies: [new("7", "Γλώσσες", ["Ελληνικά"]), new("8", "Χρώματα", ["Κόκκινο"])],
            templates: [Template("5", "Πρακτικό", Property("dcterms:language", "12", "Γλώσσα", false, "customvocab:7"))]);

        var plan = SchemaImporter.Plan(Local(), schema, Selection(templates: new(StringComparer.Ordinal) { ["5"] = ["dcterms:language"] }), Now);

        Assert.Equal(["Γλώσσες"], plan.NewVocabularies.Select(v => v.Name), StringComparer.Ordinal);
        Assert.Equal(FieldType.SingleSelect, Assert.Single(Assert.Single(plan.NewTemplates).Template.Fields).FieldType);
    }

    [Fact]
    public void Leaving_out_every_category_and_type_warns_that_nothing_new_can_be_catalogued()
    {
        var category = new Category { Id = 1, Name = "Πρακτικά", ExternalItemSetId = "301" };
        var type = new DocumentType { Id = 3, Name = "Πρακτικό", ExternalTemplateId = "5" };

        var plan = SchemaImporter.Plan(
            Local(categories: [category], documentTypes: [type]),
            Schema(itemSets: [new("301", "Πρακτικά")], templates: [Template("5", "Πρακτικό")]),
            Selection(),
            Now);

        Assert.Contains(plan.Warnings, warning => warning.Contains("κατηγορία", StringComparison.Ordinal));
        Assert.Contains(plan.Warnings, warning => warning.Contains("τύπος τεκμηρίου", StringComparison.Ordinal));
    }

    /// <summary>
    /// The screen starts from what the last import left: live links are checked, retired and new
    /// ones are not, and required fields are always in. The title is DocPro's own and never listed.
    /// </summary>
    [Fact]
    public void The_catalog_pre_checks_what_is_imported_and_every_required_field()
    {
        var live = new Category { Id = 1, Name = "Πρακτικά", ExternalItemSetId = "301" };
        var retired = new Category { Id = 2, Name = "Παλιά", ExternalItemSetId = "302", IsRetired = true };
        var type = new DocumentType { Id = 3, Name = "Πρακτικό", ExternalTemplateId = "5" };
        var form = new FormTemplate
        {
            Id = 20,
            Name = "Πρακτικό",
            Version = 2,
            State = FormTemplateState.Published,
            DocumentTypeId = 3,
            SourceTemplateExternalId = "5",
            Fields =
            [
                new FieldDefinition { Key = "dcterms_description", LabelEl = "Περίληψη", FieldType = FieldType.MultilineText },
                new FieldDefinition { Key = "dcterms_subject", LabelEl = "Θέμα", FieldType = FieldType.Text, IsDeprecated = true },
            ],
        };
        List<PublishingMapping> mappings =
        [
            new() { SourceKey = "dcterms_description", TargetTerm = "dcterms:description", TargetPropertyId = "4" },
            new() { SourceKey = "dcterms_subject", TargetTerm = "dcterms:subject", TargetPropertyId = "3" },
        ];
        var schema = Schema(
            itemSets: [new("301", "Πρακτικά"), new("302", "Παλιά"), new("303", "Νέα")],
            templates:
            [
                Template("5", "Πρακτικό",
                    Property("dcterms:title", "1", "Τίτλος", true),
                    Property("dcterms:identifier", "10", "Αριθμός", true),
                    Property("dcterms:description", "4", "Περίληψη"),
                    Property("dcterms:subject", "3", "Θέμα"),
                    Property("myvocab:fileNumber", "400", "Φάκελος")),
                Template("6", "Επιστολή"),
            ]);

        var catalog = SchemaImportCatalogBuilder.Build(
            Local(categories: [live, retired], documentTypes: [type], latestPublishedByType: new() { [3] = form }, mappings: mappings),
            schema);

        Assert.Equal([SchemaImportChoiceState.Imported, SchemaImportChoiceState.Retired, SchemaImportChoiceState.New], catalog.ItemSets.Select(c => c.State));
        Assert.Equal(["301"], catalog.DefaultSelection.ItemSetIds, StringComparer.Ordinal);
        Assert.Equal([SchemaImportChoiceState.Imported, SchemaImportChoiceState.New], catalog.Templates.Select(t => t.State));

        var fields = catalog.Templates[0].Fields;
        Assert.Equal(["dcterms:identifier", "dcterms:description", "dcterms:subject", "myvocab:fileNumber"], fields.Select(f => f.Term), StringComparer.Ordinal);
        Assert.Equal(
            [SchemaImportChoiceState.New, SchemaImportChoiceState.Imported, SchemaImportChoiceState.Retired, SchemaImportChoiceState.New],
            fields.Select(f => f.State));
        Assert.True(fields[0].IsDublinCore);
        Assert.False(fields[3].IsDublinCore);
        Assert.Equal("myvocab", fields[3].Prefix);

        Assert.Equal(["5"], catalog.DefaultSelection.TemplateTerms.Keys, StringComparer.Ordinal);
        Assert.Equal(
            ["dcterms:description", "dcterms:identifier"],
            catalog.DefaultSelection.TemplateTerms["5"].Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("dcterms:description", "dcterms_description")]
    [InlineData("dcterms:tableOfContents", "dcterms_table_of_contents")]
    [InlineData("dcterms:isPartOf", "dcterms_is_part_of")]
    [InlineData("dc:title", "dc_title")]
    public void TermToKey_derives_a_valid_snake_case_key(string term, string expected)
    {
        var key = SchemaImporter.TermToKey(term);

        Assert.Equal(expected, key);
        Assert.True(FieldKeyValidator.IsValid(key));
    }
}
