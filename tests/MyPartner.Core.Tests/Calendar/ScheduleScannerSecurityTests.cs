using System.IO;
using System.Text;
using MyPartner.Core.Calendar;
using MyPartner.Core.Security;
using Xunit;

namespace MyPartner.Core.Tests.Calendar;

public sealed class ScheduleScannerSecurityTests : IDisposable
{
    private readonly string _tempDir;

    public ScheduleScannerSecurityTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"MyPartner_ScanTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ValidateFile_RejectsSpoofedMagicBytesAndUnsafeExtensions()
    {
        string fakePdf = Path.Combine(_tempDir, "malicious.pdf");
        File.WriteAllText(fakePdf, "MZ executable masquerading as PDF");
        DocumentScanValidationResult pdfRes = DocumentScanValidator.ValidateFile(fakePdf);
        Assert.False(pdfRes.IsValid);
        Assert.Contains("signature", pdfRes.RejectionReason, StringComparison.OrdinalIgnoreCase);

        string fakePng = Path.Combine(_tempDir, "xss.png");
        File.WriteAllText(fakePng, "<svg onload=alert(1)></svg>");
        DocumentScanValidationResult pngRes = DocumentScanValidator.ValidateFile(fakePng);
        Assert.False(pngRes.IsValid);

        string htmlFile = Path.Combine(_tempDir, "schedule.html");
        File.WriteAllText(htmlFile, "<html><body>09:00 Meeting</body></html>");
        DocumentScanValidationResult htmlRes = DocumentScanValidator.ValidateFile(htmlFile);
        Assert.False(htmlRes.IsValid);
    }

