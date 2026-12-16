using System.Buffers.Binary;
using System.Text;

namespace Lx.Core.Tests;

// The pure halves of the Windows stand-ins for the Mac's system services; no Swift original.

public class TimerTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NamesAndCountsDown()
    {
        var plain = new RunningTimer("a", "", 600, Now.AddSeconds(245.2));
        Assert.Equal("10m timer", plain.Title);
        Assert.Equal("4:06", plain.Left(Now));
        Assert.Equal(246, plain.SecondsLeft(Now));
        Assert.Equal("0:00", plain.Left(Now.AddSeconds(300)));
        Assert.Equal("tea", (plain with { Label = "tea" }).Title);
    }

    [Fact]
    public void RoundTripsThroughTheFile()
    {
        var timers = new[]
        {
            new RunningTimer("b", "later", 3600, Now.AddHours(1)),
            new RunningTimer("a", "tea \"green\"", 600, Now.AddMinutes(10)),
            new RunningTimer("c", "", 60, Now.AddSeconds(-1)),
        };
        var read = TimerFile.Decode(TimerFile.Encode(timers), Now);
        Assert.Equal(["a", "b"], read.Select(t => t.Id));
        Assert.Equal("tea \"green\"", read[0].Label);
        Assert.Equal(600, read[0].Seconds);
        Assert.Equal(Now.AddMinutes(10), read[0].End);
    }

    [Fact]
    public void ReadsABrokenFileAsNone()
    {
        Assert.Empty(TimerFile.Decode("", Now));
        Assert.Empty(TimerFile.Decode("{\"id\": 1}", Now));
        var mixed = TimerFile.Decode("[{\"id\": 3}, {\"id\": \"x\", \"end\": \"soon\"}, {\"id\": \"ok\", \"end\": 4e9}]", Now);
        Assert.Equal(["ok"], mixed.Select(t => t.Id));
        Assert.Equal("", mixed[0].Label);
    }

    [Fact]
    public void WritesTheNotice()
    {
        var timer = TimerNotice.For(new TimerSpec(600, ""), Now);
        Assert.Equal(new TimerNotice(600, "", "timer", "10m timer is up"), timer);
        Assert.Equal("tea", TimerNotice.For(new TimerSpec(90, "tea"), Now).Title);

        var alarm = TimerNotice.For(new TimerSpec(3600, "", Now.AddMinutes(90).AddSeconds(0.5)), Now, TimeZoneInfo.Utc);
        Assert.Equal(new TimerNotice(5401, "13:30", "13:30", "it's 13:30"), alarm);
        var past = TimerNotice.For(new TimerSpec(10, "call", Now.AddSeconds(-5)), Now, TimeZoneInfo.Utc);
        Assert.Equal(1, past.Seconds);
        Assert.Equal("call", past.Title);
    }

    [Fact]
    public void EscapesTheToast()
    {
        var xml = new TimerNotice(1, "a<b & \"c\"", "a<b & \"c\"", "it's 14:00").ToastXml();
        Assert.Contains("<text>a&lt;b &amp; &quot;c&quot;</text>", xml);
        Assert.Contains("<text>it&apos;s 14:00</text>", xml);
        Assert.StartsWith("<toast>", xml);
    }

    [Fact]
    public void TitlesTheTray()
    {
        var tea = new RunningTimer("a", "tea", 600, Now.AddSeconds(245));
        var plain = new RunningTimer("b", "", 600, Now.AddSeconds(600));
        Assert.Equal("tea 4:05 +1", TimerTray.Title([tea, plain], Now));
        Assert.Equal("10:00", TimerTray.Title([plain], Now));
        Assert.Equal("", TimerTray.Title([], Now));
        var long_ = tea with { Label = "a very long label indeed" };
        Assert.Equal("a very long lab… 4:05", TimerTray.Title([long_], Now));
        Assert.Equal("cancel", TimerTray.CancelTitle(plain, false));
        Assert.Equal("cancel 10m timer", TimerTray.CancelTitle(plain, true));
    }

    [Fact]
    public void BadgesInThreeCharacters()
    {
        Assert.Equal("0s", TimerTray.Badge(-3));
        Assert.Equal("59s", TimerTray.Badge(59));
        Assert.Equal("1m", TimerTray.Badge(60));
        Assert.Equal("2m", TimerTray.Badge(61));
        Assert.Equal("12m", TimerTray.Badge(12 * 60));
        Assert.Equal("99m", TimerTray.Badge(99 * 60));
        Assert.Equal("2h", TimerTray.Badge(99 * 60 + 1));
        Assert.Equal("99h", TimerTray.Badge(99 * 3600));
        Assert.Equal("5d", TimerTray.Badge(99 * 3600 + 1));
        Assert.Equal("99d", TimerTray.Badge(1_000_000_000));
        Assert.All(new long[] { 0, 59, 3599, 359_999, 8_000_000 }, s => Assert.True(TimerTray.Badge(s).Length <= 3));
    }
}

