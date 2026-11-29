using MyPartner.Core.Repositories;

namespace MyPartner.Core.Calendar;

/// <summary>
/// Represents a single expanded occurrence of a <see cref="CalendarEvent"/>.
/// </summary>
public sealed record CalendarOccurrence(
    CalendarEvent Event,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

/// <summary>
/// Represents an upcoming calendar occurrence falling inside an event's reminder window.
/// </summary>
public sealed record ImminentAgendaItem(
    CalendarEvent Event,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    TimeSpan StartsIn);

/// <summary>
/// Expands bounded calendar event recurrences and locates imminent agenda reminders.
/// </summary>
public static class RecurrenceEngine
{
    public const int DefaultMaxOccurrences = 365;

    /// <summary>
    /// Expands <paramref name="ev"/> into concrete occurrences intersecting
    /// [<paramref name="windowStart"/>, <paramref name="windowEnd"/>], capped at <paramref name="maxOccurrences"/>.
    /// </summary>
    public static IReadOnlyList<CalendarOccurrence> ExpandOccurrences(
        CalendarEvent ev,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        int maxOccurrences = DefaultMaxOccurrences)
    {
        ArgumentNullException.ThrowIfNull(ev);

        if (windowEnd < windowStart || maxOccurrences <= 0)
        {
            return [];
        }

        TimeSpan duration = ev.EndAt - ev.StartAt;
        if (duration < TimeSpan.Zero)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(ev.Recurrence))
        {
            return [];
        }

        string recurrence = ev.Recurrence.Trim().ToLowerInvariant();
        if (recurrence == "none")
        {
            return ev.EndAt >= windowStart && ev.StartAt <= windowEnd
                ? [new CalendarOccurrence(ev, ev.StartAt, ev.EndAt)]
                : [];
        }

        int stepDays = recurrence switch
        {
            "daily" => 1,
            "weekly" => 7,
            _ => 0,
        };

        if (stepDays == 0)
        {
            return [];
        }

        long stepTicks = stepDays * TimeSpan.TicksPerDay;
        long maxK = (DateTimeOffset.MaxValue.UtcTicks - ev.StartAt.UtcTicks) / stepTicks;

        DateTimeOffset threshold = windowStart - DateTimeOffset.MinValue >= duration
            ? windowStart - duration
            : DateTimeOffset.MinValue;

        long startK = 0;
        if (ev.StartAt < threshold)
        {
            long ticksBehind = threshold.UtcTicks - ev.StartAt.UtcTicks;
            startK = Math.Max(0, (ticksBehind / stepTicks) - 1);
        }

        List<CalendarOccurrence> results = [];
        for (long k = startK; k <= maxK && results.Count < maxOccurrences; k++)
        {
            DateTimeOffset occStart = ev.StartAt.AddTicks(k * stepTicks);
            if (occStart > windowEnd)
            {
                break;
            }

            if (DateTimeOffset.MaxValue - occStart < duration)
            {
                break;
            }

            DateTimeOffset occEnd = occStart + duration;
            if (occEnd >= windowStart)
            {
                results.Add(new CalendarOccurrence(ev, occStart, occEnd));
            }
        }

        return results;
    }

    /// <summary>
    /// Finds occurrences across <paramref name="events"/> starting within
    /// [<paramref name="now"/>, <paramref name="now"/> + event's ReminderMinutes], sorted soonest-first.
    /// </summary>
    public static IReadOnlyList<ImminentAgendaItem> FindImminentEvents(
        IEnumerable<CalendarEvent> events,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(events);

        List<ImminentAgendaItem> imminent = [];
        double maxMinutesRemaining = (DateTimeOffset.MaxValue - now).TotalMinutes;

        foreach (CalendarEvent ev in events)
        {
            if (ev is null || ev.ReminderMinutes < 0)
            {
                continue;
            }

            DateTimeOffset deadline = ev.ReminderMinutes >= maxMinutesRemaining
                ? DateTimeOffset.MaxValue
                : now.AddMinutes(ev.ReminderMinutes);

            IReadOnlyList<CalendarOccurrence> occurrences = ExpandOccurrences(ev, now, deadline);
            foreach (CalendarOccurrence occ in occurrences)
            {
                if (occ.StartAt >= now && occ.StartAt <= deadline)
                {
                    imminent.Add(new ImminentAgendaItem(occ.Event, occ.StartAt, occ.EndAt, occ.StartAt - now));
                }
            }
        }

        imminent.Sort((a, b) =>
        {
            int timeCmp = a.StartAt.CompareTo(b.StartAt);
            if (timeCmp != 0)
            {
                return timeCmp;
            }

            int idCmp = a.Event.Id.CompareTo(b.Event.Id);
            return idCmp != 0
                ? idCmp
                : string.CompareOrdinal(a.Event.Title, b.Event.Title);
        });

        return imminent;
    }
}
