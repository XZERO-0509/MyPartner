using System.IO;
using System.Text;
using MyPartner.Core.Calendar;
using MyPartner.Core.Repositories;
using Xunit;

namespace MyPartner.Core.Tests.Calendar;

public sealed class CalendarEngineTests
{
    [Fact]
    public void IcsParser_RejectsOversizedStreamAndCapsAt2000Events()
    {
        using var oversized = new MemoryStream(new byte[5_242_881]);
        Assert.Throws<InvalidOperationException>(() => IcsParser.ParseStream(oversized));

        using var nonSeekableOversized = new NonSeekableInfiniteStream();
        Assert.Throws<InvalidOperationException>(() => IcsParser.ParseStream(nonSeekableOversized, maxBytes: 1_024));
        Assert.True(nonSeekableOversized.BytesConsumed <= 1_025 + 16_384);

        string twoThousandOneEvents = BuildCalendarWithEvents(2_005);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(twoThousandOneEvents));
        IcsParseResult result = IcsParser.ParseStream(stream);

        Assert.Equal(2_000, result.Events.Count);
        Assert.True(result.Truncated);
        Assert.NotEmpty(result.Warnings);

        string exactTwoThousand = BuildCalendarWithEvents(2_000);
        using var exactStream = new MemoryStream(Encoding.UTF8.GetBytes(exactTwoThousand));
        IcsParseResult exactResult = IcsParser.ParseStream(exactStream);