public class FreeDictionaryTests
{
    private const string Hello = """
        [{"word":"hello","phonetic":"/həˈləʊ/","phonetics":[{"text":"/həˈləʊ/","audio":""}],
          "meanings":[
            {"partOfSpeech":"noun","definitions":[{"definition":"\"Hello!\" or an equivalent greeting.","synonyms":[]}]},
            {"partOfSpeech":"interjection","definitions":[
              {"definition":"A greeting said when meeting someone.","example":"Hello, everyone."},
              {"definition":"Used to attract attention.","example":"  "}]}],
          "origin":"early 19th century"}]
        """;

    [Fact]
    public void LaysOutAnEntry()
    {
        var runs = FreeDictionary.Runs(Hello)!;
        Assert.Equal(new TextRun("hello", TextStyle.Bold), runs[0]);
        Assert.Equal(
            "hello | həˈləʊ | noun\n\n1. \"Hello!\" or an equivalent greeting.\n\ninterjection"
            + "\n\n1. A greeting said when meeting someone: Hello, everyone.\n\n2. Used to attract attention."
            + "\n\nORIGIN early 19th century",
            string.Concat(runs.Select(r => r.Text)));
        Assert.All(runs.Skip(1), r => Assert.Equal(TextStyle.None, r.Style));
    }

    [Fact]
    public void JoinsEntriesAndTakesPhoneticsWhereGiven()
    {
        var json = """
            [{"word":"bank","phonetics":[{"audio":"x"},{"text":"[bæŋk]"}],"meanings":[{"partOfSpeech":"noun","definitions":[{"definition":"An institution."}]}]},
             {"word":"bank","meanings":[{"definitions":[{"definition":"To tilt."}]}]}]
            """;
        Assert.Equal(
            "bank | [bæŋk] | noun\n\n1. An institution.\n\nbank\n\n1. To tilt.",
            string.Concat(FreeDictionary.Runs(json)!.Select(r => r.Text)));
    }

    [Fact]
    public void FindsNothingInOtherAnswers()
    {
        Assert.Null(FreeDictionary.Runs("""{"title":"No Definitions Found"}"""));
        Assert.Null(FreeDictionary.Runs("[]"));
        Assert.Null(FreeDictionary.Runs("<html>"));
        Assert.Null(FreeDictionary.Runs("""[{"meanings":[]}]"""));
    }

    [Fact]
    public void JoinsExamples()
    {
        Assert.Equal("a greeting: hi there", FreeDictionary.Sense("a greeting.", "hi there"));
        Assert.Equal("and so on...: etc", FreeDictionary.Sense("and so on...", "etc"));
        Assert.Equal("a greeting.", FreeDictionary.Sense("a greeting.", null));
    }

