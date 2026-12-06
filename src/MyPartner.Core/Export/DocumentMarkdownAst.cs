using System.Text.RegularExpressions;
using MyPartner.Core.Security;

namespace MyPartner.Core.Export;

/// <summary>
/// Safe structured Markdown AST shared across PDF, Word (.docx), and Excel (.xlsx) exporters.
/// </summary>
public static partial class DocumentMarkdownAst
{
    public sealed record InlineSpan(string Kind, string Text, string? Url = null);

    public abstract record MarkdownBlock;
    public sealed record HeadingBlock(int Level, IReadOnlyList<InlineSpan> Inlines) : MarkdownBlock;
    public sealed record ParagraphBlock(IReadOnlyList<InlineSpan> Inlines) : MarkdownBlock;
    public sealed record ListBlock(bool Ordered, IReadOnlyList<IReadOnlyList<InlineSpan>> Items) : MarkdownBlock;
    public sealed record CodeBlock(string Language, string Code) : MarkdownBlock;
    public sealed record QuoteBlock(IReadOnlyList<InlineSpan> Inlines) : MarkdownBlock;
    public sealed record TableBlock(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows) : MarkdownBlock;
    public sealed record HorizontalRuleBlock : MarkdownBlock;

    [GeneratedRegex(@"^#{1,6}\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^\d+\.\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex(@"^[-*]\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex BulletListRegex();

    [GeneratedRegex(@"^\|?[\s:-]+(?:\|[\s:-]+)+\|?$", RegexOptions.CultureInvariant)]
    private static partial Regex TableSeparatorRegex();

    [GeneratedRegex(@"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`|\[[^\]]+\]\([^)]+\))", RegexOptions.CultureInvariant)]
    private static partial Regex InlineTokenRegex();

    public static IReadOnlyList<MarkdownBlock> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<MarkdownBlock> blocks = [];
        int i = 0;

        while (i < lines.Length)
        {
            string line = lines[i];
            string trimmed = line.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                i++;
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                string lang = trimmed[3..].Trim();
                List<string> codeLines = [];
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }

                if (i < lines.Length)
                {
                    i++;
                }

                blocks.Add(new CodeBlock(lang, string.Join("\n", codeLines)));
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                blocks.Add(new HorizontalRuleBlock());
                i++;
                continue;
            }

            Match headingMatch = HeadingRegex().Match(trimmed);
            if (headingMatch.Success)
            {
                int level = 0;
                while (level < trimmed.Length && trimmed[level] == '#')
                {
                    level++;
                }

                blocks.Add(new HeadingBlock(Math.Clamp(level, 1, 6), ParseInlines(headingMatch.Groups[1].Value.Trim())));
                i++;
                continue;
            }

            // Pipe Table check
            if (trimmed.Contains('|', StringComparison.Ordinal) &&
                i + 1 < lines.Length &&
                TableSeparatorRegex().IsMatch(lines[i + 1].Trim()))
            {
                IReadOnlyList<string> headers = SplitTableRow(trimmed);
                i += 2;
                List<IReadOnlyList<string>> rows = [];
                while (i < lines.Length && lines[i].Trim().Contains('|', StringComparison.Ordinal))
                {
                    string rowText = lines[i].Trim();
                    if (string.IsNullOrEmpty(rowText))
                    {
                        break;
                    }

                    rows.Add(NormalizeRowWidth(SplitTableRow(rowText), headers.Count));
                    i++;
                }

                blocks.Add(new TableBlock(headers, rows));
                continue;
            }

            if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                List<string> quoteLines = [];
                while (i < lines.Length && lines[i].Trim().StartsWith("> ", StringComparison.Ordinal))
                {
                    quoteLines.Add(lines[i].Trim()[2..]);
                    i++;
                }

                blocks.Add(new QuoteBlock(ParseInlines(string.Join(" ", quoteLines))));
                continue;
            }

            if (BulletListRegex().IsMatch(trimmed))
            {
                List<IReadOnlyList<InlineSpan>> items = [];
                while (i < lines.Length)
                {
                    Match m = BulletListRegex().Match(lines[i].Trim());
                    if (!m.Success)
                    {
                        break;
                    }

                    items.Add(ParseInlines(m.Groups[1].Value.Trim()));
                    i++;
                }

                blocks.Add(new ListBlock(Ordered: false, items));
                continue;
            }

