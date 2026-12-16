namespace Lx.Core.Tests;

// Ported from Tests/LxCoreTests/LanguagesTests.swift.
public class LanguagesTests
{
    private static readonly string[] Supported = ["en-GB", "de-CH", "de", "en", "fr", "zh", "zh-TW", "pt", "pt-PT", "ar-AE", "it"];

    [Fact]
    public void LooksUpCodes()
    {
        Assert.Equal("de", Languages.Lookup("de", Supported));
        Assert.Equal("de", Languages.Lookup("DE", Supported));
        Assert.Null(Languages.Lookup("german", Supported));
        Assert.Equal("de-CH", Languages.Lookup("de-CH", Supported));
        Assert.Equal("pt-PT", Languages.Lookup("pt_pt", Supported));
        Assert.Equal("ar-AE", Languages.Lookup("ar", Supported));
    }

    [Fact]
    public void ParsesOneOrTwoLanguages()
    {
        var one = LanguagePair.Parse("en", Supported);
        Assert.Equal(new LanguagePair("en"), one.Pair);
        Assert.Equal("", one.Text);
        var two = LanguagePair.Parse(" de  en ", Supported);
        Assert.Equal(new LanguagePair("de", "en"), two.Pair);
        Assert.Equal("", two.Text);
    }

    [Fact]
    public void ParsesTextAfterLanguages()
    {
        var two = LanguagePair.Parse("en de Krankenhaus", Supported);
        Assert.Equal(new LanguagePair("en", "de"), two.Pair);
        Assert.Equal("Krankenhaus", two.Text);
        var one = LanguagePair.Parse("fr good  morning\n", Supported);
        Assert.Equal(new LanguagePair("fr"), one.Pair);
        Assert.Equal("good  morning", one.Text);
    }

    [Fact]
    public void RejectsBadPairs()
    {
        Assert.Equal(LanguageError.Missing(), Assert.Throws<LanguageError>(() => LanguagePair.Parse(" ", Supported)));
        Assert.Equal(LanguageError.Unknown("xx"), Assert.Throws<LanguageError>(() => LanguagePair.Parse("xx de", Supported)));
        Assert.Equal(LanguageError.Same("de"), Assert.Throws<LanguageError>(() => LanguagePair.Parse("de de-CH", Supported)));
    }

    [Fact]
    public void KeepsScriptsApart()
    {
        Assert.True(Languages.Same("de", "de-CH"));
        Assert.False(Languages.Same("zh", "zh-TW"));
        Assert.False(Languages.Same("de", "en"));
    }

    [Fact]
    public void FlipsAPairWhenTheTextIsInItsTarget()
    {
        var pair = new LanguagePair("de", "en");
        Assert.Equal(new LanguagePair.Direction.Translate("de", "en"), pair.DirectionFor("de"));
        Assert.Equal(new LanguagePair.Direction.Translate("en", "de"), pair.DirectionFor("en"));
        Assert.Equal(new LanguagePair.Direction.Translate("de", "en"), pair.DirectionFor((string?)null));
    }

    [Fact]
    public void NeedsAnotherLanguageForALoneTarget()
    {
        var pair = new LanguagePair("en");
        Assert.Equal(new LanguagePair.Direction.Translate("fr", "en"), pair.DirectionFor("fr"));
        Assert.Equal(new LanguagePair.Direction.Already("en"), pair.DirectionFor("en-GB"));
        Assert.Equal(new LanguagePair.Direction.Unknown(), pair.DirectionFor((string?)null));
    }

    /// <summary>
    /// Stands in for NaturalLanguage, which the Mac test uses: German for the German sentence,
    /// English for the English one, and only among the constraints it is given.
    /// </summary>
    private sealed class FakeRecognizer : ILanguageRecognizer
    {
        public List<IReadOnlyCollection<string>> Asked { get; } = [];

        public string? DominantLanguage(string text, IReadOnlyCollection<string> constraints)
        {
            Asked.Add(constraints);
            var guess = text.Contains("Bahnhof") ? "de" : text.Contains("station") ? "en" : null;
            return guess != null && constraints.Contains(guess) ? guess : null;
        }
    }

    [Fact]
    public void DetectsTheLanguage()
    {
        var recognizer = new FakeRecognizer();
        Assert.Equal("de", Languages.Detect("Wo ist der Bahnhof, bitte?", Supported, recognizer));
        Assert.Equal(["en", "de", "fr", "zh-Hans", "zh-Hant", "pt", "ar", "it"], recognizer.Asked[0]);
        Assert.Equal(
            new LanguagePair.Direction.Translate("en", "de"),
            new LanguagePair("de", "en").DirectionFor("Where is the station, please?", Supported, recognizer));
        Assert.Equal(["de", "en"], recognizer.Asked[1]);
    }

    [Fact]
    public void NamesLanguagesInEnglish()
    {
        Assert.Equal("German", Languages.Name("de"));
        Assert.Equal("German (Switzerland)", Languages.Name("de-CH"));
        Assert.Equal("xx-nope", Languages.Name("xx-nope"));
    }
}
