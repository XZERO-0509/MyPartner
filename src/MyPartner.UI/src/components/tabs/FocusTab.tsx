import { useEffect, useState } from 'react';
import {
  AlarmClock,
  CheckCircle2,
  CloudRain,
  Coffee,
  Disc3,
  Flame,
  Music2,
  Pause,
  Play,
  Plus,
  RotateCcw,
  SkipForward,
  SlidersHorizontal,
  Sparkles,
  Target,
  Timer,
  Trash2,
  Volume2,
  VolumeX,
  Waves,
  Wind,
  X,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type {
  ChecklistItem,
  PomodoroStats,
  TimerAlarmItem,
} from '../../bridge/types';
import { focusEngineStore, useFocusEngine, type PomodoroPhase } from '../../state/focusEngine';
import type { SoundscapeId } from '../../utils/soundscapeEngine';
import { useI18n, type TranslationKey } from '../../i18n/translations';
import { islandStore, useIslandStore } from '../../state/islandStore';
import {
  formatClockSeconds,
  formatFocusMinutesLabel,
  formatTimeShort,
} from '../../utils/formatters';

const PHASE_OPTIONS: ReadonlyArray<{ id: PomodoroPhase; labelKey: TranslationKey }> = [
  { id: 'focus', labelKey: 'focus.phaseFocus' },
  { id: 'shortBreak', labelKey: 'focus.phaseShortBreak' },
  { id: 'longBreak', labelKey: 'focus.phaseLongBreak' },
];

const WEEKDAY_OPTIONS: ReadonlyArray<{ key: string; labelKey: TranslationKey }> = [
  { key: 'mon', labelKey: 'weekday.mon' },
  { key: 'tue', labelKey: 'weekday.tue' },
  { key: 'wed', labelKey: 'weekday.wed' },
  { key: 'thu', labelKey: 'weekday.thu' },
  { key: 'fri', labelKey: 'weekday.fri' },
  { key: 'sat', labelKey: 'weekday.sat' },
  { key: 'sun', labelKey: 'weekday.sun' },
];

const DAY_KEY_TO_INDEX: Record<string, number> = {
  sun: 0,
  mon: 1,
  tue: 2,
  wed: 3,
  thu: 4,
  fri: 5,
  sat: 6,
};

type AlarmRecurrenceMode = 'once' | 'daily' | 'weekdays' | 'custom';

function computeNextAlarmTargetIso(
  hhmm: string,
  recurrenceJson: string | null,
  now: Date = new Date(),
): string {
  const match = /^(\d{1,2}):(\d{2})$/.exec(hhmm.trim());
  const hh = match ? Math.min(23, Math.max(0, Number.parseInt(match[1]!, 10))) : 8;
  const mm = match ? Math.min(59, Math.max(0, Number.parseInt(match[2]!, 10))) : 0;

  const candidate = new Date(
    now.getFullYear(),
    now.getMonth(),
    now.getDate(),
    hh,
    mm,
    0,
    0,
  );
  if (candidate.getTime() <= now.getTime()) {
    candidate.setDate(candidate.getDate() + 1);
  }

  if (recurrenceJson && recurrenceJson !== 'daily') {
    try {
      const parsed = JSON.parse(recurrenceJson) as unknown;
      if (Array.isArray(parsed)) {
        const allowedDays = new Set(
          parsed
            .map((d) => (typeof d === 'string' ? DAY_KEY_TO_INDEX[d.toLowerCase()] : undefined))
            .filter((n): n is number => n !== undefined),
        );
        if (allowedDays.size > 0) {
          for (let i = 0; i < 8 && !allowedDays.has(candidate.getDay()); i += 1) {
            candidate.setDate(candidate.getDate() + 1);
          }
        }
      }
    } catch {
      // Fall back to next calendar day if recurrence JSON cannot be parsed.
    }
  }

  return candidate.toISOString();
}

function formatAlarmRecurrenceBadge(
  recurrenceJson: string | null | undefined,
  tr: (key: TranslationKey) => string,
): string {
  if (!recurrenceJson || !recurrenceJson.trim()) {
    return tr('focus.once');
  }
  const trimmed = recurrenceJson.trim();
  if (trimmed.toLowerCase() === 'daily') {
    return tr('focus.daily');
  }
  try {
    const parsed = JSON.parse(trimmed) as unknown;
    if (Array.isArray(parsed) && parsed.length > 0) {
      const labels = parsed
        .filter((d): d is string => typeof d === 'string')
        .map((d) => {
          const match = WEEKDAY_OPTIONS.find((w) => w.key === d.toLowerCase());
          return match ? tr(match.labelKey) : d;
        });
      if (labels.length > 0) {
        return labels.join(' ');
      }
    }
  } catch {
    // Ignore invalid JSON.
  }
  return tr('focus.recurring');
}

export function FocusTab() {
  const tr = useI18n();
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
  const soundscapePlaying = useFocusEngine((s) => s.soundscapePlaying);
  const soundscapeVolume = useFocusEngine((s) => s.soundscapeVolume);
  const soundscapeAutoWithFocus = useFocusEngine((s) => s.soundscapeAutoWithFocus);
  const soundscapeActiveChannels = useFocusEngine((s) => s.soundscapeActiveChannels);
  const soundscapeChannelVolumes = useFocusEngine((s) => s.soundscapeChannelVolumes);
  const [showAllMixerSliders, setShowAllMixerSliders] = useState(false);

  const timersAlarms = useIslandStore((s) => s.timersAlarms);
  const setTimersAlarms = useIslandStore((s) => s.setTimersAlarms);
  const modulePomodoroEnabled = useIslandStore((s) => s.settings.modulePomodoroEnabled);
  const moduleTimersAlarmsEnabled = useIslandStore((s) => s.settings.moduleTimersAlarmsEnabled);
  const moduleNotesEnabled = useIslandStore((s) => s.settings.moduleNotesEnabled);
  const cyclesLimit = useIslandStore((s) => s.settings.pomodoroCyclesBeforeLongBreak || 4);
  const setActiveTab = useIslandStore((s) => s.setActiveTab);
  const setTyping = useIslandStore((s) => s.setTyping);

  const [customMinutes, setCustomMinutes] = useState('');
  const [alarmTime, setAlarmTime] = useState('08:00');
  const [alarmLabel, setAlarmLabel] = useState('');
  const [alarmRecurrenceMode, setAlarmRecurrenceMode] = useState<AlarmRecurrenceMode>('once');
  const [alarmCustomDays, setAlarmCustomDays] = useState<string[]>([
    'mon',
    'tue',
    'wed',
    'thu',
    'fri',
  ]);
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
      try {
        const [checklistRes, statsRes, alarmsRes] = await Promise.all([
          modulePomodoroEnabled
            ? hostBridge.send('data:crud', { entity: 'checklist', action: 'list' })
            : Promise.resolve(null),
          modulePomodoroEnabled
            ? hostBridge.send('data:crud', { entity: 'pomodoro', action: 'stats' })
            : Promise.resolve(null),
          moduleTimersAlarmsEnabled
            ? hostBridge.send('data:crud', { entity: 'timerAlarm', action: 'list' })
            : Promise.resolve(null),
        ]);

        if (cancelled) {
          return;
        }

        if (checklistRes?.ok && Array.isArray(checklistRes.data)) {
          const items = checklistRes.data as ChecklistItem[];
          const focused = items.find((i) => i.isFocusTask && !i.completed) ?? items.find((i) => i.isFocusTask);
          if (focused) {
            focusEngineStore.getState().setFocusTask(focused.id, focused.text);
          }
        }

        if (statsRes?.ok && statsRes.data && typeof statsRes.data === 'object') {
          setStats(statsRes.data as PomodoroStats);
        }

        if (alarmsRes?.ok && Array.isArray(alarmsRes.data)) {
          setTimersAlarms(alarmsRes.data as TimerAlarmItem[]);
        }
      } catch {
        // Ignore bridge disposal errors during unmount/shutdown.
      }
    };

    void loadFocusData();
    return () => {
      cancelled = true;
      if (islandStore.getState().isTyping) {
        setTyping(false);
      }
    };
  }, [modulePomodoroEnabled, moduleTimersAlarmsEnabled, setTimersAlarms, setTyping]);

  const handleAddCustomTimer = () => {
    const mins = Number.parseInt(customMinutes.trim(), 10);
    if (!Number.isFinite(mins) || mins <= 0) {
      return;
    }
    focusEngineStore.getState().startQuickTimer(Math.min(240, mins));
    setCustomMinutes('');
    setTyping(false);
  };

  const handleToggleDay = (dayKey: string) => {
    setAlarmCustomDays((prev) =>
      prev.includes(dayKey) ? prev.filter((d) => d !== dayKey) : [...prev, dayKey],
    );
  };

  const handleCreateAlarm = async () => {
    if (!alarmTime.trim()) {
      return;
    }

    let recurrenceJson: string | null = null;
    if (alarmRecurrenceMode === 'daily') {
      recurrenceJson = 'daily';
    } else if (alarmRecurrenceMode === 'weekdays') {
      recurrenceJson = JSON.stringify(['mon', 'tue', 'wed', 'thu', 'fri']);
    } else if (alarmRecurrenceMode === 'custom' && alarmCustomDays.length > 0) {
      recurrenceJson = JSON.stringify(alarmCustomDays);
    }

    const targetTime = computeNextAlarmTargetIso(alarmTime, recurrenceJson);
    const label = alarmLabel.trim() || tr('focus.alarmDefault');

    try {
      const res = await hostBridge.send('data:crud', {
        entity: 'timerAlarm',
        action: 'create',
        kind: 'alarm',
        label,
        durationSec: null,
        targetTime,
        recurrenceJson,
        enabled: true,
      });

      if (res.ok && res.data && typeof res.data === 'object') {
        const created = res.data as TimerAlarmItem;
        const curr = islandStore.getState().timersAlarms;
        if (!curr.some((item) => item.id === created.id)) {
          setTimersAlarms([...curr, created]);
        }
      }

      setAlarmLabel('');
      setTyping(false);
    } catch {
      // Ignore bridge disposal errors.
    }
  };

  const handleToggleAlarm = async (alarm: TimerAlarmItem) => {
    const nextEnabled = !alarm.enabled;
    let nextTargetTime: string | undefined;
    if (nextEnabled) {
      const existingMs = alarm.targetTime ? new Date(alarm.targetTime).getTime() : NaN;
      if (!Number.isFinite(existingMs) || existingMs <= Date.now()) {
        const hhmm = alarm.targetTime ? formatTimeShort(alarm.targetTime) : '08:00';
        nextTargetTime = computeNextAlarmTargetIso(hhmm || '08:00', alarm.recurrenceJson ?? null);
      }
    }

    setTimersAlarms(
      islandStore.getState().timersAlarms.map((item) =>
        item.id === alarm.id
          ? {
              ...item,
              enabled: nextEnabled,
              ...(nextTargetTime ? { targetTime: nextTargetTime } : {}),
            }
          : item,
      ),
    );

    await hostBridge
      .send('data:crud', {
        entity: 'timerAlarm',
        action: 'update',
        id: alarm.id,
        enabled: nextEnabled,
        ...(nextTargetTime ? { targetTime: nextTargetTime } : {}),
      })
      .catch(() => {});
  };

  const handleDeleteAlarm = async (alarmId: number) => {
    setTimersAlarms(islandStore.getState().timersAlarms.filter((item) => item.id !== alarmId));
    await hostBridge
      .send('data:crud', {
        entity: 'timerAlarm',
        action: 'delete',
        id: alarmId,
      })
      .catch(() => {});
  };

  const alarms = timersAlarms.filter((item) => item.kind === 'alarm');
  const progressRatio = totalPhaseSec > 0 ? Math.max(0, Math.min(1, 1 - remainingSec / totalPhaseSec)) : 0;
  const activeCycleSlot = (cycleCount % cyclesLimit) + 1;

  return (
    <div className="space-y-3">
      {modulePomodoroEnabled && (
        <>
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
                {tr(opt.labelKey)}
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
                  <span>{tr('focus.cycle')} {activeCycleSlot}/{cyclesLimit}</span>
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
                  onClick={() =>
                    running
                      ? focusEngineStore.getState().pausePomodoro()
                      : focusEngineStore.getState().startPomodoro()
                  }
                  className="flex items-center gap-1.5 rounded-full bg-[#FF453A] hover:bg-[#ff5a50] px-3.5 py-1.5 text-[12px] font-semibold text-white transition-colors"
                >
                  {running ? <Pause className="h-3.5 w-3.5" /> : <Play className="h-3.5 w-3.5" />}
                  <span>{running ? tr('focus.pause') : tr('focus.start')}</span>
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
                  {tr('focus.currentFocusTask')}
                </div>
                <div className="text-[12px] font-medium text-white truncate">
                  {focusTaskText ?? tr('focus.noFocusTask')}
                </div>
              </div>
            </div>
            {moduleNotesEnabled && (
              <button
                type="button"
                onClick={() => setActiveTab('notes')}
                className="text-[11px] text-[#64D2FF] hover:underline shrink-0"
              >
                {tr('focus.pickTask')}
              </button>
            )}
          </div>

          {/* Daily / Weekly Stats */}
          <div className="grid grid-cols-3 gap-2">
            <div className="rounded-xl border border-white/10 bg-white/[0.03] px-2.5 py-2">
              <div className="flex items-center gap-1 text-[10px] text-white/50">
                <CheckCircle2 className="h-3 w-3 text-[#30D158]" />
                <span>{tr('focus.sessions')}</span>
              </div>
              <div className="mt-0.5 text-[13px] font-semibold text-white tabular-nums">
                {stats.completedSessions}
              </div>
            </div>
            <div className="rounded-xl border border-white/10 bg-white/[0.03] px-2.5 py-2">
              <div className="flex items-center gap-1 text-[10px] text-white/50">
                <Flame className="h-3 w-3 text-[#FF9F0A]" />
                <span>{tr('focus.today')}</span>
              </div>
              <div className="mt-0.5 text-[13px] font-semibold text-white tabular-nums">
                {formatFocusMinutesLabel(stats.todayFocusSeconds)}
              </div>
            </div>
            <div className="rounded-xl border border-white/10 bg-white/[0.03] px-2.5 py-2">
              <div className="flex items-center gap-1 text-[10px] text-white/50">
                <Timer className="h-3 w-3 text-[#64D2FF]" />
                <span>{tr('focus.thisWeek')}</span>
              </div>
              <div className="mt-0.5 text-[13px] font-semibold text-white tabular-nums">
                {formatFocusMinutesLabel(stats.weekFocusSeconds)}
              </div>
            </div>
          </div>

          {/* Focus Soundscape & Music Mixer */}
          {(() => {
            const channels: ReadonlyArray<{ id: SoundscapeId; label: string; Icon: typeof CloudRain; accent: string }> = [
              { id: 'rain', label: tr('focus.soundRain'), Icon: CloudRain, accent: '#64D2FF' },
              { id: 'brown', label: tr('focus.soundBrown'), Icon: Waves, accent: '#BF9B7A' },
              { id: 'white', label: tr('focus.soundWhite'), Icon: Wind, accent: '#A8C7FA' },
              { id: 'cafe', label: tr('focus.soundCafe'), Icon: Coffee, accent: '#FFD60A' },
              { id: 'lofi', label: tr('focus.soundLofi'), Icon: Disc3, accent: '#C084FC' },
              { id: 'relax', label: tr('focus.soundRelax'), Icon: Sparkles, accent: '#30D158' },
              { id: 'jazz', label: tr('focus.soundJazz'), Icon: Music2, accent: '#FF9F0A' },
            ];
            const mixerRows = showAllMixerSliders
              ? channels
              : channels.filter((c) => soundscapeActiveChannels.includes(c.id));

            return (
              <div
                data-testid="focus-soundscape-card"
                className="rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2.5 space-y-2"
              >
                <div className="flex items-center justify-between gap-2">
                  <span className="inline-flex items-center gap-1.5 text-[11px] font-medium text-white/85">
                    <Waves className="h-3.5 w-3.5 text-[#64D2FF]" />
                    <span>{tr('focus.soundscape')}</span>
                    {soundscapeActiveChannels.length > 1 && (
                      <span className="rounded-full bg-[#64D2FF]/15 px-1.5 py-0.2 text-[9.5px] font-semibold text-[#64D2FF] tabular-nums">
                        {soundscapeActiveChannels.length}
                      </span>
                    )}
                  </span>
                  <div className="flex items-center gap-1">
                    <button
                      type="button"
                      aria-pressed={showAllMixerSliders}
                      aria-label={tr('focus.soundMixer')}
                      onClick={() => setShowAllMixerSliders((v) => !v)}
                      className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[9.5px] font-medium border transition-colors ${
                        showAllMixerSliders
                          ? 'border-[#C084FC]/45 bg-[#C084FC]/20 text-[#E9D5FF]'
                          : 'border-white/10 bg-white/5 text-white/60 hover:text-white'
                      }`}
                    >
                      <SlidersHorizontal className="h-2.5 w-2.5" />
                      <span>{tr('focus.soundMixer')}</span>
                    </button>
                    <button
                      type="button"
                      aria-pressed={soundscapeAutoWithFocus}
                      onClick={() =>
                        focusEngineStore.getState().setSoundscapeAutoWithFocus(!soundscapeAutoWithFocus)
                      }
                      className={`rounded-full px-2 py-0.5 text-[9.5px] font-medium border transition-colors ${
                        soundscapeAutoWithFocus
                          ? 'border-[#0A84FF]/45 bg-[#0A84FF]/20 text-[#64D2FF]'
                          : 'border-white/10 bg-white/5 text-white/50 hover:text-white'
                      }`}
                    >
                      {tr('focus.soundAutoFocus')}
                    </button>
                    <button
                      type="button"
                      aria-label={soundscapePlaying ? 'Stop soundscape' : 'Play soundscape'}
                      onClick={() => focusEngineStore.getState().toggleSoundscape()}
                      className={`inline-flex items-center gap-1 rounded-full px-2.5 py-0.5 text-[10px] font-semibold transition-colors ${
                        soundscapePlaying
                          ? 'bg-[#30D158]/25 text-[#30D158] border border-[#30D158]/40'
                          : 'bg-white/10 text-white/80 hover:bg-white/20'
                      }`}
                    >
                      {soundscapePlaying ? <Pause className="h-2.5 w-2.5" /> : <Play className="h-2.5 w-2.5" />}
                      <span>{soundscapePlaying ? tr('focus.stop') : tr('focus.go')}</span>
                    </button>
                  </div>
                </div>

                {/* Multi-layer Sound & Music Channel Pills */}
                <div className="space-y-1">
                  <div className="flex items-center gap-1 flex-wrap">
                    {channels.map(({ id, label, Icon, accent }) => {
                      const inMix = soundscapeActiveChannels.includes(id);
                      const isLive = inMix && soundscapePlaying;
                      return (
                        <button
                          key={id}
                          type="button"
                          aria-pressed={isLive}
                          onClick={() => focusEngineStore.getState().toggleSoundscapeChannel(id)}
                          className={`inline-flex items-center gap-1 rounded-lg px-2 py-1 text-[10.5px] font-medium border transition-colors ${
                            isLive
                              ? 'border-[#64D2FF]/55 bg-[#64D2FF]/16 text-white'
                              : inMix
                                ? 'border-white/25 bg-white/10 text-white/90'
                                : 'border-white/10 bg-white/[0.03] text-white/65 hover:text-white hover:bg-white/[0.08]'
                          }`}
                        >
                          <Icon className="h-3 w-3 shrink-0" style={{ color: isLive ? accent : undefined }} />
                          <span>{label}</span>
                          {isLive && (
                            <span className="h-1.5 w-1.5 rounded-full bg-[#30D158] animate-pulse" />
                          )}
                        </button>
                      );
                    })}
                  </div>
                  <div className="flex items-center justify-between text-[9.5px] text-white/40">
                    <span>{tr('focus.soundMixHint')}</span>
                    {soundscapeActiveChannels.length > 1 && (
                      <button
                        type="button"
                        onClick={() => focusEngineStore.getState().clearSoundscapeMix()}
                        className="text-white/55 hover:text-white transition-colors"
                      >
                        {tr('focus.clear')}
                      </button>
                    )}
                  </div>
                </div>

                {/* Per-Channel Volume Mixer Sliders */}
                {mixerRows.length > 0 && (
                  <div
                    data-testid="soundscape-mixer-panel"
                    className="rounded-lg border border-white/10 bg-black/25 px-2.5 py-2 space-y-1.5"
                  >
                    {mixerRows.map(({ id, label, Icon, accent }) => {
                      const chVol = soundscapeChannelVolumes[id] ?? 60;
                      const inMix = soundscapeActiveChannels.includes(id);
                      return (
                        <div key={id} className="flex items-center gap-2">
                          <Icon className="h-3 w-3 shrink-0" style={{ color: inMix ? accent : 'rgba(255,255,255,0.4)' }} />
                          <span className={`w-16 truncate text-[10px] ${inMix ? 'text-white/85 font-medium' : 'text-white/45'}`}>
                            {label}
                          </span>
                          <input
                            type="range"
                            aria-label={`${label} volume`}
                            min={0}
                            max={100}
                            value={chVol}
                            onChange={(e) =>
                              focusEngineStore.getState().setSoundscapeChannelVolume(id, Number(e.target.value))
                            }
                            className="island-slider flex-1"
                          />
                          <span className="w-7 text-right text-[10px] text-white/65 tabular-nums">
                            {chVol}%
                          </span>
                          {inMix && (
                            <button
                              type="button"
                              aria-label={`Remove ${label}`}
                              onClick={() => focusEngineStore.getState().toggleSoundscapeChannel(id)}
                              className="rounded p-0.5 text-white/40 hover:text-white hover:bg-white/10 transition-colors"
                            >
                              <X className="h-2.5 w-2.5" />
                            </button>
                          )}
                        </div>
                      );
                    })}
                  </div>
                )}

                {/* Master Volume */}
                <div className="flex items-center gap-2 pt-0.5">
                  {soundscapeVolume === 0 ? (
                    <VolumeX className="h-3.5 w-3.5 text-white/45 shrink-0" />
                  ) : (
                    <Volume2 className="h-3.5 w-3.5 text-white/65 shrink-0" />
                  )}
                  <span className="text-[10px] text-white/55 shrink-0">{tr('focus.soundMaster')}</span>
                  <input
                    type="range"
                    aria-label="Soundscape volume"
                    min={0}
                    max={100}
                    value={soundscapeVolume}
                    onChange={(e) =>
                      focusEngineStore.getState().setSoundscapeVolume(Number(e.target.value))
                    }
                    className="island-slider flex-1"
                  />
                  <span className="w-8 text-right text-[10.5px] text-white/70 tabular-nums">
                    {soundscapeVolume}%
                  </span>
                </div>
              </div>
            );
          })()}
        </>
      )}

      {/* Quick Timers, Stopwatch & Alarms */}
      {moduleTimersAlarmsEnabled && (
        <div className="rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2 space-y-2">
          <div className="flex items-center justify-between gap-2 flex-wrap">
            <span className="text-[11px] font-medium text-white/65">{tr('focus.quickTimers')}</span>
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
                placeholder={tr('focus.minPlaceholder')}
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
                {tr('focus.set')}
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
                  {t.running ? tr('focus.pause') : tr('focus.resume')}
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
              <span className="text-white/65">{tr('focus.stopwatch')}</span>
              <div className="flex items-center gap-1.5">
                <span className="tabular-nums font-semibold text-[#64D2FF]">
                  {formatClockSeconds(stopwatchSec)}
                </span>
                <button
                  type="button"
                  onClick={() => focusEngineStore.getState().toggleStopwatch()}
                  className="rounded bg-white/10 hover:bg-white/20 px-2 py-0.5 text-[10.5px] text-white"
                >
                  {stopwatchRunning ? tr('focus.stop') : tr('focus.go')}
                </button>
                <button
                  type="button"
                  onClick={() => focusEngineStore.getState().lapStopwatch()}
                  className="rounded bg-white/10 hover:bg-white/20 px-2 py-0.5 text-[10.5px] text-white/85"
                >
                  {tr('focus.lap')}
                </button>
                <button
                  type="button"
                  onClick={() => focusEngineStore.getState().resetStopwatch()}
                  className="text-[10.5px] text-white/50 hover:text-white"
                >
                  {tr('focus.clear')}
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
                    {tr('focus.lap')} {stopwatchLaps.length - idx}: {formatClockSeconds(lapSec)}
                  </span>
                ))}
              </div>
            )}
          </div>

          {/* Alarms */}
          <div className="pt-1.5 border-t border-white/10 space-y-2">
            <div className="flex items-center justify-between">
              <span className="inline-flex items-center gap-1 text-[11px] font-medium text-white/65">
                <AlarmClock className="h-3 w-3 text-[#FF453A]" />
                <span>{tr('focus.alarms')}</span>
              </span>
              <span className="text-[10px] text-white/45 tabular-nums">{alarms.length}</span>
            </div>

            <div className="flex items-center gap-1 flex-wrap">
              <input
                type="time"
                aria-label="Alarm time"
                value={alarmTime}
                onFocus={() => setTyping(true)}
                onBlur={() => setTyping(false)}
                onChange={(e) => setAlarmTime(e.target.value)}
                className="rounded-md bg-black/60 border border-white/15 px-1.5 py-0.5 text-[10.5px] text-white tabular-nums focus:outline-none focus:border-[#0A84FF]"
              />
              <input
                type="text"
                placeholder={tr('focus.alarmLabelPlaceholder')}
                aria-label="Alarm label"
                value={alarmLabel}
                onFocus={() => setTyping(true)}
                onBlur={() => setTyping(false)}
                onChange={(e) => setAlarmLabel(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') {
                    void handleCreateAlarm();
                  }
                }}
                className="flex-1 min-w-[80px] rounded-md bg-black/60 border border-white/15 px-2 py-0.5 text-[10.5px] text-white placeholder:text-white/35 focus:outline-none focus:border-[#0A84FF]"
              />
              <select
                aria-label="Alarm recurrence"
                value={alarmRecurrenceMode}
                onChange={(e) => setAlarmRecurrenceMode(e.target.value as AlarmRecurrenceMode)}
                className="rounded-md bg-black/60 border border-white/15 px-1.5 py-0.5 text-[10.5px] text-white"
              >
                <option value="once">{tr('focus.once')}</option>
                <option value="daily">{tr('focus.daily')}</option>
                <option value="weekdays">{tr('focus.weekdays')}</option>
                <option value="custom">{tr('focus.custom')}</option>
              </select>
              <button
                type="button"
                aria-label="Add alarm"
                onClick={() => void handleCreateAlarm()}
                className="inline-flex items-center gap-0.5 rounded-md bg-[#FF453A]/25 hover:bg-[#FF453A]/40 px-2 py-0.5 text-[10.5px] font-medium text-[#FF453A]"
              >
                <Plus className="h-3 w-3" />
                <span>{tr('focus.add')}</span>
              </button>
            </div>

            {alarmRecurrenceMode === 'custom' && (
              <div className="flex items-center gap-1 flex-wrap">
                {WEEKDAY_OPTIONS.map((day) => {
                  const selected = alarmCustomDays.includes(day.key);
                  return (
                    <button
                      key={day.key}
                      type="button"
                      aria-pressed={selected}
                      onClick={() => handleToggleDay(day.key)}
                      className={`rounded px-1.5 py-0.5 text-[9.5px] font-medium transition-colors ${
                        selected
                          ? 'bg-[#0A84FF] text-white'
                          : 'bg-white/10 text-white/55 hover:text-white'
                      }`}
                    >
                      {tr(day.labelKey)}
                    </button>
                  );
                })}
              </div>
            )}

            {alarms.length > 0 && (
              <div className="space-y-1">
                {alarms.map((alarm) => {
                  const timeLabel = alarm.targetTime ? formatTimeShort(alarm.targetTime) : '--:--';
                  return (
                    <div
                      key={alarm.id}
                      className="flex items-center justify-between gap-2 rounded-lg bg-white/[0.04] px-2 py-1 text-[11px]"
                    >
                      <div className="flex items-center gap-2 min-w-0">
                        <span className="font-semibold text-white tabular-nums shrink-0">
                          {timeLabel}
                        </span>
                        <span className="text-white/80 truncate">{alarm.label || tr('focus.alarmDefault')}</span>
                        <span className="rounded bg-white/10 px-1 py-0.2 text-[9.5px] text-white/60 shrink-0">
                          {formatAlarmRecurrenceBadge(alarm.recurrenceJson, tr)}
                        </span>
                      </div>
                      <div className="flex items-center gap-1.5 shrink-0">
                        <button
                          type="button"
                          role="switch"
                          aria-checked={alarm.enabled}
                          aria-label={`Toggle alarm ${alarm.label || alarm.id}`}
                          onClick={() => void handleToggleAlarm(alarm)}
                          className={`rounded-full px-2 py-0.5 text-[9.5px] font-semibold transition-colors ${
                            alarm.enabled
                              ? 'bg-[#30D158]/25 text-[#30D158]'
                              : 'bg-white/10 text-white/45'
                          }`}
                        >
                          {alarm.enabled ? tr('summary.on') : tr('summary.off')}
                        </button>
                        <button
                          type="button"
                          aria-label={`Delete alarm ${alarm.label || alarm.id}`}
                          onClick={() => void handleDeleteAlarm(alarm.id)}
                          className="p-0.5 rounded text-white/40 hover:text-[#FF453A] hover:bg-white/10"
                        >
                          <Trash2 className="h-3 w-3" />
                        </button>
                      </div>
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
