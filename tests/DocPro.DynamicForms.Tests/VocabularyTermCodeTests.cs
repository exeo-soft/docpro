using System.Globalization;

namespace DocPro.DynamicForms.Tests;

public sealed class VocabularyTermCodeTests
{
    [Fact]
    public void Prefers_the_English_value()
    {
        Assert.Equal("byzantine-archive", VocabularyTermCode.Generate("Βυζαντινό αρχείο", "Byzantine Archive", []));
    }

    [Fact]
    public void Transliterates_the_Greek_value_when_there_is_no_English_one()
    {
        Assert.Equal("vyzantino-archeio", VocabularyTermCode.Generate("Βυζαντινό αρχείο", null, []));
    }

    [Fact]
    public void Keeps_digits_and_drops_punctuation()
    {
        Assert.Equal("modern-archive-1800-1912", VocabularyTermCode.Generate("x", "Modern Archive (1800–1912)", []));
        Assert.Equal("15", VocabularyTermCode.Generate("15", null, []));
    }

    [Fact]
    public void Is_unique_within_the_vocabulary()
    {
        Assert.Equal("copy-2", VocabularyTermCode.Generate("Αντίγραφο", "Copy", ["copy"]));
        Assert.Equal("copy-3", VocabularyTermCode.Generate("Αντίγραφο", "Copy", ["COPY", "copy-2"]));
    }

    [Fact]
    public void Falls_back_when_nothing_is_left_after_cleaning()
    {
        Assert.Equal("term", VocabularyTermCode.Generate("???", null, []));
    }

    [Fact]
    public void Never_exceeds_the_column_length()
    {
        var code = VocabularyTermCode.Generate("x", new string('a', 80), [new string('a', VocabularyTermCode.MaxLength)]);
        Assert.True(code.Length <= VocabularyTermCode.MaxLength);
        Assert.EndsWith("-2", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Label_follows_the_UI_culture_and_falls_back_to_Greek()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var term = new VocabularyTerm { Code = "paper", ValueEl = "Χαρτί", ValueEn = "Paper" };
            var untranslated = new VocabularyTerm { Code = "x", ValueEl = "Περγαμηνή" };

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("Paper", term.Label);
            Assert.Equal("Περγαμηνή", untranslated.Label);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("el-GR");
            Assert.Equal("Χαρτί", term.Label);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
