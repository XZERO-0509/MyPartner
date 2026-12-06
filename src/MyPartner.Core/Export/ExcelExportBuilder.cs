using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using MyPartner.Core.Ai;

namespace MyPartner.Core.Export;

/// <summary>
/// Builds multi-sheet native Excel (<c>.xlsx</c>) workbooks via OpenXML with styled headers,
/// frozen top rows, CJK-safe column sizing, and strict formula-injection neutralization (CWE-1236).
/// </summary>
public static class ExcelExportBuilder
{
    public static byte[] BuildXlsxBytes(
        string title,
        string content,
        IReadOnlyList<AiExportSheet>? explicitSheets = null)
    {
        List<AiExportSheet> sheets = BuildEffectiveSheets(title, content, explicitSheets);

        using var ms = new MemoryStream();
        using (SpreadsheetDocument doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            WorkbookPart workbookPart = doc.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();

            WorkbookStylesPart stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = CreateStylesheet();
            stylesPart.Stylesheet.Save();

            Sheets sheetsElement = workbookPart.Workbook.AppendChild(new Sheets());
            HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);

            for (uint i = 0; i < sheets.Count; i++)
            {
                AiExportSheet sheetSpec = sheets[(int)i];
                WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
                worksheetPart.Worksheet = BuildWorksheet(sheetSpec);
                worksheetPart.Worksheet.Save();

                string sheetName = SanitizeWorksheetName(sheetSpec.Name, i + 1, usedNames);
                sheetsElement.AppendChild(new Sheet
                {
                    Id = workbookPart.GetIdOfPart(worksheetPart),
                    SheetId = i + 1,
                    Name = sheetName,
                });
            }

            workbookPart.Workbook.Save();
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Neutralizes CSV/Excel formula injection (DDE / CWE-1236) by prefixing leading dangerous triggers
    /// (<c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, <c>\t</c>, <c>\r</c>) with an apostrophe so Excel keeps them strictly literal.
    /// </summary>
    public static string NeutralizeFormulaInjection(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        char first = value[0];
        if (first is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            return "'" + value;
        }

        string trimmedStart = value.TrimStart();
        if (trimmedStart.Length > 0 && trimmedStart[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            return "'" + value;
        }

        return value;
    }

    private static List<AiExportSheet> BuildEffectiveSheets(
        string title,
        string content,
        IReadOnlyList<AiExportSheet>? explicitSheets)
    {
        if (explicitSheets is { Count: > 0 })
        {
            return explicitSheets.ToList();
        }

        List<AiExportSheet> extracted = [];
        IReadOnlyList<DocumentMarkdownAst.MarkdownBlock> blocks = DocumentMarkdownAst.Parse(content);
        int tableIndex = 1;
        foreach (DocumentMarkdownAst.MarkdownBlock block in blocks)
        {
            if (block is DocumentMarkdownAst.TableBlock t)
            {
                extracted.Add(new AiExportSheet(
                    tableIndex == 1 ? "Data" : $"Table {tableIndex}",
                    t.Headers,
                    t.Rows));
                tableIndex++;
            }
        }

        if (extracted.Count > 0)
        {
            return extracted;
        }

        List<IReadOnlyList<string>> fallbackRows = [];
        foreach (DocumentMarkdownAst.MarkdownBlock block in blocks)
        {
            switch (block)
            {
                case DocumentMarkdownAst.HeadingBlock h:
                    fallbackRows.Add(["Section", DocumentMarkdownAst.FlattenInlinesToPlainText(h.Inlines)]);
                    break;
                case DocumentMarkdownAst.ParagraphBlock p:
                    fallbackRows.Add(["Note", DocumentMarkdownAst.FlattenInlinesToPlainText(p.Inlines)]);
                    break;
                case DocumentMarkdownAst.QuoteBlock q:
                    fallbackRows.Add(["Quote", DocumentMarkdownAst.FlattenInlinesToPlainText(q.Inlines)]);
                    break;
                case DocumentMarkdownAst.ListBlock list:
                    foreach (IReadOnlyList<DocumentMarkdownAst.InlineSpan> item in list.Items)
                    {
                        fallbackRows.Add(["Item", DocumentMarkdownAst.FlattenInlinesToPlainText(item)]);
                    }

                    break;
                case DocumentMarkdownAst.CodeBlock c:
                    fallbackRows.Add([string.IsNullOrWhiteSpace(c.Language) ? "Code" : c.Language, c.Code]);
                    break;
            }
        }

        if (fallbackRows.Count == 0 && !string.IsNullOrWhiteSpace(content))
        {
            fallbackRows.Add(["Content", content]);
        }

        string fallbackTitle = string.IsNullOrWhiteSpace(title) ? "Summary" : title;
        return [new AiExportSheet(fallbackTitle, ["Type", "Content"], fallbackRows)];
    }

    private static Worksheet BuildWorksheet(AiExportSheet spec)
    {
        int colCount = Math.Max(spec.Headers.Count, spec.Rows.Count > 0 ? spec.Rows.Max(static r => r.Count) : 1);
        double[] colWidths = new double[colCount];
        Array.Fill(colWidths, 14.0);

        var sheetData = new SheetData();
        uint rowIndex = 1;

        if (spec.Headers.Count > 0)
        {
            var headerRow = new Row { RowIndex = rowIndex, Height = 24, CustomHeight = true };
            for (int c = 0; c < spec.Headers.Count; c++)
            {
                string safeText = NeutralizeFormulaInjection(spec.Headers[c]);
                colWidths[c] = Math.Max(colWidths[c], EstimateColumnWidth(safeText));
                headerRow.AppendChild(CreateInlineStringCell(GetColumnRef(c) + rowIndex, safeText, styleIndex: 1));
            }

            sheetData.AppendChild(headerRow);
            rowIndex++;
        }

        foreach (IReadOnlyList<string> rowData in spec.Rows)
        {
            var row = new Row { RowIndex = rowIndex };
            for (int c = 0; c < colCount; c++)
            {
                string raw = c < rowData.Count ? rowData[c] : string.Empty;
                string safeText = NeutralizeFormulaInjection(raw);
                colWidths[c] = Math.Max(colWidths[c], EstimateColumnWidth(safeText));
                row.AppendChild(CreateInlineStringCell(GetColumnRef(c) + rowIndex, safeText, styleIndex: 2));
            }

            sheetData.AppendChild(row);
            rowIndex++;
        }

        var columns = new Columns();
        for (int c = 0; c < colCount; c++)
        {
            columns.AppendChild(new Column
            {
                Min = (uint)(c + 1),
                Max = (uint)(c + 1),
                Width = Math.Clamp(colWidths[c] + 3.0, 12.0, 52.0),
                CustomWidth = true,
            });
        }

        var sheetViews = new SheetViews(
            new SheetView
            {
                WorkbookViewId = 0,
                Pane = new Pane
                {
                    VerticalSplit = 1D,
                    TopLeftCell = "A2",
                    ActivePane = PaneValues.BottomLeft,
                    State = PaneStateValues.Frozen,
                },
            });

        return new Worksheet(sheetViews, columns, sheetData);
    }

    private static Cell CreateInlineStringCell(string cellRef, string text, uint styleIndex) =>
        new()
        {
            CellReference = cellRef,
            DataType = CellValues.InlineString,
            StyleIndex = styleIndex,
            InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }),
        };

