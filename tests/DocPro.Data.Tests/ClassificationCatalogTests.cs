using DocPro.Data.Cataloguing;

namespace DocPro.Data.Tests;

public sealed class ClassificationCatalogTests
{
    [Fact]
    public void SubCategoriesOf_returns_the_children_in_alphabetical_order()
    {
        var catalog = Catalog();

        var subCategories = catalog.SubCategoriesOf(1);

        Assert.Equal(["Αποφάσεις", "Πρακτικά"], subCategories.Select(s => s.Name), StringComparer.Ordinal);
    }

    [Fact]
    public void SubCategoriesOf_an_unknown_category_is_empty() =>
        Assert.Empty(Catalog().SubCategoriesOf(99));

    /// <summary>
    /// The combination is what has to be right, not each id on its own — so a sub-category that
    /// belongs to another category is dropped rather than rejected. The operator changing category
    /// is making a correction, not a mistake to be shouted at.
    /// </summary>
    [Fact]
    public void Create_drops_a_sub_category_that_belongs_to_another_category()
    {
        var classification = Catalog().Create(categoryId: 2, subCategoryId: 10, documentTypeId: 1);

        Assert.Null(classification.SubCategoryId);
        Assert.Equal(2, classification.CategoryId);
        Assert.Equal(1, classification.DocumentTypeId);
    }

    [Fact]
    public void Create_keeps_a_sub_category_of_the_picked_category()
    {
        var classification = Catalog().Create(categoryId: 1, subCategoryId: 10, documentTypeId: 1);

        Assert.Equal(10, classification.SubCategoryId);
    }

    [Fact]
    public void Create_keeps_no_sub_category_as_no_sub_category()
    {
        var classification = Catalog().Create(categoryId: 1, subCategoryId: null, documentTypeId: 1);

        Assert.Null(classification.SubCategoryId);
    }

    /// <summary>
    /// A batch of scans is catalogued under one heading for an hour at a time, so the next blank
    /// record starts where the last one left off rather than at the top of the list.
    /// </summary>
    [Fact]
    public void Default_carries_the_previous_record_s_classification_forward()
    {
        var previous = new DocumentClassification(CategoryId: 2, SubCategoryId: null, DocumentTypeId: 2);

        var classification = Catalog().Default(previous);

        Assert.Equal(previous, classification);
    }

    [Fact]
    public void Default_falls_back_to_the_first_of_each_list_when_there_is_nothing_to_carry()
    {
        var classification = Catalog().Default(previous: null);

        // Alphabetical, not insertion order: it is the order the combo box offers them in.
        Assert.Equal(1, classification.CategoryId);
        Assert.Equal(2, classification.DocumentTypeId);
        Assert.Null(classification.SubCategoryId);
    }

    /// <summary>A lookup the admin retired between two records must not come back on the next one.</summary>
    [Fact]
    public void Default_ignores_a_previous_pick_that_no_longer_exists()
    {
        var previous = new DocumentClassification(CategoryId: 404, SubCategoryId: 405, DocumentTypeId: 406);

        var classification = Catalog().Default(previous);

        Assert.Equal(1, classification.CategoryId);
        Assert.Equal(2, classification.DocumentTypeId);
        Assert.Null(classification.SubCategoryId);
    }