    [Fact]
    public void EscapesTheWord()
    {
        Assert.Equal("https://api.dictionaryapi.dev/api/v2/entries/en/ice%20cream%2F",
            FreeDictionary.Request("ice cream/").Url.AbsoluteUri);
        Assert.Equal("GET", FreeDictionary.Request("a").Method);
    }
}

public class GoogleTranslateTests
{
    [Fact]
    public void JoinsSentencesAndReadsTheSource()
    {
        var json = """[[["Hallo Welt. ","Hello world. ",null,null,10],["Wie geht's?","How are you?",null,null,10]],null,"en",null,null,null,null,[]]""";
        Assert.Equal(("Hallo Welt. Wie geht's?", "en"), GoogleTranslate.Parse(json));
        Assert.Equal(("", (string?)null), GoogleTranslate.Parse("[null,null,\"auto\"]"));
        Assert.Equal(("x", "he"), GoogleTranslate.Parse("""[[["x","y"]],null,"iw"]"""));
        Assert.Equal(("x", "zh"), GoogleTranslate.Parse("""[[["x","y"],[null,null,"pinyin"]],null,"zh-CN"]"""));
    }

    [Fact]
    public void RejectsOtherAnswers()
    {
        Assert.Throws<TranslationError>(() => GoogleTranslate.Parse("<html><title>302 Moved</title>"));
        Assert.Throws<TranslationError>(() => GoogleTranslate.Parse("{}"));
        Assert.Throws<TranslationError>(() => GoogleTranslate.Parse("[\"x\"]"));
    }

    [Fact]
    public void MapsCodes()
    {
        Assert.Equal("zh-CN", GoogleTranslate.Code("zh"));
        Assert.Equal("zh-TW", GoogleTranslate.Code("zh-TW"));
        Assert.Equal("iw", GoogleTranslate.Code("he"));
        Assert.Equal("de", GoogleTranslate.Code("de"));
        Assert.Equal("zh-TW", GoogleTranslate.Identifier("zh-TW"));
        Assert.Equal("jv", GoogleTranslate.Identifier("jw"));
        Assert.Equal("de", Languages.Lookup("DE", GoogleTranslate.Supported));
        Assert.Equal("zh", Languages.Lookup("zh", GoogleTranslate.Supported));
        Assert.Equal("pt-PT", Languages.Lookup("pt_pt", GoogleTranslate.Supported));
        Assert.Equal(GoogleTranslate.Supported.Count, GoogleTranslate.Supported.Distinct().Count());
    }

    [Fact]
    public void BuildsRequests()
    {
        var get = GoogleTranslate.Request("a b&c", null, "zh");
        Assert.Equal("GET", get.Method);
        Assert.Equal(
            "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t&ie=UTF-8&oe=UTF-8&q=a%20b%26c",
            get.Url.AbsoluteUri);
        var post = GoogleTranslate.Request(new string('ä', 3000), "de", "en");
        Assert.Equal("POST", post.Method);
        Assert.Contains("sl=de&tl=en", post.Url.Query);
        Assert.DoesNotContain("q=", post.Url.Query);
        Assert.StartsWith("q=%C3%A4", Encoding.UTF8.GetString(post.Body));
        Assert.Equal("application/x-www-form-urlencoded; charset=utf-8", post.Header("Content-Type"));
    }

    [Fact]
    public async Task TranslatesThroughHttp()
    {
        HttpRequest? sent = null;
        var http = new HTTP(
            (_, _) => throw new NotSupportedException(),
            (request, _) =>
            {
                sent = request;
                return Task.FromResult((200, Encoding.UTF8.GetBytes("""[[["Haus","house"]],null,"en"]""")));
            });
        Assert.Equal(("Haus", "en"), await GoogleTranslate.TranslateAsync(http, "house", null, "de"));
        Assert.Contains("q=house", sent!.Url.Query);

        var refused = new HTTP((_, _) => throw new NotSupportedException(),
            (_, _) => Task.FromResult((429, Array.Empty<byte>())));
        var error = await Assert.ThrowsAsync<TranslationError>(() => GoogleTranslate.TranslateAsync(refused, "x", null, "de"));
        Assert.Equal("Google Translate answered 429", error.Message);

        var offline = new HTTP((_, _) => throw new NotSupportedException(),
            (_, _) => throw new HttpRequestException("no route"));
        error = await Assert.ThrowsAsync<TranslationError>(() => GoogleTranslate.TranslateAsync(offline, "x", null, "de"));
        Assert.Equal("can't reach Google Translate: no route", error.Message);
    }

