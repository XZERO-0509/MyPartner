using System.Globalization;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Represents a Mini Checklist task item stored in SQLite.
/// </summary>
public sealed record ChecklistItem(
    long Id,
    string Text,
    bool Completed,
    bool IsFocusTask,
    int SortOrder,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

/// <summary>
/// Represents a logged Pomodoro session.
/// </summary>
public sealed record PomodoroSession(
    long Id,
    long? TaskId,
    string Phase,
    int DurationSec,
    bool Completed,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt);

/// <summary>
/// Aggregated Pomodoro completion statistics.
/// </summary>
public sealed record PomodoroStats(
    int TotalSessions,
    int CompletedSessions,
    int TotalFocusSeconds,
    int TodayFocusSeconds,
    int WeekFocusSeconds);

/// <summary>
/// Represents a configured countdown timer or scheduled alarm.
/// </summary>
public sealed record TimerAlarmItem(
    long Id,
    string Kind,
    string Label,
    int? DurationSec,
    DateTimeOffset? TargetTime,
    string? RecurrenceJson,
    bool Enabled,
    DateTimeOffset CreatedAt);

/// <summary>
/// Represents a Scratchpad note whose content is DPAPI-encrypted at rest.
/// </summary>
public sealed record ScratchpadNote(
    long Id,
    string Title,
    string Content,
    bool Pinned,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Represents a local or ICS-imported calendar event.
/// </summary>
public sealed record CalendarEvent(
    long Id,
    string Title,
    string Notes,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string Recurrence,
    int ReminderMinutes,
    string Source,
    string? ExternalUid,
    DateTimeOffset? CreatedAt = null);

/// <summary>
/// Represents a local file reference pinned on the File Shelf.
/// </summary>
public sealed record FileShelfItem(
    long Id,
    string FilePath,
    string DisplayName,
    long FileSize,
    DateTimeOffset AddedAt);

/// <summary>
/// Represents a clipboard history item whose text or image file is DPAPI-encrypted at rest.
/// </summary>
public sealed record ClipboardEntry(
    long Id,
    string ContentType,
    string? TextContent,
    string? ImagePath,
    bool Pinned,
    DateTimeOffset CreatedAt);

/// <summary>
/// Summarizes the outcome of a validated JSON backup import.
/// </summary>
public sealed record BackupImportResult(
    bool Success,
    int ImportedSettings,
    int ImportedCalendarEvents,
    int ImportedChecklistItems,
    int ImportedScratchpadNotes,
    int ImportedTimersAlarms,
    int ImportedShelfItems,
    IReadOnlyList<string> SkippedReasons,
    string? ErrorMessage = null);

/// <summary>
/// Summary card metadata for a NotebookLM-style topic notebook.
/// </summary>
public sealed record NotebookSummary(
    string Id,
    string Title,
    string Emoji,
    string? CoverImageDataUrl,
    string? ColorAccent,
    bool Pinned,
    int SourceCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Individual topic source (<c>file</c>, DPAPI-encrypted <c>note</c>, or <c>link</c>) belonging to a notebook.
/// </summary>
public sealed record NotebookSourceRecord(
    string Id,
    string NotebookId,
    string Kind,
    string Title,
    string? FilePath,
    long FileSize,
    string? FileExt,
    string? Url,
    string? NoteContent,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Full notebook detail containing header metadata and ordered sources.
/// </summary>
public sealed record NotebookDetail(
    NotebookSummary Notebook,
    IReadOnlyList<NotebookSourceRecord> Sources);

/// <summary>
/// Bounded text/code preview read from an attached local notebook source file.
/// </summary>
public sealed record NotebookFilePreview(
    string SourceId,
    string Title,
    string? Content,
    bool Supported,
    bool Truncated,
    string? Message = null);

internal static class SqliteTimestamp
{
    internal static string FormatUtc(DateTimeOffset value) =>
        value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    internal static DateTimeOffset Parse(string raw) =>
        DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