        Assert.Equal(2_000, exactResult.Events.Count);
        Assert.False(exactResult.Truncated);
    }

    [Fact]
    public void IcsParser_UnfoldsLinesAndStripsUnsafeControlChars()
    {
        string ics =
            "BEGIN:VCALENDAR\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:u1\r\n" +
            "SUMMARY:Weekly \r\n <script>Sync</script>\r\n" +
            "DTSTART:20261129T090000Z\r\n" +
            "DTEND:20261129T100000Z\r\n" +
            "RRULE:FREQ=WEEKLY\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR";

        IcsParseResult res = IcsParser.ParseStream(new MemoryStream(Encoding.UTF8.GetBytes(ics)));
        Assert.Single(res.Events);
        Assert.Equal("Weekly <script>Sync</script>", res.Events[0].Title); // Stored raw; UI renders plain text
        Assert.Equal("weekly", res.Events[0].Recurrence);
    }

    [Fact]
    public void IcsParser_UnescapesTextAndIsolatesNestedValarmProperties()
    {
        string ics =
            "BEGIN:VCALENDAR\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:u\u0007-2\r\n" +
            "SUMMARY:Team\\, Review\\; Q4\u0000\u001B\r\n" +
            "DESCRIPTION:Line 1\\n\r\n\tLine 2\\\\path\\, ok\tkept\u0007\r\n" +
            "DTSTART:20261129T090000Z\r\n" +
            "DTEND:20261129T100000Z\r\n" +
            "BEGIN:VALARM\r\n" +
            "ACTION:DISPLAY\r\n" +
            "SUMMARY:Alarm Summary Should Not Overwrite\r\n" +
            "DESCRIPTION:Alarm Description Should Not Overwrite\r\n" +
            "END:VALARM\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR";

        IcsParseResult res = IcsParser.ParseStream(new MemoryStream(Encoding.UTF8.GetBytes(ics)));
        Assert.Single(res.Events);
        CalendarEvent ev = res.Events[0];
        Assert.Equal("u-2", ev.ExternalUid);
        Assert.Equal("Team, Review; Q4", ev.Title);
        Assert.Equal("Line 1\nLine 2\\path, ok\tkept", ev.Notes);
        Assert.Equal("none", ev.Recurrence);
        Assert.Equal("ics", ev.Source);
    }

    [Fact]
    public void IcsParser_HandlesDateFormatsAndNeutralizesUnsupportedRruleBombs()
    {
        string ics =
            "BEGIN:VCALENDAR\n" +
            "BEGIN:VEVENT\n" +
            "UID:all-day\n" +
            "SUMMARY:Holiday\n" +
            "DTSTART;VALUE=DATE:20261225\n" +
            "RRULE:FREQ=SECONDLY;COUNT=999999\n" +
            "END:VEVENT\n" +
            "BEGIN:VEVENT\n" +
            "UID:tz-event\n" +
            "SUMMARY:NY Call\n" +
            "DTSTART;TZID=\"America/New_York\":20261129T090000\n" +
            "DTEND;TZID=America/New_York:20261129T103000\n" +
            "RRULE:FREQ=DAILY\n" +
            "END:VEVENT\n" +
            "BEGIN:VEVENT\n" +
            "UID:floating\n" +
            "SUMMARY:Local Focus\n" +
            "DTSTART:20261129T140000\n" +
            "DTEND:20261129T150000\n" +
            "END:VEVENT\n" +
            "END:VCALENDAR";

        IcsParseResult res = IcsParser.ParseStream(new MemoryStream(Encoding.UTF8.GetBytes(ics)));
        Assert.Equal(3, res.Events.Count);
        Assert.NotEmpty(res.Warnings);

        CalendarEvent allDay = res.Events[0];
        Assert.Equal(new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero), allDay.StartAt);
        Assert.Equal(TimeSpan.FromDays(1), allDay.EndAt - allDay.StartAt);
        Assert.Equal("none", allDay.Recurrence);

        CalendarEvent tzEvent = res.Events[1];
        Assert.Equal(9, tzEvent.StartAt.Hour);
        Assert.Equal(TimeSpan.FromHours(-5), tzEvent.StartAt.Offset);
        Assert.Equal(TimeSpan.FromMinutes(90), tzEvent.EndAt - tzEvent.StartAt);
        Assert.Equal("daily", tzEvent.Recurrence);

        CalendarEvent floating = res.Events[2];
        Assert.Equal(14, floating.StartAt.Hour);
        Assert.Equal(TimeSpan.FromHours(1), floating.EndAt - floating.StartAt);
    }

    [Fact]
    public void RecurrenceEngine_BoundsExtremeRruleExpansion()
    {
        var ev = new CalendarEvent(
            1,
            "Bomb",
            "",
            DateTimeOffset.UtcNow.AddDays(-10),
            DateTimeOffset.UtcNow.AddDays(-10).AddMinutes(10),
            "daily",
            15,
            "ics",
            "x");
        IReadOnlyList<CalendarOccurrence> occurrences = RecurrenceEngine.ExpandOccurrences(
            ev,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddYears(5),
            maxOccurrences: 100);
        Assert.Equal(100, occurrences.Count);
    }

    [Fact]
    public void RecurrenceEngine_HandlesWeeklyOldStartZeroNegativeDurationsAndInvalidRecurrence()
    {
        DateTimeOffset windowStart = new(2026, 11, 29, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset windowEnd = windowStart.AddDays(21).AddHours(12);

        // Started 200 weeks ago, weekly recurrence -> should jump efficiently into window
        var weeklyOld = new CalendarEvent(
            1,
            "Weekly Sync",
            "",
            windowStart.AddDays(-7 * 200).AddHours(9),
            windowStart.AddDays(-7 * 200).AddHours(10),
            "weekly",
            15,
            "local",
            null);

        IReadOnlyList<CalendarOccurrence> weeklyOccurrences =
            RecurrenceEngine.ExpandOccurrences(weeklyOld, windowStart, windowEnd);
        Assert.Equal(4, weeklyOccurrences.Count); // Day 0, 7, 14, 21
        Assert.All(weeklyOccurrences, o => Assert.Equal(TimeSpan.FromHours(1), o.EndAt - o.StartAt));

        // Occurrence that started before windowStart and ends inside [windowStart, windowEnd] -> included
        var overlappingOld = weeklyOld with
        {
            StartAt = windowStart.AddDays(-7).AddHours(-1),
            EndAt = windowStart.AddDays(-7).AddHours(1),
        };
        IReadOnlyList<CalendarOccurrence> overlapping =
            RecurrenceEngine.ExpandOccurrences(overlappingOld, windowStart, windowStart.AddMinutes(30));
        Assert.Single(overlapping);
        Assert.Equal(windowStart.AddHours(-1), overlapping[0].StartAt);

        // Zero duration inside window -> 1 occurrence, no hang
        var zeroDuration = weeklyOld with { StartAt = windowStart.AddHours(12), EndAt = windowStart.AddHours(12), Recurrence = "none" };
        Assert.Single(RecurrenceEngine.ExpandOccurrences(zeroDuration, windowStart, windowEnd));

        // Negative duration -> safely ignored
        var negativeDuration = weeklyOld with { EndAt = weeklyOld.StartAt.AddMinutes(-5) };
        Assert.Empty(RecurrenceEngine.ExpandOccurrences(negativeDuration, windowStart, windowEnd));

        // Null / invalid recurrence -> safely skipped
        var nullRecurrence = weeklyOld with { Recurrence = null! };
        var invalidRecurrence = weeklyOld with { Recurrence = "secondly" };
        Assert.Empty(RecurrenceEngine.ExpandOccurrences(nullRecurrence, windowStart, windowEnd));
        Assert.Empty(RecurrenceEngine.ExpandOccurrences(invalidRecurrence, windowStart, windowEnd));
    }

    [Fact]
    public void RecurrenceEngine_FindImminentEvents_FiltersAndSortsSoonestFirst()
    {
        DateTimeOffset now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

        CalendarEvent[] events =
        [
            // Started 5m ago (still ongoing, but already started) -> excluded
            new(1, "Already Started", "", now.AddMinutes(-5), now.AddMinutes(25), "none", 15, "local", null),
            // Starts in 12m, reminder 15m -> included (2nd)
            new(2, "Later Imminent", "", now.AddMinutes(12), now.AddMinutes(42), "none", 15, "local", null),
            // Recurring daily started 5 days ago, today's occurrence starts in 4m, reminder 10m -> included (1st)
            new(3, "Daily Standup", "", now.AddDays(-5).AddMinutes(4), now.AddDays(-5).AddMinutes(19), "daily", 10, "ics", "standup"),
            // Starts in 20m, reminder 15m -> excluded (outside window)
            new(4, "Too Far", "", now.AddMinutes(20), now.AddMinutes(50), "none", 15, "local", null),
            // Starts exactly at boundary now + 15m, reminder 15m -> included (3rd)
            new(5, "Boundary Match", "", now.AddMinutes(15), now.AddMinutes(45), "none", 15, "local", null),
        ];

        IReadOnlyList<ImminentAgendaItem> imminent = RecurrenceEngine.FindImminentEvents(events, now);

        Assert.Equal(3, imminent.Count);
        Assert.Equal("Daily Standup", imminent[0].Event.Title);
        Assert.Equal(TimeSpan.FromMinutes(4), imminent[0].StartsIn);
        Assert.Equal("Later Imminent", imminent[1].Event.Title);
        Assert.Equal(TimeSpan.FromMinutes(12), imminent[1].StartsIn);
        Assert.Equal("Boundary Match", imminent[2].Event.Title);
        Assert.Equal(TimeSpan.FromMinutes(15), imminent[2].StartsIn);
    }

    private static string BuildCalendarWithEvents(int count)
    {
        StringBuilder sb = new();
        sb.AppendLine("BEGIN:VCALENDAR");
        for (int i = 0; i < count; i++)
        {
            sb.AppendLine("BEGIN:VEVENT");
            sb.Append("UID:uid-").Append(i).AppendLine();
            sb.Append("SUMMARY:Event ").Append(i).AppendLine();
            sb.AppendLine("DTSTART:20261129T090000Z");
            sb.AppendLine("DTEND:20261129T100000Z");
            sb.AppendLine("END:VEVENT");
        }
        sb.AppendLine("END:VCALENDAR");
        return sb.ToString();
    }

    private sealed class NonSeekableInfiniteStream : Stream
    {
        public long BytesConsumed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'A', offset, count);
            BytesConsumed += count;
            return count;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
