namespace DocPro.Data.Cataloguing;

public interface ICategoryService
{
    Task<IReadOnlyList<Category>> ListAsync(CancellationToken cancellationToken = default);

    Task<Category> CreateAsync(string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default);

    Task RenameAsync(int categoryId, string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default);

    Task DeleteAsync(int categoryId, CancellationToken cancellationToken = default);

    Task<SubCategory> AddSubCategoryAsync(int categoryId, string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default);

    Task RenameSubCategoryAsync(int subCategoryId, string name, string? nameEn, string? externalItemSetId, CancellationToken cancellationToken = default);

    Task DeleteSubCategoryAsync(int subCategoryId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retires or reactivates a category by hand. Only a local one (no <c>ExternalItemSetId</c>):
    /// a category linked to an item set belongs to the schema import, which would
    /// undo a manual change on its next run. Retired rows leave the choices for new records but
    /// stay on the records that already use them.
    /// </summary>
    Task SetRetiredAsync(int categoryId, bool isRetired, CancellationToken cancellationToken = default);

    /// <summary>The sub-category counterpart of <see cref="SetRetiredAsync"/>, with the same local-only rule.</summary>
    Task SetSubCategoryRetiredAsync(int subCategoryId, bool isRetired, CancellationToken cancellationToken = default);

    /// <summary>
    /// The hierarchy screen the target has flat item sets, so every imported one
    /// arrives as a category, and this is where the admin files one under another. The category
    /// becomes a sub-category of <paramref name="parentCategoryId"/> keeping its name and item-set
    /// link, and every record filed under it moves with it. Refused for a category that has
    /// sub-categories of its own — the hierarchy is two levels deep.
    /// </summary>
    /// <returns>How many records were re-classified.</returns>
    Task<int> MoveUnderAsync(int categoryId, int parentCategoryId, CancellationToken cancellationToken = default);

    /// <summary>The reverse of <see cref="MoveUnderAsync"/>: the sub-category becomes a category of its own, with its records.</summary>
    /// <returns>How many records were re-classified.</returns>
    Task<int> PromoteAsync(int subCategoryId, CancellationToken cancellationToken = default);
}
