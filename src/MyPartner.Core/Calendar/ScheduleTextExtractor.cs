using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyPartner.Core.Calendar;

/// <summary>
/// Single OCR text line with bounding box in page pixel coordinates.
/// </summary>
public sealed record OcrLayoutLine(
    string Text,
    double Left,
    double Top,
    double Width,
    double Height)
{
    public double Right => Left + Math.Max(0, Width);
    public double Bottom => Top + Math.Max(0, Height);
    public double CenterX => Left + (Math.Max(0, Width) / 2.0);
    public double CenterY => Top + (Math.Max(0, Height) / 2.0);
}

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
/// and bidi spoofing overrides) and deterministically extracts schedule candidates from both
/// flat text lines and 2D weekly timetable grids (English, Indonesian, and Japanese).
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

    [GeneratedRegex(@"\b(\d{4})[/.-](\d{1,2})[/.-](\d{1,2})\b", RegexOptions.CultureInvariant)]
    private static partial Regex YearFirstDateRegex();

    [GeneratedRegex(@"(\d{4})年(\d{1,2})月(\d{1,2})日", RegexOptions.CultureInvariant)]
    private static partial Regex JapaneseDateRegex();

    [GeneratedRegex(@"\b(\d{1,2})[/-](\d{1,2})[/-](\d{2,4})\b", RegexOptions.CultureInvariant)]
    private static partial Regex SlashDateRegex();

    [GeneratedRegex(@"\b(\d{1,2})\s+(januari|jan|februari|feb|maret|mar|april|apr|mei|may|juni|jun|juli|jul|agustus|agu|agt|aug|september|sep|sept|oktober|okt|oct|november|nov|desember|des|dec)(?:\s+(\d{4}))?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthNameDateRegex();

    [GeneratedRegex(@"(?:\b(?:senin|selasa|rabu|kamis|jumat|jum'at|sabtu|minggu|ahad|monday|mon|tuesday|tue|wednesday|wed|thursday|thu|friday|fri|saturday|sat|sunday|sun)\b|月曜日?|火曜日?|水曜日?|木曜日?|金曜日?|土曜日?|日曜日?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WeekdayRegex();

    [GeneratedRegex(@"\b(\d{1,2})[:.](\d{2})(?:\s*(am|pm))?(?:\s*(?:-|–|—|~|～|〜|to|s/d|sd)\s*(\d{1,2})[:.](\d{2})(?:\s*(am|pm))?)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimeRangeRegex();

    [GeneratedRegex(@"\b(\d(?:\s?\d)?)\s*:\s*(\d(?:\s?\d)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SpacedClockRegex();

    [GeneratedRegex(@"\b(\d{2,4})\s*/\s*(\d{1,2})\s*/\s*(\d{1,4})\b", RegexOptions.CultureInvariant)]
    private static partial Regex SpacedSlashDateRegex();

    [GeneratedRegex(@"(\d{4})\s*年\s*(\d{1,2})\s*月\s*(\d{1,2})\s*日", RegexOptions.CultureInvariant)]
    private static partial Regex SpacedJapaneseDateRegex();

    [GeneratedRegex(@"(?<=[\u3000-\u303F\u3040-\u30FF\u4E00-\u9FFF])[ \t]+(?=[\u3000-\u303F\u3040-\u30FF\u4E00-\u9FFF])", RegexOptions.CultureInvariant)]
    private static partial Regex CjkInnerSpacesRegex();

    [GeneratedRegex(@"(?<=[\u3000-\u303F\u3040-\u30FF\u4E00-\u9FFF])[ \t]+(?=[A-Za-z0-9(\[【])|[ \t]+(?=\([\u3000-\u303F\u3040-\u30FF\u4E00-\u9FFF])", RegexOptions.CultureInvariant)]
    private static partial Regex CjkBeforeAsciiRegex();

    [GeneratedRegex(@"(?<=[A-Za-z0-9)\]】])[ \t]+(?=[\u3000-\u303F\u3040-\u30FF\u4E00-\u9FFF])", RegexOptions.CultureInvariant)]
    private static partial Regex AsciiBeforeCjkRegex();

    [GeneratedRegex(@"\b([A-Za-z](?:[ \t]+[A-Za-z]){2,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex SpacedLatinLettersRegex();

    [GeneratedRegex(@"\(\s+", RegexOptions.CultureInvariant)]
    private static partial Regex OpenParenSpaceRegex();

    [GeneratedRegex(@"\s+\)", RegexOptions.CultureInvariant)]
    private static partial Regex CloseParenSpaceRegex();

    [GeneratedRegex(@"^(?:第?\s*[1-9]\s*(?:時限|限|コマ)|Period\s*\d+|Jam\s*ke[-\s]*\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PeriodLabelRegex();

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
        ["senin"] = DayOfWeek.Monday, ["monday"] = DayOfWeek.Monday, ["mon"] = DayOfWeek.Monday, ["月曜日"] = DayOfWeek.Monday, ["月曜"] = DayOfWeek.Monday,
        ["selasa"] = DayOfWeek.Tuesday, ["tuesday"] = DayOfWeek.Tuesday, ["tue"] = DayOfWeek.Tuesday, ["火曜日"] = DayOfWeek.Tuesday, ["火曜"] = DayOfWeek.Tuesday,
        ["rabu"] = DayOfWeek.Wednesday, ["wednesday"] = DayOfWeek.Wednesday, ["wed"] = DayOfWeek.Wednesday, ["水曜日"] = DayOfWeek.Wednesday, ["水曜"] = DayOfWeek.Wednesday,
        ["kamis"] = DayOfWeek.Thursday, ["thursday"] = DayOfWeek.Thursday, ["thu"] = DayOfWeek.Thursday, ["木曜日"] = DayOfWeek.Thursday, ["木曜"] = DayOfWeek.Thursday,
        ["jumat"] = DayOfWeek.Friday, ["jum'at"] = DayOfWeek.Friday, ["friday"] = DayOfWeek.Friday, ["fri"] = DayOfWeek.Friday, ["金曜日"] = DayOfWeek.Friday, ["金曜"] = DayOfWeek.Friday,
        ["sabtu"] = DayOfWeek.Saturday, ["saturday"] = DayOfWeek.Saturday, ["sat"] = DayOfWeek.Saturday, ["土曜日"] = DayOfWeek.Saturday, ["土曜"] = DayOfWeek.Saturday,
        ["minggu"] = DayOfWeek.Sunday, ["ahad"] = DayOfWeek.Sunday, ["sunday"] = DayOfWeek.Sunday, ["sun"] = DayOfWeek.Sunday, ["日曜日"] = DayOfWeek.Sunday, ["日曜"] = DayOfWeek.Sunday,
    };

    private static readonly Dictionary<string, DayOfWeek> ShortHeaderWeekdayMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["月"] = DayOfWeek.Monday,
        ["火"] = DayOfWeek.Tuesday,
        ["水"] = DayOfWeek.Wednesday,
        ["木"] = DayOfWeek.Thursday,
        ["金"] = DayOfWeek.Friday,
        ["土"] = DayOfWeek.Saturday,
        ["日"] = DayOfWeek.Sunday,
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
        string normalized = bounded.Normalize(NormalizationForm.FormKC);
        string stripped = StripTagsAndDangerousSchemes(normalized, maxPasses: 4);

        var sb = new StringBuilder(stripped.Length);
        foreach (char ch in stripped)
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

    internal static string NormalizeOcrTextForParsing(string sanitized)
    {
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return string.Empty;
        }

        string text = sanitized.Normalize(NormalizationForm.FormKC);
        text = SpacedClockRegex().Replace(
            text,
            static m => $"{m.Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal)}:{m.Groups[2].Value.Replace(" ", string.Empty, StringComparison.Ordinal)}");
        text = SpacedSlashDateRegex().Replace(text, "$1/$2/$3");
        text = SpacedJapaneseDateRegex().Replace(text, "$1年$2月$3日");
        text = SpacedLatinLettersRegex().Replace(
            text,
            static m => m.Value.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\t", string.Empty, StringComparison.Ordinal));
        text = CjkInnerSpacesRegex().Replace(text, string.Empty);
        text = OpenParenSpaceRegex().Replace(text, "(");
        text = CloseParenSpaceRegex().Replace(text, ")");
        text = CjkBeforeAsciiRegex().Replace(text, string.Empty);
        text = AsciiBeforeCjkRegex().Replace(text, string.Empty);
        return StripTagsAndDangerousSchemes(text, maxPasses: 2);
    }

    private static string StripTagsAndDangerousSchemes(string input, int maxPasses)
    {
        string current = input;
        for (int pass = 0; pass < maxPasses; pass++)
        {
            string next = HtmlTagRegex().Replace(current, " ");
            next = DangerousSchemeRegex().Replace(next, string.Empty);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                break;
            }

            current = next;
        }

        return current;
    }

    public static ScheduleScanResult ExtractFromLayout(
        IReadOnlyList<OcrLayoutLine>? layoutLines,
        DateTimeOffset referenceLocalTime,
        string? fileName = null)
    {
        if (layoutLines is null || layoutLines.Count == 0)
        {
            return new ScheduleScanResult(
                Cancelled: false,
                FileName: fileName,
                Events: [],
                Warnings: ["No readable text could be extracted from the document."],
                Truncated: false);
        }

        var normalizedLines = new List<OcrLayoutLine>(layoutLines.Count);
        var joinedText = new StringBuilder();
        foreach (OcrLayoutLine rawLine in layoutLines)
        {
            string clean = SanitizeUntrustedText(rawLine.Text);
            string normalized = Regex.Replace(NormalizeOcrTextForParsing(clean), @"\s+", " ").Trim();
            if (string.IsNullOrWhiteSpace(normalized))
            {
                continue;
            }

            normalizedLines.Add(rawLine with { Text = normalized });
            joinedText.AppendLine(normalized);
        }

        if (normalizedLines.Count == 0)
        {
            return new ScheduleScanResult(
                Cancelled: false,
                FileName: fileName,
                Events: [],
                Warnings: ["No readable text could be extracted from the document."],
                Truncated: false);
        }

        if (TryExtractTimetableGrid(normalizedLines, referenceLocalTime, fileName, out ScheduleScanResult gridResult) &&
            gridResult.Events.Count > 0)
        {
            return gridResult;
        }

        return Extract(joinedText.ToString(), referenceLocalTime, fileName);
    }

    public static ScheduleScanResult Extract(
        string? rawOcrText,
        DateTimeOffset referenceLocalTime,
        string? fileName = null)
    {
        string sanitized = NormalizeOcrTextForParsing(SanitizeUntrustedText(rawOcrText));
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
        Match jp = JapaneseDateRegex().Match(line);
        if (jp.Success &&
            int.TryParse(jp.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int jy) &&
            int.TryParse(jp.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int jm) &&
            int.TryParse(jp.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int jd) &&
            TryBuildDate(jy, jm, jd, out date))
        {
            remaining = line.Remove(jp.Index, jp.Length);
            return true;
        }

        Match yearFirst = YearFirstDateRegex().Match(line);
        if (yearFirst.Success &&
            int.TryParse(yearFirst.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) &&
            int.TryParse(yearFirst.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) &&
            int.TryParse(yearFirst.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) &&
            TryBuildDate(y, m, d, out date))
        {
            remaining = line.Remove(yearFirst.Index, yearFirst.Length);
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

    private static bool TryExtractTimetableGrid(
        IReadOnlyList<OcrLayoutLine> lines,
        DateTimeOffset referenceLocalTime,
        string? fileName,
        out ScheduleScanResult result)
    {
        result = default!;
        var headerCandidates = new List<(OcrLayoutLine Line, DayOfWeek Day)>();
        foreach (OcrLayoutLine line in lines)
        {
            if (TryParseHeaderWeekday(line.Text, out DayOfWeek day))
            {
                headerCandidates.Add((line, day));
            }
        }

        if (headerCandidates.Count < 3)
        {
            return false;
        }

        List<(OcrLayoutLine Line, DayOfWeek Day)>? headerCluster = SelectWeekdayHeaderCluster(headerCandidates);
        if (headerCluster is null || headerCluster.Count < 3)
        {
            return false;
        }

        headerCluster.Sort(static (a, b) => a.Line.CenterX.CompareTo(b.Line.CenterX));
        double headerBottomY = headerCluster.Max(static h => h.Line.Bottom);

        double sumColGaps = 0;
        for (int i = 1; i < headerCluster.Count; i++)
        {
            sumColGaps += headerCluster[i].Line.CenterX - headerCluster[i - 1].Line.CenterX;
        }

        double avgColWidth = sumColGaps / (headerCluster.Count - 1);
        if (avgColWidth <= 20)
        {
            return false;
        }

        double firstColLeft = headerCluster[0].Line.CenterX - (avgColWidth * 0.5);
        double lastColRight = headerCluster[^1].Line.CenterX + (avgColWidth * 0.5);

        var colBounds = new List<(DayOfWeek Day, double Left, double Right)>(headerCluster.Count);
        for (int i = 0; i < headerCluster.Count; i++)
        {
            double left = i == 0
                ? firstColLeft
                : (headerCluster[i - 1].Line.CenterX + headerCluster[i].Line.CenterX) / 2.0;
            double right = i == headerCluster.Count - 1
                ? lastColRight
                : (headerCluster[i].Line.CenterX + headerCluster[i + 1].Line.CenterX) / 2.0;
            colBounds.Add((headerCluster[i].Day, left, right));
        }

        double leftTimeCutoffX = firstColLeft + (avgColWidth * 0.15);
        double rightTimeCutoffX = lastColRight - (avgColWidth * 0.15);

        var leftTimeRows = new List<(OcrLayoutLine Line, TimeSpan Start, TimeSpan End)>();
        var rightTimeRows = new List<(OcrLayoutLine Line, TimeSpan Start, TimeSpan End)>();
        foreach (OcrLayoutLine line in lines)
        {
            if (line.CenterY <= headerBottomY)
            {
                continue;
            }

            if (!TryExtractTimeRange(line.Text, out TimeSpan start, out TimeSpan end, out _))
            {
                continue;
            }

            if (line.CenterX < leftTimeCutoffX)
            {
                leftTimeRows.Add((line, start, end));
            }
            else if (line.CenterX > rightTimeCutoffX)
            {
                rightTimeRows.Add((line, start, end));
            }
        }

        bool useLeftTimeColumn = leftTimeRows.Count > 0 || rightTimeRows.Count == 0;
        List<(OcrLayoutLine Line, TimeSpan Start, TimeSpan End)> timeRows = useLeftTimeColumn ? leftTimeRows : rightTimeRows;
        if (timeRows.Count == 0)
        {
            return false;
        }

        timeRows.Sort(static (a, b) => a.Line.CenterY.CompareTo(b.Line.CenterY));

        // Estimate vertical step between time rows so period labels ("1時限", "Period 1") can adjust row anchors.
        double avgRowStep = 0;
        if (timeRows.Count >= 2)
        {
            double stepSum = 0;
            for (int i = 1; i < timeRows.Count; i++)
            {
                stepSum += timeRows[i].Line.CenterY - timeRows[i - 1].Line.CenterY;
            }

            avgRowStep = stepSum / (timeRows.Count - 1);
        }
        else
        {
            avgRowStep = Math.Max(80.0, timeRows[0].Line.Height * 5.0);
        }

        if (avgRowStep <= 20)
        {
            return false;
        }

        var periodLabels = lines.Where(l =>
                l.CenterY > headerBottomY &&
                (useLeftTimeColumn ? l.CenterX < leftTimeCutoffX : l.CenterX > rightTimeCutoffX) &&
                PeriodLabelRegex().IsMatch(l.Text.Trim()))
            .ToList();

        var anchors = new double[timeRows.Count];
        for (int i = 0; i < timeRows.Count; i++)
        {
            OcrLayoutLine timeLine = timeRows[i].Line;
            double anchorY = timeLine.CenterY;
            OcrLayoutLine? matchingLabel = periodLabels
                .Where(lbl => lbl.Top < timeLine.Top && (timeLine.Top - lbl.Top) <= avgRowStep * 0.45)
                .OrderByDescending(static lbl => lbl.Top)
                .FirstOrDefault();

            if (matchingLabel is not null)
            {
                anchorY = timeLine.CenterY - ((timeLine.Top - matchingLabel.Top) * 0.35);
            }

            anchors[i] = anchorY;
        }

        var rowBounds = new List<(TimeSpan Start, TimeSpan End, double Top, double Bottom)>(timeRows.Count);
        for (int i = 0; i < timeRows.Count; i++)
        {
            double top = i == 0
                ? headerBottomY
                : (anchors[i - 1] + anchors[i]) / 2.0;
            double bottom = i == timeRows.Count - 1
                ? anchors[i] + (avgRowStep * 0.58)
                : (anchors[i] + anchors[i + 1]) / 2.0;
            rowBounds.Add((timeRows[i].Start, timeRows[i].End, top, bottom));
        }

        var headerLineSet = new HashSet<OcrLayoutLine>(headerCluster.Select(static h => h.Line));
        var timeLineSet = new HashSet<OcrLayoutLine>(timeRows.Select(static t => t.Line));

        var gridCells = new Dictionary<(int Col, int Row), List<OcrLayoutLine>>();
        foreach (OcrLayoutLine line in lines)
        {
            if (headerLineSet.Contains(line) || timeLineSet.Contains(line))
            {
                continue;
            }

            if (line.CenterY < headerBottomY || line.CenterY > rowBounds[^1].Bottom)
            {
                continue;
            }

            if (useLeftTimeColumn ? line.CenterX < firstColLeft : line.CenterX > lastColRight)
            {
                continue;
            }

            int colIdx = -1;
            for (int c = 0; c < colBounds.Count; c++)
            {
                if (line.CenterX >= colBounds[c].Left && line.CenterX < colBounds[c].Right)
                {
                    colIdx = c;
                    break;
                }
            }

            if (colIdx < 0)
            {
                continue;
            }

            int rowIdx = -1;
            for (int r = 0; r < rowBounds.Count; r++)
            {
                if (line.CenterY >= rowBounds[r].Top && line.CenterY < rowBounds[r].Bottom)
                {
                    rowIdx = r;
                    break;
                }
            }

            if (rowIdx < 0)
            {
                continue;
            }

            var key = (colIdx, rowIdx);
            if (!gridCells.TryGetValue(key, out List<OcrLayoutLine>? cellLines))
            {
                cellLines = [];
                gridCells[key] = cellLines;
            }

            cellLines.Add(line);
        }

        if (gridCells.Count == 0)
        {
            return false;
        }

        var rawEvents = new List<(int DaySortOrder, TimeSpan StartTod, ScannedScheduleCandidate Candidate)>();
        bool truncated = false;
        TimeSpan offset = referenceLocalTime.Offset;
        DateTime today = referenceLocalTime.Date;

        foreach (KeyValuePair<(int Col, int Row), List<OcrLayoutLine>> entry in gridCells)
        {
            List<string> mergedRows = MergeVisualCellRows(entry.Value);
            if (mergedRows.Count == 0)
            {
                continue;
            }

            string title = CleanEventTitle(mergedRows[0]);
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            string notes = mergedRows.Count > 1
                ? string.Join(" · ", mergedRows.Skip(1))
                : title;
            if (notes.Length > MaxNotesChars)
            {
                notes = notes[..MaxNotesChars];
            }

            DayOfWeek day = colBounds[entry.Key.Col].Day;
            TimeSpan startTod = rowBounds[entry.Key.Row].Start;
            TimeSpan endTod = rowBounds[entry.Key.Row].End;

            int deltaDays = ((int)day - (int)today.DayOfWeek + 7) % 7;
            DateTime targetDate = today.AddDays(deltaDays);
            var startAt = new DateTimeOffset(targetDate.Year, targetDate.Month, targetDate.Day, startTod.Hours, startTod.Minutes, 0, offset);
            var endAt = new DateTimeOffset(targetDate.Year, targetDate.Month, targetDate.Day, endTod.Hours, endTod.Minutes, 0, offset);
            if (endAt <= startAt)
            {
                endAt = startAt.AddMinutes(60);
            }

            int dayOrder = day == DayOfWeek.Sunday ? 7 : (int)day;
            rawEvents.Add((dayOrder, startTod, new ScannedScheduleCandidate(title, notes, startAt, endAt, "weekly")));
        }

        if (rawEvents.Count == 0)
        {
            return false;
        }

        rawEvents.Sort(static (a, b) =>
        {
            int dayCmp = a.DaySortOrder.CompareTo(b.DaySortOrder);
            return dayCmp != 0 ? dayCmp : a.StartTod.CompareTo(b.StartTod);
        });

        var finalEvents = new List<ScannedScheduleCandidate>(Math.Min(MaxEvents, rawEvents.Count));
        foreach ((int _, TimeSpan _, ScannedScheduleCandidate candidate) in rawEvents)
        {
            if (finalEvents.Count >= MaxEvents)
            {
                truncated = true;
                break;
            }

            finalEvents.Add(candidate);
        }

        result = new ScheduleScanResult(
            Cancelled: false,
            FileName: fileName,
            Events: finalEvents,
            Warnings: [],
            Truncated: truncated);
        return true;
    }

    private static List<(OcrLayoutLine Line, DayOfWeek Day)>? SelectWeekdayHeaderCluster(
        List<(OcrLayoutLine Line, DayOfWeek Day)> candidates)
    {
        double[] heights = candidates.Select(static c => Math.Max(1.0, c.Line.Height)).OrderBy(static h => h).ToArray();
        double medianHeight = heights[heights.Length / 2];
        double yTolerance = Math.Max(24.0, medianHeight * 1.5);

        List<(OcrLayoutLine Line, DayOfWeek Day)>? bestCluster = null;
        int bestDistinctCount = 0;

        foreach ((OcrLayoutLine Line, DayOfWeek Day) anchor in candidates)
        {
            var cluster = new List<(OcrLayoutLine Line, DayOfWeek Day)>();
            var distinctDays = new Dictionary<DayOfWeek, (OcrLayoutLine Line, DayOfWeek Day)>();

            foreach ((OcrLayoutLine Line, DayOfWeek Day) candidate in candidates)
            {
                if (Math.Abs(candidate.Line.CenterY - anchor.Line.CenterY) > yTolerance)
                {
                    continue;
                }

                if (!distinctDays.ContainsKey(candidate.Day))
                {
                    distinctDays[candidate.Day] = candidate;
                }
            }

            if (distinctDays.Count >= 3 && distinctDays.Count > bestDistinctCount)
            {
                cluster.AddRange(distinctDays.Values);
                bestCluster = cluster;
                bestDistinctCount = distinctDays.Count;
            }
        }

        return bestCluster;
    }

    private static List<string> MergeVisualCellRows(List<OcrLayoutLine> cellLines)
    {
        if (cellLines.Count == 0)
        {
            return [];
        }

        List<OcrLayoutLine> sorted = cellLines
            .OrderBy(static l => l.CenterY)
            .ThenBy(static l => l.Left)
            .ToList();

        var visualRows = new List<List<OcrLayoutLine>>();
        foreach (OcrLayoutLine line in sorted)
        {
            if (visualRows.Count == 0)
            {
                visualRows.Add([line]);
                continue;
            }

            List<OcrLayoutLine> currentRow = visualRows[^1];
            double rowY = currentRow.Average(static l => l.CenterY);
            double minHeight = Math.Max(1.0, Math.Min(line.Height, currentRow.Min(static l => l.Height)));
            double threshold = Math.Max(12.0, minHeight * 0.7);

            if (Math.Abs(line.CenterY - rowY) <= threshold)
            {
                currentRow.Add(line);
            }
            else
            {
                visualRows.Add([line]);
            }
        }

        var merged = new List<string>(visualRows.Count);
        foreach (List<OcrLayoutLine> row in visualRows)
        {
            string combined = string.Join(" ", row.OrderBy(static l => l.Left).Select(static l => l.Text)).Trim();
            combined = Regex.Replace(combined, @"\s+", " ").Trim();
            if (!string.IsNullOrWhiteSpace(combined))
            {
                merged.Add(combined);
            }
        }

        return merged;
    }

    private static bool TryParseHeaderWeekday(string text, out DayOfWeek day)
    {
        string trimmed = text.Trim().Trim('(', ')', '[', ']', '【', '】', ':', '：', '.', '・', ' ');
        if (WeekdayMap.TryGetValue(trimmed, out day))
        {
            return true;
        }

        return ShortHeaderWeekdayMap.TryGetValue(trimmed, out day);
    }

    private static bool IsInvisibleOrBidiSpoof(char ch) =>
        ch is '\uFEFF' or (>= '\u200B' and <= '\u200F') or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
}
