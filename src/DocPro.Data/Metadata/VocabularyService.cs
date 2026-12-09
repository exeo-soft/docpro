using System.Globalization;

using DocPro.DynamicForms;
using Microsoft.EntityFrameworkCore;

namespace DocPro.Data.Metadata;

public sealed class VocabularyService(IDbContextFactory<DocProDbContext> dbFactory) : IVocabularyService
{
    public async Task<IReadOnlyList<Vocabulary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Vocabularies
            .Include(v => v.Terms)
            .OrderBy(v => v.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<Vocabulary> CreateAsync(string name, string? nameEn, string? externalId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var vocabulary = new Vocabulary { Name = name, NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(), ExternalId = externalId };
        db.Vocabularies.Add(vocabulary);
        await db.SaveChangesAsync(cancellationToken);
        return vocabulary;
    }

    public async Task RenameAsync(int vocabularyId, string name, string? nameEn, string? externalId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var vocabulary = await db.Vocabularies.SingleOrDefaultAsync(v => v.Id == vocabularyId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε λίστα τιμών με Id {vocabularyId}."));

        vocabulary.Name = name;
        vocabulary.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        vocabulary.ExternalId = externalId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(int vocabularyId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var vocabulary = await db.Vocabularies.SingleOrDefaultAsync(v => v.Id == vocabularyId, cancellationToken)
            ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"Δεν βρέθηκε λίστα τιμών με Id {vocabularyId}."));

        // Checked explicitly rather than relying on the FK's DeleteBehavior.Restrict: EF Core
        // nulls a tracked dependent's FK client-side on principal delete even under Restrict, so
        // a FieldDefinition tracked by this DbContext would silently lose its VocabularyId
        // instead of blocking the delete.
        var isInUse = await db.FieldDefinitions.AnyAsync(f => f.VocabularyId == vocabularyId, cancellationToken);
        if (isInUse)
            throw new InvalidOperationException("Η λίστα τιμών χρησιμοποιείται από πεδία και δεν μπορεί να διαγραφεί.");

        db.Vocabularies.Remove(vocabulary);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<VocabularyTerm> AddTermAsync(int vocabularyId, string valueEl, string? valueEn, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var vocabulary = await db.Vocabularies
            .Include(v => v.Terms)
            .SingleOrDefaultAsync(v => v.Id == vocabularyId, cancellationToken)
            ?? throw new InvalidOperationException($"Δεν βρέθηκε λίστα τιμών με Id {vocabularyId}.");

        var term = new VocabularyTerm
        {
            VocabularyId = vocabularyId,
            Code = VocabularyTermCode.Generate(valueEl, valueEn, vocabulary.Terms.Select(t => t.Code)),
            ValueEl = valueEl.Trim(),
            ValueEn = string.IsNullOrWhiteSpace(valueEn) ? null : valueEn.Trim(),
            SortOrder = vocabulary.Terms.Count == 0 ? 1 : vocabulary.Terms.Max(t => t.SortOrder) + 1,
        };

        db.VocabularyTerms.Add(term);
        await db.SaveChangesAsync(cancellationToken);
        return term;
    }

    public async Task UpdateTermAsync(int termId, string valueEl, string? valueEn, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var term = await db.VocabularyTerms.SingleOrDefaultAsync(t => t.Id == termId, cancellationToken)
            ?? throw new InvalidOperationException($"Δεν βρέθηκε όρος με Id {termId}.");

        term.ValueEl = valueEl.Trim();
        term.ValueEn = string.IsNullOrWhiteSpace(valueEn) ? null : valueEn.Trim();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetTermActiveAsync(int termId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var term = await db.VocabularyTerms.SingleOrDefaultAsync(t => t.Id == termId, cancellationToken)
            ?? throw new InvalidOperationException($"Δεν βρέθηκε όρος με Id {termId}.");

        term.IsActive = isActive;
        await db.SaveChangesAsync(cancellationToken);
    }
}
