namespace MyPartner.Core.Island;

/// <summary>
/// Categories of live activities that can occupy the Dynamic Island primary or secondary slot.
/// </summary>
public enum LiveActivityKind
{
    Alarm,
    Reminder,
    Pomodoro,
    Timer,
    Stopwatch,
    Media,
    Agenda,
    SystemPulse,
}

/// <summary>
/// Five-tier priority ranking defined by spec §5.2 (lower numeric value = higher priority).
/// </summary>
public enum ActivityPriorityTier
{
    CriticalAlert = 1,
    ActiveTimeSensitive = 2,
    ActiveMedia = 3,
    ImminentAgenda = 4,
    BackgroundPassive = 5,
}

/// <summary>
/// Resolved visual presentation state of the Dynamic Island.
/// </summary>
public enum IslandVisibilityState
{
    Hidden,
    Idle,
    Compact,
    Split,
    Expanded,
}

/// <summary>
/// Represents an active or background activity competing for the Island's primary/secondary slots.
/// </summary>
public sealed record LiveActivity(
    string Id,
    LiveActivityKind Kind,
    string Title,
    string? Subtitle = null,
    bool IsActive = true,
    bool IsPaused = false,
    bool IsActionableAlert = false,
    DateTimeOffset? TriggerAt = null,
    int? RemainingSeconds = null);

/// <summary>
/// Current window visibility flags affecting fullscreen/manual-hide precedence.
/// </summary>
public sealed record IslandVisibilityContext(
    bool IsFullscreen,
    bool IsManuallyHidden,
    bool SummonedOverFullscreen,
    bool IsExpanded = false,
    bool WakeOnAlarm = false)
{
    /// <summary>
    /// Default non-hidden, non-fullscreen visibility context.
    /// </summary>
    public static IslandVisibilityContext Normal { get; } = new(
        IsFullscreen: false,
        IsManuallyHidden: false,
        SummonedOverFullscreen: false);
}

/// <summary>
/// Output of <see cref="ActivityPriorityEngine.ResolveSlots"/> specifying visibility,
/// primary/secondary slots, audio-only chime flag, and auto-rehide latch.
/// </summary>
public sealed record ResolvedIslandPresentation(
    IslandVisibilityState Visibility,
    LiveActivity? Primary,
    LiveActivity? Secondary,
    bool PlayAudioOnly,
    bool AutoRehideOnCollapse);

/// <summary>
/// Implements spec §5.2 5-tier activity priority ranking, secondary slot cycling,
/// and fullscreen / manual-hide precedence rules.
/// </summary>
public static class ActivityPriorityEngine
{
    /// <summary>
    /// Maps <paramref name="activity"/> to its spec §5.2 priority tier.
    /// </summary>
    public static ActivityPriorityTier GetPriorityTier(LiveActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        if (activity.IsActionableAlert ||
            activity.Kind is LiveActivityKind.Alarm or LiveActivityKind.Reminder)
        {
            return ActivityPriorityTier.CriticalAlert;
        }

        if (activity.Kind is LiveActivityKind.Pomodoro or LiveActivityKind.Timer or LiveActivityKind.Stopwatch)
        {
            return ActivityPriorityTier.ActiveTimeSensitive;
        }

        if (activity.Kind == LiveActivityKind.Media && !activity.IsPaused)
        {
            return ActivityPriorityTier.ActiveMedia;
        }

        if (activity.Kind == LiveActivityKind.Agenda)
        {
            return ActivityPriorityTier.ImminentAgenda;
        }

        return ActivityPriorityTier.BackgroundPassive;
    }

    /// <summary>
    /// Returns <see langword="true"/> when transient visual alerts (System HUDs and Wellness Nudges)
    /// must remain visually suppressed due to fullscreen or manual-hide state.
    /// </summary>
    public static bool ShouldSuppressVisualTransient(IslandVisibilityContext? ctx)
    {
        IslandVisibilityContext context = ctx ?? IslandVisibilityContext.Normal;
        if (context.IsFullscreen)
        {
            return !context.SummonedOverFullscreen;
        }

        return context.IsManuallyHidden;
    }

