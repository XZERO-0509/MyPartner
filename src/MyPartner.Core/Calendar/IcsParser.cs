using System.Globalization;
using System.IO;
using System.Text;
using MyPartner.Core.Repositories;

namespace MyPartner.Core.Calendar;

/// <summary>
/// Result of parsing an RFC 5545 <c>.ics</c> calendar stream with bounded limits.
/// </summary>
public sealed record IcsParseResult(
    IReadOnlyList<CalendarEvent> Events,
    bool Truncated,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Bounded, safe RFC 5545 <c>.ics</c> parser that enforces stream size and event count limits,
/// unfolds folded lines, strips unsafe control characters, and normalizes supported recurrences.
/// </summary>
public static class IcsParser
{
    public const long DefaultMaxBytes = 5_242_880;
    public const int DefaultMaxEvents = 2_000;
    private const int DefaultReminderMinutes = 15;
    private const int ReadBufferSize = 16_384;

    /// <summary>
    /// Parses an <c>.ics</c> stream into <see cref="CalendarEvent"/> records while strictly enforcing
    /// <paramref name="maxBytes"/> before unbounded buffering and capping output at <paramref name="maxEvents"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the stream exceeds <paramref name="maxBytes"/>.</exception>
    public static IcsParseResult ParseStream(
        Stream stream,
        long maxBytes = DefaultMaxBytes,
        int maxEvents = DefaultMaxEvents)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead)
        {
            throw new ArgumentException("Stream must be readable.", nameof(stream));
        }

        if (maxBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBytes), "maxBytes must be positive.");
        }

        if (maxEvents <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEvents), "maxEvents must be positive.");
        }

        string content = ReadBoundedUtf8(stream, maxBytes);
        List<CalendarEvent> events = [];
        List<string> warnings = [];
        bool truncated = false;

        Stack<string> componentStack = new();
        EventBuilder? currentEvent = null;

        foreach (string line in UnfoldLines(content))
        {
            if (!TrySplitContentLine(line, out string name, out Dictionary<string, string> parameters, out string value))
            {
                continue;
            }

            if (name == "BEGIN")
            {
                string component = value.Trim().ToUpperInvariant();
                if (component == "VEVENT" && currentEvent is null)
                {
                    if (events.Count >= maxEvents)
                    {
                        truncated = true;
                        warnings.Add($"ICS feed exceeded the maximum limit of {maxEvents} events and was truncated.");
                        break;
                    }

                    currentEvent = new EventBuilder();
                }

                componentStack.Push(component);
                continue;
            }

            if (name == "END")
            {
                string component = value.Trim().ToUpperInvariant();
                if (componentStack.Count > 0 && componentStack.Peek() == component)
                {
                    componentStack.Pop();
                }
                else if (componentStack.Contains(component))
                {
                    warnings.Add($"Malformed ICS nesting encountered before END:{component}.");
                    while (componentStack.Count > 0 && componentStack.Pop() != component)
                    {
                    }
                }

                if (component == "VEVENT" && currentEvent is not null && !componentStack.Contains("VEVENT"))
                {
                    CalendarEvent? built = currentEvent.Build(warnings);
                    if (built is not null)
                    {
                        events.Add(built);
                    }

                    currentEvent = null;
                }

                continue;
            }

            if (currentEvent is not null && componentStack.Count > 0 && componentStack.Peek() == "VEVENT")
            {
                currentEvent.ApplyProperty(name, parameters, value);
            }
        }

        return new IcsParseResult(events, truncated, warnings);
    }

    private static string ReadBoundedUtf8(Stream stream, long maxBytes)
    {
        if (stream.CanSeek)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining > maxBytes)
            {
                throw new InvalidOperationException($"ICS stream exceeds the maximum allowed size of {maxBytes} bytes.");
            }
        }

        byte[] buffer = new byte[ReadBufferSize];
        using MemoryStream bounded = new();
        long totalRead = 0;

        while (true)
        {
            int maxToRead = (int)Math.Min(buffer.Length, (maxBytes - totalRead) + 1);
            int bytesRead = stream.Read(buffer, 0, maxToRead);
            if (bytesRead == 0)
            {
                break;
            }

            totalRead += bytesRead;
            if (totalRead > maxBytes)
            {
                throw new InvalidOperationException($"ICS stream exceeds the maximum allowed size of {maxBytes} bytes.");
            }

            bounded.Write(buffer, 0, bytesRead);
        }

        string text = Encoding.UTF8.GetString(bounded.GetBuffer(), 0, (int)bounded.Length);
        return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
    }

    private static IEnumerable<string> UnfoldLines(string content)
    {
        StringBuilder current = new();
        int index = 0;

        while (index < content.Length)
        {
            int newlineIndex = content.IndexOf('\n', index);
            int lineEnd = newlineIndex >= 0 ? newlineIndex : content.Length;
            int trimmedEnd = lineEnd;
            if (trimmedEnd > index && content[trimmedEnd - 1] == '\r')
            {
                trimmedEnd--;
            }

            int lineLength = trimmedEnd - index;
            int lineStart = index;
            index = newlineIndex >= 0 ? newlineIndex + 1 : content.Length;

            if (lineLength > 0 && (content[lineStart] == ' ' || content[lineStart] == '\t'))
            {
                if (current.Length > 0 && lineLength > 1)
                {
                    current.Append(content, lineStart + 1, lineLength - 1);
                }

                continue;
            }

            if (current.Length > 0)
            {
                yield return current.ToString();
                current.Clear();
            }

            if (lineLength > 0)
            {
                current.Append(content, lineStart, lineLength);
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    private static bool TrySplitContentLine(
        string line,
        out string propertyName,
        out Dictionary<string, string> parameters,
        out string value)
    {
        propertyName = string.Empty;
        parameters = [];
        value = string.Empty;

        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        bool inQuotes = false;
        int colonIndex = -1;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ':' && !inQuotes)
            {
                colonIndex = i;
                break;
            }
        }

        if (colonIndex <= 0)
        {
            return false;
        }

        string header = line[..colonIndex];
        value = line[(colonIndex + 1)..];

        List<string> headerParts = SplitUnquoted(header, ';');
        if (headerParts.Count == 0 || string.IsNullOrWhiteSpace(headerParts[0]))
        {
            return false;
        }

        propertyName = headerParts[0].Trim().ToUpperInvariant();
        for (int i = 1; i < headerParts.Count; i++)
        {
            string param = headerParts[i];
            int eqIndex = param.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            string paramName = param[..eqIndex].Trim().ToUpperInvariant();
            string paramValue = param[(eqIndex + 1)..].Trim();
            if (paramValue.Length >= 2 && paramValue[0] == '"' && paramValue[^1] == '"')
            {
                paramValue = paramValue[1..^1];
            }

            parameters[paramName] = paramValue;
        }

        return true;
    }

    private static List<string> SplitUnquoted(string input, char separator)
    {
        List<string> parts = [];
        bool inQuotes = false;
        int start = 0;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == separator && !inQuotes)
            {
                parts.Add(input[start..i]);
                start = i + 1;
            }
        }

        parts.Add(input[start..]);
        return parts;
    }

    private static string UnescapeIcsText(string input)
    {
        if (string.IsNullOrEmpty(input) || !input.Contains('\\'))
        {
            return input;
        }

        StringBuilder sb = new(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == '\\' && i + 1 < input.Length)
            {
                char next = input[i + 1];
                switch (next)
                {
                    case 'n':
                    case 'N':
                        sb.Append('\n');
                        i++;
                        continue;
                    case ',':
                    case ';':
                    case '\\':
                        sb.Append(next);
                        i++;
                        continue;
                }
            }

            sb.Append(input[i]);
        }

        return sb.ToString();
    }

    private static string SanitizeText(string input, bool allowNewlineAndTab)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        StringBuilder sb = new(input.Length);
        foreach (char c in input)
        {
            if (allowNewlineAndTab && (c == '\n' || c == '\t'))
            {
                sb.Append(c);
                continue;
            }

            if (c < 0x20 || c == 0x7F)
            {
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static string MapRRule(string? rruleRaw, string eventLabel, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(rruleRaw))
        {
            return "none";
        }

        string? freq = null;
        foreach (string part in rruleRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = part[..eq].Trim().ToUpperInvariant();
            string val = part[(eq + 1)..].Trim().ToUpperInvariant();
            if (key == "FREQ")
            {
                freq = val;
                break;
            }
        }

        return freq switch
        {
            "DAILY" => "daily",
            "WEEKLY" => "weekly",
            _ => WarnUnsupportedRRule(freq ?? rruleRaw, eventLabel, warnings),
        };
    }

    private static string WarnUnsupportedRRule(string freqOrRule, string eventLabel, List<string> warnings)
    {
        warnings.Add($"Unsupported RRULE '{freqOrRule}' on event '{eventLabel}'; defaulted to 'none'.");
        return "none";
    }

    private static bool TryParseIcsDateTime(
        string raw,
        Dictionary<string, string>? parameters,
        out DateTimeOffset result,
        out bool isAllDay,
        List<string> warnings)
    {
        result = default;
        isAllDay = false;
        string trimmed = raw.Trim();

        if (trimmed.EndsWith('Z'))
        {
            return DateTimeOffset.TryParseExact(
                trimmed,
                "yyyyMMdd'T'HHmmss'Z'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out result);
        }

        bool isDateValue = parameters is not null
            && parameters.TryGetValue("VALUE", out string? valueParam)
            && string.Equals(valueParam, "DATE", StringComparison.OrdinalIgnoreCase);

        if (isDateValue || (trimmed.Length == 8 && !trimmed.Contains('T')))
        {
            if (DateTime.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dateOnly))
            {
                result = new DateTimeOffset(DateTime.SpecifyKind(dateOnly, DateTimeKind.Unspecified), TimeSpan.Zero);
                isAllDay = true;
                return true;
            }

            return false;
        }

        if (!DateTime.TryParseExact(trimmed, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime localDt))
        {
            return false;
        }

        DateTime unspecified = DateTime.SpecifyKind(localDt, DateTimeKind.Unspecified);
        if (parameters is not null && parameters.TryGetValue("TZID", out string? tzid) && !string.IsNullOrWhiteSpace(tzid))
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(tzid, out TimeZoneInfo? tz))
            {
                result = new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified));
                return true;
            }

            warnings.Add($"Unrecognized TZID '{tzid}'; falling back to local timezone.");
        }

        result = new DateTimeOffset(unspecified, TimeZoneInfo.Local.GetUtcOffset(unspecified));
        return true;
    }

    private sealed class EventBuilder
    {
        public string? Uid { get; set; }
        public string? Summary { get; set; }
        public string? Description { get; set; }
        public string? DtStartRaw { get; set; }
        public Dictionary<string, string>? DtStartParams { get; set; }
        public string? DtEndRaw { get; set; }
        public Dictionary<string, string>? DtEndParams { get; set; }
        public string? RRuleRaw { get; set; }

        public void ApplyProperty(string name, Dictionary<string, string> parameters, string value)
        {
            switch (name)
            {
                case "UID":
                    Uid = value;
                    break;
                case "SUMMARY":
                    Summary = value;
                    break;
                case "DESCRIPTION":
                    Description = value;
                    break;
                case "DTSTART":
                    DtStartRaw = value;
                    DtStartParams = parameters;
                    break;
                case "DTEND":
                    DtEndRaw = value;
                    DtEndParams = parameters;
                    break;
                case "RRULE":
                    RRuleRaw = value;
                    break;
            }
        }

        public CalendarEvent? Build(List<string> warnings)
        {
            string label = Uid ?? Summary ?? "(unknown)";
            if (string.IsNullOrWhiteSpace(DtStartRaw) ||
                !TryParseIcsDateTime(DtStartRaw, DtStartParams, out DateTimeOffset startAt, out bool isAllDay, warnings))
            {
                warnings.Add($"Skipped VEVENT '{label}' due to missing or invalid DTSTART.");
                return null;
            }

            DateTimeOffset endAt;
            if (string.IsNullOrWhiteSpace(DtEndRaw))
            {
                endAt = isAllDay ? startAt.AddDays(1) : startAt;
            }
            else if (!TryParseIcsDateTime(DtEndRaw, DtEndParams, out endAt, out _, warnings))
            {
                warnings.Add($"VEVENT '{label}' had invalid DTEND; defaulted to DTSTART.");
                endAt = isAllDay ? startAt.AddDays(1) : startAt;
            }

            if (endAt < startAt)
            {
                warnings.Add($"VEVENT '{label}' had DTEND earlier than DTSTART; clamped to DTSTART.");
                endAt = startAt;
            }

            string title = SanitizeText(UnescapeIcsText(Summary ?? string.Empty), allowNewlineAndTab: false).Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                title = "Untitled Event";
                warnings.Add($"VEVENT '{label}' had no SUMMARY; defaulted to 'Untitled Event'.");
            }

            string notes = SanitizeText(UnescapeIcsText(Description ?? string.Empty), allowNewlineAndTab: true).Trim();
            string? externalUid = Uid is null
                ? null
                : SanitizeText(UnescapeIcsText(Uid), allowNewlineAndTab: false).Trim();
            if (string.IsNullOrWhiteSpace(externalUid))
            {
                externalUid = null;
            }

            string recurrence = MapRRule(RRuleRaw, title, warnings);

            return new CalendarEvent(
                0,
                title,
                notes,
                startAt,
                endAt,
                recurrence,
                DefaultReminderMinutes,
                "ics",
                externalUid);
        }
    }
}
