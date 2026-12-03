using MyPartner.Core.Media;
using Xunit;

namespace MyPartner.Core.Tests.Media;

public sealed class LrcParserTests
{
    [Fact]
    public void Parse_SyncedLrc_ParsesMultiTimestampsSortsAndSanitizes()
    {
        string lrc = """
            [ar:After Nourway]
            [ti:Never Mine]
            [00:18.50]Your eyes was blue
            [00:22.100][01:05.00]And the way you look at me
            [0:09]Intro line with control\u0007bell
            """;

        ParsedLyrics parsed = LrcParser.Parse(lrc);

        Assert.True(parsed.IsSynced);
        Assert.Equal(4, parsed.Lines.Count);
        Assert.Equal(9.0, parsed.Lines[0].TimeSec);
        Assert.Equal("Intro line with control\\u0007bell", parsed.Lines[0].Text);
        Assert.Equal(18.5, parsed.Lines[1].TimeSec);
        Assert.Equal("Your eyes was blue", parsed.Lines[1].Text);
        Assert.Equal(22.1, parsed.Lines[2].TimeSec);
        Assert.Equal("And the way you look at me", parsed.Lines[2].Text);
        Assert.Equal(65.0, parsed.Lines[3].TimeSec);
        Assert.Equal("And the way you look at me", parsed.Lines[3].Text);
    }

    [Fact]
    public void Parse_PlainFallback_WhenSyncedIsEmpty()
    {
        ParsedLyrics parsed = LrcParser.Parse(
            syncedLrc: null,
            plainLyrics: "First line\n\nSecond line\n");

        Assert.False(parsed.IsSynced);
        Assert.Equal(2, parsed.Lines.Count);
        Assert.Equal(0.0, parsed.Lines[0].TimeSec);
        Assert.Equal("First line", parsed.Lines[0].Text);
        Assert.Equal("Second line", parsed.Lines[1].Text);
    }

    [Fact]
    public void Parse_CapsOutputAtMaxLines()
    {
        IEnumerable<string> manyLines = Enumerable.Range(1, 700)
            .Select(i => $"[{i / 60:D2}:{i % 60:D2}.00]Line {i}");
        string lrc = string.Join('\n', manyLines);

        ParsedLyrics parsed = LrcParser.Parse(lrc);

        Assert.True(parsed.IsSynced);
        Assert.Equal(LrcParser.MaxLines, parsed.Lines.Count);
    }

    [Fact]
    public void FindActiveLineIndex_HandlesIntroGapAndTransitions()
    {
        var lines = new List<LrcLine>
        {
            new(12.0, "Line one"),
            new(18.5, "Line two"),
            new(25.0, "Line three"),
        };

        Assert.Equal(-1, LrcParser.FindActiveLineIndex(lines, 5.0));
        Assert.Equal(0, LrcParser.FindActiveLineIndex(lines, 11.9));
        Assert.Equal(0, LrcParser.FindActiveLineIndex(lines, 15.0));
        Assert.Equal(1, LrcParser.FindActiveLineIndex(lines, 18.5));
        Assert.Equal(2, LrcParser.FindActiveLineIndex(lines, 40.0));
        Assert.Equal(-1, LrcParser.FindActiveLineIndex([], 10.0));
    }

    [Fact]
    public void Parse_NonLatinScriptsFullWidthBracketsInlineKaraokeAndNfdNormalization()
    {
        // NFD decomposed Vietnamese ("La\u0323c tro\u0302i"), full-width CJK LRC tags, Japanese/Korean/Thai/Cyrillic, and inline karaoke tags
        string vietnameseNfd = "La\u0323c tro\u0302i giu\u0303a do\u0300i";
        string lrc = $"""
            ［ar：YOASOBI］
            ［00：05.12］<00:05.12>無敵の笑顔で<00:07.80>荒らすメディア
            [00:12.50]{vietnameseNfd}
            [00:18.00]사랑을 했다 우리가 만나
            [00:24.25]ฉันรักเธอที่สุดในโลก
            [00:30.00]Снег кружится летает
            """;

        ParsedLyrics parsed = LrcParser.Parse(lrc);

        Assert.True(parsed.IsSynced);
        Assert.Equal(5, parsed.Lines.Count);
        Assert.Equal(5.12, parsed.Lines[0].TimeSec);
        Assert.Equal("無敵の笑顔で荒らすメディア", parsed.Lines[0].Text);
        Assert.Equal(vietnameseNfd.Normalize(System.Text.NormalizationForm.FormC), parsed.Lines[1].Text);
        Assert.Equal("사랑을 했다 우리가 만나", parsed.Lines[2].Text);
        Assert.Equal("ฉันรักเธอที่สุดในโลก", parsed.Lines[3].Text);
        Assert.Equal("Снег кружится летает", parsed.Lines[4].Text);
    }
}
