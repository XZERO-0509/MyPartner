import { useCallback, useEffect, useState } from 'react';
import {
  Calendar,
  CalendarPlus,
  CheckCircle2,
  Circle,
  FileUp,
  ListChecks,
  ScanText,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { AiStudioTheme, AppLanguage, CalendarEvent, ChecklistItem } from '../bridge/types';
import { getLocaleForLanguage } from '../i18n/translations';
import { wt } from '../i18n/workspaceTranslations';

export interface AgendaWorkspaceViewProps {
  language?: AppLanguage;
  surfaceTheme: AiStudioTheme;
}

export function AgendaWorkspaceView({ language = 'en', surfaceTheme }: AgendaWorkspaceViewProps) {
  const isLight = surfaceTheme === 'light';
  const [events, setEvents] = useState<CalendarEvent[]>([]);
  const [tasks, setTasks] = useState<ChecklistItem[]>([]);
  const [title, setTitle] = useState('');
  const [startAt, setStartAt] = useState(() => new Date().toISOString().slice(0, 16));
  const [taskInput, setTaskInput] = useState('');
  const [statusMsg, setStatusMsg] = useState<string | null>(null);

  const loadData = useCallback(async () => {
    try {
      const [calRes, chkRes] = await Promise.all([
        hostBridge.send('data:crud', { entity: 'calendar', action: 'list' }),
        hostBridge.send('data:crud', { entity: 'checklist', action: 'list' }),
      ]);
      if (calRes.ok && Array.isArray(calRes.data)) {
        setEvents(calRes.data as CalendarEvent[]);
      }
      if (chkRes.ok && Array.isArray(chkRes.data)) {
        setTasks(chkRes.data as ChecklistItem[]);
      }
    } catch {
      // Ignore standalone mode cleanly.
    }
  }, []);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  const handleAddEvent = async () => {
    const clean = title.trim();
    if (!clean) {
      return;
    }
    const start = new Date(startAt);
    const validStart = Number.isNaN(start.getTime()) ? new Date() : start;
    const end = new Date(validStart.getTime() + 60 * 60 * 1000);
    const res = await hostBridge.send('data:crud', {
      entity: 'calendar',
      action: 'create',
      title: clean,
      startAt: validStart.toISOString(),
      endAt: end.toISOString(),
      reminderMinutes: 15,
    });
    if (res.ok) {
      setTitle('');
      setStatusMsg(wt(language, 'ws.agenda.eventAdded', { title: clean }));
      await loadData();
    }
  };

  const handleDeleteEvent = async (id: number) => {
    await hostBridge.send('data:crud', { entity: 'calendar', action: 'delete', id });
    await loadData();
  };

  const handleImportIcs = async () => {
    const res = await hostBridge.send('calendar:importIcs', {});
    if (res.ok && res.data && !res.data.cancelled) {
      setStatusMsg(wt(language, 'ws.agenda.icsImported', { count: res.data.importedCount }));
      await loadData();
    }
  };

  const handleScanDoc = async () => {
    const res = await hostBridge.send('calendar:scanDocument', {});
    if (res.ok && res.data && !res.data.cancelled) {
      const candidates = res.data.events ?? [];
      for (const cand of candidates.slice(0, 12)) {
        await hostBridge.send('data:crud', {
          entity: 'calendar',
          action: 'create',
          title: cand.title,
          notes: cand.notes,
          startAt: cand.startAt,
          endAt: cand.endAt,
          recurrence: cand.recurrence,
        });
      }
      setStatusMsg(wt(language, 'ws.agenda.docScanned', { count: candidates.length }));
      await loadData();
    }
  };

  const handleAddTask = async () => {
    const clean = taskInput.trim();
    if (!clean) {
      return;
    }
    await hostBridge.send('data:crud', { entity: 'checklist', action: 'create', text: clean });
    setTaskInput('');
    await loadData();
  };

  const handleToggleTask = async (task: ChecklistItem) => {
    await hostBridge.send('data:crud', {
      entity: 'checklist',
      action: 'update',
      id: task.id,
      text: task.text,
      completed: !task.completed,
      sortOrder: task.sortOrder,
    });
    await loadData();
  };

  const handleDeleteTask = async (id: number) => {
    await hostBridge.send('data:crud', { entity: 'checklist', action: 'delete', id });
    await loadData();
  };

  return (
    <div className="h-full min-h-0 flex flex-col gap-3">
      {/* Toolbar */}
      <div className="studio-card rounded-[20px] p-2.5 flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <Calendar className="h-4 w-4 text-sky-400" />
          <span className="text-xs font-semibold">{wt(language, 'ws.agenda.title')}</span>
        </div>

        <div className="flex items-center gap-1.5">
          <button
            type="button"
            onClick={() => void handleImportIcs()}
            className={`inline-flex items-center gap-1 rounded-full border px-3 py-1 text-xs font-medium ${
              isLight ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white' : 'border-white/15 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
            }`}
          >
            <FileUp className="h-3.5 w-3.5 text-sky-400" />
            <span>{wt(language, 'ws.agenda.importIcs')}</span>
          </button>
          <button
            type="button"
            onClick={() => void handleScanDoc()}
            className={`inline-flex items-center gap-1 rounded-full border px-3 py-1 text-xs font-medium ${
              isLight ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white' : 'border-white/15 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
            }`}
          >
            <ScanText className="h-3.5 w-3.5 text-emerald-400" />
            <span>{wt(language, 'ws.agenda.scanDoc')}</span>
          </button>
        </div>
      </div>

      {statusMsg && (
        <div className="rounded-xl border border-emerald-400/35 bg-emerald-500/15 px-3 py-1.5 text-xs text-emerald-300 flex items-center justify-between">
          <span>{statusMsg}</span>
          <button type="button" onClick={() => setStatusMsg(null)}>×</button>
        </div>
      )}

      <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-12 gap-3">
        {/* Calendar Events Pane */}
        <section className="studio-card md:col-span-7 rounded-[20px] p-3 flex flex-col min-h-0 gap-2.5">
          <div className="flex flex-wrap items-center gap-2">
            <input
              type="text"
              aria-label={wt(language, 'ws.agenda.eventTitleAria')}
              value={title}
              onChange={(e) => setTitle(e.target.value)}
              placeholder={wt(language, 'ws.agenda.eventPlaceholder')}
              className={`flex-1 min-w-[160px] rounded-xl border px-3 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/25 text-white'
              }`}
            />
            <input
              type="datetime-local"
              aria-label={wt(language, 'ws.agenda.startTimeAria')}
              value={startAt}
              onChange={(e) => setStartAt(e.target.value)}
              className={`rounded-xl border px-2.5 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/25 text-white'
              }`}
            />
            <button
              type="button"
              onClick={() => void handleAddEvent()}
              className="inline-flex items-center gap-1 rounded-xl bg-[#0A84FF] px-3 py-1.5 text-xs font-medium text-white"
            >
              <CalendarPlus className="h-3.5 w-3.5" />
              <span>{wt(language, 'ws.agenda.addBtn')}</span>
            </button>
          </div>

          <div className="flex-1 min-h-0 overflow-y-auto studio-scroll space-y-1.5 pr-1">
            {events.length === 0 ? (
              <p className="text-xs opacity-65 p-3">{wt(language, 'ws.agenda.eventsEmpty')}</p>
            ) : (
              events.map((ev) => (
                <div
                  key={ev.id}
                  className="rounded-xl border border-white/10 bg-white/[0.04] px-3 py-2 flex items-center justify-between gap-2"
                >
                  <div className="min-w-0">
                    <div className="text-xs font-semibold truncate">{ev.title}</div>
                    <div className="text-[10.5px] opacity-70">
                      {new Date(ev.startAt).toLocaleString(getLocaleForLanguage(language), {
                        weekday: 'short',
                        day: 'numeric',
                        month: 'short',
                        hour: '2-digit',
                        minute: '2-digit',
                      })}
                      {ev.notes ? ` · ${ev.notes}` : ''}
                    </div>
                  </div>
                  <button
                    type="button"
                    aria-label={`${wt(language, 'ws.agenda.deleteEventAria')} ${ev.title}`}
                    onClick={() => void handleDeleteEvent(ev.id)}
                    className="rounded-full p-1 opacity-65 hover:opacity-100 hover:text-rose-400"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
              ))
            )}
          </div>
        </section>

        {/* Checklist Tasks Pane */}
        <section className="studio-card md:col-span-5 rounded-[20px] p-3 flex flex-col min-h-0 gap-2.5">
          <div className="flex items-center gap-1.5 text-xs font-semibold">
            <ListChecks className="h-4 w-4 text-emerald-400" />
            <span>{wt(language, 'ws.agenda.checklistTitle', { count: tasks.length })}</span>
          </div>

          <div className="flex items-center gap-1.5">
            <input
              type="text"
              aria-label={wt(language, 'ws.agenda.taskAria')}
              value={taskInput}
              onChange={(e) => setTaskInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  void handleAddTask();
                }
              }}
              placeholder={wt(language, 'ws.agenda.taskPlaceholder')}
              className={`flex-1 rounded-xl border px-3 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/25 text-white'
              }`}
            />
            <button
              type="button"
              onClick={() => void handleAddTask()}
              className="rounded-xl bg-[#0A84FF] px-3 py-1.5 text-xs font-medium text-white"
            >
              +
            </button>
          </div>

          <div className="flex-1 min-h-0 overflow-y-auto studio-scroll space-y-1.5 pr-1">
            {tasks.length === 0 ? (
              <p className="text-xs opacity-65 p-2">{wt(language, 'ws.agenda.tasksEmpty')}</p>
            ) : (
              tasks.map((task) => (
                <div
                  key={task.id}
                  className="rounded-xl border border-white/10 bg-white/[0.04] px-2.5 py-2 flex items-center justify-between gap-2"
                >
                  <button
                    type="button"
                    onClick={() => void handleToggleTask(task)}
                    className="flex items-center gap-2 text-left min-w-0 flex-1"
                  >
                    {task.completed ? (
                      <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-400" />
                    ) : (
                      <Circle className="h-4 w-4 shrink-0 opacity-60" />
                    )}
                    <span className={`text-xs truncate ${task.completed ? 'line-through opacity-55' : ''}`}>
                      {task.text}
                    </span>
                  </button>
                  <button
                    type="button"
                    aria-label={`${wt(language, 'ws.agenda.deleteTaskAria')} ${task.text}`}
                    onClick={() => void handleDeleteTask(task.id)}
                    className="rounded-full p-1 opacity-60 hover:opacity-100 hover:text-rose-400"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
              ))
            )}
          </div>
        </section>
      </div>
    </div>
  );
}