    [Fact]
    public void ValidateFile_AcceptsValidPdfAndPngHeaders()
    {
        string validPdf = Path.Combine(_tempDir, "timetable.pdf");
        File.WriteAllBytes(validPdf, "%PDF-1.7\n1 0 obj\n<<>>\nendobj"u8.ToArray());
        DocumentScanValidationResult pdfRes = DocumentScanValidator.ValidateFile(validPdf);
        Assert.True(pdfRes.IsValid);
        Assert.Equal(DocumentScanKind.Pdf, pdfRes.Kind);

        string validPng = Path.Combine(_tempDir, "timetable.png");
        File.WriteAllBytes(validPng, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00]);
        DocumentScanValidationResult pngRes = DocumentScanValidator.ValidateFile(validPng);
        Assert.True(pngRes.IsValid);
        Assert.Equal(DocumentScanKind.Image, pngRes.Kind);
    }

    [Fact]
    public void Extract_StripsXssHtmlBidiAndDangerousSchemesWhileParsingSchedule()
    {
        var refTime = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(9));
        string maliciousOcr =
            "Senin\n" +
            "08.00 - 10.30 <script>alert(1)</script>Kuliah Algoritma javascript:evil() \u202ERekayasa\n" +
            "5 Desember 2026 14:00-15:30 <img src=x onerror=alert(1)> Rapat Proyek";

        ScheduleScanResult result = ScheduleTextExtractor.Extract(maliciousOcr, refTime, "jadwal.pdf");

        Assert.Equal(2, result.Events.Count);
        ScannedScheduleCandidate first = result.Events[0];
        Assert.Equal("weekly", first.Recurrence);
        Assert.DoesNotContain("<script>", first.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", first.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\u202E", first.Title, StringComparison.Ordinal);
        Assert.Contains("Kuliah Algoritma", first.Title, StringComparison.Ordinal);
        Assert.Equal(8, first.StartAt.Hour);
        Assert.Equal(10, first.EndAt.Hour);
        Assert.Equal(30, first.EndAt.Minute);

        ScannedScheduleCandidate second = result.Events[1];
        Assert.Equal("none", second.Recurrence);
        Assert.Equal(2026, second.StartAt.Year);
        Assert.Equal(12, second.StartAt.Month);
        Assert.Equal(5, second.StartAt.Day);
        Assert.DoesNotContain("<img", second.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Rapat Proyek", second.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void Extract_CapsEventsAtMaxEventsLimit()
    {
        var refTime = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(9));
        var sb = new StringBuilder();
        for (int i = 1; i <= 75; i++)
        {
            sb.AppendLine($"2026-12-10 08:00 - 09:00 Item {i}");
        }

        ScheduleScanResult result = ScheduleTextExtractor.Extract(sb.ToString(), refTime);

        Assert.True(result.Truncated);
        Assert.Equal(ScheduleTextExtractor.MaxEvents, result.Events.Count);
    }

    [Fact]
    public void ExtractFromLayout_ParsesJapanese2DWeeklyTimetableAndExcludesFootnotes()
    {
        var refTime = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(9)); // Wednesday
        var lines = new List<OcrLayoutLine>
        {
            // Weekday column headers
            Rect("月 曜 日", 435, 289, 501, 311),
            Rect("火 曜 日", 845, 289, 912, 311),
            Rect("水 曜 日", 1257, 289, 1324, 311),
            Rect("木 曜 日", 1668, 289, 1735, 311),
            Rect("金 曜 日", 2079, 288, 2147, 311),

            // Left period & time column
            Rect("1 時 限", 154, 356, 218, 379),
            Rect("09 : 30 ~ 1 1 : 00", 116, 409, 249, 423),
            Rect("2 時 限", 152, 494, 218, 517),
            Rect("1 1 : 1 0 ~ 1 2 : 40", 117, 546, 249, 560),
            Rect("3 時 限", 152, 631, 218, 654),
            Rect("1 3 : 30 ~ 1 5 : 00", 117, 683, 249, 697),
            Rect("4 時 限", 150, 768, 218, 791),
            Rect("1 5 : 1 0 ~ 1 6 : 40", 117, 820, 249, 834),
            Rect("5 時 限", 152, 905, 218, 928),
            Rect("1 6 : 50 ~ 1 8 : 20", 117, 957, 249, 971),

            // Monday (P3, P4)
            Rect("P H P 実 習 ( 選 択 )", 280, 620, 458, 645),
            Rect("対 面", 298, 666, 344, 687),
            Rect("E306", 605, 668, 662, 686),
            Rect("立 嶋 清 雅", 299, 710, 417, 734),

            Rect("P H P 実 習 ( 選 択 )", 280, 757, 458, 782),
            Rect("対 面", 298, 803, 344, 824),
            Rect("E306", 605, 805, 662, 823),
            Rect("立 嶋 清 雅", 299, 848, 417, 871),

            // Tuesday (P1, P2)
            Rect("J a v a S c r i p t 実 習 ( 選 択 )", 691, 345, 1039, 371),
            Rect("対 面", 710, 392, 756, 413),
            Rect("EW22", 1009, 394, 1073, 412),
            Rect("渡 邉 毅", 710, 436, 804, 459),

            Rect("デ ー タ ベ ー ス 設 計 ( 選 択 )", 687, 482, 942, 508),
            Rect("対 面", 710, 529, 756, 550),
            Rect("E503", 1016, 531, 1073, 549),
            Rect("渡 邉 毅", 710, 574, 804, 597),

            // Wednesday (P4)
            Rect("シ ス テ ム 開 発 入 門 ( 選 択 )", 1100, 757, 1353, 782),
            Rect("対 面", 1121, 803, 1167, 824),
            Rect("E407", 1427, 805, 1484, 823),
            Rect("今 井 豊", 1121, 848, 1215, 870),

            // Thursday (P1..P5)
            Rect("J a v a 実 習 2 ( 選 択 )", 1514, 345, 1741, 371),
            Rect("対 面", 1533, 392, 1578, 413),
            Rect("E308", 1839, 394, 1896, 412),
            Rect("水 井 英 ニ", 1533, 437, 1651, 459),

            Rect("J a v a 実 習 2 ( 選 択 )", 1514, 482, 1741, 508),
            Rect("対 面", 1533, 529, 1578, 550),
            Rect("E308", 1839, 531, 1896, 549),
            Rect("水 井 英 ニ", 1533, 574, 1651, 597),

            Rect("ア ル ゴ リ ズ ム 2 ( 選 択 )", 1511, 620, 1741, 645),
            Rect("対 面", 1533, 666, 1578, 687),
            Rect("E408", 1839, 668, 1896, 686),
            Rect("鬼 頭 孝 輔", 1533, 711, 1651, 734),

            Rect("ア ル ゴ リ ズ ム 2 ( 選 択 )", 1511, 756, 1741, 782),
            Rect("対 面", 1533, 803, 1578, 824),
            Rect("E408", 1839, 805, 1896, 823),
            Rect("鬼 頭 孝 輔", 1533, 848, 1651, 871),

            Rect("キ ャ リ ア 形 成 B ( 選 択 )", 1511, 894, 1741, 919),
            Rect("対 面", 1533, 940, 1579, 962),
            Rect("E410", 1839, 943, 1896, 960),
            Rect("佐 久 間 徹", 1532, 985, 1652, 1008),

            // Friday (P1..P3)
            Rect("計 算 機 シ ス テ ム 概 論 2 ( 必 修 )", 1921, 346, 2225, 371),
            Rect("対 面", 1944, 392, 1990, 413),
            Rect("E601", 2250, 394, 2303, 412),
            Rect("渡 邉 昭 義", 1944, 436, 2063, 459),

            Rect("計 算 機 シ ス テ ム 概 論 2 ( 必 修 )", 1921, 483, 2225, 508),
            Rect("対 面", 1944, 529, 1990, 550),
            Rect("E601", 2250, 531, 2303, 549),
            Rect("渡 邉 昭 義", 1944, 574, 2062, 596),

            Rect("特 別 講 義 2 ( 必 修 )", 1921, 619, 2104, 645),
            Rect("対 面 及 び オ ン デ マ ン ド", 1944, 665, 2181, 687),
            Rect("E601", 2250, 668, 2303, 686),
            Rect("特 別 講 義 委 員 会", 1944, 711, 2135, 734),

            // Footer lines outside grid bounds (must NOT be imported)
            Rect("時 間 割 外 の 科 目", 128, 1058, 346, 1089),
            Rect("体 育 1 ( そ の 他 )", 195, 1111, 354, 1136),
            Rect("文 化 教 養 1 ( そ の 他 )", 196, 1156, 402, 1182),
            Rect("H T M L ・ C S S 実 習 ( 選 択 )", 199, 1202, 499, 1228),
            Rect("ー 必 要 テ キ ス ト ー", 167, 1596, 556, 1639),
        };

        ScheduleScanResult result = ScheduleTextExtractor.ExtractFromLayout(lines, refTime, "E26C4827.pdf");

        Assert.Equal(13, result.Events.Count);
        Assert.All(result.Events, ev => Assert.Equal("weekly", ev.Recurrence));

        ScannedScheduleCandidate monP3 = Assert.Single(result.Events, e =>
            e.StartAt.DayOfWeek == DayOfWeek.Monday && e.StartAt.Hour == 13 && e.StartAt.Minute == 30);
        Assert.Equal("PHP実習(選択)", monP3.Title);
        Assert.Equal("対面 E306 · 立嶋清雅", monP3.Notes);
        Assert.Equal(15, monP3.EndAt.Hour);
        Assert.Equal(0, monP3.EndAt.Minute);

        ScannedScheduleCandidate monP4 = Assert.Single(result.Events, e =>
            e.StartAt.DayOfWeek == DayOfWeek.Monday && e.StartAt.Hour == 15 && e.StartAt.Minute == 10);
        Assert.Equal("PHP実習(選択)", monP4.Title);

        ScannedScheduleCandidate tueP1 = Assert.Single(result.Events, e =>
            e.StartAt.DayOfWeek == DayOfWeek.Tuesday && e.StartAt.Hour == 9 && e.StartAt.Minute == 30);
        Assert.Equal("JavaScript実習(選択)", tueP1.Title);
        Assert.Equal("対面 EW22 · 渡邉毅", tueP1.Notes);

        ScannedScheduleCandidate friP1 = Assert.Single(result.Events, e =>
            e.StartAt.DayOfWeek == DayOfWeek.Friday && e.StartAt.Hour == 9 && e.StartAt.Minute == 30);
        Assert.Equal("計算機システム概論2(必修)", friP1.Title);

        Assert.DoesNotContain(result.Events, e => e.Title.Contains("体育", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Events, e => e.Title.Contains("文化教養", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Events, e => e.Title.Contains("必要テキスト", StringComparison.Ordinal));
    }

    [Fact]
    public void ExtractFromLayout_ParsesEnglishAndIndonesian2DTimetableAndStripsCellXss()
    {
        var refTime = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(9));
        var lines = new List<OcrLayoutLine>
        {
            Rect("Senin", 250, 100, 350, 125),
            Rect("Selasa", 550, 100, 650, 125),
            Rect("Rabu", 850, 100, 950, 125),
            Rect("08:00 - 10:00", 40, 180, 160, 205),
            Rect("<script>alert(1)</script>Algoritma", 210, 180, 420, 205),
            Rect("javascript:evil() \u202ERuang A2", 210, 215, 380, 235),
            Rect("10:30 - 12:00", 40, 300, 160, 325),
            Rect("Basis Data", 510, 300, 690, 325),
        };

        ScheduleScanResult result = ScheduleTextExtractor.ExtractFromLayout(lines, refTime, "jadwal.png");

        Assert.Equal(2, result.Events.Count);
        ScannedScheduleCandidate mon = Assert.Single(result.Events, e => e.StartAt.DayOfWeek == DayOfWeek.Monday);
        Assert.Contains("Algoritma", mon.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", mon.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", mon.Notes, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\u202E", mon.Notes, StringComparison.Ordinal);

        ScannedScheduleCandidate tue = Assert.Single(result.Events, e => e.StartAt.DayOfWeek == DayOfWeek.Tuesday);
        Assert.Equal("Basis Data", tue.Title);
        Assert.Equal(10, tue.StartAt.Hour);
        Assert.Equal(30, tue.StartAt.Minute);
    }

    [Fact]
    public void Extract_ParsesJapaneseDatesAndWeekdays()
    {
        var refTime = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(9));
        string text =
            "2026年12月5日 14:00～15:30 プロジェクト会議\n" +
            "毎週月曜日 09:30～11:00 情報処理";

        ScheduleScanResult result = ScheduleTextExtractor.Extract(text, refTime, "memo.png");

        Assert.Equal(2, result.Events.Count);
        Assert.Equal(new DateTime(2026, 12, 5), result.Events[0].StartAt.Date);
        Assert.Equal("none", result.Events[0].Recurrence);
        Assert.Contains("プロジェクト会議", result.Events[0].Title, StringComparison.Ordinal);

        Assert.Equal(DayOfWeek.Monday, result.Events[1].StartAt.DayOfWeek);
        Assert.Equal("weekly", result.Events[1].Recurrence);
        Assert.Contains("情報処理", result.Events[1].Title, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateAndReadFile_ReadsValidFilesAndSanitizerStripsFullwidthSpacedAndNestedPayloads()
    {
        string validPdf = Path.Combine(_tempDir, "atomic.pdf");
        byte[] pdfBytes = "%PDF-1.7\n1 0 obj\n<<>>\nendobj"u8.ToArray();
        File.WriteAllBytes(validPdf, pdfBytes);

        (DocumentScanValidationResult okVal, byte[]? okBytes) = DocumentScanValidator.ValidateAndReadFile(validPdf);
        Assert.True(okVal.IsValid);
        Assert.Equal(DocumentScanKind.Pdf, okVal.Kind);
        Assert.Equal(pdfBytes, okBytes);

        string fakePng = Path.Combine(_tempDir, "spoof.png");
        File.WriteAllText(fakePng, "not-a-png");
        (DocumentScanValidationResult badVal, byte[]? badBytes) = DocumentScanValidator.ValidateAndReadFile(fakePng);
        Assert.False(badVal.IsValid);
        Assert.Null(badBytes);

        var refTime = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(9));
        string obfuscated =
            "2026-12-05 10:00 - 11:00 ＜ｓｃｒｉｐｔ＞alert(1)＜/ｓｃｒｉｐｔ＞ " +
            "ｊａｖａｓｃｒｉｐｔ：evil() j a v a s c r i p t :bad() <<script>script>Agenda Aman";

        ScheduleScanResult scan = ScheduleTextExtractor.Extract(obfuscated, refTime, "obf.pdf");
        ScannedScheduleCandidate ev = Assert.Single(scan.Events);
        Assert.DoesNotContain("<script>", ev.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", ev.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<", ev.Title, StringComparison.Ordinal);
        Assert.Contains("Agenda Aman", ev.Title, StringComparison.Ordinal);
    }

    private static OcrLayoutLine Rect(string text, double left, double top, double right, double bottom) =>
        new(text, left, top, right - left, bottom - top);
}
