namespace DocPro.Data.Cataloguing;

public interface IDocumentTypeService
{
    Task<IReadOnlyList<DocumentType>> ListAsync(CancellationToken cancellationToken = default);

    Task<DocumentType> CreateAsync(string name, string? nameEn, string? externalTemplateId, CancellationToken cancellationToken = default);

    Task RenameAsync(int documentTypeId, string name, string? nameEn, string? externalTemplateId, CancellationToken cancellationToken = default);

    Task DeleteAsync(int documentTypeId, CancellationToken cancellationToken = default);
}
