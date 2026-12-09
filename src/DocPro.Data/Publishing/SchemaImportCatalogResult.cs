namespace DocPro.Data.Publishing;

public sealed record SchemaImportCatalogResult(bool Success, string? ErrorMessage, SchemaImportCatalog? Catalog)
{
    public static SchemaImportCatalogResult Succeeded(SchemaImportCatalog catalog) => new(true, null, catalog);

    public static SchemaImportCatalogResult Failed(string errorMessage) => new(false, errorMessage, null);
}
