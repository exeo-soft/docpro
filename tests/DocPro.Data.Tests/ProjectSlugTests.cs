using DocPro.Data.Projects;

namespace DocPro.Data.Tests;

/// <summary>
/// Spec §6.1. Names are Greek, URLs are not: the suggestion transliterates, and whatever it
/// suggests must pass the same validation an administrator's own slug has to (review focus 3).
/// </summary>
public sealed class ProjectSlugTests
{
    [Theory]
    [InlineData("Αρχείο Δήμου", "archeio-dimou")]
    [InlineData("Ιστορικό Αρχείο 1821", "istoriko-archeio-1821")]
    [InlineData("Συλλογή Ψηφιακών Τεκμηρίων", "syllogi-psifiakon-tekmirion")]
    [InlineData("Ουρανός", "ouranos")]
    [InlineData("ΑΡΧΕΙΟ ΤΥΠΟΥ", "archeio-typou")]
    [InlineData("Πάτρα — Δημοτικό Αρχείο (Β')", "patra-dimotiko-archeio-v")]
    [InlineData("  Hello, World!  ", "hello-world")]
    [InlineData("Κέντρο Ερευνών «Αθηνά»", "kentro-ereynon-athina")]
    public void Suggests_a_latin_slug_for_a_name(string name, string expected)
    {
        Assert.Equal(expected, ProjectSlug.Suggest(name));
    }

    [Theory]
    [InlineData("!!!")]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData(null)]
    public void A_name_with_nothing_to_keep_suggests_nothing(string? name)
    {
        Assert.Equal(string.Empty, ProjectSlug.Suggest(name));
    }

    [Fact]
    public void A_long_name_is_cut_to_a_valid_slug()
    {
        var name = string.Join(' ', Enumerable.Repeat("Αρχείο", 30));

        var slug = ProjectSlug.Suggest(name);

        Assert.InRange(slug.Length, 1, ProjectSlug.MaxLength);
        Assert.True(ProjectSlug.IsValid(slug));
    }

    [Theory]
    [InlineData("archeio-dimou", true)]
    [InlineData("a", true)]
    [InlineData("archive-2026", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("-archive", false)]
    [InlineData("archive-", false)]
    [InlineData("arch--ive", false)]
    [InlineData("Archive", false)]
    [InlineData("αρχείο", false)]
    [InlineData("arch ive", false)]
    [InlineData("archive\n", false)]
    public void Validates_slugs(string? slug, bool valid)
    {
        Assert.Equal(valid, ProjectSlug.IsValid(slug));
    }

    [Fact]
    public void A_slug_longer_than_the_limit_is_invalid()
    {
        Assert.False(ProjectSlug.IsValid(new string('a', ProjectSlug.MaxLength + 1)));
    }
}
