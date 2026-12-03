using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyPartner.Core.Media;

/// <summary>
/// A single parsed lyric line with start timestamp in seconds.
/// </summary>
public sealed record LrcLine(double TimeSec, string Text);

/// <summary>
/// Result of parsing LRC or plain lyrics.
/// </summary>
public sealed record ParsedLyrics(bool IsSynced, IReadOnlyList<LrcLine> Lines);

/// <summary>
/// Bounded, zero-allocation-friendly parser for LRC synced lyrics and plain-text lyrics.
/// </summary>
public static partial class LrcParser
{
    public const int MaxInputChars = 262_144;
    public const int MaxLines = 500;
    private const double SyncLeadToleranceSec = 0.15;

    [GeneratedRegex(@"[\[\uFF3B]\s*(\d{1,3})\s*[:\uFF1A]\s*(\d{2})(?:[.:．](\d{1,3}))?\s*[\]\uFF3D]", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampTagRegex();

    [GeneratedRegex(@"<\s*\d{1,3}\s*[:\uFF1A]\s*\d{2}(?:[.:．]\d{1,3})?\s*>", RegexOptions.CultureInvariant)]
    private static partial Regex InlineWordTimestampRegex();

    [GeneratedRegex(@"^[\[\uFF3B][a-zA-Z]+[:\uFF1A].*[\]\uFF3D]$", RegexOptions.CultureInvariant)]
    private static partial Regex MetadataTagRegex();

    /// <summary>
    /// Parses LRC formatted synced lyrics first, falling back to plain-text lines when no timestamps exist.
    /// </summary>
    public static ParsedLyrics Parse(string? syncedLrc, string? plainLyrics = null)
    {
        List<LrcLine> syncedLines = ParseSynced(syncedLrc);
        if (syncedLines.Count > 0)
        {
            return new ParsedLyrics(true, syncedLines);
        }

        List<LrcLine> plain = ParsePlain(plainLyrics);
        if (plain.Count > 0)
        {
            return new ParsedLyrics(false, plain);
        }

        // If syncedLrc had non-timestamped lines only, treat them as plain lyrics fallback.
        List<LrcLine> untaggedFromSynced = ParsePlain(syncedLrc);
        return new ParsedLyrics(false, untaggedFromSynced);
    }

    /// <summary>
    /// Finds the active synced lyric line index for <paramref name="positionSec"/>,
    /// returning <c>-1</c> during intro gaps before the first timestamped line or when empty.
    /// </summary>
    public static int FindActiveLineIndex(IReadOnlyList<LrcLine>? lines, double positionSec)
    {
        if (lines is null || lines.Count == 0 || !double.IsFinite(positionSec) || positionSec < 0)
        {
            return -1;
        }

        double effectivePos = positionSec + SyncLeadToleranceSec;
        if (effectivePos < lines[0].TimeSec)
        {
            return -1;
        }

        int low = 0;
        int high = lines.Count - 1;
        int best = -1;

        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            if (lines[mid].TimeSec <= effectivePos)
            {
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return best;
    }

    private static List<LrcLine> ParseSynced(string? raw)
    {
        var result = new List<LrcLine>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        string bounded = raw.Length > MaxInputChars ? raw[..MaxInputChars] : raw;
        string[] rawLines = bounded.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        Regex regex = TimestampTagRegex();

        foreach (string rawLine in rawLines)
        {
            if (result.Count >= MaxLines)
            {
                break;
            }

            string trimmedLine = rawLine.Trim();
            if (trimmedLine.Length == 0)
            {
                continue;
            }

            MatchCollection matches = regex.Matches(trimmedLine);
            if (matches.Count == 0)
            {
                continue;
            }

            string withoutTimestamps = regex.Replace(trimmedLine, string.Empty);
            string withoutInline = InlineWordTimestampRegex().Replace(withoutTimestamps, string.Empty);
            string cleanText = SanitizeLineText(withoutInline);
            if (cleanText.Length == 0)
            {
                continue;
            }

            foreach (Match match in matches)
            {
                if (result.Count >= MaxLines)
                {
                    break;
                }

                if (TryParseTimestampSeconds(match, out double timeSec))
                {
                    result.Add(new LrcLine(Math.Round(timeSec, 3), cleanText));
                }
            }
        }

        if (result.Count > 1)
        {
            result.Sort((a, b) => a.TimeSec.CompareTo(b.TimeSec));
        }

        return result;
    }

    private static List<LrcLine> ParsePlain(string? raw)
    {
        var result = new List<LrcLine>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        string bounded = raw.Length > MaxInputChars ? raw[..MaxInputChars] : raw;
        string[] rawLines = bounded.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        Regex timestampRegex = TimestampTagRegex();
        Regex metaRegex = MetadataTagRegex();

        foreach (string rawLine in rawLines)
        {
            if (result.Count >= MaxLines)
            {
                break;
            }

            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || metaRegex.IsMatch(trimmed))
            {
                continue;
            }

            string withoutTags = InlineWordTimestampRegex().Replace(timestampRegex.Replace(trimmed, string.Empty), string.Empty);
            string cleaned = SanitizeLineText(withoutTags);
            if (cleaned.Length > 0)
            {
                result.Add(new LrcLine(0.0, cleaned));
            }
        }

        return result;
    }

    private static bool TryParseTimestampSeconds(Match match, out double seconds)
    {
        seconds = 0;
        if (!int.TryParse(match.Groups[1].ValueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes) ||
            !int.TryParse(match.Groups[2].ValueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int secs) ||
            secs >= 60)
        {
            return false;
        }

        double fraction = 0;
        if (match.Groups[3].Success)
        {
            ReadOnlySpan<char> fracSpan = match.Groups[3].ValueSpan;
            if (!int.TryParse(fracSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fracVal))
            {
                return false;
            }

            fraction = fracSpan.Length switch
            {
                1 => fracVal / 10.0,
                2 => fracVal / 100.0,
                3 => fracVal / 1000.0,
                _ => 0,
            };
        }

        seconds = (minutes * 60.0) + secs + fraction;
        return double.IsFinite(seconds) && seconds >= 0;
    }

    private static string SanitizeLineText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (!char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim().Normalize(NormalizationForm.FormC);
    }
}
