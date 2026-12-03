import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  CalendarPlus,
  ChevronLeft,
  ChevronRight,
  Edit3,
  FileScan,
  FileUp,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { CalendarOccurrence } from '../../bridge/types';
import { getLocaleForLanguage, useI18n, type TranslationKey } from '../../i18n/translations';
import { islandStore, useIslandStore } from '../../state/islandStore';
import { formatLocalDateKey, formatTimeShort } from '../../utils/formatters';

const WEEKDAY_KEYS: ReadonlyArray<TranslationKey> = [
  'weekday.mon',
  'weekday.tue',
  'weekday.wed',
  'weekday.thu',
  'weekday.fri',
  'weekday.sat',
  'weekday.sun',
];

function formatShortWeekdayLabel(isoTimestamp: string, locale: string): string {
  const parsed = new Date(isoTimestamp);
  if (Number.isNaN(parsed.getTime())) {
    return '';
  }
  return parsed.toLocaleDateString(locale, { weekday: 'short' });
}

function buildMonthCells(year: number, monthIndex: number): Array<Date | null> {
  const firstDay = new Date(year, monthIndex, 1);
  const daysInMonth = new Date(year, monthIndex + 1, 0).getDate();
  const mondayOffset = (firstDay.getDay() + 6) % 7;

  const cells: Array<Date | null> = [];
  for (let i = 0; i < mondayOffset; i += 1) {
    cells.push(null);
  }
  for (let d = 1; d <= daysInMonth; d += 1) {
    cells.push(new Date(year, monthIndex, d));
  }
  while (cells.length % 7 !== 0) {
    cells.push(null);
  }
  return cells;
}