    [Fact]
    public void Default_normalises_the_carried_sub_category_against_the_carried_category()
    {
        var previous = new DocumentClassification(CategoryId: 2, SubCategoryId: 10, DocumentTypeId: 2);

        var classification = Catalog().Default(previous);

        Assert.Equal(2, classification.CategoryId);
        Assert.Null(classification.SubCategoryId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void IsEmpty_when_either_list_is_missing(bool noCategories, bool noTypes)
    {
        var catalog = new ClassificationCatalog(
            noCategories ? [] : [new Category { Id = 1, Name = "Α" }],
            noTypes ? [] : [new DocumentType { Id = 1, Name = "Α" }]);

        Assert.True(catalog.IsEmpty);
    }

    /// <summary>
    /// An instance with no lookups cannot classify anything, and a record with no classification is
    /// not a record — so this fails loudly here rather than writing CategoryId 0 to the database.
    /// </summary>
    [Fact]
    public void Default_refuses_to_invent_a_classification_out_of_nothing() =>
        Assert.Throws<InvalidOperationException>(() => new ClassificationCatalog([], []).Default(previous: null));

    /// <summary>
    /// PLAN.md §6.5: the schema import retires rows instead of deleting them. A new record cannot
    /// be filed under one; a record that already is still shows it.
    /// </summary>
    [Fact]
    public void Selectable_lists_hide_retired_rows_except_the_record_s_own()
    {
        var catalog = RetiredCatalog();

        Assert.Equal([1], catalog.SelectableCategories(currentCategoryId: null).Select(c => c.Id));
        Assert.Equal([1, 2], catalog.SelectableCategories(currentCategoryId: 2).Select(c => c.Id));
        Assert.Equal([1], catalog.SelectableDocumentTypes(currentDocumentTypeId: null).Select(t => t.Id));
        Assert.Equal([1, 2], catalog.SelectableDocumentTypes(currentDocumentTypeId: 2).Select(t => t.Id));
        Assert.Equal([10], catalog.SubCategoriesOf(1).Select(s => s.Id));
        Assert.Equal([10, 11], catalog.SubCategoriesOf(1, currentSubCategoryId: 11).Select(s => s.Id));
    }

    [Fact]
    public void Default_never_starts_a_new_record_on_a_retired_row()
    {
        var previous = new DocumentClassification(CategoryId: 2, SubCategoryId: null, DocumentTypeId: 2);

        var fromRetired = RetiredCatalog().Default(previous);
        var fromRetiredSub = RetiredCatalog().Default(previous with { CategoryId = 1, SubCategoryId = 11 });

        Assert.Equal(new DocumentClassification(1, null, 1), fromRetired);
        Assert.Null(fromRetiredSub.SubCategoryId);
    }

    /// <summary>Re-typing an old record must not strip the sub-category it was filed under.</summary>
    [Fact]
    public void Create_keeps_a_retired_sub_category_the_record_already_has() =>
        Assert.Equal(11, RetiredCatalog().Create(categoryId: 1, subCategoryId: 11, documentTypeId: 1).SubCategoryId);

    [Fact]
    public void IsEmpty_when_everything_left_is_retired()
    {
        var catalog = new ClassificationCatalog(
            [new Category { Id = 1, Name = "Α", IsRetired = true }],
            [new DocumentType { Id = 1, Name = "Α" }]);

        Assert.True(catalog.IsEmpty);
    }

    private static ClassificationCatalog RetiredCatalog() =>
        new(
            [
                new Category
                {
                    Id = 1,
                    Name = "Ζωντανή",
                    SubCategories =
                    [
                        new SubCategory { Id = 10, CategoryId = 1, Name = "Α" },
                        new SubCategory { Id = 11, CategoryId = 1, Name = "Β", IsRetired = true },
                    ],
                },
                new Category { Id = 2, Name = "Αποσυρμένη", IsRetired = true },
            ],
            [
                new DocumentType { Id = 1, Name = "Ζωντανός" },
                new DocumentType { Id = 2, Name = "Αποσυρμένος", IsRetired = true },
            ]);

    private static ClassificationCatalog Catalog() =>
        new(
            [
                new Category
                {
                    Id = 1,
                    Name = "Διοικητικά",
                    SubCategories =
                    [
                        new SubCategory { Id = 11, CategoryId = 1, Name = "Πρακτικά" },
                        new SubCategory { Id = 10, CategoryId = 1, Name = "Αποφάσεις" },
                    ],
                },
                new Category { Id = 2, Name = "Οικονομικά" },
            ],
            [
                new DocumentType { Id = 2, Name = "Απόφαση" },
                new DocumentType { Id = 1, Name = "Εγκύκλιος" },
            ]);
}