    [Fact]
    public void PicksTheDirectionFromTheToldLanguage()
    {
        var supported = GoogleTranslate.Supported;
        var lone = new LanguagePair("de");
        Assert.Equal(new LanguagePair.Direction.Translate("en", "de"),
            lone.DirectionFor("house", supported, new KnownLanguage("en")));
        Assert.Equal(new LanguagePair.Direction.Already("de"),
            lone.DirectionFor("Haus", supported, new KnownLanguage("de")));
        Assert.Equal(new LanguagePair.Direction.Unknown(), lone.DirectionFor("?", supported, new KnownLanguage(null)));

        var pair = new LanguagePair("en", "de");
        Assert.Equal(new LanguagePair.Direction.Translate("de", "en"),
            pair.DirectionFor("Haus", supported, new KnownLanguage("de")));
        Assert.Equal(new LanguagePair.Direction.Translate("en", "de"),
            pair.DirectionFor("maison", supported, new KnownLanguage("fr")));

        var chinese = new LanguagePair("zh-TW");
        Assert.Equal(new LanguagePair.Direction.Translate("zh", "zh-TW"),
            chinese.DirectionFor("汉字", supported, new KnownLanguage(GoogleTranslate.Identifier("zh-CN"))));
    }
}

public class WindowsFindTests
{
    [Fact]
    public void BuildsTheWindowsSearchQuery()
    {
        Assert.Null(FileSearch.WindowsSearchSql("  ", [@"C:\Users\me"]));
        Assert.Null(FileSearch.WindowsSearchSql("x", []));
        Assert.Equal(
            "SELECT TOP 200 System.ItemPathDisplay FROM SystemIndex WHERE (SCOPE='file:C:/Users/o''neil') "
            + "AND System.FileName LIKE '%tax%' AND System.FileName LIKE '%50[%][_]x[[]1]''s%'",
            FileSearch.WindowsSearchSql("tax  50%_x[1]'s", [@"C:\Users\o'neil"]));
        Assert.Equal(
            "SELECT TOP 10 System.ItemPathDisplay FROM SystemIndex WHERE (SCOPE='file:C:/' OR SCOPE='file:D:/') "
            + "AND System.FileName LIKE '%a%'",
            FileSearch.WindowsSearchSql("a", [@"C:\", @"D:\"], limit: 10));
    }

    [Fact]
    public void MatchesNamesLikeSpotlight()
    {
        Assert.True(FileSearch.NameMatches("Résumé 2024.pdf", "resume 24"));
        Assert.True(FileSearch.NameMatches("Tax Return.PDF", "return TAX"));
        Assert.False(FileSearch.NameMatches("Tax.pdf", "tax return"));
        Assert.False(FileSearch.NameMatches("Tax.pdf", " "));
    }

    [Fact]
    public void WalksShallowFirstSkippingHiddenFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"lx-walk-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "deep", "deeper"));
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            File.WriteAllText(Path.Combine(root, "deep", "deeper", "notes.txt"), "");
            File.WriteAllText(Path.Combine(root, "Notes.md"), "");
            File.WriteAllText(Path.Combine(root, ".git", "notes"), "");
            File.WriteAllText(Path.Combine(root, "other.txt"), "");
            Directory.CreateDirectory(Path.Combine(root, "notes folder"));

            var found = FileSearch.Walk(root, "NOTES").Select(p => Path.GetRelativePath(root, p)).ToList();
            Assert.Equal(3, found.Count);
            Assert.Equal(Path.Combine("deep", "deeper", "notes.txt"), found[^1]);
            Assert.Contains("Notes.md", found);
            Assert.Contains("notes folder", found);
            Assert.Single(FileSearch.Walk(root, "notes", limit: 1));
            Assert.Empty(FileSearch.Walk(root, "notes", maxEntries: 0));
            Assert.Empty(FileSearch.Walk(root, ""));
            Assert.Empty(FileSearch.Walk(Path.Combine(root, "missing"), "notes"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RanksWindowsPathsHomeFirst()
    {
        var home = @"C:\Users\me";
        var ranked = FileSearch.Rank([@"D:\notes.txt", @"C:\Users\me\Documents\notes.txt", @"C:\Users\me\notes"], "notes", home);
        Assert.Equal([@"C:\Users\me\notes", @"C:\Users\me\Documents\notes.txt", @"D:\notes.txt"], ranked);
        Assert.Equal(@"~\Documents", FileSearch.Folder(@"C:\Users\me\Documents\notes.txt", home));
    }
}

public class TcpTableTests
{
    private static byte[] Table4(params (uint State, byte[] Address, int Port, uint Pid)[] rows)
    {
        var table = new byte[4 + 24 * rows.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(table, (uint)rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = table.AsSpan(4 + 24 * i, 24);
            BinaryPrimitives.WriteUInt32LittleEndian(row, rows[i].State);
            rows[i].Address.CopyTo(row[4..]);
            row[8] = (byte)(rows[i].Port >> 8);
            row[9] = (byte)rows[i].Port;
            BinaryPrimitives.WriteUInt32LittleEndian(row[20..], rows[i].Pid);
        }
        return table;
    }

    private static byte[] Table6(params (uint State, byte[] Address, int Port, uint Pid)[] rows)
    {
        var table = new byte[4 + 56 * rows.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(table, (uint)rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = table.AsSpan(4 + 56 * i, 56);
            rows[i].Address.CopyTo(row);
            row[20] = (byte)(rows[i].Port >> 8);
            row[21] = (byte)rows[i].Port;
            BinaryPrimitives.WriteUInt32LittleEndian(row[48..], rows[i].State);
            BinaryPrimitives.WriteUInt32LittleEndian(row[52..], rows[i].Pid);
        }
        return table;
    }

    [Fact]
    public void ReadsIPv4Listeners()
    {
        var table = Table4(
            (2, [0, 0, 0, 0], 3000, 42), (2, [127, 0, 0, 1], 8080, 7), (5, [10, 0, 0, 2], 3000, 9));
        Assert.Equal([(42, "*:3000", 3000), (7, "127.0.0.1:8080", 8080)], Ports.ParseTcpTable(table, ipv6: false));
    }

    [Fact]
    public void ReadsIPv6Listeners()
    {
        var loopback = new byte[16];
        loopback[15] = 1;
        var table = Table6((2, new byte[16], 443, 3), (2, loopback, 65535, 4));
        Assert.Equal([(3, "*:443", 443), (4, "[::1]:65535", 65535)], Ports.ParseTcpTable(table, ipv6: true));
    }

    [Fact]
    public void StopsAtTheEndOfTheTable()
    {
        var table = Table4((2, [0, 0, 0, 0], 1, 1), (2, [0, 0, 0, 0], 2, 2));
        BinaryPrimitives.WriteUInt32LittleEndian(table, 9);
        Assert.Equal(2, Ports.ParseTcpTable(table, ipv6: false).Count);
        Assert.Empty(Ports.ParseTcpTable(new byte[2], ipv6: true));
    }

    [Fact]
    public void GroupsListenersByProcess()
    {
        var rows = new[] { (5, "*:3000", 3000), (6, "127.0.0.1:3000", 3000), (5, "*:3000", 3000), (5, "[::1]:3000", 3000), (8, "*:80", 80) };
        var listeners = Ports.Listeners(rows, 3000, pid => $"p{pid}");
        Assert.Equal(
            [new Listener(5, "p5", ["*:3000", "[::1]:3000"]), new Listener(6, "p6", ["127.0.0.1:3000"])],
            listeners);
    }
}

public class LidSettingTests
{
    private const string English = """
        Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)
          Subgroup GUID: 4f971e89-eebd-4455-a8de-9e59040e7347  (Power buttons and lid)
            GUID Alias: SUB_BUTTONS
            Power Setting GUID: 5ca83367-6e45-459f-a27b-476b1d01c936  (Lid close action)
              GUID Alias: LIDACTION
              Possible Setting Index: 000
              Possible Setting Friendly Name: Do nothing
              Possible Setting Index: 001
              Possible Setting Friendly Name: Sleep
            Current AC Power Setting Index: 0x00000001
            Current DC Power Setting Index: 0x00000002

        """;

    [Fact]
    public void ReadsTheLidActionInAnyLanguage()
    {
        Assert.Equal((1u, 2u), LidSetting.Parse(English));
        var german = "Index der aktuellen Wechselstromeinstellung: 0x00000003\r\nIndex der aktuellen Gleichstromeinstellung: 0x00000000\r\n";
        Assert.Equal((3u, 0u), LidSetting.Parse(german));
        Assert.Null(LidSetting.Parse("Invalid Parameters -- try \"/?\" for help"));
    }

    [Fact]
    public void ReadsTheActiveScheme()
    {
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", LidSetting.Scheme(English));
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e",
            LidSetting.Scheme("GUID du mode de gestion de l'alimentation : 381B4222-F694-41F0-9685-FF5BB260DF2E  (Utilisation normale)"));
        Assert.Null(LidSetting.Scheme(""));
    }

    [Fact]
    public void BuildsPowercfgArguments()
    {
        Assert.Equal(["/query", "SCHEME_CURRENT", "SUB_BUTTONS", "LIDACTION"], LidSetting.QueryArguments("SCHEME_CURRENT"));
        var set = LidSetting.SetArguments("abc", 0, 1);
        Assert.Equal(["/setacvalueindex", "abc", "SUB_BUTTONS", "LIDACTION", "0"], set[0]);
        Assert.Equal(["/setdcvalueindex", "abc", "SUB_BUTTONS", "LIDACTION", "1"], set[1]);
        Assert.Equal(["/setactive", "SCHEME_CURRENT"], set[2]);
    }

    [Fact]
    public void KeepsTheStateAcrossRestarts()
    {
        var state = new KeepAwakeState(true, "abc", 1, 2);
        Assert.Equal(state, KeepAwakeState.Decode(state.Encode()));
        Assert.Equal(KeepAwakeState.Off, KeepAwakeState.Decode("nonsense"));
        Assert.Equal(KeepAwakeState.Off, KeepAwakeState.Decode("{\"on\": \"yes\"}"));
        Assert.Equal(new KeepAwakeState(true), KeepAwakeState.Decode("{\"on\": true}"));
    }
}

public class DibTests
{
    private static byte[] Header(uint size, ushort bits, uint compression, uint used, int extra)
    {
        var dib = new byte[size + extra];
        BinaryPrimitives.WriteUInt32LittleEndian(dib, size);
        if (size >= 40)
        {
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), bits);
            BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), compression);
            BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32), used);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(10), bits);
        }
        return dib;
    }

    private static uint Offset(byte[] bmp) => BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(10));

    [Fact]
    public void AddsTheFileHeader()
    {
        var dib = Header(40, 32, 0, 0, 4);
        var bmp = Dib.ToBmp(dib)!;
        Assert.Equal((byte)'B', bmp[0]);
        Assert.Equal((byte)'M', bmp[1]);
        Assert.Equal((uint)bmp.Length, BinaryPrimitives.ReadUInt32LittleEndian(bmp.AsSpan(2)));
        Assert.Equal(54u, Offset(bmp));
        Assert.Equal(dib, bmp[14..]);
    }

    [Fact]
    public void SkipsMasksAndColours()
    {
        Assert.Equal(14u + 40 + 12, Offset(Dib.ToBmp(Header(40, 32, 3, 0, 16))!));
        Assert.Equal(14u + 124, Offset(Dib.ToBmp(Header(124, 32, 3, 0, 4))!));
        Assert.Equal(14u + 40 + 1024, Offset(Dib.ToBmp(Header(40, 8, 0, 0, 1025))!));
        Assert.Equal(14u + 40 + 8, Offset(Dib.ToBmp(Header(40, 8, 0, 2, 9))!));
        Assert.Equal(14u + 12 + 6, Offset(Dib.ToBmp(Header(12, 1, 0, 0, 7))!));
    }

    [Fact]
    public void RefusesNonsense()
    {
        Assert.Null(Dib.ToBmp([1, 2, 3]));
        Assert.Null(Dib.ToBmp(Header(20, 0, 0, 0, 0)));
        Assert.Null(Dib.ToBmp(Header(40, 8, 0, 0, 10)));
    }
}