    private static double EstimateColumnWidth(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 12.0;
        }

        int maxLineLen = text.Split('\n').Max(static line => line.Sum(static ch => ch > 0x2E80 ? 2 : 1));
        return Math.Clamp(maxLineLen, 12, 48);
    }

    private static string GetColumnRef(int zeroBasedIndex)
    {
        int n = zeroBasedIndex + 1;
        string name = string.Empty;
        while (n > 0)
        {
            int mod = (n - 1) % 26;
            name = (char)('A' + mod) + name;
            n = (n - mod) / 26;
        }

        return name;
    }

    private static string SanitizeWorksheetName(string? rawName, uint index, HashSet<string> usedNames)
    {
        char[] invalid = ['\\', '/', '*', '?', ':', '[', ']'];
        string cleaned = new((rawName ?? $"Sheet {index}")
            .Where(c => !invalid.Contains(c) && !char.IsControl(c))
            .ToArray());
        cleaned = cleaned.Trim().Trim('\'');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = $"Sheet {index}";
        }

        if (cleaned.Length > 28)
        {
            cleaned = cleaned[..28];
        }

        string candidate = cleaned;
        int suffix = 2;
        while (!usedNames.Add(candidate))
        {
            string tag = $" ({suffix++})";
            int maxBase = Math.Max(1, 31 - tag.Length);
            candidate = (cleaned.Length > maxBase ? cleaned[..maxBase] : cleaned) + tag;
        }

        return candidate;
    }

    private static Stylesheet CreateStylesheet()
    {
        var fonts = new Fonts(
            new Font(new FontSize { Val = 11 }, new FontName { Val = "Yu Gothic UI" }),
            new Font(new Bold(), new FontSize { Val = 11 }, new Color { Rgb = "FF111827" }, new FontName { Val = "Yu Gothic UI" }));

        var fills = new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(
                new ForegroundColor { Rgb = "FFE8F1FC" })
            { PatternType = PatternValues.Solid }));

        var borders = new Borders(
            new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder()),
            new Border(
                new LeftBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFD4D4D8" } },
                new RightBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFD4D4D8" } },
                new TopBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFD4D4D8" } },
                new BottomBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FFD4D4D8" } },
                new DiagonalBorder()));

        var cellFormats = new CellFormats(
            new CellFormat { FontId = 0, FillId = 0, BorderId = 0 },
            // 1: Header style
            new CellFormat(
                new Alignment { Horizontal = HorizontalAlignmentValues.Left, Vertical = VerticalAlignmentValues.Center, WrapText = true })
            {
                FontId = 1,
                FillId = 2,
                BorderId = 1,
                ApplyFont = true,
                ApplyFill = true,
                ApplyBorder = true,
                ApplyAlignment = true,
            },
            // 2: Body wrapped cell
            new CellFormat(
                new Alignment { Horizontal = HorizontalAlignmentValues.Left, Vertical = VerticalAlignmentValues.Top, WrapText = true })
            {
                FontId = 0,
                FillId = 0,
                BorderId = 1,
                ApplyFont = true,
                ApplyBorder = true,
                ApplyAlignment = true,
            });

        return new Stylesheet(fonts, fills, borders, cellFormats);
    }
}