            if (OrderedListRegex().IsMatch(trimmed))
            {
                List<IReadOnlyList<InlineSpan>> items = [];
                while (i < lines.Length)
                {
                    Match m = OrderedListRegex().Match(lines[i].Trim());
                    if (!m.Success)
                    {
                        break;
                    }

                    items.Add(ParseInlines(m.Groups[1].Value.Trim()));
                    i++;
                }

                blocks.Add(new ListBlock(Ordered: true, items));
                continue;
            }

            List<string> paraLines = [];
            while (i < lines.Length)
            {
                string next = lines[i].Trim();
                if (string.IsNullOrEmpty(next) ||
                    next.StartsWith("```", StringComparison.Ordinal) ||
                    HeadingRegex().IsMatch(next) ||
                    BulletListRegex().IsMatch(next) ||
                    OrderedListRegex().IsMatch(next) ||
                    next.StartsWith("> ", StringComparison.Ordinal) ||
                    next is "---" or "***" or "___")
                {
                    break;
                }

                if (next.Contains('|', StringComparison.Ordinal) &&
                    i + 1 < lines.Length &&
                    TableSeparatorRegex().IsMatch(lines[i + 1].Trim()))
                {
                    break;
                }

                paraLines.Add(next);
                i++;
            }

            blocks.Add(new ParagraphBlock(ParseInlines(string.Join(" ", paraLines))));
        }

        return blocks;
    }

    public static IReadOnlyList<InlineSpan> ParseInlines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        List<InlineSpan> spans = [];
        int cursor = 0;

        foreach (Match match in InlineTokenRegex().Matches(text))
        {
            if (match.Index > cursor)
            {
                spans.Add(new InlineSpan("text", text[cursor..match.Index]));
            }

            string token = match.Value;
            if (token.StartsWith("**", StringComparison.Ordinal) && token.EndsWith("**", StringComparison.Ordinal) && token.Length > 4)
            {
                spans.Add(new InlineSpan("bold", token[2..^2]));
            }
            else if (token.StartsWith('*') && token.EndsWith('*') && token.Length > 2)
            {
                spans.Add(new InlineSpan("italic", token[1..^1]));
            }
            else if (token.StartsWith('`') && token.EndsWith('`') && token.Length > 2)
            {
                spans.Add(new InlineSpan("code", token[1..^1]));
            }
            else if (token.StartsWith('['))
            {
                int closeBracket = token.IndexOf("](", StringComparison.Ordinal);
                if (closeBracket > 1 && token.EndsWith(')'))
                {
                    string label = token[1..closeBracket];
                    string url = token[(closeBracket + 2)..^1].Trim();
                    if (BridgeSecurityGuard.IsAllowedExternalLink(url))
                    {
                        spans.Add(new InlineSpan("link", label, url));
                    }
                    else
                    {
                        spans.Add(new InlineSpan("text", label));
                    }
                }
                else
                {
                    spans.Add(new InlineSpan("text", token));
                }
            }

            cursor = match.Index + match.Length;
        }

        if (cursor < text.Length)
        {
            spans.Add(new InlineSpan("text", text[cursor..]));
        }

        return spans;
    }

    public static string FlattenInlinesToPlainText(IReadOnlyList<InlineSpan> spans) =>
        string.Concat(spans.Select(static s => s.Text));

    private static List<string> SplitTableRow(string rowLine)
    {
        string trimmed = rowLine.Trim().Trim('|');
        string[] parts = trimmed.Split('|');
        return parts.Select(static p => p.Trim()).ToList();
    }

    private static IReadOnlyList<string> NormalizeRowWidth(List<string> row, int headerCount)
    {
        if (row.Count == headerCount)
        {
            return row;
        }

        List<string> normalized = new(headerCount);
        for (int c = 0; c < headerCount; c++)
        {
            normalized.Add(c < row.Count ? row[c] : string.Empty);
        }

        return normalized;
    }
}
