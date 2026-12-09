using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Cataloguing;

/// <summary>
/// The "still in use" check behind deleting a category, sub-category or document type. Checked
/// explicitly rather than relying on the FK's DeleteBehavior.Restrict — see
/// VocabularyService.DeleteAsync for why that's not reliable on its own.
/// </summary>
internal static class DocumentReferences
{
    /// <summary>
    /// Soft-deleted records count: they still hold the foreign key, and the database refuses the
    /// delete for them just the same. The query filter hides them, so it is ignored here.
    /// </summary>
    /// <param name="referencing">The records pointing at the row, over the soft-delete bypass (<c>IgnoreQueryFilters([SoftDelete])</c>).</param>
    /// <param name="subject">The row as the message names it, e.g. "Η κατηγορία".</param>
    public static async Task EnsureNoneAsync(IQueryable<Document> referencing, string subject, CancellationToken cancellationToken)
    {
        if (await referencing.AnyAsync(d => !d.IsDeleted, cancellationToken))
            throw new InvalidOperationException($"{subject} χρησιμοποιείται από καταχωρήσεις και δεν μπορεί να διαγραφεί.");

        if (await referencing.AnyAsync(cancellationToken))
            throw new InvalidOperationException($"{subject} χρησιμοποιείται από διαγραμμένες καταχωρήσεις, που κρατούνται για το ιστορικό τους, και δεν μπορεί να διαγραφεί.");
    }
}
