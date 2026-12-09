using System.Text;
using DocPro.Data.Cataloguing;
using DocPro.DynamicForms;
using DocPro.Publishing;

namespace DocPro.Data.Publishing;

/// <summary>
/// The rules of the schema import (PLAN.md §6.5), separate from loading and saving so they can be
/// tested without a database. Only what the admin selected is imported. Matching is by external id
/// first, then by name among rows not yet linked to anything; whatever came from the target and
/// is not selected — or no longer listed by it — is retired, never deleted. Categories and
/// sub-categories created locally (no item set id) are never retired by the import.
/// </summary>
internal static class SchemaImporter
{
    private const int NameMaxLength = 200;
    private const int TermValueMaxLength = 500;

    // Keys get a kind suffix and possibly a "_2", so the base leaves room under the column's 100.
    private const int KeyBaseMaxLength = 80;

    /// <summary>The target's title is the record's built-in Title field, never a custom one.</summary>
    private const string TitleTerm = "dcterms:title";

    private static readonly HashSet<string> MultilineTerms = new(StringComparer.Ordinal)
    {
        "dcterms:description",
        "dcterms:abstract",
        "dcterms:tableOfContents",
        "dc:description",
    };

    private const string CustomVocabPrefix = "customvocab:";

    public static SchemaImportPlan Plan(SchemaImportLocalState local, PublishingSchema schema, SchemaImportSelection selection, DateTimeOffset now)
    {
        var plan = new SchemaImportPlan();
        var templates = schema.Templates
            .Where(template => selection.TemplateTerms.ContainsKey(template.ExternalId))
            .Select(template => template with { Properties = [.. template.Properties.Where(property => IsIncluded(property, selection.TemplateTerms[template.ExternalId]))] })
            .ToList();

        // A checked field on a custom vocab needs the vocab's terms, checked or not.
        var vocabularyIds = selection.VocabularyIds
            .Concat(templates.SelectMany(template => template.Properties).SelectMany(ReferencedVocabularyIds))
            .ToHashSet(StringComparer.Ordinal);

        plan.Categories = ImportItemSets(local, [.. schema.ItemSets.Where(itemSet => selection.ItemSetIds.Contains(itemSet.ExternalId))], plan);
        plan.Vocabularies = ImportVocabularies(local, [.. schema.Vocabularies.Where(vocabulary => vocabularyIds.Contains(vocabulary.ExternalId))], plan, out var vocabulariesByExternalId);
        plan.DocumentTypes = ImportTemplates(local, templates, vocabulariesByExternalId, plan, now);
        WarnIfNothingLeftToCatalogue(local, plan);
        return plan;
    }

    /// <summary>A required property is imported with its template whatever the admin checked; the title is the built-in Title field.</summary>
    internal static bool IsIncluded(PublishingPropertyOption property, IReadOnlySet<string> checkedTerms) =>
        !Same(property.Term, TitleTerm) && (property.IsRequired || checkedTerms.Contains(property.Term));

    internal static bool IsTitle(PublishingPropertyOption property) => Same(property.Term, TitleTerm);

    /// <summary>The custom vocabs a property accepts values from — imported with it whether checked or not.</summary>
    internal static IEnumerable<string> ReferencedVocabularyIds(PublishingPropertyOption property) =>
        property.DataTypes
            .Where(dataType => dataType.StartsWith(CustomVocabPrefix, StringComparison.Ordinal))
            .Select(dataType => dataType[CustomVocabPrefix.Length..]);

    /// <summary>
    /// The field a property would become, for the selection screen — the same rule the import
    /// applies, run against the target's text vocabularies instead of local ones.
    /// </summary>
    internal static (FieldType FieldType, string? VocabularyExternalId) PreviewShape(PublishingPropertyOption property, IReadOnlyCollection<PublishingVocabularyOption> vocabularies)
    {
        var textVocabularies = vocabularies
            .Where(vocabulary => vocabulary.Terms.Count > 0)
            .ToDictionary(vocabulary => vocabulary.ExternalId, vocabulary => new Vocabulary { Name = vocabulary.Name }, StringComparer.Ordinal);
        var shape = ResolveShape(property, string.Empty, textVocabularies, new SchemaImportPlan());
        return (shape.FieldType, shape.CustomVocabId);
    }