public class WindowsClipboardTests
{
    [Fact]
    public void SkipsConcealedClips()
    {
        Assert.False(ClipboardPrivacy.Skip(["UnicodeText", "Rich Text Format"], () => throw new InvalidOperationException()));
        Assert.True(ClipboardPrivacy.Skip(["UnicodeText", "ExcludeClipboardContentFromMonitorProcessing"], () => 1));
        Assert.True(ClipboardPrivacy.Skip(["Clipboard Viewer Ignore"], () => 1));
        Assert.True(ClipboardPrivacy.Skip(["UnicodeText", "CanIncludeInClipboardHistory"], () => 0));
        Assert.False(ClipboardPrivacy.Skip(["UnicodeText", "CanIncludeInClipboardHistory"], () => 1));
        Assert.False(ClipboardPrivacy.Skip(["UnicodeText", "CanIncludeInClipboardHistory"], () => null));
    }
}

public class OcrScaleTests
{
    [Fact]
    public void FitsTheEngine()
    {
        Assert.Equal(2, ScreenText.OcrScale(800, 100, 2600));
        Assert.Equal(1, ScreenText.OcrScale(1500, 100, 2600));
        Assert.Equal(0.5, ScreenText.OcrScale(5200, 1000, 2600));
        Assert.Equal(1, ScreenText.OcrScale(0, 0, 2600));
    }
}

