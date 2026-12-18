import { createStore } from 'zustand/vanilla';
import { useStore } from 'zustand';
import { hostBridge } from '../bridge/hostBridge';
import type { LiveActivity } from '../bridge/types';
import { islandStore } from './islandStore';
import {
  DEFAULT_CHANNEL_VOLUMES,
  soundscapeEngine,
  type SoundscapeId,
} from '../utils/soundscapeEngine';

export type PomodoroPhase = 'focus' | 'shortBreak' | 'longBreak';
export type SoundscapePreset = 'off' | SoundscapeId;

export interface QuickTimer {
  id: string;
  label: string;
  totalSec: number;
  remainingSec: number;
  running: boolean;
}

export interface FocusEngineState {
  phase: PomodoroPhase;
  remainingSec: number;
  totalPhaseSec: number;
  running: boolean;
  cycleCount: number;
  startedAtIso: string | null;
  focusTaskId: number | null;
  focusTaskText: string | null;
  quickTimers: QuickTimer[];
  stopwatchSec: number;
  stopwatchRunning: boolean;
  stopwatchLaps: number[];
  soundscapePreset: SoundscapePreset;
  soundscapePlaying: boolean;
  soundscapeVolume: number;
  soundscapeAutoWithFocus: boolean;
  soundscapeActiveChannels: SoundscapeId[];
  soundscapeChannelVolumes: Record<SoundscapeId, number>;

  startPomodoro: () => void;
  pausePomodoro: () => void;
  resetPomodoro: () => void;
  skipPomodoroPhase: () => void;
  selectPhase: (phase: PomodoroPhase) => void;
  setFocusTask: (taskId: number | null, text: string | null) => void;
  startQuickTimer: (minutes: number, label?: string) => void;
  toggleQuickTimer: (id: string) => void;
  removeQuickTimer: (id: string) => void;
  toggleStopwatch: () => void;
  lapStopwatch: () => void;
  resetStopwatch: () => void;
  setSoundscapePreset: (preset: SoundscapePreset) => void;
  toggleSoundscapeChannel: (id: SoundscapeId) => void;
  toggleSoundscape: () => void;
  setSoundscapeVolume: (volume: number) => void;
  setSoundscapeChannelVolume: (id: SoundscapeId, volume: number) => void;
  clearSoundscapeMix: () => void;
  setSoundscapeAutoWithFocus: (enabled: boolean) => void;
  syncIdleSettingsDurations: () => void;
  resetAll: () => void;
  tickSecond: () => void;
}

function getPhaseDurationSec(phase: PomodoroPhase): number {
  const s = islandStore.getState().settings;
  switch (phase) {
    case 'focus':
      return Math.max(60, (s.pomodoroFocusMinutes || 25) * 60);
    case 'shortBreak':
      return Math.max(60, (s.pomodoroShortBreakMinutes || 5) * 60);
    case 'longBreak':
      return Math.max(60, (s.pomodoroLongBreakMinutes || 15) * 60);
  }
}

function phaseLabel(phase: PomodoroPhase): string {
  switch (phase) {
    case 'focus':
      return 'Focus';
    case 'shortBreak':
      return 'Short Break';
    case 'longBreak':
      return 'Long Break';
  }
}

function syncFocusActivitiesToIsland(state: FocusEngineState): void {
  const current = islandStore
    .getState()
    .activities.filter(
      (a) =>
        a.id !== 'local-pomodoro' &&
        a.id !== 'local-stopwatch' &&
        !a.id.startsWith('local-timer-'),
    );

  const localActivities: LiveActivity[] = [];

  if (state.running || state.remainingSec < state.totalPhaseSec) {
    localActivities.push({
      id: 'local-pomodoro',
      kind: 'Pomodoro',
      title: state.focusTaskText || phaseLabel(state.phase),
      subtitle: phaseLabel(state.phase),
      isActive: true,
      isPaused: !state.running,
      remainingSeconds: state.remainingSec,
    });
  }

  for (const timer of state.quickTimers) {
    if (timer.running || timer.remainingSec < timer.totalSec) {
      localActivities.push({
        id: `local-timer-${timer.id}`,
        kind: 'Timer',
        title: timer.label,
        isActive: true,
        isPaused: !timer.running,
        remainingSeconds: timer.remainingSec,
      });
    }
  }

  if (state.stopwatchRunning || state.stopwatchSec > 0) {
    localActivities.push({
      id: 'local-stopwatch',
      kind: 'Stopwatch',
      title: 'Stopwatch',
      isActive: true,
      isPaused: !state.stopwatchRunning,
      remainingSeconds: state.stopwatchSec,
    });
  }

  islandStore.getState().setActivities([...current, ...localActivities]);
}

