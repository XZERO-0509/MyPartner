using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyPartner.Core.Calendar;

/// <summary>
/// Sanitized candidate event extracted offline from scanned PDF/photo OCR text.
/// </summary>
public sealed record ScannedScheduleCandidate(
    string Title,
    string Notes,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string Recurrence);

/// <summary>
/// Result of offline document OCR scanning and schedule parsing.
/// </summary>
public sealed record ScheduleScanResult(
    bool Cancelled,
    string? FileName,
    IReadOnlyList<ScannedScheduleCandidate> Events,
    IReadOnlyList<string> Warnings,
    bool Truncated);

/// <summary>
/// Sanitizes untrusted OCR text (stripping markup, dangerous URI schemes, control chars,
/// and bidi spoofing overrides) and deterministically extracts schedule candidates.
/// </summary>
public static partial class ScheduleTextExtractor
{
    public const int MaxInputChars = 65_536;
    public const int MaxEvents = 50;
    public const int MaxTitleChars = 160;
    public const int MaxNotesChars = 400;

    [GeneratedRegex(@"<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"(?:javascript|vbscript|data|file)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DangerousSchemeRegex();

    [GeneratedRegex(@"\b(\d{4})-(\d{1,2})-(\d{1,2})\b", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDateRegex();

    [GeneratedRegex(@"\b(\d{1,2})[/-](\d{1,2})[/-](\d{2,4})\b", RegexOptions.CultureInvariant)]
    private static partial Regex SlashDateRegex();

    [GeneratedRegex(@"\b(\d{1,2})\s+(januari|jan|februari|feb|maret|mar|april|apr|mei|may|juni|jun|juli|jul|agustus|agu|agt|aug|september|sep|sept|oktober|okt|oct|november|nov|desember|des|dec)(?:\s+(\d{4}))?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthNameDateRegex();

    [GeneratedRegex(@"\b(senin|selasa|rabu|kamis|jumat|jum'at|sabtu|minggu|ahad|monday|mon|tuesday|tue|wednesday|wed|thursday|thu|friday|fri|saturday|sat|sunday|sun)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WeekdayRegex();

    [GeneratedRegex(@"\b(\d{1,2})[:.](\d{2})(?:\s*(am|pm))?(?:\s*(?:-|–|—|to|s/d|sd)\s*(\d{1,2})[:.](\d{2})(?:\s*(am|pm))?)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimeRangeRegex();

    private static readonly Dictionary<string, int> MonthMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jan"] = 1, ["januari"] = 1,
        ["feb"] = 2, ["februari"] = 2,
        ["mar"] = 3, ["maret"] = 3,
        ["apr"] = 4, ["april"] = 4,
        ["mei"] = 5, ["may"] = 5,
        ["jun"] = 6, ["juni"] = 6,
        ["jul"] = 7, ["juli"] = 7,
        ["agu"] = 8, ["agt"] = 8, ["aug"] = 8, ["agustus"] = 8,
        ["sep"] = 9, ["sept"] = 9, ["september"] = 9,
        ["okt"] = 10, ["oct"] = 10, ["oktober"] = 10,
        ["nov"] = 11, ["november"] = 11,
        ["des"] = 12, ["dec"] = 12, ["desember"] = 12,
    };

    private static readonly Dictionary<string, DayOfWeek> WeekdayMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["senin"] = DayOfWeek.Monday, ["monday"] = DayOfWeek.Monday, ["mon"] = DayOfWeek.Monday,
        ["selasa"] = DayOfWeek.Tuesday, ["tuesday"] = DayOfWeek.Tuesday, ["tue"] = DayOfWeek.Tuesday,
        ["rabu"] = DayOfWeek.Wednesday, ["wednesday"] = DayOfWeek.Wednesday, ["wed"] = DayOfWeek.Wednesday,
        ["kamis"] = DayOfWeek.Thursday, ["thursday"] = DayOfWeek.Thursday, ["thu"] = DayOfWeek.Thursday,
        ["jumat"] = DayOfWeek.Friday, ["jum'at"] = DayOfWeek.Friday, ["friday"] = DayOfWeek.Friday, ["fri"] = DayOfWeek.Friday,
        ["sabtu"] = DayOfWeek.Saturday, ["saturday"] = DayOfWeek.Saturday, ["sat"] = DayOfWeek.Saturday,
        ["minggu"] = DayOfWeek.Sunday, ["ahad"] = DayOfWeek.Sunday, ["sunday"] = DayOfWeek.Sunday, ["sun"] = DayOfWeek.Sunday,
    };

    /// <summary>
    /// Strips dangerous markup, control characters, bidi overrides, and unsafe URI schemes from OCR text.
    /// </summary>
    public static string SanitizeUntrustedText(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        string bounded = rawText.Length > MaxInputChars ? rawText[..MaxInputChars] : rawText;
        string noTags = HtmlTagRegex().Replace(bounded, " ");
        string noSchemes = DangerousSchemeRegex().Replace(noTags, string.Empty);

        var sb = new StringBuilder(noSchemes.Length);
        foreach (char ch in noSchemes)
        {
            if (IsInvisibleOrBidiSpoof(ch))
            {
                continue;
            }

            if (ch is '\r' or '\n')
            {
                sb.Append('\n');
                continue;
            }

            if (char.IsControl(ch))
            {
                sb.Append(' ');
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    public static ScheduleScanResult Extract(
        string? rawOcrText,
        DateTimeOffset referenceLocalTime,
        string? fileName = null)
    {
        string sanitized = SanitizeUntrustedText(rawOcrText);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return new ScheduleScanResult(
                Cancelled: false,
                FileName: fileName,
                Events: [],
                Warnings: ["No readable text could be extracted from the document."],
                Truncated: false);
        }

        var events = new List<ScannedScheduleCandidate>();
        var warnings = new List<string>();
        bool truncated = false;

        DateTime currentContextDate = referenceLocalTime.Date;
        string currentContextRecurrence = "none";

        string[] lines = sanitized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string rawLine in lines)
        {
            if (events.Count >= MaxEvents)
            {
                truncated = true;
                break;
            }

            string line = Regex.Replace(rawLine, @"\s+", " ").Trim();
            if (line.Length < 3)
            {
                continue;
            }

            DateTime lineDate = currentContextDate;
            string lineRecurrence = currentContextRecurrence;
            string remaining = line;

            if (TryExtractExplicitDate(remaining, referenceLocalTime.Year, out DateTime parsedDate, out string afterDate))
            {
                lineDate = parsedDate;
                lineRecurrence = "none";
                currentContextDate = parsedDate;
                currentContextRecurrence = "none";
                remaining = afterDate;
            }
            else if (TryExtractWeekday(remaining, referenceLocalTime.Date, out DateTime nextWeekdayDate, out string afterWeekday))
            {
                lineDate = nextWeekdayDate;
                lineRecurrence = "weekly";
                currentContextDate = nextWeekdayDate;
                currentContextRecurrence = "weekly";
                remaining = afterWeekday;
            }

            if (!TryExtractTimeRange(remaining, out TimeSpan startTod, out TimeSpan endTod, out string afterTime))
            {
                continue;
            }

            string cleanTitle = CleanEventTitle(afterTime);
            if (string.IsNullOrWhiteSpace(cleanTitle))
            {
                cleanTitle = "Scheduled Event";
            }

            TimeSpan offset = referenceLocalTime.Offset;
            var startAt = new DateTimeOffset(lineDate.Year, lineDate.Month, lineDate.Day, startTod.Hours, startTod.Minutes, 0, offset);
            var endAt = new DateTimeOffset(lineDate.Year, lineDate.Month, lineDate.Day, endTod.Hours, endTod.Minutes, 0, offset);
            if (endAt <= startAt)
            {
                endAt = startAt.AddMinutes(60);
            }

            string cleanNotes = line.Length > MaxNotesChars ? line[..MaxNotesChars] : line;
            events.Add(new ScannedScheduleCandidate(cleanTitle, cleanNotes, startAt, endAt, lineRecurrence));
        }

        if (events.Count == 0)
        {
            warnings.Add("No date/time schedule patterns were recognized in the scanned document.");
        }

        return new ScheduleScanResult(
            Cancelled: false,
            FileName: fileName,
            Events: events,
            Warnings: warnings,
            Truncated: truncated);
    }

    private static bool TryExtractExplicitDate(string line, int defaultYear, out DateTime date, out string remaining)
    {
        Match iso = IsoDateRegex().Match(line);
        if (iso.Success &&
            int.TryParse(iso.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) &&
            int.TryParse(iso.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
            int.TryParse(iso.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) &&
            TryBuildDate(y, m, d, out date))
        {
            remaining = line.Remove(iso.Index, iso.Length);
            return true;
        }

        Match monthMatch = MonthNameDateRegex().Match(line);
        if (monthMatch.Success &&
            int.TryParse(monthMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int md) &&
            MonthMap.TryGetValue(monthMatch.Groups[2].Value, out int mm))
        {
            int my = defaultYear;
            if (monthMatch.Groups[3].Success &&
                int.TryParse(monthMatch.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedYear))
            {
                my = parsedYear;
            }

            if (TryBuildDate(my, mm, md, out date))
            {
                remaining = line.Remove(monthMatch.Index, monthMatch.Length);
                return true;
            }
        }

        Match slash = SlashDateRegex().Match(line);
        if (slash.Success &&
            int.TryParse(slash.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p1) &&
            int.TryParse(slash.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p2) &&
            int.TryParse(slash.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p3))
        {
            int fullYear = p3 < 100 ? 2000 + p3 : p3;
            // Support DD/MM/YYYY (Indonesian/international default) and fall back to MM/DD/YYYY if p2 > 12.
            if ((p2 <= 12 && TryBuildDate(fullYear, p2, p1, out date)) ||
                (p1 <= 12 && TryBuildDate(fullYear, p1, p2, out date)))
            {
                remaining = line.Remove(slash.Index, slash.Length);
                return true;
            }
        }

        date = default;
        remaining = line;
        return false;
    }

    private static bool TryExtractWeekday(string line, DateTime today, out DateTime nextDate, out string remaining)
    {
        Match match = WeekdayRegex().Match(line);
        if (match.Success && WeekdayMap.TryGetValue(match.Value, out DayOfWeek dow))
        {
            int delta = ((int)dow - (int)today.DayOfWeek + 7) % 7;
            nextDate = today.AddDays(delta);
            remaining = line.Remove(match.Index, match.Length);
            return true;
        }

        nextDate = default;
        remaining = line;
        return false;
    }

    private static bool TryExtractTimeRange(
        string line,
        out TimeSpan start,
        out TimeSpan end,
        out string remaining)
    {
        Match match = TimeRangeRegex().Match(line);
        if (!match.Success)
        {
            start = default;
            end = default;
            remaining = line;
            return false;
        }

        if (!TryParseClock(
                match.Groups[1].Value,
                match.Groups[2].Value,
                match.Groups[3].Success ? match.Groups[3].Value : null,
                out start))
        {
            start = default;
            end = default;
            remaining = line;
            return false;
        }

        if (match.Groups[4].Success &&
            TryParseClock(
                match.Groups[4].Value,
                match.Groups[5].Value,
                match.Groups[6].Success ? match.Groups[6].Value : null,
                out TimeSpan parsedEnd))
        {
            end = parsedEnd;
        }
        else
        {
            end = start.Add(TimeSpan.FromMinutes(60));
            if (end.Days > 0)
            {
                end = new TimeSpan(23, 59, 0);
            }
        }

        remaining = line.Remove(match.Index, match.Length);
        return true;
    }

    private static bool TryParseClock(string hourStr, string minStr, string? amPm, out TimeSpan result)
    {
        result = default;
        if (!int.TryParse(hourStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(minStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minute) ||
            minute is < 0 or > 59)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(amPm))
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }

            if (string.Equals(amPm, "pm", StringComparison.OrdinalIgnoreCase) && hour < 12)
            {
                hour += 12;
            }
            else if (string.Equals(amPm, "am", StringComparison.OrdinalIgnoreCase) && hour == 12)
            {
                hour = 0;
            }
        }
        else if (hour is < 0 or > 23)
        {
            return false;
        }

        result = new TimeSpan(hour, minute, 0);
        return true;
    }

    private static bool TryBuildDate(int year, int month, int day, out DateTime date)
    {
        date = default;
        if (year is < 2000 or > 2100 || month is < 1 or > 12 || day is < 1 or > 31)
        {
            return false;
        }

        if (day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateTime(year, month, day);
        return true;
    }

    private static string CleanEventTitle(string raw)
    {
        string trimmed = raw.Trim(' ', '-', '–', '—', ':', '|', ',', ';', '.', '/');
        trimmed = Regex.Replace(trimmed, @"\s+", " ").Trim();
        return trimmed.Length > MaxTitleChars ? trimmed[..MaxTitleChars] : trimmed;
    }

    private static bool IsInvisibleOrBidiSpoof(char ch) =>
        ch is '\uFEFF' or (>= '\u200B' and <= '\u200F') or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
}