    /// <summary>
    /// Resolves the Island's visibility state, primary and secondary activity slots, audio-only chime flag,
    /// and fullscreen auto-rehide latch.
    /// </summary>
    public static ResolvedIslandPresentation ResolveSlots(
        IReadOnlyList<LiveActivity>? activities,
        int secondaryCycleIndex,
        IslandVisibilityContext? ctx)
    {
        IslandVisibilityContext context = ctx ?? IslandVisibilityContext.Normal;
        List<LiveActivity> sorted = SortActiveActivities(activities);

        bool hasAudioChimeCandidate = sorted.Any(static a =>
            a.IsActionableAlert ||
            a.Kind is LiveActivityKind.Alarm or LiveActivityKind.Timer or LiveActivityKind.Reminder);

        bool hasCriticalAlert = sorted.Any(static a =>
            a.IsActionableAlert ||
            a.Kind is LiveActivityKind.Alarm or LiveActivityKind.Reminder);

        if (context.IsFullscreen)
        {
            if (!context.SummonedOverFullscreen)
            {
                return new ResolvedIslandPresentation(
                    IslandVisibilityState.Hidden,
                    Primary: null,
                    Secondary: null,
                    PlayAudioOnly: hasAudioChimeCandidate,
                    AutoRehideOnCollapse: false);
            }

            (LiveActivity? summonedPrimary, LiveActivity? summonedSecondary) = SelectSlots(sorted, secondaryCycleIndex);
            return new ResolvedIslandPresentation(
                IslandVisibilityState.Expanded,
                summonedPrimary,
                summonedSecondary,
                PlayAudioOnly: false,
                AutoRehideOnCollapse: true);
        }

        if (context.IsManuallyHidden)
        {
            if (context.WakeOnAlarm && hasCriticalAlert)
            {
                (LiveActivity? wakePrimary, LiveActivity? wakeSecondary) = SelectSlots(sorted, secondaryCycleIndex);
                IslandVisibilityState wakeState = sorted.Count >= 2
                    ? IslandVisibilityState.Split
                    : IslandVisibilityState.Compact;

                return new ResolvedIslandPresentation(
                    wakeState,
                    wakePrimary,
                    wakeSecondary,
                    PlayAudioOnly: false,
                    AutoRehideOnCollapse: false);
            }

            return new ResolvedIslandPresentation(
                IslandVisibilityState.Hidden,
                Primary: null,
                Secondary: null,
                PlayAudioOnly: hasAudioChimeCandidate,
                AutoRehideOnCollapse: false);
        }

        (LiveActivity? primary, LiveActivity? secondary) = SelectSlots(sorted, secondaryCycleIndex);
        IslandVisibilityState visibility = context.IsExpanded
            ? IslandVisibilityState.Expanded
            : sorted.Count >= 2
                ? IslandVisibilityState.Split
                : sorted.Count == 1
                    ? IslandVisibilityState.Compact
                    : IslandVisibilityState.Idle;

        return new ResolvedIslandPresentation(
            visibility,
            primary,
            secondary,
            PlayAudioOnly: false,
            AutoRehideOnCollapse: false);
    }

    private static List<LiveActivity> SortActiveActivities(IReadOnlyList<LiveActivity>? activities)
    {
        if (activities is null || activities.Count == 0)
        {
            return [];
        }

        return activities
            .Where(static a => a is not null && a.IsActive)
            .OrderBy(static a => (int)GetPriorityTier(a))
            .ThenBy(static a => GetKindTieBreakOrder(a.Kind))
            .ThenBy(static a => a.RemainingSeconds ?? int.MaxValue)
            .ToList();
    }

    private static (LiveActivity? Primary, LiveActivity? Secondary) SelectSlots(
        IReadOnlyList<LiveActivity> sorted,
        int secondaryCycleIndex)
    {
        if (sorted.Count == 0)
        {
            return (null, null);
        }

        if (sorted.Count == 1)
        {
            return (sorted[0], null);
        }

        int remainingCount = sorted.Count - 1;
        int offset = ((secondaryCycleIndex % remainingCount) + remainingCount) % remainingCount;
        return (sorted[0], sorted[1 + offset]);
    }

    private static int GetKindTieBreakOrder(LiveActivityKind kind) => kind switch
    {
        LiveActivityKind.Alarm => 0,
        LiveActivityKind.Reminder => 1,
        LiveActivityKind.Pomodoro => 2,
        LiveActivityKind.Timer => 3,
        LiveActivityKind.Stopwatch => 4,
        LiveActivityKind.Media => 5,
        LiveActivityKind.Agenda => 6,
        LiveActivityKind.SystemPulse => 7,
        _ => 8,
    };
}
