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
}