public class FreeDictionaryLookupTests
{
    private static HTTP Answer(int status, string body) => new(
        (_, _) => throw new NotSupportedException(),
        (_, _) => Task.FromResult((status, Encoding.UTF8.GetBytes(body))));

    [Fact]
    public async Task LooksUpWords()
    {
        var json = """[{"word":"tea","meanings":[{"partOfSpeech":"noun","definitions":[{"definition":"A drink."}]}]}]""";
        var lookup = new FreeDictionaryLookup(Answer(200, json));
        Assert.Equal("tea noun\n\n1. A drink.", await lookup.DefineAsync("tea"));
        Assert.Null(await new FreeDictionaryLookup(Answer(404, """{"title":"No Definitions Found"}""")).DefineAsync("qwzx"));
        var error = await Assert.ThrowsAsync<DictionaryError>(() => new FreeDictionaryLookup(Answer(500, "")).RunsAsync("x"));
        Assert.Equal("the dictionary answered 500", error.Message);
        var offline = new HTTP((_, _) => throw new NotSupportedException(), (_, _) => throw new TimeoutException("The request timed out."));
        error = await Assert.ThrowsAsync<DictionaryError>(() => new FreeDictionaryLookup(offline).RunsAsync("x"));
        Assert.Equal("can't reach the dictionary: The request timed out.", error.Message);
    }
}