let tickerHandle: ReturnType<typeof setInterval> | null = null;

function ensureTickerRunning(): void {
  const s = focusEngineStore.getState();
  const anyRunning =
    s.running || s.stopwatchRunning || s.quickTimers.some((t) => t.running);
  if (anyRunning && tickerHandle === null) {
    tickerHandle = setInterval(() => {
      focusEngineStore.getState().tickSecond();
    }, 1000);
  } else if (!anyRunning && tickerHandle !== null) {
    clearInterval(tickerHandle);
    tickerHandle = null;
  }
}

function logPomodoroSession(
  phase: PomodoroPhase,
  durationSec: number,
  completed: boolean,
  taskId: number | null,
  startedAt: string | null,
): void {
  void hostBridge
    .send('data:crud', {
      entity: 'pomodoro',
      action: 'log',
      phase,
      durationSec: Math.max(0, Math.round(durationSec)),
      completed,
      taskId,
      startedAt: startedAt ?? new Date().toISOString(),
      endedAt: new Date().toISOString(),
    })
    .catch(() => {});
}

export const focusEngineStore = createStore<FocusEngineState>((set, get) => {
  const initialDuration = getPhaseDurationSec('focus');

  const advancePhase = (completed: boolean) => {
    const s = get();
    const elapsed = Math.max(0, s.totalPhaseSec - s.remainingSec);
    logPomodoroSession(
      s.phase,
      completed ? s.totalPhaseSec : elapsed,
      completed,
      s.focusTaskId,
      s.startedAtIso,
    );

    const { settings, media } = islandStore.getState();
    if (settings.pomodoroAutoPauseMedia && media?.status === 'playing') {
      void hostBridge.send('media:control', { action: 'playPause' }).catch(() => {});
    }

    const cyclesLimit = Math.max(1, settings.pomodoroCyclesBeforeLongBreak || 4);
    let nextPhase: PomodoroPhase = 'focus';
    let nextCycleCount = s.cycleCount;

    if (s.phase === 'focus') {
      nextCycleCount = s.cycleCount + 1;
      nextPhase = nextCycleCount % cyclesLimit === 0 ? 'longBreak' : 'shortBreak';
    } else {
      nextPhase = 'focus';
    }

    const nextDuration = getPhaseDurationSec(nextPhase);
    if (s.soundscapePlaying && s.soundscapeAutoWithFocus && nextPhase !== 'focus') {
      soundscapeEngine.stop();
    }
    set({
      phase: nextPhase,
      totalPhaseSec: nextDuration,
      remainingSec: nextDuration,
      running: false,
      cycleCount: nextCycleCount,
      startedAtIso: null,
      ...(s.soundscapePlaying && s.soundscapeAutoWithFocus && nextPhase !== 'focus'
        ? { soundscapePlaying: false }
        : {}),
    });
    ensureTickerRunning();
    syncFocusActivitiesToIsland(get());
  };

  return {
    phase: 'focus',
    remainingSec: initialDuration,
    totalPhaseSec: initialDuration,
    running: false,
    cycleCount: 0,
    startedAtIso: null,
    focusTaskId: null,
    focusTaskText: null,
    quickTimers: [],
    stopwatchSec: 0,
    stopwatchRunning: false,
    stopwatchLaps: [],
    soundscapePreset: 'rain',
    soundscapePlaying: false,
    soundscapeVolume: 45,
    soundscapeAutoWithFocus: true,
    soundscapeActiveChannels: ['rain'],
    soundscapeChannelVolumes: { ...DEFAULT_CHANNEL_VOLUMES },

    startPomodoro: () => {
      const s = get();
      const channelsToPlay: SoundscapeId[] =
        s.soundscapeActiveChannels.length > 0
          ? s.soundscapeActiveChannels
          : s.soundscapePreset !== 'off'
            ? [s.soundscapePreset]
            : [];
      const shouldStartSound =
        s.phase === 'focus' && s.soundscapeAutoWithFocus && channelsToPlay.length > 0;
      if (shouldStartSound) {
        soundscapeEngine.syncMix(channelsToPlay, s.soundscapeChannelVolumes, s.soundscapeVolume);
      }
      set({
        running: true,
        startedAtIso: s.startedAtIso ?? new Date().toISOString(),
        ...(shouldStartSound
          ? { soundscapePlaying: true, soundscapeActiveChannels: channelsToPlay }
          : {}),
      });
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    pausePomodoro: () => {
      const s = get();
      if (s.soundscapePlaying && s.soundscapeAutoWithFocus) {
        soundscapeEngine.stop();
      }
      set({
        running: false,
        ...(s.soundscapePlaying && s.soundscapeAutoWithFocus ? { soundscapePlaying: false } : {}),
      });
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    resetPomodoro: () => {
      const s = get();
      const dur = getPhaseDurationSec(s.phase);
      if (s.soundscapePlaying && s.soundscapeAutoWithFocus) {
        soundscapeEngine.stop();
      }
      set({
        running: false,
        totalPhaseSec: dur,
        remainingSec: dur,
        startedAtIso: null,
        ...(s.soundscapePlaying && s.soundscapeAutoWithFocus ? { soundscapePlaying: false } : {}),
      });
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    skipPomodoroPhase: () => {
      advancePhase(false);
    },

    selectPhase: (phase) => {
      const dur = getPhaseDurationSec(phase);
      set({
        phase,
        running: false,
        totalPhaseSec: dur,
        remainingSec: dur,
        startedAtIso: null,
      });
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    setFocusTask: (taskId, text) => {
      set({ focusTaskId: taskId, focusTaskText: text });
      syncFocusActivitiesToIsland(get());
    },

    startQuickTimer: (minutes, label) => {
      const sec = Math.max(10, Math.round(minutes * 60));
      const id = `${Date.now()}-${Math.random().toString(36).slice(2, 6)}`;
      set((s) => ({
        quickTimers: [
          ...s.quickTimers,
          {
            id,
            label: label ?? `${minutes}m Timer`,
            totalSec: sec,
            remainingSec: sec,
            running: true,
          },
        ],
      }));
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    toggleQuickTimer: (id) => {
      set((s) => ({
        quickTimers: s.quickTimers.map((t) =>
          t.id === id ? { ...t, running: !t.running } : t,
        ),
      }));
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    removeQuickTimer: (id) => {
      set((s) => ({
        quickTimers: s.quickTimers.filter((t) => t.id !== id),
      }));
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    toggleStopwatch: () => {
      set((s) => ({ stopwatchRunning: !s.stopwatchRunning }));
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    lapStopwatch: () => {
      set((s) => ({ stopwatchLaps: [s.stopwatchSec, ...s.stopwatchLaps].slice(0, 8) }));
    },

    resetStopwatch: () => {
      set({ stopwatchRunning: false, stopwatchSec: 0, stopwatchLaps: [] });
      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },

    setSoundscapePreset: (preset) => {
      const s = get();
      if (preset === 'off') {
        soundscapeEngine.stop();
        set({ soundscapePreset: 'off', soundscapeActiveChannels: [], soundscapePlaying: false });
        return;
      }
      const nextChannels: SoundscapeId[] = [preset];
      soundscapeEngine.syncMix(nextChannels, s.soundscapeChannelVolumes, s.soundscapeVolume);
      set({ soundscapePreset: preset, soundscapeActiveChannels: nextChannels, soundscapePlaying: true });
    },

    toggleSoundscapeChannel: (id) => {
      const s = get();
      if (!s.soundscapePlaying) {
        const nextChannels: SoundscapeId[] =
          s.soundscapeActiveChannels.length > 1
            ? Array.from(new Set([...s.soundscapeActiveChannels, id]))
            : [id];
        soundscapeEngine.syncMix(nextChannels, s.soundscapeChannelVolumes, s.soundscapeVolume);
        set({
          soundscapeActiveChannels: nextChannels,
          soundscapePreset: id,
          soundscapePlaying: true,
        });
        return;
      }

      const exists = s.soundscapeActiveChannels.includes(id);
      const nextChannels = exists
        ? s.soundscapeActiveChannels.filter((ch) => ch !== id)
        : [...s.soundscapeActiveChannels, id];

      if (nextChannels.length === 0) {
        soundscapeEngine.stop();
        set({
          soundscapeActiveChannels: [],
          soundscapePreset: 'off',
          soundscapePlaying: false,
        });
        return;
      }

      soundscapeEngine.syncMix(nextChannels, s.soundscapeChannelVolumes, s.soundscapeVolume);
      set({
        soundscapeActiveChannels: nextChannels,
        soundscapePreset: exists ? nextChannels[0]! : id,
        soundscapePlaying: true,
      });
    },

    toggleSoundscape: () => {
      const s = get();
      if (s.soundscapePlaying) {
        soundscapeEngine.stop();
        set({ soundscapePlaying: false });
        return;
      }
      const channels: SoundscapeId[] =
        s.soundscapeActiveChannels.length > 0
          ? s.soundscapeActiveChannels
          : [s.soundscapePreset === 'off' ? 'rain' : s.soundscapePreset];
      soundscapeEngine.syncMix(channels, s.soundscapeChannelVolumes, s.soundscapeVolume);
      set({
        soundscapeActiveChannels: channels,
        soundscapePreset: channels[0] ?? 'rain',
        soundscapePlaying: true,
      });
    },

    setSoundscapeVolume: (volume) => {
      const clamped = Math.round(Math.max(0, Math.min(100, volume)));
      soundscapeEngine.setVolume(clamped);
      set({ soundscapeVolume: clamped });
    },

    setSoundscapeChannelVolume: (id, volume) => {
      const clamped = Math.round(Math.max(0, Math.min(100, volume)));
      const s = get();
      const nextVolumes = { ...s.soundscapeChannelVolumes, [id]: clamped };
      if (s.soundscapePlaying && s.soundscapeActiveChannels.includes(id)) {
        soundscapeEngine.setChannelVolume(id, clamped);
      }
      set({ soundscapeChannelVolumes: nextVolumes });
    },

    clearSoundscapeMix: () => {
      soundscapeEngine.stop();
      set({
        soundscapeActiveChannels: [],
        soundscapePreset: 'off',
        soundscapePlaying: false,
      });
    },

    setSoundscapeAutoWithFocus: (enabled) => {
      set({ soundscapeAutoWithFocus: enabled });
    },

    syncIdleSettingsDurations: () => {
      const s = get();
      if (!s.running && s.startedAtIso === null && s.remainingSec === s.totalPhaseSec) {
        const dur = getPhaseDurationSec(s.phase);
        if (dur !== s.totalPhaseSec) {
          set({ totalPhaseSec: dur, remainingSec: dur });
        }
      }
    },

    resetAll: () => {
      soundscapeEngine.stop();
      if (tickerHandle !== null) {
        clearInterval(tickerHandle);
        tickerHandle = null;
      }
      const dur = getPhaseDurationSec('focus');
      set({
        phase: 'focus',
        remainingSec: dur,
        totalPhaseSec: dur,
        running: false,
        cycleCount: 0,
        startedAtIso: null,
        focusTaskId: null,
        focusTaskText: null,
        quickTimers: [],
        stopwatchSec: 0,
        stopwatchRunning: false,
        stopwatchLaps: [],
        soundscapePreset: 'rain',
        soundscapePlaying: false,
        soundscapeVolume: 45,
        soundscapeAutoWithFocus: true,
        soundscapeActiveChannels: ['rain'],
        soundscapeChannelVolumes: { ...DEFAULT_CHANNEL_VOLUMES },
      });
    },

    tickSecond: () => {
      const s = get();
      if (s.running) {
        if (s.remainingSec <= 1) {
          islandStore.getState().pushTransient({
            kind: 'wellness',
            title: `${phaseLabel(s.phase)} Complete`,
            label: s.phase === 'focus' ? 'Time for a break' : 'Ready to focus',
          });
          advancePhase(true);
        } else {
          set({ remainingSec: s.remainingSec - 1 });
        }
      }

      if (s.quickTimers.some((t) => t.running)) {
        const nextTimers: QuickTimer[] = [];
        for (const t of get().quickTimers) {
          if (!t.running) {
            nextTimers.push(t);
            continue;
          }
          if (t.remainingSec <= 1) {
            islandStore.getState().pushTransient({
              kind: 'wellness',
              title: t.label,
              label: 'Timer finished',
            });
          } else {
            nextTimers.push({ ...t, remainingSec: t.remainingSec - 1 });
          }
        }
        set({ quickTimers: nextTimers });
      }

      if (get().stopwatchRunning) {
        set((curr) => ({ stopwatchSec: curr.stopwatchSec + 1 }));
      }

      ensureTickerRunning();
      syncFocusActivitiesToIsland(get());
    },
  };
});

export function useFocusEngine<T>(selector: (state: FocusEngineState) => T): T {
  return useStore(focusEngineStore, selector);
}
