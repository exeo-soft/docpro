using DocPro.Data.Cataloguing;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.IntegrationTests;

public sealed class CategoryServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 10, 20, 10, 0, 0, TimeSpan.Zero);

    private TestDatabase _database = null!;
    private Catalogue _catalogue = null!;
    private CategoryService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await postgres.GetEmptyDatabaseAsync(nameof(CategoryServiceTests));
        _catalogue = await Catalogue.SeedAsync(_database);
        _service = new CategoryService(_database);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Promoting_a_sub_category_marks_its_synced_records_pending()
    {
        var documentId = await AddSyncedAsync();

        await _service.PromoteAsync(_catalogue.SubCategoryId, Ct);

        Assert.Equal(SyncState.Pending, await SyncStateAsync(documentId));
    }

    [Fact]
    public async Task A_local_category_and_sub_category_can_be_retired_and_reactivated_by_hand()
    {
        await _service.SetRetiredAsync(_catalogue.CategoryId, true, Ct);
        await _service.SetSubCategoryRetiredAsync(_catalogue.SubCategoryId, true, Ct);

        var category = (await _service.ListAsync(Ct)).Single(c => c.Id == _catalogue.CategoryId);
        Assert.True(category.IsRetired);
        Assert.True(category.SubCategories.Single(s => s.Id == _catalogue.SubCategoryId).IsRetired);

        await _service.SetRetiredAsync(_catalogue.CategoryId, false, Ct);
        await _service.SetSubCategoryRetiredAsync(_catalogue.SubCategoryId, false, Ct);

        category = (await _service.ListAsync(Ct)).Single(c => c.Id == _catalogue.CategoryId);
        Assert.False(category.IsRetired);
        Assert.False(category.SubCategories.Single(s => s.Id == _catalogue.SubCategoryId).IsRetired);
    }

    [Fact]
    public async Task A_category_or_sub_category_linked_to_an_item_set_cannot_be_retired_by_hand()
    {
        await _service.RenameAsync(_catalogue.CategoryId, "Δημοτικό Συμβούλιο", null, "301", Ct);
        await _service.RenameSubCategoryAsync(_catalogue.SubCategoryId, "Αποφάσεις", null, "302", Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SetRetiredAsync(_catalogue.CategoryId, true, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SetSubCategoryRetiredAsync(_catalogue.SubCategoryId, true, Ct));

        var category = (await _service.ListAsync(Ct)).Single(c => c.Id == _catalogue.CategoryId);
        Assert.False(category.IsRetired);
        Assert.False(category.SubCategories.Single(s => s.Id == _catalogue.SubCategoryId).IsRetired);
    }

    private async Task<int> AddSyncedAsync()
    {
        await using var db = _database.CreateDbContext();
        var document = Document.CreateDraft("Πρακτικό συνεδρίασης", _catalogue.Classification, _catalogue.ImportedTemplateId);
        document.RecordCreation(Start, "cataloguer");
        document.RecordSyncOutcome("77", SyncState.Synced, "hash", Start);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Id;
    }

    private async Task<SyncState> SyncStateAsync(int documentId)
    {
        await using var db = _database.CreateDbContext();
        return await db.Documents.Where(d => d.Id == documentId).Select(d => d.Sync.State).SingleAsync(Ct);
    }
}