    /// <summary>
    /// Leaving everything out is allowed — it is what the admin asked for — but a new record needs
    /// a live category and a live type, so the preview says so before the apply makes it true.
    /// </summary>
    private static void WarnIfNothingLeftToCatalogue(SchemaImportLocalState local, SchemaImportPlan plan)
    {
        if (plan.NewCategories.Count == 0 && local.Categories.All(category => category.IsRetired))
            plan.Warnings.Add("Μετά την εισαγωγή δεν θα μένει καμία ενεργή κατηγορία· δεν θα μπορούν να δημιουργηθούν νέες καταχωρήσεις.");

        if (plan.NewDocumentTypes.Count == 0 && local.DocumentTypes.All(type => type.IsRetired))
            plan.Warnings.Add("Μετά την εισαγωγή δεν θα μένει κανένας ενεργός τύπος τεκμηρίου· δεν θα μπορούν να δημιουργηθούν νέες καταχωρήσεις.");
    }

    /// <summary>
    /// <c>dcterms:tableOfContents</c> → <c>dcterms_table_of_contents</c>. Deterministic, so a
    /// re-import lands on the same key and every type that uses a term shares its field and mapping.
    /// </summary>
    internal static string TermToKey(string term)
    {
        var builder = new StringBuilder(term.Length + 8);
        var lastWasSeparator = true;
        foreach (var character in term)
        {
            if (char.IsAsciiLetterUpper(character) && !lastWasSeparator)
                builder.Append('_');

            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
                lastWasSeparator = false;
            }
            else if (!lastWasSeparator)
            {
                builder.Append('_');
                lastWasSeparator = true;
            }
        }

        var key = builder.ToString().Trim('_');
        if (key.Length == 0 || !char.IsAsciiLetterLower(key[0]))
            key = "f_" + key;

