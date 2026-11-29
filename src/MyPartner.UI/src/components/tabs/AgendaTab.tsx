import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  CalendarPlus,
  ChevronLeft,
  ChevronRight,
  FileUp,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { CalendarOccurrence } from '../../bridge/types';
import { islandStore, useIslandStore } from '../../state/islandStore';
import { formatLocalDateKey, formatTimeShort } from '../../utils/formatters';

const WEEKDAYS = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su'];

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
  const setTyping = useIslandStore((s) => s.setTyping);
  const today = useMemo(() => new Date(), []);
  const todayKey = formatLocalDateKey(today);

  const [viewMonth, setViewMonth] = useState(() => ({
    year: today.getFullYear(),
    month: today.getMonth(),
  }));
  const [selectedDateKey, setSelectedDateKey] = useState<string>(todayKey);
  const [occurrences, setOccurrences] = useState<CalendarOccurrence[]>([]);
  const [showAddForm, setShowAddForm] = useState(false);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  const [title, setTitle] = useState('');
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

  const visibleOccurrences = useMemo(() => {
    const matchingSelected = occurrences.filter((occ) => {
      const d = new Date(occ.startAt);
      return !Number.isNaN(d.getTime()) && formatLocalDateKey(d) === selectedDateKey;
    });
    if (matchingSelected.length > 0) {
      return matchingSelected;
    }
    return occurrences.slice(0, 8);
  }, [occurrences, selectedDateKey]);

  const handleShiftMonth = (delta: number) => {
    setViewMonth((prev) => {
      const next = new Date(prev.year, prev.month + delta, 1);
      return { year: next.getFullYear(), month: next.getMonth() };
    });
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

    await hostBridge.send('data:crud', {
      entity: 'calendar',
      action: 'create',
      title: trimmed,
      notes: '',
      startAt: safeStart.toISOString(),
      endAt: safeEnd.toISOString(),
      recurrence,
      reminderMinutes,
    });

    setTitle('');
    setShowAddForm(false);
    setTyping(false);
    await loadOccurrences();
  };

  const handleImportIcs = async () => {
    const res = await hostBridge.send('calendar:importIcs', {});
    if (res.ok && res.data && !res.data.cancelled) {
      setStatusMessage(`Imported ${res.data.importedCount} event(s)`);
      await loadOccurrences();
    } else if (!res.ok) {
      setStatusMessage(res.errorMessage ?? 'ICS import failed');
    }
  };

  const handleDeleteEvent = async (eventId: number) => {
    await hostBridge.send('data:crud', {
      entity: 'calendar',
      action: 'delete',
      id: eventId,
    });
    await loadOccurrences();
  };

  const monthLabel = new Date(viewMonth.year, viewMonth.month, 1).toLocaleDateString([], {
    month: 'long',
    year: 'numeric',
  });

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
            onClick={() => void handleImportIcs()}
            className="inline-flex items-center gap-1 rounded-lg bg-white/10 hover:bg-white/15 px-2 py-1 text-[10.5px] font-medium text-white/85"
          >
            <FileUp className="h-3 w-3" />
            <span>Import .ics</span>
          </button>
          <button
            type="button"
            onClick={() => {
              setDateStr(selectedDateKey);
              setShowAddForm((v) => !v);
            }}
            className="inline-flex items-center gap-1 rounded-lg bg-[#0A84FF] hover:bg-[#1e90ff] px-2 py-1 text-[10.5px] font-semibold text-white"
          >
            <CalendarPlus className="h-3 w-3" />
            <span>+ Event</span>
          </button>
        </div>
      </div>

      {/* Monthly Mini-Grid */}
      <div className="rounded-xl border border-white/10 bg-white/[0.03] p-2">
        <div className="grid grid-cols-7 gap-1 text-center text-[10px] text-white/45 pb-1">
          {WEEKDAYS.map((wd) => (
            <span key={wd}>{wd}</span>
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
                onClick={() => setSelectedDateKey(key)}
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

      {/* Quick-Add Event Form */}
      {showAddForm && (
        <div className="rounded-xl border border-white/15 bg-white/[0.05] p-2.5 space-y-2">
          <input
            type="text"
            placeholder="Event title"
            value={title}
            onFocus={() => setTyping(true)}
            onBlur={() => setTyping(false)}
            onChange={(e) => setTitle(e.target.value)}
            className="w-full rounded-lg bg-black/60 border border-white/15 px-2.5 py-1.5 text-[12px] text-white placeholder:text-white/40 focus:outline-none focus:border-[#0A84FF]"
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
                <option value="none">One-time</option>
                <option value="daily">Daily</option>
                <option value="weekly">Weekly</option>
              </select>
              <select
                aria-label="Reminder lead time"
                value={reminderMinutes}
                onChange={(e) => setReminderMinutes(Number(e.target.value))}
                className="rounded-lg bg-black/60 border border-white/15 px-2 py-1 text-[11px] text-white tabular-nums"
              >
                <option value={5}>5m before</option>
                <option value={15}>15m before</option>
                <option value={30}>30m before</option>
                <option value={60}>1h before</option>
              </select>
            </div>
            <button
              type="button"
              onClick={() => void handleSaveEvent()}
              className="rounded-lg bg-[#0A84FF] hover:bg-[#1e90ff] px-2.5 py-1 text-[11px] font-semibold text-white"
            >
              Save Event
            </button>
          </div>
        </div>
      )}

      {statusMessage && (
        <div className="text-[11px] text-[#64D2FF] px-1">{statusMessage}</div>
      )}

      {/* Today & Upcoming List */}
      <div className="space-y-1.5">
        {visibleOccurrences.length === 0 ? (
          <div className="rounded-xl border border-white/10 bg-white/[0.02] px-3 py-3 text-center text-[11.5px] text-white/50">
            No scheduled events for {selectedDateKey}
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
                <div className="flex items-center gap-2 text-[10.5px] text-white/60 tabular-nums">
                  <span>
                    {formatTimeShort(occ.startAt)} – {formatTimeShort(occ.endAt)}
                  </span>
                  {occ.event.recurrence !== 'none' && (
                    <span className="rounded bg-white/10 px-1.5 py-0.2 text-[9.5px] uppercase text-white/75">
                      {occ.event.recurrence}
                    </span>
                  )}
                  <span>{occ.event.reminderMinutes}m</span>
                </div>
              </div>
              <button
                type="button"
                aria-label={`Delete event ${occ.event.title}`}
                onClick={() => void handleDeleteEvent(occ.event.id)}
                className="p-1 rounded-md text-white/40 hover:text-[#FF453A] hover:bg-white/10 shrink-0"
              >
                <Trash2 className="h-3.5 w-3.5" />
              </button>
            </div>
          ))
        )}
      </div>
    </div>
  );
}
