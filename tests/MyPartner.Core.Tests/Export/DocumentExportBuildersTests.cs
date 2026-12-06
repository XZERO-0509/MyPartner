using DocumentFormat.OpenXml.Packaging;
using MyPartner.Core.Ai;
using MyPartner.Core.Export;
using Xunit;

namespace MyPartner.Core.Tests.Export;

public sealed class DocumentExportBuildersTests
{
    [Fact]
    public void PdfHtmlBuilder_EncodesXssScriptsBlocksJavascriptUrlsAndPreservesJapanese()
    {
        string maliciousContent = """
            # 日本語レポート <script>alert(1)</script>

            [Bad Link](javascript:alert(2)) and [Good Link](https://example.com/study)

            | 漢字 | 読み | 意味 |
            | --- | --- | --- |
            | 講義 | こうぎ | Lecture |
            """;

        string html = PdfHtmlBuilder.BuildPrintHtml("Title <img src=x onerror=alert(1)>", maliciousContent, [
            new AiCitation("Reference", "https://example.com/ref"),
            new AiCitation("Evil", "javascript:alert(9)"),
        ]);

        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", html);
        Assert.Contains("日本語レポート", html);
        Assert.Contains("<th>漢字</th>", html);
        Assert.Contains("https://example.com/study", html);
        Assert.Contains("https://example.com/ref", html);
    }

    [Fact]
    public void WordExportBuilder_ProducesValidOpenXmlDocxWithJapaneseAndTables()
    {
        string md = """
            # Summary 講義メモ

            - Bullet **bold** item

            | Topic | Status |
            | --- | --- |
            | 敬語 | Mastered |
            """;

        byte[] docxBytes = WordExportBuilder.BuildDocxBytes("JLPT Notes", md, [
            new AiCitation("Jisho", "https://jisho.org"),
        ]);

        Assert.True(docxBytes.Length > 256);
        using var ms = new MemoryStream(docxBytes, writable: false);
        using WordprocessingDocument doc = WordprocessingDocument.Open(ms, false);
        string innerText = doc.MainDocumentPart?.Document?.Body?.InnerText ?? string.Empty;
        Assert.Contains("JLPT Notes", innerText);
        Assert.Contains("講義メモ", innerText);
        Assert.Contains("敬語", innerText);
        Assert.Contains("https://jisho.org", innerText);
    }

    [Fact]
    public void ExcelExportBuilder_BuildsMultiSheetXlsxAndNeutralizesFormulaInjection()
    {
        List<AiExportSheet> sheets =
        [
            new AiExportSheet(
                "Vocab & Payloads",
                ["Word", "FormulaTest"],
                [
                    ["大学", "=SUM(A1:A2)"],
                    ["テスト", "+cmd|'/C calc'!A0"],
                    ["マイナス", "-1+1"],
                    ["アット", "@SUM(1,1)"],
                    ["Normal", "  =HYPERLINK(\"http://evil\")"],
                ]),
        ];

        byte[] xlsxBytes = ExcelExportBuilder.BuildXlsxBytes("Study Table", string.Empty, sheets);
        Assert.True(xlsxBytes.Length > 256);

        using var ms = new MemoryStream(xlsxBytes, writable: false);
        using SpreadsheetDocument doc = SpreadsheetDocument.Open(ms, false);
        WorksheetPart wsPart = doc.WorkbookPart!.WorksheetParts.First();
        var cellTexts = wsPart.Worksheet!
            .Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>()
            .Select(static c => c.InnerText)
            .ToList();

        Assert.Contains("'=SUM(A1:A2)", cellTexts);
        Assert.Contains("'+cmd|'/C calc'!A0", cellTexts);
        Assert.Contains("'-1+1", cellTexts);
        Assert.Contains("'@SUM(1,1)", cellTexts);
        Assert.Contains("'  =HYPERLINK(\"http://evil\")", cellTexts);
        Assert.Contains("大学", cellTexts);
    }
}