        return key.Length > KeyBaseMaxLength ? key[..KeyBaseMaxLength].TrimEnd('_') : key;
    }

    private static SchemaImportChanges ImportItemSets(SchemaImportLocalState local, IReadOnlyList<PublishingItemSetOption> itemSets, SchemaImportPlan plan)
    {
        List<string> added = [], updated = [], retired = [];

        // Categories before subcategories, so an id linked at both levels resolves to the category.
        List<ItemSetRow> rows =
        [
            .. local.Categories.Select(category => new ItemSetRow(category, null)),
            .. local.Categories.SelectMany(category => category.SubCategories).Select(subCategory => new ItemSetRow(null, subCategory)),
        ];
        var rowsByExternalId = rows
            .Where(row => row.ExternalId is not null)
            .GroupBy(row => row.ExternalId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var matched = new HashSet<ItemSetRow>();

        foreach (var itemSet in itemSets)
        {
            var name = Truncate(itemSet.Name, NameMaxLength);
            var row = rowsByExternalId.GetValueOrDefault(itemSet.ExternalId);
            if (row is not null && matched.Contains(row))
                row = null;
            row ??= rows.FirstOrDefault(candidate => candidate.ExternalId is null && !matched.Contains(candidate) && SameName(candidate.Name, name));

            if (row is null)
            {
                // New item sets arrive as top-level categories; the hierarchy screen is where the
                // admin moves one under another — the target itself has no hierarchy to import.
                plan.NewCategories.Add(new Category { Name = name, ExternalItemSetId = itemSet.ExternalId });
                added.Add(name);
                continue;
            }

            matched.Add(row);
            if (row.IsRetired || !Same(row.Name, name) || !Same(row.ExternalId, itemSet.ExternalId))
            {
                row.Name = name;
                row.ExternalId = itemSet.ExternalId;
                row.IsRetired = false;
                updated.Add(name);
            }
        }

        // Only rows the target owns (linked by an item set id) can be retired by the import. A
        // category the admin created locally was never the target's to take away — retiring it
        // would leave a template-only import with nothing to catalogue new records under.
        foreach (var row in rows.Where(row => row.ExternalId is not null && !matched.Contains(row) && !row.IsRetired))
        {
            row.IsRetired = true;
            retired.Add(row.Name);
        }

        return new SchemaImportChanges(added, updated, retired);
    }

    /// <summary>
    /// Local vocabularies the target does not list are left alone rather than retired: a local
    /// field may still be bound to one, and a vocabulary has no retired state of its own.
    /// </summary>
    private static SchemaImportChanges ImportVocabularies(
        SchemaImportLocalState local,
        IReadOnlyList<PublishingVocabularyOption> options,
        SchemaImportPlan plan,
        out Dictionary<string, Vocabulary> vocabulariesByExternalId)
    {
        List<string> added = [], updated = [];
        vocabulariesByExternalId = new Dictionary<string, Vocabulary>(StringComparer.Ordinal);

        var linked = local.Vocabularies
            .Where(vocabulary => vocabulary.ExternalId is not null)
            .GroupBy(vocabulary => vocabulary.ExternalId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var matched = new HashSet<Vocabulary>();

        foreach (var option in options)
        {
            var name = Truncate(option.Name, NameMaxLength);
            var vocabulary = linked.GetValueOrDefault(option.ExternalId);
            if (vocabulary is not null && matched.Contains(vocabulary))
                vocabulary = null;
            vocabulary ??= local.Vocabularies.FirstOrDefault(candidate => candidate.ExternalId is null && !matched.Contains(candidate) && SameName(candidate.Name, name));

            var isNew = vocabulary is null;
            if (vocabulary is null)
            {
                vocabulary = new Vocabulary { Name = name, ExternalId = option.ExternalId };
                plan.NewVocabularies.Add(vocabulary);
            }

            matched.Add(vocabulary);

            var changed = !Same(vocabulary.Name, name) || !Same(vocabulary.ExternalId, option.ExternalId);
            vocabulary.Name = name;
            vocabulary.ExternalId = option.ExternalId;

            if (option.Terms.Count == 0)
            {
                // A URI- or item-backed list: nothing literal to sync, and an empty list must not
                // read as "every term was removed".
                plan.Warnings.Add($"Το λεξιλόγιο «{name}» δεν έχει όρους κειμένου στον στόχο δημοσίευσης· οι τοπικοί όροι του δεν αλλάζουν.");
            }
            else
            {
                changed |= SyncTerms(vocabulary, option.Terms);

                // Only a text list can back a select field — local terms sent against a URI- or
                // item-backed list would be values the target does not recognise.
                vocabulariesByExternalId[option.ExternalId] = vocabulary;
            }

            if (isNew)
                added.Add(name);
            else if (changed)
                updated.Add(name);
        }

        return new SchemaImportChanges(added, updated, []);
    }

    /// <summary>
    /// Terms carry no id of their own in the target, so they are matched by their Greek value. A term that
    /// disappears is deactivated rather than removed — records that picked it keep their value.
    /// </summary>
    private static bool SyncTerms(Vocabulary vocabulary, IReadOnlyList<string> incomingTerms)
    {
        var incoming = incomingTerms
            .Select(term => Truncate(term.Trim(), TermValueMaxLength))
            .Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var incomingSet = incoming.ToHashSet(StringComparer.Ordinal);
        var existing = vocabulary.Terms.ToList();
        var existingByValue = existing
            .GroupBy(term => term.ValueEl, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var changed = false;
        for (var index = 0; index < incoming.Count; index++)
        {
            var sortOrder = index + 1;
            if (existingByValue.TryGetValue(incoming[index], out var term))
            {
                if (!term.IsActive || term.SortOrder != sortOrder)
                {
                    term.IsActive = true;
                    term.SortOrder = sortOrder;
                    changed = true;
                }
            }
            else
            {
                vocabulary.Terms.Add(new VocabularyTerm
                {
                    Code = VocabularyTermCode.Generate(incoming[index], null, vocabulary.Terms.Select(t => t.Code)),
                    ValueEl = incoming[index],
                    SortOrder = sortOrder,
                });
                changed = true;
            }
        }

        foreach (var term in existing.Where(term => term.IsActive && !incomingSet.Contains(term.ValueEl)))
        {
            term.IsActive = false;
            changed = true;
        }

        return changed;
    }

    private static SchemaImportChanges ImportTemplates(
        SchemaImportLocalState local,
        IReadOnlyList<PublishingTemplateOption> templates,
        Dictionary<string, Vocabulary> vocabulariesByExternalId,
        SchemaImportPlan plan,
        DateTimeOffset now)
    {
        List<string> added = [], updated = [], retired = [];

        var linked = local.DocumentTypes
            .Where(type => type.ExternalTemplateId is not null)
            .GroupBy(type => type.ExternalTemplateId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var matched = new HashSet<DocumentType>();
        var mappingsByKey = local.Mappings
            .GroupBy(mapping => mapping.SourceKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        foreach (var template in templates)
        {
            var name = Truncate(template.Label, NameMaxLength);
            var type = linked.GetValueOrDefault(template.ExternalId);
            if (type is not null && matched.Contains(type))
                type = null;
            type ??= local.DocumentTypes.FirstOrDefault(candidate => candidate.ExternalTemplateId is null && !matched.Contains(candidate) && SameName(candidate.Name, name));

            if (type is null)
            {
                type = new DocumentType { Name = name, ExternalTemplateId = template.ExternalId };
                plan.NewDocumentTypes.Add(type);
                added.Add(name);
            }
            else if (type.IsRetired || !Same(type.Name, name) || !Same(type.ExternalTemplateId, template.ExternalId))
            {
                type.Name = name;
                type.ExternalTemplateId = template.ExternalId;
                type.IsRetired = false;
                updated.Add(name);
            }

            matched.Add(type);
            ImportForm(local, type, template, vocabulariesByExternalId, mappingsByKey, plan, now);
        }

        foreach (var type in local.DocumentTypes.Where(type => !matched.Contains(type) && !type.IsRetired))
        {
            type.IsRetired = true;
            retired.Add(type.Name);
        }

        return new SchemaImportChanges(added, updated, retired);
    }

    /// <summary>
    /// Builds the type's next form version from the template and publishes it only if it differs
    /// from the current one. The target decides which fields exist, their labels, types and whether
    /// they are required; the admin's layout choices (column span, group, searchability, English
    /// label) survive. Fields the admin added locally are kept; imported fields the template has
    /// dropped are kept deprecated, so records that hold a value do not lose it.
    /// </summary>
    private static void ImportForm(
        SchemaImportLocalState local,
        DocumentType type,
        PublishingTemplateOption template,
        Dictionary<string, Vocabulary> vocabulariesByExternalId,
        Dictionary<string, PublishingMapping> mappingsByKey,
        SchemaImportPlan plan,
        DateTimeOffset now)
    {
        var previous = type.Id != 0 ? local.LatestPublishedByType.GetValueOrDefault(type.Id) : null;
        var previousFields = previous?.Fields.OrderBy(field => field.DisplayOrder).ToList() ?? [];
        var (fields, bindings) = BuildImportedFields(local, type.Name, template, previousFields, vocabulariesByExternalId, mappingsByKey, plan);
        var importedKeys = fields.Select(field => field.Key).ToHashSet(StringComparer.Ordinal);

        var importedFieldCount = fields.Count;
        foreach (var before in previousFields.Where(field => !importedKeys.Contains(field.Key)))
        {
            fields.Add(CopyField(before, fields.Count + 1, deprecate: before.IsDeprecated || WasImported(before.Key, mappingsByKey)));
        }

        var unchanged = previous is not null &&
            Same(previous.Name, type.Name) &&
            Same(previous.SourceTemplateExternalId, template.ExternalId) &&
            SameFields(previousFields, fields);
        if (unchanged)
            return;

        if (type.Id != 0 && local.DraftsByType.TryGetValue(type.Id, out var draft))
        {
            // Its version number is the one the new version takes, and it was built on a shape
            // that no longer exists.
            plan.DraftsToDiscard.Add(draft);
            plan.Warnings.Add($"Το πρόχειρο της φόρμας «{type.Name}» απορρίπτεται, γιατί η φόρμα αλλάζει από το εισαγόμενο σχήμα.");
        }

        var newVersion = new FormTemplate
        {
            Name = type.Name,
            Version = (previous?.Version ?? 0) + 1,
            State = FormTemplateState.Published,
            PublishedAt = now,
            DocumentTypeId = type.Id,
            SourceTemplateExternalId = template.ExternalId,
            Fields = fields,
        };
        plan.NewTemplates.Add(new PendingTemplate(type, newVersion, bindings));
        plan.FieldsImported += importedFieldCount;
    }

    /// <summary>The template's fields in its own order, with the admin's layout choices carried over from <paramref name="previousFields"/>.</summary>
    private static (List<FieldDefinition> Fields, List<(FieldDefinition, Vocabulary)> Bindings) BuildImportedFields(
        SchemaImportLocalState local,
        string typeName,
        PublishingTemplateOption template,
        List<FieldDefinition> previousFields,
        Dictionary<string, Vocabulary> vocabulariesByExternalId,
        Dictionary<string, PublishingMapping> mappingsByKey,
        SchemaImportPlan plan)
    {
        var previousByKey = previousFields
            .GroupBy(field => field.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var fields = new List<FieldDefinition>();
        var bindings = new List<(FieldDefinition, Vocabulary)>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        // Already narrowed to what the admin checked (see Plan) — Dublin Core or any other vocabulary
        // the target has; the term's prefix keeps their keys apart.
        foreach (var property in template.Properties)
        {
            if (Same(property.Term, TitleTerm))
                continue;

            var shape = ResolveShape(property, typeName, vocabulariesByExternalId, plan);
            var key = ResolveKey(property.Term, shape.KeySuffix, local.FieldKeysEverUsed, mappingsByKey);
            if (!keys.Add(key))
                continue;

            local.FieldKeysEverUsed.Add(key);
            UpsertMapping(key, property, shape, mappingsByKey, plan);

            var field = BuildField(key, property, shape, previousByKey.GetValueOrDefault(key), fields.Count + 1);
            fields.Add(field);
            if (shape.Vocabulary is not null)
                bindings.Add((field, shape.Vocabulary));
        }

        return (fields, bindings);
    }

    private static FieldDefinition BuildField(string key, PublishingPropertyOption property, FieldShape shape, FieldDefinition? before, int displayOrder)
    {
        var sameType = before?.FieldType == shape.FieldType;
        return new FieldDefinition
        {
            Key = key,
            LabelEl = Truncate(property.Label, NameMaxLength),
            LabelEn = before?.LabelEn,
            FieldType = shape.FieldType,
            IsRequired = property.IsRequired,
            IsSearchable = before?.IsSearchable ?? false,
            DisplayOrder = displayOrder,
            ColumnSpan = before?.ColumnSpan ?? (shape.FieldType == FieldType.MultilineText ? FieldDefinition.MaxColumnSpan : FieldDefinition.DefaultColumnSpan),
            GroupName = before?.GroupName,
            GroupNameEn = before?.GroupNameEn,
            ValidationJson = sameType ? before!.ValidationJson : null,
            DefaultValue = sameType ? before!.DefaultValue : null,
            // Zero for a vocabulary this import creates — never equal to a saved id, so the
            // unchanged-check sees a change, and BindGeneratedIds fills in the real one.
            VocabularyId = shape.Vocabulary?.Id,
        };
    }

    private sealed record FieldShape(FieldType FieldType, PublishingValueType ValueType, string KeySuffix, Vocabulary? Vocabulary = null, string? CustomVocabId = null);

    /// <summary>
    /// Picks the form field for a template property from the value kinds it allows. A property
    /// open to plain text stays text even if it also allows something narrower, since text is what
    /// the curator can always type. The key suffix keeps two templates that use the same term in
    /// different ways from sharing a field (and a mapping) that fits only one of them.
    /// </summary>
    private static FieldShape ResolveShape(PublishingPropertyOption property, string typeName, Dictionary<string, Vocabulary> vocabulariesByExternalId, SchemaImportPlan plan)
    {
        var dataTypes = property.DataTypes;

        foreach (var dataType in dataTypes.Where(dataType => dataType.StartsWith(CustomVocabPrefix, StringComparison.Ordinal)))
        {
            var vocabularyId = dataType[CustomVocabPrefix.Length..];
            if (vocabulariesByExternalId.TryGetValue(vocabularyId, out var vocabulary))
                return new FieldShape(FieldType.SingleSelect, PublishingValueType.CustomVocab, "_cv" + vocabularyId, vocabulary, vocabularyId);
        }

        var textType = MultilineTerms.Contains(property.Term) ? FieldType.MultilineText : FieldType.Text;
        if (dataTypes.Count == 0 || dataTypes.Contains("literal", StringComparer.Ordinal))
            return new FieldShape(textType, PublishingValueType.Literal, "");
        if (dataTypes.Any(dataType => dataType.StartsWith(CustomVocabPrefix, StringComparison.Ordinal)))
        {
            plan.Warnings.Add($"Το πεδίο «{property.Label}» του «{typeName}» δείχνει σε λεξιλόγιο χωρίς όρους κειμένου· εισάγεται ως ελεύθερο κείμενο.");
            return new FieldShape(textType, PublishingValueType.Literal, "");
        }
        if (dataTypes.Contains("numeric:timestamp", StringComparer.Ordinal))
            return new FieldShape(FieldType.Date, PublishingValueType.Literal, "_date");
        if (dataTypes.Contains("numeric:integer", StringComparer.Ordinal))
            return new FieldShape(FieldType.Number, PublishingValueType.Literal, "_number");
        if (dataTypes.Contains("uri", StringComparer.Ordinal))
            return new FieldShape(FieldType.Text, PublishingValueType.Uri, "_uri");

        plan.Warnings.Add($"Το πεδίο «{property.Label}» του «{typeName}» δέχεται μόνο {string.Join(", ", dataTypes)}, που δεν υποστηρίζεται· εισάγεται ως ελεύθερο κείμενο.");
        return new FieldShape(textType, PublishingValueType.Literal, "");
    }

    /// <summary>
    /// The derived key, unless something unrelated already used it — then the first free
    /// "_2", "_3"… A key counts as this term's own when its mapping points at the same term, which
    /// is what keeps the choice stable from one import to the next.
    /// </summary>
    private static string ResolveKey(string term, string suffix, HashSet<string> keysEverUsed, Dictionary<string, PublishingMapping> mappingsByKey)
    {
        var baseKey = TermToKey(term) + suffix;
        var key = baseKey;
        for (var attempt = 2; keysEverUsed.Contains(key) && !(mappingsByKey.TryGetValue(key, out var mapping) && Same(mapping.TargetTerm, term)); attempt++)
            key = $"{baseKey}_{attempt}";
        return key;
    }

    /// <summary>
    /// Keeps the admin's language and multi-value choices on an existing mapping — the target's
    /// schema says nothing about either.
    /// </summary>
    private static void UpsertMapping(string key, PublishingPropertyOption property, FieldShape shape, Dictionary<string, PublishingMapping> mappingsByKey, SchemaImportPlan plan)
    {
        if (!mappingsByKey.TryGetValue(key, out var mapping))
        {
            mapping = new PublishingMapping
            {
                SourceKey = key,
                TargetTerm = property.Term,
                TargetPropertyId = property.PropertyId,
                ValueType = shape.ValueType,
                CustomVocabId = shape.CustomVocabId,
            };
            mappingsByKey[key] = mapping;
            plan.NewMappings.Add(mapping);
            plan.WrittenMappings.Add(mapping);
            return;
        }

        if (Same(mapping.TargetTerm, property.Term) &&
            Same(mapping.TargetPropertyId, property.PropertyId) &&
            mapping.ValueType == shape.ValueType &&
            Same(mapping.CustomVocabId, shape.CustomVocabId))
        {
            return;
        }

        mapping.TargetTerm = property.Term;
        mapping.TargetPropertyId = property.PropertyId;
        mapping.ValueType = shape.ValueType;
        mapping.CustomVocabId = shape.CustomVocabId;
        plan.WrittenMappings.Add(mapping);
    }

    /// <summary>A field an earlier import created, as opposed to one the admin added: its key is the one its mapping's term derives to.</summary>
    private static bool WasImported(string key, Dictionary<string, PublishingMapping> mappingsByKey)
    {
        if (!mappingsByKey.TryGetValue(key, out var mapping))
            return false;

        var derived = TermToKey(mapping.TargetTerm);
        return Same(key, derived) || key.StartsWith(derived + "_", StringComparison.Ordinal);
    }

    private static FieldDefinition CopyField(FieldDefinition field, int displayOrder, bool deprecate) => new()
    {
        Key = field.Key,
        LabelEl = field.LabelEl,
        LabelEn = field.LabelEn,
        FieldType = field.FieldType,
        IsRequired = field.IsRequired && !deprecate,
        IsSearchable = field.IsSearchable,
        IsDeprecated = deprecate,
        DisplayOrder = displayOrder,
        ColumnSpan = field.ColumnSpan,
        GroupName = field.GroupName,
        GroupNameEn = field.GroupNameEn,
        ValidationJson = field.ValidationJson,
        DefaultValue = field.DefaultValue,
        VocabularyId = field.VocabularyId,
    };

    private static bool SameFields(List<FieldDefinition> before, List<FieldDefinition> after) =>
        before.Count == after.Count &&
        before.Zip(after).All(pair =>
            Same(pair.First.Key, pair.Second.Key) &&
            Same(pair.First.LabelEl, pair.Second.LabelEl) &&
            Same(pair.First.LabelEn, pair.Second.LabelEn) &&
            pair.First.FieldType == pair.Second.FieldType &&
            pair.First.IsRequired == pair.Second.IsRequired &&
            pair.First.IsSearchable == pair.Second.IsSearchable &&
            pair.First.IsDeprecated == pair.Second.IsDeprecated &&
            pair.First.DisplayOrder == pair.Second.DisplayOrder &&
            pair.First.ColumnSpan == pair.Second.ColumnSpan &&
            Same(pair.First.GroupName, pair.Second.GroupName) &&
            Same(pair.First.GroupNameEn, pair.Second.GroupNameEn) &&
            Same(pair.First.ValidationJson, pair.Second.ValidationJson) &&
            Same(pair.First.DefaultValue, pair.Second.DefaultValue) &&
            pair.First.VocabularyId == pair.Second.VocabularyId);

    private static bool Same(string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal);

    private static bool SameName(string left, string right) =>
        string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Truncate(string value, int maxLength) =>
        value.Length > maxLength ? value[..maxLength] : value;

    /// <summary>Categories and subcategories both link to an item set; this lets one matching pass cover both.</summary>
    private sealed class ItemSetRow(Category? category, SubCategory? subCategory)
    {
        public string Name
        {
            get => category?.Name ?? subCategory!.Name;
            set
            {
                if (category is not null)
                    category.Name = value;
                else
                    subCategory!.Name = value;
            }
        }

        public string? ExternalId
        {
            get => category is not null ? category.ExternalItemSetId : subCategory!.ExternalItemSetId;
            set
            {
                if (category is not null)
                    category.ExternalItemSetId = value;
                else
                    subCategory!.ExternalItemSetId = value;
            }
        }

        public bool IsRetired
        {
            get => category?.IsRetired ?? subCategory!.IsRetired;
            set
            {
                if (category is not null)
                    category.IsRetired = value;
                else
                    subCategory!.IsRetired = value;
            }
        }
    }
}