export function AgendaTab() {
  const tr = useI18n();
  const language = useIslandStore((s) => s.settings.language);
  const locale = getLocaleForLanguage(language);
  const setTyping = useIslandStore((s) => s.setTyping);
  const scanBusy = useIslandStore((s) => s.agendaScanBusy);
  const statusMessage = useIslandStore((s) => s.agendaScanStatus);
  const scanReview = useIslandStore((s) => s.agendaScanReview);
  const setModalDialogOpen = useIslandStore((s) => s.setModalDialogOpen);
  const setScanBusy = useIslandStore((s) => s.setAgendaScanBusy);
  const setStatusMessage = useIslandStore((s) => s.setAgendaScanStatus);
  const setScanReview = useIslandStore((s) => s.setAgendaScanReview);
  const toggleScanSelection = useIslandStore((s) => s.toggleAgendaScanSelection);
  const setAllScanSelection = useIslandStore((s) => s.setAllAgendaScanSelection);
  const today = useMemo(() => new Date(), []);
  const todayKey = formatLocalDateKey(today);

  const [viewMonth, setViewMonth] = useState(() => ({
    year: today.getFullYear(),
    month: today.getMonth(),
  }));
  const [selectedDateKey, setSelectedDateKey] = useState<string>(todayKey);
  const [listView, setListView] = useState<'day' | 'upcoming'>('day');
  const [occurrences, setOccurrences] = useState<CalendarOccurrence[]>([]);
  const [showAddForm, setShowAddForm] = useState(false);
  const [editingEventId, setEditingEventId] = useState<number | null>(null);

  const [title, setTitle] = useState('');
  const [notes, setNotes] = useState('');
  const [dateStr, setDateStr] = useState(todayKey);
  const [startTime, setStartTime] = useState('09:00');
  const [endTime, setEndTime] = useState('09:30');
  const [recurrence, setRecurrence] = useState<'none' | 'daily' | 'weekly'>('none');
  const [reminderMinutes, setReminderMinutes] = useState(15);

  const loadOccurrences = useCallback(async () => {
    const fromDate = new Date(viewMonth.year, viewMonth.month, 1);
    fromDate.setDate(fromDate.getDate() - 7);
    const toDate = new Date(viewMonth.year, viewMonth.month + 1, 0);
    toDate.setDate(toDate.getDate() + 14);

    const res = await hostBridge.send('data:crud', {
      entity: 'calendar',
      action: 'occurrences',
      from: fromDate.toISOString(),
      to: toDate.toISOString(),
    });

    if (res.ok && Array.isArray(res.data)) {
      setOccurrences(res.data as CalendarOccurrence[]);
    }
  }, [viewMonth.month, viewMonth.year]);

  useEffect(() => {
    void loadOccurrences();
  }, [loadOccurrences]);

  useEffect(() => {
    return () => {
      if (islandStore.getState().isTyping) {
        setTyping(false);
      }
    };
  }, [setTyping]);

  const eventDayKeys = useMemo(() => {
    const keys = new Set<string>();
    for (const occ of occurrences) {
      const d = new Date(occ.startAt);
      if (!Number.isNaN(d.getTime())) {
        keys.add(formatLocalDateKey(d));
      }
    }
    return keys;
  }, [occurrences]);

  const monthCells = useMemo(
    () => buildMonthCells(viewMonth.year, viewMonth.month),
    [viewMonth.month, viewMonth.year],
  );

  const dayOccurrences = useMemo(
    () =>
      occurrences.filter((occ) => {
        const d = new Date(occ.startAt);
        return !Number.isNaN(d.getTime()) && formatLocalDateKey(d) === selectedDateKey;
      }),
    [occurrences, selectedDateKey],
  );

  const upcomingOccurrences = useMemo(() => {
    const startOfToday = new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime();
    return occurrences
      .filter((occ) => {
        const t = new Date(occ.endAt || occ.startAt).getTime();
        return !Number.isNaN(t) && t >= startOfToday;
      })
      .slice(0, 10);
  }, [occurrences, today]);

  const visibleOccurrences = listView === 'day' ? dayOccurrences : upcomingOccurrences;

  const handleShiftMonth = (delta: number) => {
    setViewMonth((prev) => {
      const next = new Date(prev.year, prev.month + delta, 1);
      return { year: next.getFullYear(), month: next.getMonth() };
    });
  };

  const resetForm = () => {
    setEditingEventId(null);
    setTitle('');
    setNotes('');
    setDateStr(selectedDateKey);
    setStartTime('09:00');
    setEndTime('09:30');
    setRecurrence('none');
    setReminderMinutes(15);
    setShowAddForm(false);
    setTyping(false);
  };

  const handleStartEdit = (occ: CalendarOccurrence) => {
    const startD = new Date(occ.startAt);
    const endD = new Date(occ.endAt);
    setEditingEventId(occ.event.id);
    setTitle(occ.event.title);
    setNotes(occ.event.notes ?? '');
    setDateStr(!Number.isNaN(startD.getTime()) ? formatLocalDateKey(startD) : selectedDateKey);
    setStartTime(!Number.isNaN(startD.getTime()) ? formatTimeShort(occ.startAt) : '09:00');
    setEndTime(!Number.isNaN(endD.getTime()) ? formatTimeShort(occ.endAt) : '09:30');
    const rec = occ.event.recurrence;
    setRecurrence(rec === 'daily' || rec === 'weekly' ? rec : 'none');
    setReminderMinutes(occ.event.reminderMinutes || 15);
    setShowAddForm(true);
  };

  const handleSaveEvent = async () => {
    const trimmed = title.trim();
    if (!trimmed) {
      return;
    }

    const startDate = new Date(`${dateStr}T${startTime}:00`);
    const endDate = new Date(`${dateStr}T${endTime}:00`);
    const safeStart = Number.isNaN(startDate.getTime()) ? new Date() : startDate;
    const safeEnd =
      Number.isNaN(endDate.getTime()) || endDate <= safeStart
        ? new Date(safeStart.getTime() + 30 * 60_000)
        : endDate;

    const safeRecurrence = recurrence;
    if (editingEventId !== null) {
      await hostBridge.send('data:crud', {
        entity: 'calendar',
        action: 'update',
        id: editingEventId,
        title: trimmed,
        notes: notes.trim(),
        startAt: safeStart.toISOString(),
        endAt: safeEnd.toISOString(),
        recurrence: safeRecurrence,
        reminderMinutes,
      });
    } else {
      await hostBridge.send('data:crud', {
        entity: 'calendar',
        action: 'create',
        title: trimmed,
        notes: notes.trim(),
        startAt: safeStart.toISOString(),
        endAt: safeEnd.toISOString(),
        recurrence: safeRecurrence,
        reminderMinutes,
      });
    }

    resetForm();
    await loadOccurrences();
  };

  const handleImportIcs = async () => {
    setModalDialogOpen(true);
    try {
      const res = await hostBridge.send('calendar:importIcs', {});
      if (res.ok && res.data && !res.data.cancelled) {
        setStatusMessage(`Imported ${res.data.importedCount} event(s)`);
        await loadOccurrences();
      } else if (!res.ok) {
        setStatusMessage(res.errorMessage ?? 'ICS import failed');
      }
    } catch (err) {
      setStatusMessage(err instanceof Error ? err.message : 'ICS import failed');
    } finally {
      setModalDialogOpen(false);
    }
  };

  const handleScanDocument = async () => {
    setModalDialogOpen(true);
    setScanBusy(true);
    setStatusMessage(null);
    try {
      const res = await hostBridge.send('calendar:scanDocument', {});
      if (!res.ok) {
        setStatusMessage(res.errorMessage ?? 'Document scan failed');
        islandStore.getState().expand('agenda');
        return;
      }

      if (!res.data || res.data.cancelled) {
        return;
      }

      if (res.data.events.length === 0) {
        setStatusMessage(
          res.data.warnings?.[0] ?? 'No date/time schedule entries found in document.',
        );
        islandStore.getState().expand('agenda');
        return;
      }

      setScanReview({
        fileName: res.data.fileName,
        events: res.data.events,
        selected: res.data.events.map(() => true),
        warnings: res.data.warnings ?? [],
      });
      islandStore.getState().expand('agenda');
    } catch (err) {
      setStatusMessage(err instanceof Error ? err.message : 'Document scan failed');
      islandStore.getState().expand('agenda');
    } finally {
      setScanBusy(false);
      setModalDialogOpen(false);
    }
  };

  const handleConfirmScannedImport = async () => {
    const latestReview = islandStore.getState().agendaScanReview;
    if (!latestReview) {
      return;
    }

    let imported = 0;
    for (let i = 0; i < latestReview.events.length; i += 1) {
      if (!latestReview.selected[i]) {
        continue;
      }

      const ev = latestReview.events[i]!;
      const res = await hostBridge.send('data:crud', {
        entity: 'calendar',
        action: 'create',
        title: ev.title,
        notes: ev.notes,
        startAt: ev.startAt,
        endAt: ev.endAt,
        recurrence: ev.recurrence || 'none',
        reminderMinutes: 15,
      });
      if (res.ok) {
        imported += 1;
      }
    }

    setScanReview(null);
    setStatusMessage(`Added ${imported} scanned event(s) to Agenda`);
    await loadOccurrences();
  };

  const handleDeleteEvent = async (eventId: number) => {
    await hostBridge.send('data:crud', {
      entity: 'calendar',
      action: 'delete',
      id: eventId,
    });
    await loadOccurrences();
  };

  const monthLabel = new Date(viewMonth.year, viewMonth.month, 1).toLocaleDateString(locale, {
    month: 'long',
    year: 'numeric',
  });

  const selectedScanCount = scanReview
    ? scanReview.selected.filter(Boolean).length
    : 0;
  const allScanSelected = Boolean(
    scanReview && scanReview.events.length > 0 && selectedScanCount === scanReview.events.length,
  );

  return (
    <div className="space-y-2.5">
      {/* Header Controls */}
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-1">
          <button
            type="button"
            aria-label="Previous month"
            onClick={() => handleShiftMonth(-1)}
            className="p-1 rounded-lg hover:bg-white/10 text-white/70"
          >
            <ChevronLeft className="h-3.5 w-3.5" />
          </button>
          <span className="text-[12px] font-semibold text-white min-w-[110px] text-center">
            {monthLabel}
          </span>
          <button
            type="button"
            aria-label="Next month"
            onClick={() => handleShiftMonth(1)}
            className="p-1 rounded-lg hover:bg-white/10 text-white/70"
          >
            <ChevronRight className="h-3.5 w-3.5" />
          </button>
        </div>

        <div className="flex items-center gap-1.5">
          <button
            type="button"
            disabled={scanBusy}
            onClick={() => void handleScanDocument()}
            className="inline-flex items-center gap-1 rounded-lg bg-white/10 hover:bg-white/15 disabled:opacity-50 px-2 py-1 text-[10.5px] font-medium text-white/85"
          >
            <FileScan className="h-3 w-3" />
            <span>{scanBusy ? tr('agenda.scanning') : tr('agenda.scanDoc')}</span>
          </button>
          <button
            type="button"
            onClick={() => void handleImportIcs()}
            className="inline-flex items-center gap-1 rounded-lg bg-white/10 hover:bg-white/15 px-2 py-1 text-[10.5px] font-medium text-white/85"
          >
            <FileUp className="h-3 w-3" />
            <span>{tr('agenda.importIcs')}</span>
          </button>
          <button
            type="button"
            onClick={() => {
              if (showAddForm) {
                resetForm();
              } else {
                setEditingEventId(null);
                setTitle('');
                setNotes('');
                setDateStr(selectedDateKey);
                setShowAddForm(true);
              }
            }}
            className="inline-flex items-center gap-1 rounded-lg bg-[#0A84FF] hover:bg-[#1e90ff] px-2 py-1 text-[10.5px] font-semibold text-white"
          >
            <CalendarPlus className="h-3 w-3" />
            <span>{tr('agenda.addEvent')}</span>
          </button>
        </div>
      </div>

      {/* Monthly Mini-Grid (hidden while reviewing scanned schedule so review list has room) */}
      {!scanReview && (
        <div className="rounded-xl border border-white/10 bg-white/[0.03] p-2">
          <div className="grid grid-cols-7 gap-1 text-center text-[10px] text-white/45 pb-1">
            {WEEKDAY_KEYS.map((wk) => (
              <span key={wk}>{tr(wk)}</span>
            ))}
          </div>
          <div className="grid grid-cols-7 gap-1">
            {monthCells.map((cell, idx) => {
              if (!cell) {
                return <span key={`empty-${idx}`} className="h-6" />;
              }
              const key = formatLocalDateKey(cell);
              const isSelected = key === selectedDateKey;
              const isToday = key === todayKey;
              const hasEvent = eventDayKeys.has(key);

              return (
                <button
                  key={key}
                  type="button"
                  onClick={() => {
                    setSelectedDateKey(key);
                    setListView('day');
                  }}
                  className={`relative flex flex-col items-center justify-center h-6 rounded-md text-[11px] tabular-nums transition-colors ${
                    isSelected
                      ? 'bg-[#0A84FF] text-white font-semibold'
                      : isToday
                        ? 'bg-white/15 text-white font-semibold'
                        : 'text-white/80 hover:bg-white/10'
                  }`}
                >
                  <span>{cell.getDate()}</span>
                  {hasEvent && (
                    <span
                      className={`absolute bottom-0.5 h-1 w-1 rounded-full ${
                        isSelected ? 'bg-white' : 'bg-[#64D2FF]'
                      }`}
                    />
                  )}
                </button>
              );
            })}
          </div>
        </div>
      )}

      {/* Scanned PDF/Photo Schedule Review Panel */}
      {scanReview && (
        <div
          data-testid="scanned-schedule-review"
          className="rounded-xl border border-[#0A84FF]/40 bg-[#0A84FF]/10 p-2.5 space-y-2"
        >
          <div className="flex items-center justify-between gap-2 text-[11px]">
            <span className="font-semibold text-white truncate">
              {tr('agenda.reviewTitle')}{scanReview.fileName ? ` — ${scanReview.fileName}` : ''}
            </span>
            <div className="flex items-center gap-2 shrink-0">
              <button
                type="button"
                onClick={() => setAllScanSelection(!allScanSelected)}
                className="text-[10px] font-medium text-[#64D2FF] hover:text-white"
              >
                {allScanSelected ? tr('agenda.clear') : tr('agenda.selectAll')}
              </button>
              <span className="text-[10px] text-white/60 tabular-nums">
                {selectedScanCount}/{scanReview.events.length}
              </span>
            </div>
          </div>

          <div className="space-y-1 max-h-[240px] overflow-y-auto island-scroll">
            {scanReview.events.map((ev, idx) => {
              const weekdayLabel = formatShortWeekdayLabel(ev.startAt, locale);
              return (
                <label
                  key={`${ev.startAt}-${idx}`}
                  className="flex items-start gap-2 rounded-lg bg-black/35 px-2 py-1.5 text-[11px] cursor-pointer"
                >
                  <input
                    type="checkbox"
                    checked={scanReview.selected[idx] ?? false}
                    onChange={(e) => toggleScanSelection(idx, e.target.checked)}
                    className="mt-0.5 accent-[#0A84FF]"
                  />
                  <div className="min-w-0 flex-1">
                    <div className="font-medium text-white truncate">{ev.title}</div>
                    <div className="text-[10px] text-white/60 tabular-nums">
                      {weekdayLabel ? `${weekdayLabel} · ` : ''}
                      {formatLocalDateKey(new Date(ev.startAt))} · {formatTimeShort(ev.startAt)} – {formatTimeShort(ev.endAt)}
                      {ev.recurrence === 'weekly' ? ` · ${tr('agenda.weekly')}` : ''}
                    </div>
                    {ev.notes && ev.notes !== ev.title && (
                      <div className="text-[10px] text-white/45 truncate">{ev.notes}</div>
                    )}
                  </div>
                </label>
              );
            })}
          </div>

          <div className="flex items-center justify-end gap-1.5">
            <button
              type="button"
              onClick={() => setScanReview(null)}
              className="px-2 py-1 rounded-lg text-[10.5px] text-white/70 hover:text-white"
            >
              {tr('common.cancel')}
            </button>
            <button
              type="button"
              disabled={selectedScanCount === 0}
              onClick={() => void handleConfirmScannedImport()}
              className="px-2.5 py-1 rounded-lg bg-[#0A84FF] hover:bg-[#1e90ff] disabled:opacity-40 text-[10.5px] font-semibold text-white"
            >
              {`${tr('agenda.importSelected')} (${selectedScanCount})`}
            </button>
          </div>
        </div>
      )}

      {/* Quick-Add / Edit Event Form */}
      {showAddForm && (
        <div className="rounded-xl border border-white/15 bg-white/[0.05] p-2.5 space-y-2">
          <input
            type="text"
            placeholder={tr('agenda.eventTitlePlaceholder')}
            value={title}
            onFocus={() => setTyping(true)}
            onBlur={() => setTyping(false)}
            onChange={(e) => setTitle(e.target.value)}
            className="w-full rounded-lg bg-black/60 border border-white/15 px-2.5 py-1.5 text-[12px] text-white placeholder:text-white/40 focus:outline-none focus:border-[#0A84FF]"
          />
          <input
            type="text"
            placeholder={tr('agenda.notesPlaceholder')}
            value={notes}
            onFocus={() => setTyping(true)}
            onBlur={() => setTyping(false)}
            onChange={(e) => setNotes(e.target.value)}
            className="w-full rounded-lg bg-black/60 border border-white/15 px-2.5 py-1 text-[11px] text-white placeholder:text-white/40 focus:outline-none focus:border-[#0A84FF]"
          />
          <div className="grid grid-cols-3 gap-1.5">
            <input
              type="date"
              aria-label="Event date"
              value={dateStr}
              onFocus={() => setTyping(true)}
              onBlur={() => setTyping(false)}
              onChange={(e) => setDateStr(e.target.value)}
              className="rounded-lg bg-black/60 border border-white/15 px-2 py-1 text-[11px] text-white tabular-nums"
            />
            <input
              type="time"
              aria-label="Start time"
              value={startTime}
              onFocus={() => setTyping(true)}
              onBlur={() => setTyping(false)}
              onChange={(e) => setStartTime(e.target.value)}
              className="rounded-lg bg-black/60 border border-white/15 px-2 py-1 text-[11px] text-white tabular-nums"
            />
            <input
              type="time"
              aria-label="End time"
              value={endTime}
              onFocus={() => setTyping(true)}
              onBlur={() => setTyping(false)}
              onChange={(e) => setEndTime(e.target.value)}
              className="rounded-lg bg-black/60 border border-white/15 px-2 py-1 text-[11px] text-white tabular-nums"
            />
          </div>
          <div className="flex items-center justify-between gap-2">
            <div className="flex items-center gap-1.5">
              <select
                aria-label="Recurrence"
                value={recurrence}
                onChange={(e) =>
                  setRecurrence(e.target.value as 'none' | 'daily' | 'weekly')
                }
                className="rounded-lg bg-black/60 border border-white/15 px-2 py-1 text-[11px] text-white"
              >
                <option value="none">{tr('agenda.oneTime')}</option>
                <option value="daily">{tr('agenda.daily')}</option>
                <option value="weekly">{tr('agenda.weekly')}</option>
              </select>
              <select
                aria-label="Reminder lead time"
                value={reminderMinutes}
                onChange={(e) => setReminderMinutes(Number(e.target.value))}
                className="rounded-lg bg-black/60 border border-white/15 px-2 py-1 text-[11px] text-white tabular-nums"
              >
                <option value={5}>{tr('agenda.before5m')}</option>
                <option value={15}>{tr('agenda.before15m')}</option>
                <option value={30}>{tr('agenda.before30m')}</option>
                <option value={60}>{tr('agenda.before1h')}</option>
              </select>
            </div>
            <div className="flex items-center gap-1.5">
              <button
                type="button"
                onClick={resetForm}
                className="rounded-lg bg-white/10 hover:bg-white/15 px-2 py-1 text-[11px] text-white/80"
              >
                {tr('common.cancel')}
              </button>
              <button
                type="button"
                onClick={() => void handleSaveEvent()}
                className="rounded-lg bg-[#0A84FF] hover:bg-[#1e90ff] px-2.5 py-1 text-[11px] font-semibold text-white"
              >
                {editingEventId !== null ? tr('agenda.updateEvent') : tr('agenda.saveEvent')}
              </button>
            </div>
          </div>
        </div>
      )}

      {statusMessage && (
        <div className="text-[11px] text-[#64D2FF] px-1">{statusMessage}</div>
      )}

      {/* Selected Day / Upcoming Switcher */}
      <div className="flex items-center justify-between gap-2 px-0.5">
        <div className="inline-flex items-center gap-1 rounded-lg bg-white/[0.04] p-0.5 border border-white/10">
          <button
            type="button"
            onClick={() => setListView('day')}
            className={`rounded-md px-2 py-0.5 text-[10.5px] font-medium ${
              listView === 'day' ? 'bg-white/15 text-white' : 'text-white/55 hover:text-white'
            }`}
          >
            {tr('agenda.selectedDay')}
          </button>
          <button
            type="button"
            onClick={() => setListView('upcoming')}
            className={`rounded-md px-2 py-0.5 text-[10.5px] font-medium ${
              listView === 'upcoming' ? 'bg-white/15 text-white' : 'text-white/55 hover:text-white'
            }`}
          >
            {tr('agenda.upcoming')}
          </button>
        </div>
        <span className="text-[10.5px] text-white/45 tabular-nums">
          {listView === 'day' ? selectedDateKey : `${upcomingOccurrences.length} ${tr('agenda.upcoming').toLowerCase()}`}
        </span>
      </div>

      {/* Event List */}
      <div className="space-y-1.5">
        {visibleOccurrences.length === 0 ? (
          <div className="rounded-xl border border-white/10 bg-white/[0.02] px-3 py-3 text-center text-[11.5px] text-white/50">
            {listView === 'day'
              ? `${tr('agenda.noEventsDay')} ${selectedDateKey}`
              : tr('agenda.noEventsUpcoming')}
          </div>
        ) : (
          visibleOccurrences.map((occ, idx) => (
            <div
              key={`${occ.event.id}-${occ.startAt}-${idx}`}
              className="flex items-center justify-between gap-2 rounded-xl border border-white/10 bg-white/[0.04] px-3 py-2"
            >
              <div className="min-w-0">
                <div className="text-[12px] font-medium text-white truncate">
                  {occ.event.title}
                </div>
                {occ.event.notes && (
                  <div className="text-[10.5px] text-white/55 truncate">
                    {occ.event.notes}
                  </div>
                )}
                <div className="flex items-center gap-2 text-[10.5px] text-white/60 tabular-nums">
                  {listView === 'upcoming' && (
                    <span>{formatLocalDateKey(new Date(occ.startAt))}</span>
                  )}
                  <span>
                    {formatTimeShort(occ.startAt)} – {formatTimeShort(occ.endAt)}
                  </span>
                  {occ.event.recurrence !== 'none' && (
                    <span className="rounded bg-white/10 px-1.5 py-0.2 text-[9.5px] uppercase text-white/75">
                      {occ.event.recurrence === 'daily'
                        ? tr('agenda.daily')
                        : occ.event.recurrence === 'weekly'
                          ? tr('agenda.weekly')
                          : occ.event.recurrence}
                    </span>
                  )}
                  <span>{occ.event.reminderMinutes}m</span>
                </div>
              </div>
              <div className="flex items-center gap-1 shrink-0">
                <button
                  type="button"
                  aria-label={`Edit event ${occ.event.title}`}
                  onClick={() => handleStartEdit(occ)}
                  className="p-1 rounded-md text-white/45 hover:text-white hover:bg-white/10"
                >
                  <Edit3 className="h-3.5 w-3.5" />
                </button>
                <button
                  type="button"
                  aria-label={`Delete event ${occ.event.title}`}
                  onClick={() => void handleDeleteEvent(occ.event.id)}
                  className="p-1 rounded-md text-white/40 hover:text-[#FF453A] hover:bg-white/10"
                >
                  <Trash2 className="h-3.5 w-3.5" />
                </button>
              </div>
            </div>
          ))
        )}
      </div>
    </div>
  );
}
