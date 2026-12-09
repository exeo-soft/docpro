using DocPro.Storage;

namespace DocPro.Data.Storage;

/// <summary>Builds the currently-configured <see cref="IDocumentStorage"/> from the current project's settings (PLAN.md §7 / D17).</summary>
public interface IDocumentStorageResolver
{
    Task<IDocumentStorage> GetActiveAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Like <see cref="GetActiveAsync"/>, but never on a session kept from an earlier request — for
    /// the connection test, whose point is to log in afresh and see the server's host key.
    /// </summary>
    Task<IDocumentStorage> GetActiveUnpooledAsync(CancellationToken cancellationToken = default);
}
