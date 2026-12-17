using System.Text;

namespace Lx.Core.Tests;

// Ported from Tests/LxCoreTests/LxCoreTests.swift, suite by suite.

public class FuzzyTests
{
    [Fact]
    public void MatchesSubsequences()
    {
        Assert.NotNull(Fuzzy.Score("sfr", "Safari"));
        Assert.Null(Fuzzy.Score("xyz", "Safari"));
        Assert.Equal(0, Fuzzy.Score("", "Safari"));
    }

    [Fact]
    public void PrefersPrefixAndWordStarts()
    {
        var prefix = Fuzzy.Score("ter", "Terminal")!.Value;
        var middle = Fuzzy.Score("ter", "Theater")!.Value;
        Assert.True(prefix > middle);
        var acronym = Fuzzy.Score("vsc", "Visual Studio Code")!.Value;
        var scattered = Fuzzy.Score("vsc", "Vivaldi Snapshot Cache")!.Value;
        Assert.True(acronym >= scattered);
    }

    [Fact]
    public void ReportsMatchedPositions()
    {
        Assert.Equal([0, 7, 14], Fuzzy.Positions("vsc", "Visual Studio Code"));
        Assert.Equal([0, 1, 2], Fuzzy.Positions("ter", "Terminal"));
        Assert.Empty(Fuzzy.Positions("xyz", "Safari"));
        Assert.Empty(Fuzzy.Positions("", "Safari"));
    }

    [Fact]
    public void RankerUsesFrecencyAsTiebreak()
    {
        string[] names = ["Notes", "Notion"];
        var ranked = Ranker.Rank(names, "no", n => n, n => n == "Notion" ? 20 : 0);
        Assert.Equal(["Notion", "Notes"], ranked);
        var byName = Ranker.Rank(names, "", n => n, _ => 0);
        Assert.Equal(["Notes", "Notion"], byName);
    }
}

public class FrecencyTests
{
    [Fact]
    public void WeightsRecentLaunches()
    {
        Assert.Equal(8, Frecency.Score(2, 60));
        Assert.Equal(4, Frecency.Score(2, 7200));
        Assert.Equal(0.5, Frecency.Score(2, 10 * 86400));
    }

    [Fact]
    public void RecordsLaunches()
    {
        var frecency = new Frecency(new Database(":memory:"));
        var now = DateTimeOffset.Now;
        frecency.Record("/Applications/Safari.app", now);
        frecency.Record("/Applications/Safari.app", now);
        Assert.Equal(new Dictionary<string, double> { ["/Applications/Safari.app"] = 8 }, frecency.Scores(now));
    }

    [Fact]
    public void AgesCountsPastMaxAge()
    {
        var frecency = new Frecency(new Database(":memory:"), maxAge: 10);
        var now = DateTimeOffset.Now;
        for (int i = 0; i < 10; i++) frecency.Record("old", now);
        frecency.Record("new", now);
        // Total 11 > 10: scaled to 9, so old 10 → ~8.2 and new 1 → ~0.8, which is dropped.
        var scores = frecency.Scores(now);
        Assert.Equal(["old"], scores.Keys.Order());
        Assert.True(Math.Abs(scores["old"] - 4.0 * 10 * 9 / 11) < 1e-9);
    }

    [Fact]
    public void PrunesRejectedKeys()
    {
        var frecency = new Frecency(new Database(":memory:"));
        var now = DateTimeOffset.Now;
        frecency.Record("/Applications/Gone.app", now);
        frecency.Record("/Applications/Safari.app", now);
        frecency.Prune(k => k != "/Applications/Gone.app");
        Assert.Equal(["/Applications/Safari.app"], frecency.Scores(now).Keys.Order());
    }

    [Fact]
    public void ScoresLaunchesReadEarlierAsTheDatabaseWould()
    {
        var frecency = new Frecency(new Database(":memory:"), maxAge: 10);
        var start = DateTimeOffset.Now;
        for (int i = 0; i < 10; i++) frecency.Record("old", start.AddDays(-3));
        frecency.Record("new", start.AddMinutes(-5));
        frecency.Record("new", start);
        var launches = frecency.Launches();
        // Read once, scored later, as the launcher does on opening: the same as asking the database then.
        foreach (var later in new[] { start, start.AddMinutes(30), start.AddHours(2), start.AddDays(2), start.AddDays(9) })
        {
            Assert.Equal(frecency.Scores(later), Frecency.Scores(launches, later));
        }
    }
}

