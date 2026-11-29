import { useEffect, useState } from 'react';
import {
  CheckCircle2,
  Flame,
  Pause,
  Play,
  RotateCcw,
  SkipForward,
  Target,
  Timer,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { ChecklistItem, PomodoroStats } from '../../bridge/types';
import { focusEngineStore, useFocusEngine, type PomodoroPhase } from '../../state/focusEngine';
import { islandStore, useIslandStore } from '../../state/islandStore';
import { formatClockSeconds, formatFocusMinutesLabel } from '../../utils/formatters';

const PHASE_OPTIONS: ReadonlyArray<{ id: PomodoroPhase; label: string }> = [
  { id: 'focus', label: 'Focus' },
  { id: 'shortBreak', label: 'Short Break' },
  { id: 'longBreak', label: 'Long Break' },
];

export function FocusTab() {
  const phase = useFocusEngine((s) => s.phase);
  const remainingSec = useFocusEngine((s) => s.remainingSec);
  const totalPhaseSec = useFocusEngine((s) => s.totalPhaseSec);
  const running = useFocusEngine((s) => s.running);
  const cycleCount = useFocusEngine((s) => s.cycleCount);
  const focusTaskText = useFocusEngine((s) => s.focusTaskText);
  const quickTimers = useFocusEngine((s) => s.quickTimers);
  const stopwatchSec = useFocusEngine((s) => s.stopwatchSec);
  const stopwatchRunning = useFocusEngine((s) => s.stopwatchRunning);
  const stopwatchLaps = useFocusEngine((s) => s.stopwatchLaps);

  const cyclesLimit = useIslandStore((s) => s.settings.pomodoroCyclesBeforeLongBreak || 4);
  const setActiveTab = useIslandStore((s) => s.setActiveTab);
  const setTyping = useIslandStore((s) => s.setTyping);

  const [customMinutes, setCustomMinutes] = useState('');
  const [stats, setStats] = useState<PomodoroStats>({
    totalSessions: 0,
    completedSessions: 0,
    totalFocusSeconds: 0,
    todayFocusSeconds: 0,
    weekFocusSeconds: 0,
  });

  useEffect(() => {
    let cancelled = false;

    const loadFocusData = async () => {
      const [checklistRes, statsRes] = await Promise.all([
        hostBridge.send('data:crud', { entity: 'checklist', action: 'list' }),
        hostBridge.send('data:crud', { entity: 'pomodoro', action: 'stats' }),
      ]);

      if (cancelled) {
        return;
      }

      if (checklistRes.ok && Array.isArray(checklistRes.data)) {
        const items = checklistRes.data as ChecklistItem[];
        const focused = items.find((i) => i.isFocusTask && !i.completed) ?? items.find((i) => i.isFocusTask);
        if (focused) {
          focusEngineStore.getState().setFocusTask(focused.id, focused.text);
        }
      }

      if (statsRes.ok && statsRes.data && typeof statsRes.data === 'object') {
        setStats(statsRes.data as PomodoroStats);
      }
    };

    void loadFocusData();
    return () => {
      cancelled = true;
      if (islandStore.getState().isTyping) {
        setTyping(false);
      }
    };
  }, [setTyping]);

  const handleAddCustomTimer = () => {
    const mins = Number.parseInt(customMinutes.trim(), 10);
    if (!Number.isFinite(mins) || mins <= 0) {
      return;
    }
    focusEngineStore.getState().startQuickTimer(Math.min(240, mins));
    setCustomMinutes('');
    setTyping(false);
  };

  const progressRatio = totalPhaseSec > 0 ? Math.max(0, Math.min(1, 1 - remainingSec / totalPhaseSec)) : 0;
  const activeCycleSlot = (cycleCount % cyclesLimit) + 1;

  return (
    <div className="space-y-3">
      {/* Phase Selector */}
      <div className="flex items-center justify-between gap-1 rounded-xl bg-white/[0.04] p-1 border border-white/10">
        {PHASE_OPTIONS.map((opt) => (
          <button
            key={opt.id}
            type="button"
            onClick={() => focusEngineStore.getState().selectPhase(opt.id)}
            className={`flex-1 rounded-lg py-1 text-[11px] font-medium transition-colors ${
              phase === opt.id
                ? 'bg-white/15 text-white'
                : 'text-white/55 hover:text-white/85'
            }`}
          >
            {opt.label}
          </button>
        ))}
      </div>

      {/* Main Countdown & Controls */}
      <div className="rounded-2xl border border-white/10 bg-white/[0.04] p-3 space-y-2.5">
        <div className="flex items-center justify-between">
          <div>
            <div className="text-[28px] leading-none font-bold tracking-tight text-white tabular-nums">
              {formatClockSeconds(remainingSec)}
            </div>
            <div className="mt-1 flex items-center gap-1.5 text-[11px] text-white/60 tabular-nums">
              <span>Cycle {activeCycleSlot}/{cyclesLimit}</span>
              <span className="inline-flex gap-1">
                {Array.from({ length: cyclesLimit }, (_, i) => (
                  <span
                    key={i}
                    className={`h-1.5 w-1.5 rounded-full ${
                      i < (cycleCount % cyclesLimit)
                        ? 'bg-[#FF453A]'
                        : i === (cycleCount % cyclesLimit) && running
                          ? 'bg-[#FF9F0A]'
                          : 'bg-white/20'
                    }`}
                  />
                ))}
              </span>
            </div>
          </div>

          <div className="flex items-center gap-1.5">
            <button
              type="button"
              aria-label={running ? 'Pause' : 'Start'}
              onClick={() =>
                running
                  ? focusEngineStore.getState().pausePomodoro()
                  : focusEngineStore.getState().startPomodoro()
              }
              className="flex items-center gap-1.5 rounded-full bg-[#FF453A] hover:bg-[#ff5a50] px-3.5 py-1.5 text-[12px] font-semibold text-white transition-colors"
            >
              {running ? <Pause className="h-3.5 w-3.5" /> : <Play className="h-3.5 w-3.5" />}
              <span>{running ? 'Pause' : 'Start'}</span>
            </button>
            <button
              type="button"
              aria-label="Reset timer"
              onClick={() => focusEngineStore.getState().resetPomodoro()}
              className="p-2 rounded-full bg-white/10 hover:bg-white/15 text-white/80 transition-colors"
            >
              <RotateCcw className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              aria-label="Skip phase"
              onClick={() => focusEngineStore.getState().skipPomodoroPhase()}
              className="p-2 rounded-full bg-white/10 hover:bg-white/15 text-white/80 transition-colors"
            >
              <SkipForward className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>

        <div className="h-1.5 w-full rounded-full bg-white/10 overflow-hidden">
          <div
            className="h-full rounded-full bg-[#FF453A] transition-all duration-300"
            style={{ width: `${Math.round(progressRatio * 100)}%` }}
          />
        </div>
      </div>

      {/* Linked Current Focus Task */}
      <div className="flex items-center justify-between rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2">
        <div className="flex items-center gap-2 min-w-0">
          <Target className="h-4 w-4 text-[#FF9F0A] shrink-0" />
          <div className="min-w-0">
            <div className="text-[10px] uppercase tracking-wider text-white/45">
              Current Focus Task
            </div>
            <div className="text-[12px] font-medium text-white truncate">
              {focusTaskText ?? 'No focus task linked'}
            </div>
          </div>
        </div>
        <button
          type="button"
          onClick={() => setActiveTab('notes')}
          className="text-[11px] text-[#64D2FF] hover:underline shrink-0"
        >
          Pick Task
        </button>
      </div>

      {/* Daily / Weekly Stats */}
      <div className="grid grid-cols-3 gap-2">
        <div className="rounded-xl border border-white/10 bg-white/[0.03] px-2.5 py-2">
          <div className="flex items-center gap-1 text-[10px] text-white/50">
            <CheckCircle2 className="h-3 w-3 text-[#30D158]" />
            <span>Sessions</span>
          </div>
          <div className="mt-0.5 text-[13px] font-semibold text-white tabular-nums">
            {stats.completedSessions}
          </div>
        </div>
        <div className="rounded-xl border border-white/10 bg-white/[0.03] px-2.5 py-2">
          <div className="flex items-center gap-1 text-[10px] text-white/50">
            <Flame className="h-3 w-3 text-[#FF9F0A]" />
            <span>Today</span>
          </div>
          <div className="mt-0.5 text-[13px] font-semibold text-white tabular-nums">
            {formatFocusMinutesLabel(stats.todayFocusSeconds)}
          </div>
        </div>
        <div className="rounded-xl border border-white/10 bg-white/[0.03] px-2.5 py-2">
          <div className="flex items-center gap-1 text-[10px] text-white/50">
            <Timer className="h-3 w-3 text-[#64D2FF]" />
            <span>This Week</span>
          </div>
          <div className="mt-0.5 text-[13px] font-semibold text-white tabular-nums">
            {formatFocusMinutesLabel(stats.weekFocusSeconds)}
          </div>
        </div>
      </div>

      {/* Quick Timers & Stopwatch Strip */}
      <div className="rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2 space-y-2">
        <div className="flex items-center justify-between gap-2 flex-wrap">
          <span className="text-[11px] font-medium text-white/65">Quick Timers</span>
          <div className="flex items-center gap-1">
            {[5, 10, 15, 30].map((mins) => (
              <button
                key={mins}
                type="button"
                onClick={() => focusEngineStore.getState().startQuickTimer(mins)}
                className="rounded-md bg-white/10 hover:bg-white/20 px-2 py-0.5 text-[10.5px] font-medium text-white tabular-nums transition-colors"
              >
                +{mins}m
              </button>
            ))}
            <input
              type="number"
              min={1}
              max={240}
              placeholder="Min"
              aria-label="Custom timer minutes"
              value={customMinutes}
              onFocus={() => setTyping(true)}
              onBlur={() => setTyping(false)}
              onChange={(e) => setCustomMinutes(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  handleAddCustomTimer();
                }
              }}
              className="w-11 rounded-md bg-black/60 border border-white/15 px-1.5 py-0.5 text-[10.5px] text-white tabular-nums focus:outline-none focus:border-[#0A84FF]"
            />
            <button
              type="button"
              aria-label="Add custom timer"
              onClick={handleAddCustomTimer}
              className="rounded-md bg-[#FF9F0A]/25 hover:bg-[#FF9F0A]/40 px-1.5 py-0.5 text-[10.5px] font-medium text-[#FF9F0A]"
            >
              Set
            </button>
          </div>
        </div>

        {quickTimers.map((t) => (
          <div key={t.id} className="flex items-center justify-between text-[11.5px]">
            <span className="text-white/85 truncate">{t.label}</span>
            <div className="flex items-center gap-2">
              <span className="tabular-nums text-[#FF9F0A] font-semibold">
                {formatClockSeconds(t.remainingSec)}
              </span>
              <button
                type="button"
                onClick={() => focusEngineStore.getState().toggleQuickTimer(t.id)}
                className="text-[10.5px] text-white/65 hover:text-white"
              >
                {t.running ? 'Pause' : 'Resume'}
              </button>
              <button
                type="button"
                onClick={() => focusEngineStore.getState().removeQuickTimer(t.id)}
                className="text-[10.5px] text-white/45 hover:text-[#FF453A]"
              >
                ×
              </button>
            </div>
          </div>
        ))}

        <div className="pt-1 border-t border-white/10 space-y-1.5">
          <div className="flex items-center justify-between text-[11.5px]">
            <span className="text-white/65">Stopwatch</span>
            <div className="flex items-center gap-1.5">
              <span className="tabular-nums font-semibold text-[#64D2FF]">
                {formatClockSeconds(stopwatchSec)}
              </span>
              <button
                type="button"
                onClick={() => focusEngineStore.getState().toggleStopwatch()}
                className="rounded bg-white/10 hover:bg-white/20 px-2 py-0.5 text-[10.5px] text-white"
              >
                {stopwatchRunning ? 'Stop' : 'Go'}
              </button>
              <button
                type="button"
                onClick={() => focusEngineStore.getState().lapStopwatch()}
                className="rounded bg-white/10 hover:bg-white/20 px-2 py-0.5 text-[10.5px] text-white/85"
              >
                Lap
              </button>
              <button
                type="button"
                onClick={() => focusEngineStore.getState().resetStopwatch()}
                className="text-[10.5px] text-white/50 hover:text-white"
              >
                Clear
              </button>
            </div>
          </div>

          {stopwatchLaps.length > 0 && (
            <div className="flex flex-wrap gap-1.5 text-[10px] text-white/70 tabular-nums">
              {stopwatchLaps.map((lapSec, idx) => (
                <span
                  key={`${idx}-${lapSec}`}
                  className="rounded bg-white/[0.06] px-1.5 py-0.5"
                >
                  Lap {stopwatchLaps.length - idx}: {formatClockSeconds(lapSec)}
                </span>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