public class AppIndexTests
{
    [Fact]
    public void FindsBundlesNotInsideThem()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            foreach (var dir in new[] { "apps/A.app/Contents/Helper.app", "apps/Utilities/B.app", "apps/x/y/z/Deep.app", "core/C.app" })
            {
                Directory.CreateDirectory(Path.Combine(root, dir));
            }
            var bundles = new[] { "core/C.app", "core/Missing.app" }.Select(b => Path.Combine(root, b));
            var names = AppIndex.Scan([Path.Combine(root, "apps")], bundles).Select(a => a.Name).Order();
            Assert.Equal(["A", "B", "C"], names);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

public sealed class ClipboardStoreTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
    private readonly ClipboardStore store;

    public ClipboardStoreTests()
    {
        store = new ClipboardStore(new Database(":memory:"), Path.Combine(dir, "images"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static NewClip Text(string s) => new(ClipKind.Text) { Text = s };

    [Fact]
    public void DedupesToTop()
    {
        var t = DateTimeOffset.Now;
        store.Add(Text("a"), t);
        store.Add(Text("b"), t.AddSeconds(1));
        store.Add(Text("a"), t.AddSeconds(2));
        Assert.Equal(["a", "b"], store.List().Select(e => e.Text));
    }

    [Fact]
    public void SkipsBlank()
    {
        store.Add(Text("  \n "));
        Assert.Empty(store.List());
    }

    [Fact]
    public void TrimsUnpinnedAndKeepsPinned()
    {
        var t = DateTimeOffset.Now;
        store.Add(Text("old"), t);
        var old = store.List().First();
        store.SetPinned(old.Id, true);
        for (int i = 1; i <= 501; i++) store.Add(Text(i.ToString()), t.AddSeconds(i));
        var kept = Enumerable.Range(2, 500).Reverse().Select(i => i.ToString()).ToList();
        Assert.Equal(["old", .. kept], store.List().Select(e => e.Text));
        store.SetPinned(old.Id, false);
        Assert.Equal(kept, store.List().Select(e => e.Text));
    }

    [Fact]
    public void StoresImagesAsFilesAndDeletesThem()
    {
        var clip = new NewClip(ClipKind.Image) { Png = [0x89, 0x50, 0x4E, 0x47], Width = 1280, Height = 720 };
        store.Add(clip);
        var entry = store.List().First();
        Assert.Equal("[img] 1280×720 png", entry.Title);
        var path = store.ImagePath(entry)!;
        Assert.True(File.Exists(path));
        store.Delete(entry.Id);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ClearKeepsPinnedAndDeletesImages()
    {
        var t = DateTimeOffset.Now;
        store.Add(new NewClip(ClipKind.Image) { Png = [0x89, 0x50, 0x4E, 0x47] }, t);
        store.Add(Text("keep"), t.AddSeconds(1));
        store.Add(Text("drop"), t.AddSeconds(2));
        var path = store.ImagePath(store.List().Last())!;
        var keep = store.List().First(e => e.Text == "keep");
        store.SetPinned(keep.Id, true);
        store.Clear();
        Assert.Equal(["keep"], store.List().Select(e => e.Text));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void KeepsRichPayload()
    {
        store.Add(new NewClip(ClipKind.Rich) { Text = "hello", Html = Encoding.UTF8.GetBytes("<b>hello</b>") });
        var entry = store.List().First();
        Assert.Equal(ClipKind.Rich, entry.Kind);
        Assert.Equal(Encoding.UTF8.GetBytes("<b>hello</b>"), store.RichData(entry.Id).Html);
    }

    [Fact]
    public void SkipsClipsOverTheCaps()
    {
        store.Add(Text(new string('a', ClipboardStore.MaxTextBytes + 1)));
        store.Add(new NewClip(ClipKind.Image) { Png = new byte[ClipboardStore.MaxImageBytes + 1] });
        Assert.Empty(store.List());
        store.Add(Text(new string('a', ClipboardStore.MaxTextBytes)));
        Assert.Single(store.List());
    }

    [Fact]
    public void DropsOversizedRichPayload()
    {
        store.Add(new NewClip(ClipKind.Rich) { Text = "hello", Html = new byte[ClipboardStore.MaxTextBytes + 1] });
        var entry = store.List().First();
        Assert.Equal(ClipKind.Text, entry.Kind);
        Assert.Null(store.RichData(entry.Id).Html);
    }

    [Fact]
    public void Titles()
    {
        static ClipEntry Entry(ClipKind kind, string text) =>
            new(1, kind, text, text.Length, null, 0, 0, null, false, DateTimeOffset.Now);
        Assert.Equal("first line", Entry(ClipKind.Text, "\n  first   line \nsecond").Title);
        Assert.Equal("[file] b.pdf", Entry(ClipKind.Files, "/a/b.pdf").Title);
        Assert.Equal("[files] 2 · b.pdf, d.txt", Entry(ClipKind.Files, "/a/b.pdf\n/c/d.txt").Title);
    }

    [Fact]
    public void FiltersByAllWords()
    {
        var clip = Text("git push origin main");
        clip.App = "Ghostty";
        store.Add(clip);
        store.Add(Text("hello world"));
        Assert.Equal([clip.Text], store.Search("push ghost").Select(e => e.Text));
        Assert.Equal(2, store.Search("").Count);
        Assert.Empty(store.Search("nothing"));
        store.Add(Text("nothing here"));
        Assert.Single(store.Search("nothing"));
    }

    [Fact]
    public void ListsPreviewAndLoadsFullText()
    {
        var text = new string('x', ClipboardStore.PreviewLength) + "tail";
        store.Add(Text(text));
        var entry = store.List().First();
        Assert.Equal(ClipboardStore.PreviewLength, entry.Text.Length);
        Assert.Equal(text.Length, entry.Length);
        Assert.Equal(text, store.Text(entry.Id));
        Assert.Equal("xxx", store.Text(entry.Id, maxLength: 3));
    }
}

public class DefinitionTests
{
    [Fact]
    public void SplitsSensesAndSections()
    {
        var raw = "run verb 1 move fast. sprint. 2 flee. ANTONYMS stay. ORIGIN 1754: Old English.";
        Assert.Equal(
            "run verb\n\n1. move fast. sprint.\n\n2. flee.\n\nANTONYMS stay.\n\nORIGIN 1754: Old English.",
            Definition.Format(raw));
    }
}

public class CalculatorTests
{
    [Fact]
    public void EvaluatesWithPrecedence()
    {
        Assert.Equal(14, Calculator.Evaluate("2+3*4"));
        Assert.Equal(20, Calculator.Evaluate(" (2 + 3) * 4 "));
        Assert.Equal(512, Calculator.Evaluate("2^3^2"));
        Assert.Equal(-4, Calculator.Evaluate("-2^2"));
        Assert.Equal(2, Calculator.Evaluate("10 % 4"));
        Assert.Equal(3.5, Calculator.Evaluate("7 ÷ 2"));
        Assert.Equal(3, Calculator.Evaluate("=1.5*2"));
        Assert.Equal(5, Calculator.Evaluate("sqrt(16) + abs(-1)"));
        Assert.Equal(2 * Math.PI, Calculator.Evaluate("2*pi"));
        Assert.Equal(Math.PI, Calculator.Evaluate("=pi"));
        Assert.Equal(3, Calculator.Evaluate("= 3"));
        Assert.Equal(2 * Math.Asin(1.0 / 3), Calculator.Evaluate("2*arcsin(1/3)"));
        Assert.Equal(Math.PI, Calculator.Evaluate("atan(1)*4"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("3")]
    [InlineData("-3")]
    [InlineData("(3)")]
    [InlineData("pi")]
    [InlineData("1Password")]
    [InlineData("2+")]
    [InlineData("2 3")]
    [InlineData("1/0")]
    [InlineData("foo(2)")]
    [InlineData("1.2.3+1")]
    [InlineData("=")]
    [InlineData("asin(2)")]
    public void IgnoresNonComputations(string query)
    {
        Assert.Null(Calculator.Evaluate(query));
    }

    [Fact]
    public void FormatsResults()
    {
        Assert.Equal("14", Calculator.Format(14));
        Assert.Equal("0.3", Calculator.Format(0.1 + 0.2));
        Assert.Equal("-2.5", Calculator.Format(-2.5));
        Assert.Equal("1e+20", Calculator.Format(1e20));
    }
}

public class QueryHistoryTests
{
    [Fact]
    public void RecordsNewestFirstAndDedupes()
    {
        var history = new QueryHistory(new Database(":memory:"), limit: 2);
        var start = DateTimeOffset.FromUnixTimeSeconds(1000);
        history.Record("safari", start);
        history.Record("  ", start.AddSeconds(1));
        history.Record("2+2", start.AddSeconds(2));
        history.Record("safari ", start.AddSeconds(3));
        Assert.Equal(["safari", "2+2"], history.Recent());
        history.Record("define cat", start.AddSeconds(4));
        Assert.Equal(["define cat", "safari"], history.Recent());
    }

    [Fact]
    public void CursorWalksLikeAShell()
    {
        var cursor = new HistoryCursor(["b", "a"]);
        Assert.Null(cursor.Newer());
        Assert.Equal("b", cursor.Older());
        Assert.Equal("a", cursor.Older());
        Assert.Null(cursor.Older());
        Assert.Equal("b", cursor.Newer());
        Assert.Equal("", cursor.Newer());
        Assert.False(cursor.IsBrowsing);
        _ = cursor.Older();
        cursor.Reset();
        Assert.Equal("b", cursor.Older());
    }

    [Fact]
    public void CalculationsAreForcedAndDeduped()
    {
        string[] entries = ["safari", "2+2", "=pi", "=2+2", "1Password", "sqrt(9)"];
        Assert.Equal(["=2+2", "=pi", "=sqrt(9)"], QueryHistory.Calculations(entries));
    }

    [Fact]
    public void CursorReturnsHome()
    {
        var cursor = new HistoryCursor(["=1+1"], home: "=");
        Assert.Equal("=1+1", cursor.Older());
        Assert.Equal("=", cursor.Newer());
        Assert.False(cursor.IsBrowsing);
    }
}

public class UnitConverterTests
{
    private static string? Convert(string query) =>
        UnitConverter.Convert(query) is { } c ? Calculator.Format(c.Value) + " " + c.Unit : null;

    [Fact]
    public void Converts()
    {
        Assert.Equal("3.106855961 mi", Convert("5 km to mi"));
        Assert.Equal("12 in", Convert("1 ft in in"));
        Assert.Equal("12.7 cm", Convert("5 in to cm"));
        Assert.Equal("22.04622622 lbs", Convert("2*5 kg as lbs"));
        Assert.Equal("14.78676478 ml", Convert("1/2 fl oz to ml"));
        Assert.Equal("4828.032 meters", Convert("3 miles to meters"));
        Assert.Equal("1.5 h", Convert("90 min in h"));
        Assert.Equal("1073.741824 MB", Convert("1 GiB to MB"));
        Assert.Equal("800 Mb", Convert("100 mb to Mb"));
        Assert.Equal("3.141592654 rad", Convert("180 deg to rad"));
        Assert.Equal("3.106855961 mi", Convert("=5 km to mi"));
    }

    [Fact]
    public void ConvertsTemperatures()
    {
        Assert.Equal("37.77777778 c", Convert("100f in c"));
        Assert.Equal("-40 °F", Convert("-40 °C to °F"));
        Assert.Equal("-273.15 C", Convert("0 K to C"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("5 km")]
    [InlineData("km to mi")]
    [InlineData("5 km to")]
    [InlineData("5 km to s")]
    [InlineData("5 foo to m")]
    [InlineData("go to bed")]
    [InlineData("5 km mi")]
    [InlineData("x km to mi")]
    [InlineData("=")]
    [InlineData("== 5 km to mi")]
    public void IgnoresNonConversions(string query)
    {
        Assert.Null(UnitConverter.Convert(query));
    }
}

public class CurrencyConverterTests
{
    private static readonly CurrencyConverter.Rates Rates = new("2026-12-10",
        new Dictionary<string, double> { ["EUR"] = 1, ["USD"] = 1.25, ["CHF"] = 0.9375, ["GBP"] = 0.8, ["TRY"] = 40 });

    private static string? Convert(string query) =>
        CurrencyConverter.Convert(query, Rates) is { } c ? CurrencyConverter.Format(c.Value) + " " + c.Currency : null;

    [Fact]
    public void ParsesECBRates()
    {
        var xml =
            """
            <Cube><Cube time='2026-12-10'>
            <Cube currency='USD' rate='1.0812'/>
            <Cube currency='JPY' rate='162.5'/>
            </Cube></Cube>
            """;
        var rates = CurrencyConverter.Parse(xml);
        Assert.Equal("2026-12-10", rates?.Date);
        Assert.Equal(new Dictionary<string, double> { ["EUR"] = 1, ["USD"] = 1.0812, ["JPY"] = 162.5 }, rates?.PerEuro);
        Assert.Null(CurrencyConverter.Parse("<html>maintenance</html>"));
    }

    [Fact]
    public void Converts()
    {
        Assert.Equal("75.00 CHF", Convert("100 usd to chf"));
        Assert.Equal("80.00 EUR", Convert("100usd in eur"));
        Assert.Equal("16.00 EUR", Convert("$20 to €"));
        Assert.Equal("8.00 GBP", Convert("€ 5*2 as gbp"));
        Assert.Equal("3.20 EUR", Convert("chf 3 to EUR"));
        Assert.Equal("0.03 USD", Convert("=1 try to usd"));
        Assert.Equal("0.42 USD", Convert("1/3 eur to usd"));
    }

    [Fact]
    public void FlagsStaleRates()
    {
        var day = TimeSpan.FromDays(1);
        var set = DateTimeOffset.Parse("2026-12-10T16:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(Rates.IsStale(set + 3 * day));
        Assert.True(Rates.IsStale(set + 6 * day));
    }

    [Fact]
    public void RecognisesConversionsWithoutRates()
    {
        Assert.NotNull(CurrencyConverter.Convert("100 usd to chf", CurrencyConverter.Rates.Placeholder));
        Assert.Null(CurrencyConverter.Convert("5 km to mi", CurrencyConverter.Rates.Placeholder));
    }

    [Theory]
    [InlineData("")]
    [InlineData("100 usd")]
    [InlineData("usd to chf")]
    [InlineData("100 usd to")]
    [InlineData("100 usd to xyz")]
    [InlineData("100 xyz to usd")]
    [InlineData("5 km to mi")]
    [InlineData("go to bed")]
    [InlineData("100 usd chf")]
    public void IgnoresNonConversions(string query)
    {
        Assert.Null(CurrencyConverter.Convert(query, Rates));
    }
}

public class ScriptTests
{
    [Fact]
    public void ReadsHeaders()
    {
        var header = ScriptIndex.ParseHeader(
            """
            #!/bin/sh
            # lx.name: Say Hello
            #lx.mode: List
            echo hi
            """);
        Assert.Equal("Say Hello", header.Name);
        Assert.Equal(ScriptMode.List, header.Mode);
        Assert.Equal("js thing", ScriptIndex.ParseHeader("// lx.name: js thing\n").Name);
        Assert.Equal(ScriptMode.Run, ScriptIndex.ParseHeader("-- lx.mode: run").Mode);
    }

    // Windows only: scripts saved with \r\n line breaks.

    [Fact]
    public void ReadsCRLFHeaders()
    {
        var header = ScriptIndex.ParseHeader("@echo off\r\n:: x\r\n# lx.name: Say Hello\r\n# lx.mode: list\r\necho hi\r\n");
        Assert.Equal("Say Hello", header.Name);
        Assert.Equal(ScriptMode.List, header.Mode);
        Assert.Equal(ScriptMode.List, ScriptIndex.ParseHeader("// lx.mode: list\r").Mode);
    }

    [Fact]
    public void IgnoresHeadersPastTenLinesAndOutsideComments()
    {
        var late = string.Concat(Enumerable.Repeat("#\n", 10)) + "# lx.name: late";
        Assert.Null(ScriptIndex.ParseHeader(late).Name);
        Assert.Null(ScriptIndex.ParseHeader("echo lx.name: x").Name);
        Assert.Null(ScriptIndex.ParseHeader("# lx.name:   ").Name);
    }

    [Fact]
    public void ScansExecutables()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "folder"));
            var files = new (string Name, string Text, UnixFileMode Mode)[]
            {
                ("b.sh", "#!/bin/sh\n# lx.mode: list\n", (UnixFileMode)0b111_101_101),
                ("a.py", "#!/usr/bin/env python3\n", (UnixFileMode)0b111_101_101),
                ("notes.txt", "", (UnixFileMode)0b110_100_100),
                (".hidden", "", (UnixFileMode)0b111_101_101),
            };
            var executable = new HashSet<string>();
            foreach (var (name, text, mode) in files)
            {
                var path = Path.Combine(dir, name);
                File.WriteAllText(path, text);
                if (OperatingSystem.IsWindows())
                {
                    if ((mode & UnixFileMode.UserExecute) != 0) executable.Add(path);
                }
                else
                {
                    File.SetUnixFileMode(path, mode);
                }
            }
            // Windows has no execute bit: stand in for it there.
            var scripts = OperatingSystem.IsWindows() ? ScriptIndex.Scan(dir, executable.Contains) : ScriptIndex.Scan(dir);
            Assert.Equal(["a", "b"], scripts.Select(s => s.Name));
            Assert.Equal([ScriptMode.Run, ScriptMode.List], scripts.Select(s => s.Mode));
            Assert.Equal("b.sh", scripts[1].File);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ScriptsSitBesideConfig()
    {
        var xdg = Path.Combine(Path.GetTempPath(), "xdg");
        var config = Path.Combine(xdg, "lx", "config.toml");
        Assert.Equal(Path.Combine(xdg, "lx", "scripts"), ScriptIndex.Directory(config));
    }
}

public class FileSearchTests
{
    [Fact]
    public void BuildsAnEscapedPredicate()
    {
        Assert.Null(FileSearch.Predicate("  "));
        Assert.Equal("kMDItemFSName == \"*Report*\"cd", FileSearch.Predicate("Report"));
        Assert.Equal(
            """kMDItemFSName == "*a\"b*"cd && kMDItemFSName == "*\*c\\*"cd""",
            FileSearch.Predicate("""a"b *c\"""));
    }

    [Fact]
    public void RanksHomeFirstThenNameMatch()
    {
        string[] paths =
        [
            "/Library/notes.txt", "/Users/me/Documents/old notes.txt", "/Users/me/notes",
            "/Users/me/Documents/notes.txt", "/Users/me/notes", "/Users/meg/notes",
            "/System/Volumes/Preboot/notes",
        ];
        Assert.Equal(
            [
                "/Users/me/notes", "/Users/me/Documents/notes.txt", "/Users/me/Documents/old notes.txt",
                "/Users/meg/notes", "/Library/notes.txt",
            ],
            FileSearch.Rank(paths, "Notes", "/Users/me"));
        Assert.Single(FileSearch.Rank(paths, "notes", "/Users/me", limit: 1));
    }

    [Fact]
    public void AbbreviatesTheFolder()
    {
        Assert.Equal("~", FileSearch.Folder("/Users/me/a.txt", "/Users/me"));
        Assert.Equal("~/Docs", FileSearch.Folder("/Users/me/Docs/a.txt", "/Users/me"));
        Assert.Equal("/Users/meg", FileSearch.Folder("/Users/meg/a.txt", "/Users/me"));
    }

    // Windows only: the same with Windows paths.

    [Fact]
    public void HandlesWindowsPaths()
    {
        Assert.Equal("~", FileSearch.Folder(@"C:\Users\me\a.txt", @"C:\Users\me"));
        Assert.Equal(@"~\Docs", FileSearch.Folder(@"C:\Users\me\Docs\a.txt", @"C:\Users\me"));
        Assert.Equal(@"C:\Users\meg", FileSearch.Folder(@"C:\Users\meg\a.txt", @"C:\Users\me"));
        Assert.Equal(
            [@"C:\Users\me\notes", @"C:\notes.txt"],
            FileSearch.Rank([@"C:\notes.txt", @"C:\Users\me\notes"], "notes", @"C:\Users\me"));
    }
}

public class SymbolsTests
{
    private static readonly Symbol[] Sample =
    [
        new("🐷", "Pig Face", true),
        new("❤️", "red heart", true),
        new("😀", "grinning face", true),
        new("π", "greek small letter pi", false),
        new("⌘", "command key (place of interest sign)", false, "cmd"),
    ];

    private static List<string> Search(string query, string[]? recent = null) =>
        Symbols.Search(query, Sample, recent ?? []).Select(s => s.Symbol.Value).ToList();

    [Fact]
    public void MatchesWordPrefixesInAnyOrder()
    {
        Assert.Equal(["🐷", "😀"], Search("face"));
        Assert.Equal(["😀"], Search("FACE gri"));
        Assert.Equal(["❤️"], Search("he r"));
        Assert.Empty(Search("face face"));
        Assert.Empty(Search("ace"));
        Assert.Equal(["😀"], Search("grins"));
        Assert.Empty(Search("grinxx"));
    }

    [Fact]
    public void WholeWordsAndFirstWordsWin()
    {
        Symbol[] symbols = [new("🐖", "pig", true), new("π", "letter pi", false)];
        Assert.Equal(["π", "🐖"], Symbols.Search("pi", symbols).Select(s => s.Symbol.Value));
        Symbol[] stems = [new("a", "piga", true), new("b", "pigs", true)];
        Assert.Equal(["b", "a"], Symbols.Search("pigs", stems).Select(s => s.Symbol.Value));
    }

    [Fact]
    public void RecentComeFirst()
    {
        Assert.Equal(["π", "🐷", "❤️", "😀", "⌘"], Search("", ["π", "🐷"]));
        Assert.Equal(["😀", "🐷"], Search("face", ["😀"]));
    }

    [Fact]
    public void FindsKeywordsSymbolsAndCodePoints()
    {
        Assert.Equal(["⌘"], Search("cmd"));
        Assert.Equal(["❤️"], Search("❤"));
        Assert.Equal(["π"], Search("u+03c0"));
        Assert.Equal("U+2764", Sample[1].CodePoint);
    }

    [Fact]
    public void ReportsMatchedOffsets()
    {
        var found = Symbols.Search("let pi", Sample);
        Assert.Equal([12, 13, 14, 19, 20], found.First().Matches);
        Assert.Empty(Symbols.Search("cmd", Sample).First().Matches);
    }

    [Fact]
    public void LoadsEmojiThenOtherSymbols()
    {
        var all = Symbols.All();
        var emoji = all.TakeWhile(s => s.IsEmoji).ToList();
        Assert.Contains(emoji, s => s.Value == "😀" && s.Name == "grinning face");
        Assert.Contains(all, s => s.Value == "→" && s.Name == "rightwards arrow");
        Assert.Contains(all, s => s.Value == "⌘" && s.Name.StartsWith("command key", StringComparison.Ordinal));
        Assert.DoesNotContain(all.Skip(emoji.Count), s => s.IsEmoji);
        Assert.Equal(all.Count, all.Select(s => s.Value).Distinct().Count());
        // ☀ is an emoji on macOS but has no emoji presentation in Unicode, so it stays a symbol.
        Assert.DoesNotContain(emoji, s => s.Value == "☀");
    }

    [Fact]
    public void ReadsAppleNames()
    {
        // Swift reads these from macOS's AppleName.strings plist; here they come as a table.
        var all = Symbols.All(new Dictionary<string, string> { ["☀️"] = "Sun", ["😀"] = "grinning face" });
        Assert.Equal(["☀️", "😀"], all.Take(2).Select(s => s.Value));
        Assert.DoesNotContain(all, s => s.Value == "☀");
        Assert.Equal("sun", all.First().Name);
    }
}

public class EmojiHistoryTests
{
    [Fact]
    public void KeepsItsOwnTable()
    {
        var db = new Database(":memory:");
        var queries = new QueryHistory(db);
        var emoji = new QueryHistory(db, table: "emoji");
        emoji.Record("😀");
        Assert.Empty(queries.Recent());
        Assert.Equal(["😀"], emoji.Recent());
    }
}

public class PortsTests
{
    [Fact]
    public void ReadsPortQueries()
    {
        Assert.Equal(3000, Ports.Port(":3000"));
        Assert.Equal(8080, Ports.Port(" 8080 "));
        Assert.Null(Ports.Port(":"));
        Assert.Null(Ports.Port("0"));
        Assert.Null(Ports.Port("70000"));
        Assert.Null(Ports.Port("slack"));
        Assert.Null(Ports.Port("+80"));
    }

    [Fact]
    public void ParsesLsofFields()
    {
        var output = "p689\ncnode\nf13\nn*:3000\nf19\nn*:3000\nf20\nn[::1]:3000\np702\ncpython3\nf4\nn127.0.0.1:3000\n";
        Assert.Equal(
            [
                new Listener(689, "node", ["*:3000", "[::1]:3000"]),
                new Listener(702, "python3", ["127.0.0.1:3000"]),
            ],
            Ports.Parse(output));
        Assert.Empty(Ports.Parse(""));
    }
}

public class CountdownTests
{
    [Fact]
    public void ParsesDurationAndLabel()
    {
        Assert.Equal(new TimerSpec(600, "tea"), Countdown.Parse("10m tea"));
        Assert.Equal(new TimerSpec(5400, ""), Countdown.Parse("1h30m"));
        Assert.Equal(new TimerSpec(5400, "pasta al dente"), Countdown.Parse("1h 30m  pasta al dente"));
        Assert.Equal(new TimerSpec(600, "eggs"), Countdown.Parse("10 min eggs"));
        Assert.Equal(new TimerSpec(5400, ""), Countdown.Parse("1.5h"));
        Assert.Equal(new TimerSpec(300, "eggs"), Countdown.Parse("5 eggs"));
        Assert.Equal(new TimerSpec(5400, ""), Countdown.Parse("1h30"));
        Assert.Equal(new TimerSpec(90, ""), Countdown.Parse("1m 30"));
        Assert.Equal(new TimerSpec(45, ""), Countdown.Parse("45S"));
    }

    [Fact]
    public void RejectsDurationsTooLongToCount()
    {
        Assert.Equal(new TimerSpec(3_600_000_000, ""), Countdown.Parse("1000000h"));
        Assert.Null(Countdown.Parse("99999999999999999999h tea"));
        Assert.Null(Countdown.Parse(new string('9', 400)));
    }

    [Fact]
    public void RejectsMissingDuration()
    {
        Assert.Null(Countdown.Parse(""));
        Assert.Null(Countdown.Parse("tea"));
        Assert.Null(Countdown.Parse("tea 10m"));
        Assert.Null(Countdown.Parse("0m"));
        Assert.Null(Countdown.Parse("10x"));
    }

    [Fact]
    public void ParsesAlarms()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        DateTimeOffset At(int day, int hour, int minute) =>
            new(TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Unspecified), zone));
        var now = At(9, 13, 0);
        TimerSpec? Parse(string text) => Countdown.Parse(text, now, zone);
        Assert.Equal(new TimerSpec(5400, "tea", At(9, 14, 30)), Parse("14:30 tea"));
        Assert.Equal(At(9, 14, 0), Parse("2pm")?.Until);
        Assert.Equal(new TimerSpec(5400, "call mom", At(9, 14, 30)), Parse("2:30 PM call mom"));
        Assert.Equal(At(10, 7, 0), Parse("at 7am")?.Until);
        Assert.Equal(At(10, 0, 0), Parse("12am")?.Until);
        Assert.Equal(At(10, 12, 0), Parse("12pm")?.Until);
        Assert.Equal(At(10, 13, 0), Parse("13:00")?.Until);
        Assert.Equal(At(10, 0, 5), Parse("0:05")?.Until);
        Assert.Null(Parse("25:00"));
        Assert.Null(Parse("13pm"));
        Assert.Null(Parse("14:3"));
        Assert.Null(Parse("at"));
        Assert.Equal(new TimerSpec(840, "tea"), Parse("14 tea"));
        Assert.Equal("14:30", Countdown.Time(At(9, 14, 30), zone));
        Assert.Equal("07:05", Countdown.Time(At(10, 7, 5), zone));
    }

    [Fact]
    public void Formats()
    {
        Assert.Equal("1h 30m", Countdown.Format(5400));
        Assert.Equal("45s", Countdown.Format(45));
        Assert.Equal("1m 30s", Countdown.Format(90));
        Assert.Equal("4:05", Countdown.Clock(245));
        Assert.Equal("1:02:03", Countdown.Clock(3723));
        Assert.Equal("0:00", Countdown.Clock(-3));
    }
}

public class SleepSettingTests
{
    [Fact]
    public void ReadsDisableSleep()
    {
        var header = "System-wide power settings:\n";
        var rest = "Currently in use:\n standby              1\n sleep                1\n";
        Assert.True(SleepSetting.Disabled(header + " SleepDisabled\t\t1\n" + rest));
        Assert.False(SleepSetting.Disabled(header + " SleepDisabled\t\t0\n" + rest));
        Assert.False(SleepSetting.Disabled(header + rest));
    }
}
