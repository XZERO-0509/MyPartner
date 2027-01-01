import { createStore } from 'zustand/vanilla';
import { useStore } from 'zustand';
import { hostBridge } from '../bridge/hostBridge';
import {
  DEFAULT_SETTINGS,
  type AiOverlayMode,
  type AiProviderStatusSnapshot,
  type AiSnipCaptureResult,
  type AudioOutputDeviceInfo,
  type BluetoothDevicePayload,
  type BridgeCommandPayloadMap,
  type BridgeCommandType,
  type ClipboardEntry,
  type FileShelfItem,
  type HostPushMessage,
  type IslandMode,
  type IslandTabId,
  type LiveActivity,
  type LiveActivityKind,
  type MediaLyricsPayload,
  type MediaStatePayload,
  type PrivacyStatePayload,
  type ScannedScheduleCandidate,
  type SettingsSnapshot,
  type SystemAudioBrightnessPayload,
  type SystemPulsePayload,
  type TimerAlarmItem,
  type TransientHudItem,
  type WeatherSnapshot,
} from '../bridge/types';
import { publishMediaBeat } from './mediaBeatBus';

export function isIslandTabEnabled(tab: IslandTabId, settings: SettingsSnapshot): boolean {
  switch (tab) {
    case 'live':
    case 'system':
      return true;
    case 'focus':
      return settings.modulePomodoroEnabled || settings.moduleTimersAlarmsEnabled;
    case 'agenda':
      return settings.moduleCalendarEnabled;
    case 'notes':
      return settings.moduleNotesEnabled;
    case 'shelf':
      return settings.moduleShelfClipboardEnabled;
  }
}

export function resolveEnabledIslandTab(tab: IslandTabId, settings: SettingsSnapshot): IslandTabId {
  return isIslandTabEnabled(tab, settings) ? tab : 'live';
}

export const DEFAULT_HOVER_OPEN_DELAY_MS = 220;
export const DEFAULT_LEAVE_COLLAPSE_DELAY_MS = 300;
export const DEFAULT_TRANSIENT_DURATION_MS = 2200;
const MIN_TRANSIENT_DURATION_MS = 1800;
const MAX_TRANSIENT_DURATION_MS = 3000;

export type BridgeSendFn = <K extends BridgeCommandType>(
  type: K,
  payload: BridgeCommandPayloadMap[K],
) => Promise<unknown>;

export interface IslandStoreDeps {
  sendCommand?: BridgeSendFn;
  hoverOpenDelayMs?: number;
  leaveCollapseDelayMs?: number;
  transientDurationMs?: number;
}

export interface AgendaScanReviewState {
  fileName?: string | null;
  events: ScannedScheduleCandidate[];
  selected: boolean[];
  warnings: string[];
}

export interface IslandStoreState {
  mode: IslandMode;
  activeTab: IslandTabId;
  activities: LiveActivity[];
  primaryActivity: LiveActivity | null;
  secondaryActivity: LiveActivity | null;
  secondaryCycleIndex: number;
  transient: TransientHudItem | null;
  media: MediaStatePayload | null;
  mediaLyrics: MediaLyricsPayload | null;
  musicAppDetected: boolean;
  musicAppName: string | null;
  privacy: PrivacyStatePayload;
  systemPulse: SystemPulsePayload | null;
  weather: WeatherSnapshot | null;
  shelfItems: FileShelfItem[];
  clipboardEntries: ClipboardEntry[];
  timersAlarms: TimerAlarmItem[];
  settings: SettingsSnapshot;
  isFullscreen: boolean;
  isManuallyHidden: boolean;
  isSummonedOverFullscreen: boolean;
  isDraggingOverDesktopTop: boolean;
  isPointerInside: boolean;
  isTyping: boolean;
  isDragging: boolean;
  isPinned: boolean;
  isModalDialogOpen: boolean;
  isCalculatorOpen: boolean;
  isCommandPaletteOpen: boolean;
  isAiOverlayOpen: boolean;
  audioOutputs: AudioOutputDeviceInfo[];
  bluetoothDevices: BluetoothDevicePayload[];
  liveCaptionsRunning: boolean;
  liveCaptionsDetectedLang: string;
  appUpdate: import('../bridge/types').AppUpdateStateSnapshot | null;
  aiOverlayMode: AiOverlayMode;
  aiOverlayPrefillText: string;
  aiOverlaySnip: AiSnipCaptureResult | null;
  aiOverlayAutoRunToken: number;
  aiStatus: AiProviderStatusSnapshot | null;
  agendaScanBusy: boolean;
  agendaScanStatus: string | null;
  agendaScanReview: AgendaScanReviewState | null;
  hasFocus: boolean;
  privacyMode: boolean;
  dndMode: boolean;
  volumePercent: number;
  isMuted: boolean;
  brightnessPercent: number;
  brightnessSupported: boolean;

  setActivities: (activities: LiveActivity[]) => void;
  cycleSecondary: (delta?: number) => void;
  onMouseEnterPill: () => void;
  onMouseLeavePill: () => void;
  expand: (tab?: IslandTabId) => void;
  collapse: () => void;
  toggleExpand: () => void;
  setActiveTab: (tab: IslandTabId) => void;
  setTyping: (typing: boolean) => void;
  setDragging: (dragging: boolean) => void;
  setPinned: (pinned: boolean) => void;
  setModalDialogOpen: (open: boolean) => void;
  openCalculator: () => void;
  closeCalculator: () => void;
  toggleCalculator: () => void;
  openCommandPalette: () => void;
  closeCommandPalette: () => void;
  toggleCommandPalette: () => void;
  setAudioOutputs: (devices: AudioOutputDeviceInfo[]) => void;
  openAiOverlay: (mode?: AiOverlayMode, prefillText?: string, snip?: AiSnipCaptureResult | null) => void;
  closeAiOverlay: () => void;
  toggleAiOverlay: () => void;
  setAiOverlayMode: (mode: AiOverlayMode) => void;
  setAiOverlaySnip: (snip: AiSnipCaptureResult | null) => void;
  setAgendaScanBusy: (busy: boolean) => void;
  setAgendaScanStatus: (status: string | null) => void;
  setAgendaScanReview: (review: AgendaScanReviewState | null) => void;
  toggleAgendaScanSelection: (index: number, checked: boolean) => void;
  setAllAgendaScanSelection: (checked: boolean) => void;
  requestFocus: (force?: boolean) => void;
  releaseFocus: () => void;
  pushTransient: (item: TransientHudItem) => void;
  clearTransient: () => void;
  setFullscreen: (isFullscreen: boolean) => void;
  setManuallyHidden: (hidden: boolean) => void;
  summonOverFullscreen: () => void;
  setPrivacyMode: (enabled: boolean) => void;
  togglePrivacyMode: () => void;
  setDnd: (enabled: boolean) => void;
  toggleDnd: () => void;
  setVolumeState: (volumePercent: number, isMuted?: boolean) => void;
  setMutedState: (isMuted: boolean) => void;
  setBrightnessState: (brightnessPercent: number) => void;
  setBrightnessSupported: (supported: boolean) => void;
  setTimersAlarms: (items: TimerAlarmItem[]) => void;
  updateSettings: (patch: Partial<SettingsSnapshot>) => void;
  applyHostMessage: (message: HostPushMessage) => void;
  dispose: () => void;
}

const KIND_TIE_BREAK: Record<LiveActivityKind, number> = {
  Alarm: 0,
  Reminder: 1,
  Pomodoro: 2,
  Timer: 3,
  Stopwatch: 4,
  Media: 5,
  Agenda: 6,
  SystemPulse: 7,
};

function getPriorityTier(activity: LiveActivity): number {
  if (activity.isActionableAlert || activity.kind === 'Alarm' || activity.kind === 'Reminder') {
    return 1;
  }
  if (activity.kind === 'Pomodoro' || activity.kind === 'Timer' || activity.kind === 'Stopwatch') {
    return 2;
  }
  if (activity.kind === 'Media' && !activity.isPaused) {
    return 3;
  }
  if (activity.kind === 'Agenda') {
    return 4;
  }
  return 5;
}

function sortActiveActivities(activities: readonly LiveActivity[]): LiveActivity[] {
  return activities
    .filter((a) => a.isActive)
    .slice()
    .sort((a, b) => {
      const tierDiff = getPriorityTier(a) - getPriorityTier(b);
      if (tierDiff !== 0) {
        return tierDiff;
      }
      const kindDiff = (KIND_TIE_BREAK[a.kind] ?? 8) - (KIND_TIE_BREAK[b.kind] ?? 8);
      if (kindDiff !== 0) {
        return kindDiff;
      }
      return (a.remainingSeconds ?? Number.MAX_SAFE_INTEGER) - (b.remainingSeconds ?? Number.MAX_SAFE_INTEGER);
    });
}

function selectSlots(
  sorted: readonly LiveActivity[],
  secondaryCycleIndex: number,
): { primary: LiveActivity | null; secondary: LiveActivity | null } {
  if (sorted.length === 0) {
    return { primary: null, secondary: null };
  }
  if (sorted.length === 1) {
    return { primary: sorted[0]!, secondary: null };
  }
  const remaining = sorted.length - 1;
  const offset = ((secondaryCycleIndex % remaining) + remaining) % remaining;
  return {
    primary: sorted[0]!,
    secondary: sorted[1 + offset]!,
  };
}

function resolveBaseMode(state: {
  activities: readonly LiveActivity[];
  secondaryCycleIndex: number;
  isFullscreen: boolean;
  isManuallyHidden: boolean;
  isSummonedOverFullscreen: boolean;
  settings: SettingsSnapshot;
}): {
  baseMode: Exclude<IslandMode, 'transient' | 'expanded'>;
  primary: LiveActivity | null;
  secondary: LiveActivity | null;
} {
  const sorted = sortActiveActivities(state.activities);
  const hasCriticalAlert = sorted.some(
    (a) => a.isActionableAlert || a.kind === 'Alarm' || a.kind === 'Reminder',
  );

  if (state.isFullscreen && state.settings.fullscreenAutoHide && !state.isSummonedOverFullscreen) {
    return { baseMode: 'hidden', primary: null, secondary: null };
  }

  if (state.isManuallyHidden && !(state.settings.wakeOnAlarm && hasCriticalAlert)) {
    return { baseMode: 'hidden', primary: null, secondary: null };
  }

  const { primary, secondary } = selectSlots(sorted, state.secondaryCycleIndex);
  const baseMode = sorted.length >= 2 ? 'split' : sorted.length === 1 ? 'compact' : 'idle';
  return { baseMode, primary, secondary };
}

function shouldSuppressVisualTransient(state: {
  isFullscreen: boolean;
  isManuallyHidden: boolean;
  isSummonedOverFullscreen: boolean;
  settings: SettingsSnapshot;
  dndMode: boolean;
}, item: TransientHudItem): boolean {
  if (state.isFullscreen && state.settings.fullscreenAutoHide && !state.isSummonedOverFullscreen) {
    return true;
  }
  if (state.isManuallyHidden) {
    return true;
  }
  if (state.dndMode && (item.kind === 'wellness' || item.kind === 'notification')) {
    return true;
  }
  return false;
}

function normalizePercentValue(value: number | undefined): number | null {
  if (typeof value !== 'number' || !Number.isFinite(value)) {
    return null;
  }
  const scaled = value <= 1 ? value * 100 : value;
  return Math.round(Math.max(0, Math.min(100, scaled)));
}

function clampTransientDuration(durationMs: number | undefined, fallbackMs: number): number {
  const raw = durationMs ?? fallbackMs;
  if (!Number.isFinite(raw)) {
    return fallbackMs;
  }
  return Math.min(MAX_TRANSIENT_DURATION_MS, Math.max(MIN_TRANSIENT_DURATION_MS, raw));
}

function mergeHostActivities(
  existing: readonly LiveActivity[],
  incoming: readonly LiveActivity[],
): LiveActivity[] {
  const hostIds = new Set(incoming.map((a) => a.id));
  const clientOwned = existing.filter(
    (a) => (a.id === 'smtc-media' || a.id.startsWith('local-')) && !hostIds.has(a.id),
  );
  return [...clientOwned, ...incoming];
}

/**
 * Creates a standalone Zustand store managing Dynamic Island modes, hover/leave debounces,
 * focus/typing guards, interruptible transient HUDs, priority slot cycling, and Privacy Mode.
 */
export function createIslandStore(deps: IslandStoreDeps = {}) {
  const sendCommand: BridgeSendFn =
    deps.sendCommand ?? ((type, payload) => hostBridge.send(type, payload));

  let hoverTimer: ReturnType<typeof setTimeout> | null = null;
  let leaveTimer: ReturnType<typeof setTimeout> | null = null;
  let transientTimer: ReturnType<typeof setTimeout> | null = null;
  let lastUserVolumeEditAt = 0;
  let lastUserBrightnessEditAt = 0;
  const USER_EDIT_HOST_GRACE_MS = 1500;

  const clearHoverTimer = () => {
    if (hoverTimer !== null) {
      clearTimeout(hoverTimer);
      hoverTimer = null;
    }
  };

  const clearLeaveTimer = () => {
    if (leaveTimer !== null) {
      clearTimeout(leaveTimer);
      leaveTimer = null;
    }
  };

  const clearTransientTimer = () => {
    if (transientTimer !== null) {
      clearTimeout(transientTimer);
      transientTimer = null;
    }
  };

  const initialSettings: SettingsSnapshot = {
    ...DEFAULT_SETTINGS,
    ...(deps.hoverOpenDelayMs !== undefined ? { hoverOpenDelayMs: deps.hoverOpenDelayMs } : {}),
    ...(deps.leaveCollapseDelayMs !== undefined
      ? { leaveCollapseDelayMs: deps.leaveCollapseDelayMs }
      : {}),
  };
  const defaultTransientMs = deps.transientDurationMs ?? DEFAULT_TRANSIENT_DURATION_MS;

  return createStore<IslandStoreState>((set, get) => {
    const syncPresentation = (overrideMode?: IslandMode) => {
      const s = get();
      const resolved = resolveBaseMode(s);
      const nextMode =
        overrideMode ??
        (s.mode === 'expanded' && resolved.baseMode !== 'hidden'
          ? 'expanded'
          : s.mode === 'expanded' && s.isSummonedOverFullscreen
            ? 'expanded'
            : s.transient && resolved.baseMode !== 'hidden'
              ? 'transient'
              : resolved.baseMode);

      set({
        mode: nextMode,
        primaryActivity: resolved.primary,
        secondaryActivity: resolved.secondary,
      });
    };

    const emitFocus = (wantFocus: boolean, force = false) => {
      const s = get();
      if (wantFocus === s.hasFocus && !(force && wantFocus)) {
        return;
      }
      set({ hasFocus: wantFocus });
      const cmd = wantFocus ? 'island:requestFocus' : 'island:releaseFocus';
      void sendCommand(cmd, {}).catch(() => {
        // Ignore bridge disposal errors in background cleanup.
      });
    };

    const scheduleCollapseIfAllowed = () => {
      const s = get();
      if (
        s.mode !== 'expanded' ||
        s.isPointerInside ||
        s.isTyping ||
        s.isDragging ||
        s.isDraggingOverDesktopTop ||
        s.isPinned ||
        s.isModalDialogOpen ||
        s.isCalculatorOpen ||
        s.isCommandPaletteOpen ||
        s.isAiOverlayOpen ||
        s.agendaScanReview !== null
      ) {
        return;
      }
      clearLeaveTimer();
      const delay = s.settings.leaveCollapseDelayMs;
      leaveTimer = setTimeout(() => {
        leaveTimer = null;
        const latest = get();
        if (
          latest.isTyping ||
          latest.isDragging ||
          latest.isDraggingOverDesktopTop ||
          latest.isPinned ||
          latest.isModalDialogOpen ||
          latest.isCalculatorOpen ||
          latest.isCommandPaletteOpen ||
          latest.isAiOverlayOpen ||
          latest.agendaScanReview !== null ||
          latest.isPointerInside
        ) {
          return;
        }
        latest.collapse();
      }, delay);
    };

    return {
      mode: 'idle',
      activeTab: 'live',
      activities: [],
      primaryActivity: null,
      secondaryActivity: null,
      secondaryCycleIndex: 0,
      transient: null,
      media: null,
      mediaLyrics: null,
      musicAppDetected: false,
      musicAppName: null,
      privacy: {
        cameraActive: false,
        cameraApps: [],
        micActive: false,
        micApps: [],
      },
      systemPulse: null,
      weather: null,
      shelfItems: [],
      clipboardEntries: [],
      timersAlarms: [],
      settings: initialSettings,
      isFullscreen: false,
      isManuallyHidden: false,
      isSummonedOverFullscreen: false,
      isDraggingOverDesktopTop: false,
      isPointerInside: false,
      isTyping: false,
      isDragging: false,
      isPinned: false,
      isModalDialogOpen: false,
      isCalculatorOpen: false,
      isCommandPaletteOpen: false,
      isAiOverlayOpen: false,
      audioOutputs: [],
      bluetoothDevices: [],
      liveCaptionsRunning: false,
      liveCaptionsDetectedLang: 'auto',
      appUpdate: null,
      aiOverlayMode: 'ai',
      aiOverlayPrefillText: '',
      aiOverlaySnip: null,
      aiOverlayAutoRunToken: 0,
      aiStatus: null,
      agendaScanBusy: false,
      agendaScanStatus: null,
      agendaScanReview: null,
      hasFocus: false,
      privacyMode: initialSettings.privacyMode,
      dndMode: initialSettings.dndMode,
      volumePercent: 65,
      isMuted: false,
      brightnessPercent: 80,
      brightnessSupported: true,

      setActivities: (activities) => {
        set({ activities });
        syncPresentation();
      },

      cycleSecondary: (delta = 1) => {
        set((s) => ({ secondaryCycleIndex: s.secondaryCycleIndex + delta }));
        syncPresentation();
      },

      onMouseEnterPill: () => {
        const s = get();
        set({ isPointerInside: true });
        clearLeaveTimer();

        if (s.mode === 'hidden' || s.mode === 'expanded') {
          return;
        }
        if (s.settings.triggerMode === 'clickOnly') {
          return;
        }

        clearHoverTimer();
        hoverTimer = setTimeout(() => {
          hoverTimer = null;
          const latest = get();
          if (latest.mode !== 'hidden' && latest.isPointerInside) {
            latest.expand();
          }
        }, s.settings.hoverOpenDelayMs);
      },

      onMouseLeavePill: () => {
        set({ isPointerInside: false });
        clearHoverTimer();
        scheduleCollapseIfAllowed();
      },

      expand: (tab) => {
        clearHoverTimer();
        clearLeaveTimer();
        clearTransientTimer();
        const s = get();
        if (s.mode === 'hidden' && !s.isSummonedOverFullscreen) {
          return;
        }
        const nextTab = resolveEnabledIslandTab(tab ?? s.activeTab, s.settings);
        if (nextTab !== s.activeTab) {
          set({ activeTab: nextTab });
        }
        set({ transient: null });
        syncPresentation('expanded');
      },

      collapse: () => {
        clearHoverTimer();
        clearLeaveTimer();
        const s = get();
        if (s.isTyping || s.isCalculatorOpen || s.isCommandPaletteOpen || s.isAiOverlayOpen) {
          set({
            isTyping: false,
            isCalculatorOpen: false,
            isCommandPaletteOpen: false,
            isAiOverlayOpen: false,
          });
        }
        emitFocus(false);
        if (s.isSummonedOverFullscreen) {
          set({ isSummonedOverFullscreen: false });
        }
        const resolved = resolveBaseMode({
          ...get(),
          isSummonedOverFullscreen: false,
        });
        set({
          mode: resolved.baseMode,
          primaryActivity: resolved.primary,
          secondaryActivity: resolved.secondary,
        });
      },

      toggleExpand: () => {
        const s = get();
        if (s.mode === 'expanded') {
          s.collapse();
        } else {
          s.expand();
        }
      },

      setActiveTab: (tab) => {
        const wasOverlayOpen =
          get().isCalculatorOpen || get().isCommandPaletteOpen || get().isAiOverlayOpen;
        set((s) => ({
          activeTab: resolveEnabledIslandTab(tab, s.settings),
          isCalculatorOpen: false,
          isCommandPaletteOpen: false,
          isAiOverlayOpen: false,
        }));
        if (wasOverlayOpen && !get().isTyping) {
          emitFocus(false);
        }
      },

      setTyping: (typing) => {
        if (typing && get().mode !== 'expanded') {
          return;
        }
        set({ isTyping: typing });
        if (typing) {
          clearLeaveTimer();
          emitFocus(true);
        } else {
          emitFocus(false);
          scheduleCollapseIfAllowed();
        }
      },

      setDragging: (dragging) => {
        set({ isDragging: dragging });
        if (dragging) {
          clearLeaveTimer();
        } else {
          scheduleCollapseIfAllowed();
        }
      },

      setPinned: (pinned) => {
        set({ isPinned: pinned });
        if (pinned) {
          clearLeaveTimer();
        } else {
          scheduleCollapseIfAllowed();
        }
      },

      setModalDialogOpen: (open) => {
        set({ isModalDialogOpen: open });
        if (open) {
          clearLeaveTimer();
        } else {
          scheduleCollapseIfAllowed();
        }
      },

      openCalculator: () => {
        const s = get();
        if (!s.settings.moduleCalculatorEnabled) {
          return;
        }
        if (s.mode !== 'expanded') {
          s.expand();
        }
        if (get().mode !== 'expanded') {
          return;
        }
        clearLeaveTimer();
        set({ isCalculatorOpen: true, isCommandPaletteOpen: false, isAiOverlayOpen: false });
        emitFocus(true);
      },

      closeCalculator: () => {
        if (!get().isCalculatorOpen) {
          return;
        }
        set({ isCalculatorOpen: false });
        if (!get().isTyping && !get().isCommandPaletteOpen && !get().isAiOverlayOpen) {
          emitFocus(false);
        }
        scheduleCollapseIfAllowed();
      },

      toggleCalculator: () => {
        const s = get();
        if (s.mode === 'expanded' && s.isCalculatorOpen) {
          s.closeCalculator();
        } else {
          s.openCalculator();
        }
      },

      openCommandPalette: () => {
        const s = get();
        if (s.mode !== 'expanded') {
          s.expand();
        }
        if (get().mode !== 'expanded') {
          return;
        }
        clearLeaveTimer();
        set({ isCommandPaletteOpen: true, isCalculatorOpen: false, isAiOverlayOpen: false });
        emitFocus(true);
      },

      closeCommandPalette: () => {
        if (!get().isCommandPaletteOpen) {
          return;
        }
        set({ isCommandPaletteOpen: false });
        if (!get().isTyping && !get().isCalculatorOpen && !get().isAiOverlayOpen) {
          emitFocus(false);
        }
        scheduleCollapseIfAllowed();
      },

      toggleCommandPalette: () => {
        const s = get();
        if (s.mode === 'expanded' && s.isCommandPaletteOpen) {
          s.closeCommandPalette();
        } else {
          s.openCommandPalette();
        }
      },

      setAudioOutputs: (devices) => {
        set({ audioOutputs: devices });
      },

      openAiOverlay: (mode = 'ai', prefillText = '', snip = null) => {
        const s = get();
        if (!s.settings.moduleAiEnabled) {
          return;
        }
        if (s.mode !== 'expanded') {
          s.expand();
        }
        if (get().mode !== 'expanded') {
          return;
        }
        clearLeaveTimer();
        const trimmedPrefill = prefillText ?? '';
        const shouldBumpAutoRun = Boolean(trimmedPrefill.trim()) || Boolean(snip && !snip.cancelled);
        set((curr) => ({
          isAiOverlayOpen: true,
          isCalculatorOpen: false,
          isCommandPaletteOpen: false,
          aiOverlayMode: mode,
          aiOverlayPrefillText: trimmedPrefill,
          aiOverlaySnip: snip ?? curr.aiOverlaySnip,
          aiOverlayAutoRunToken: shouldBumpAutoRun ? curr.aiOverlayAutoRunToken + 1 : curr.aiOverlayAutoRunToken,
        }));
        emitFocus(true);
      },

      closeAiOverlay: () => {
        if (!get().isAiOverlayOpen) {
          return;
        }
        set({ isAiOverlayOpen: false });
        if (!get().isTyping && !get().isCalculatorOpen && !get().isCommandPaletteOpen) {
          emitFocus(false);
        }
        scheduleCollapseIfAllowed();
      },

      toggleAiOverlay: () => {
        const s = get();
        if (s.mode === 'expanded' && s.isAiOverlayOpen) {
          s.closeAiOverlay();
        } else {
          s.openAiOverlay(s.aiOverlayMode);
        }
      },

      setAiOverlayMode: (mode) => {
        set({ aiOverlayMode: mode });
      },

      setAiOverlaySnip: (snip) => {
        set({ aiOverlaySnip: snip });
      },

      setAgendaScanBusy: (busy) => {
        set({ agendaScanBusy: busy });
      },

      setAgendaScanStatus: (status) => {
        set({ agendaScanStatus: status });
      },

      setAgendaScanReview: (review) => {
        set({ agendaScanReview: review });
        if (review !== null) {
          clearLeaveTimer();
        } else {
          scheduleCollapseIfAllowed();
        }
      },

      toggleAgendaScanSelection: (index, checked) => {
        set((s) => {
          if (!s.agendaScanReview || index < 0 || index >= s.agendaScanReview.selected.length) {
            return {};
          }
          return {
            agendaScanReview: {
              ...s.agendaScanReview,
              selected: s.agendaScanReview.selected.map((v, i) => (i === index ? checked : v)),
            },
          };
        });
      },

      setAllAgendaScanSelection: (checked) => {
        set((s) => {
          if (!s.agendaScanReview) {
            return {};
          }
          return {
            agendaScanReview: {
              ...s.agendaScanReview,
              selected: s.agendaScanReview.selected.map(() => checked),
            },
          };
        });
      },

      requestFocus: (force = false) => emitFocus(true, force),
      releaseFocus: () => emitFocus(false),

      pushTransient: (item) => {
        if (item.kind === 'volume') {
          const pct = normalizePercentValue(item.value);
          set((curr) => ({
            volumePercent: pct ?? curr.volumePercent,
            isMuted: typeof item.muted === 'boolean' ? item.muted : curr.isMuted,
          }));
        } else if (item.kind === 'brightness') {
          const pct = normalizePercentValue(item.value);
          if (pct !== null) {
            set({ brightnessPercent: pct, brightnessSupported: true });
          }
        }

        const s = get();
        if (shouldSuppressVisualTransient(s, item)) {
          return;
        }
        // Keep expanded view stable if user is actively interacting with expanded tabs.
        if (s.mode === 'expanded') {
          return;
        }

        clearTransientTimer();
        const duration = clampTransientDuration(item.durationMs, defaultTransientMs);
        set({ transient: item, mode: 'transient' });

        transientTimer = setTimeout(() => {
          transientTimer = null;
          set({ transient: null });
          syncPresentation();
        }, duration);
      },

      clearTransient: () => {
        clearTransientTimer();
        set({ transient: null });
        syncPresentation();
      },

      setFullscreen: (isFullscreen) => {
        if (isFullscreen === get().isFullscreen) {
          return;
        }
        clearHoverTimer();
        clearLeaveTimer();
        if (isFullscreen) {
          clearTransientTimer();
          set({
            isFullscreen: true,
            isSummonedOverFullscreen: false,
            transient: null,
            isTyping: false,
          });
          emitFocus(false);
        } else {
          set({ isFullscreen: false, isSummonedOverFullscreen: false });
        }
        syncPresentation();
      },

      setManuallyHidden: (hidden) => {
        clearHoverTimer();
        clearLeaveTimer();
        if (hidden) {
          clearTransientTimer();
          set({ isManuallyHidden: true, transient: null, isTyping: false });
          emitFocus(false);
        } else {
          set({ isManuallyHidden: false });
        }
        syncPresentation();
      },

      summonOverFullscreen: () => {
        clearHoverTimer();
        clearLeaveTimer();
        clearTransientTimer();
        set({
          isSummonedOverFullscreen: true,
          transient: null,
        });
        syncPresentation('expanded');
      },

      setPrivacyMode: (enabled) => {
        set((s) => ({
          privacyMode: enabled,
          settings: { ...s.settings, privacyMode: enabled },
        }));
      },

      togglePrivacyMode: () => {
        get().setPrivacyMode(!get().privacyMode);
      },

      setDnd: (enabled) => {
        set((s) => ({
          dndMode: enabled,
          settings: { ...s.settings, dndMode: enabled },
        }));
      },

      toggleDnd: () => {
        get().setDnd(!get().dndMode);
      },

      setVolumeState: (volumePercent, isMuted) => {
        lastUserVolumeEditAt = Date.now();
        const clamped = Math.round(Math.max(0, Math.min(100, volumePercent)));
        set((s) => ({
          volumePercent: clamped,
          isMuted: isMuted ?? s.isMuted,
        }));
      },

      setMutedState: (isMuted) => {
        lastUserVolumeEditAt = Date.now();
        set({ isMuted });
      },

      setBrightnessState: (brightnessPercent) => {
        lastUserBrightnessEditAt = Date.now();
        const clamped = Math.round(Math.max(0, Math.min(100, brightnessPercent)));
        set({ brightnessPercent: clamped });
      },

      setBrightnessSupported: (supported) => {
        set({ brightnessSupported: supported });
      },

      setTimersAlarms: (items) => {
        set({ timersAlarms: items });
      },

      updateSettings: (patch) => {
        set((s) => {
          const nextSettings: SettingsSnapshot = { ...s.settings, ...patch };
          return {
            settings: nextSettings,
            activeTab: resolveEnabledIslandTab(s.activeTab, nextSettings),
            ...(nextSettings.moduleCalculatorEnabled ? {} : { isCalculatorOpen: false }),
            ...(nextSettings.moduleAiEnabled ? {} : { isAiOverlayOpen: false }),
            ...(patch.privacyMode !== undefined ? { privacyMode: patch.privacyMode } : {}),
            ...(patch.dndMode !== undefined ? { dndMode: patch.dndMode } : {}),
          };
        });
        syncPresentation();
      },

      applyHostMessage: (message) => {
        const applyAudioBrightness = (payload: SystemAudioBrightnessPayload) => {
          const nowMs = Date.now();
          const allowVolumeUpdate = nowMs - lastUserVolumeEditAt > USER_EDIT_HOST_GRACE_MS;
          const allowBrightnessUpdate = nowMs - lastUserBrightnessEditAt > USER_EDIT_HOST_GRACE_MS;

          set((s) => {
            const nextVolume =
              allowVolumeUpdate &&
              typeof payload.volumePercent === 'number' &&
              Number.isFinite(payload.volumePercent)
                ? Math.round(Math.max(0, Math.min(100, payload.volumePercent)))
                : s.volumePercent;
            const nextMuted =
              allowVolumeUpdate && typeof payload.isMuted === 'boolean'
                ? payload.isMuted
                : s.isMuted;
            const nextBrightness =
              allowBrightnessUpdate &&
              typeof payload.brightnessPercent === 'number' &&
              Number.isFinite(payload.brightnessPercent)
                ? Math.round(Math.max(0, Math.min(100, payload.brightnessPercent)))
                : s.brightnessPercent;
            return {
              volumePercent: nextVolume,
              isMuted: nextMuted,
              brightnessPercent: nextBrightness,
              brightnessSupported: payload.brightnessSupported,
            };
          });
        };

        switch (message.type) {
          case 'app:bootstrap': {
            const p = message.payload;
            if (p.settings) {
              get().updateSettings(p.settings);
            }
            if (p.activities) {
              get().setActivities(mergeHostActivities(get().activities, p.activities));
            }
            if (p.shelfItems) {
              set({ shelfItems: p.shelfItems });
            }
            if (p.clipboardEntries) {
              set({ clipboardEntries: p.clipboardEntries });
            }
            if (Array.isArray(p.timersAlarms)) {
              set({ timersAlarms: p.timersAlarms });
            }
            if (p.audioBrightness) {
              applyAudioBrightness(p.audioBrightness);
            }
            if (p.aiStatus !== undefined) {
              set({ aiStatus: p.aiStatus ?? null });
            }
            if (p.weather !== undefined) {
              set({ weather: p.weather ?? null });
            }
            break;
          }
          case 'ai:status':
            set({ aiStatus: message.payload });
            break;
          case 'weather:state':
            set({ weather: message.payload });
            break;
          case 'island:command': {
            const { command, tab, enabled, mode: aiMode, text, snip } = message.payload;
            if (command === 'toggleExpand') {
              get().toggleExpand();
            } else if (command === 'toggleHide') {
              get().setManuallyHidden(!get().isManuallyHidden);
            } else if (command === 'openTab' && tab) {
              get().expand(tab);
            } else if (command === 'setDnd') {
              get().setDnd(enabled ?? !get().dndMode);
            } else if (command === 'setPrivacyMode') {
              get().setPrivacyMode(enabled ?? !get().privacyMode);
            } else if (command === 'summonOverFullscreen') {
              get().summonOverFullscreen();
            } else if (command === 'toggleCalculator') {
              get().toggleCalculator();
            } else if (command === 'toggleCommandPalette') {
              get().toggleCommandPalette();
            } else if (command === 'toggleAiOverlay') {
              get().toggleAiOverlay();
            } else if (command === 'openAiOverlay') {
              get().openAiOverlay(aiMode ?? 'ai', text ?? '', snip ?? null);
            } else if (command === 'pointerLeave') {
              get().onMouseLeavePill();
            } else if (command === 'hostFocusLost') {
              set({ hasFocus: false, isTyping: false });
              scheduleCollapseIfAllowed();
            }
            break;
          }
          case 'media:state': {
            const media = message.payload;
            set((s) => {
              const filtered = s.activities.filter((a) => a.id !== 'smtc-media');
              const isStopped = media.status === 'stopped';
              const nextActivities: LiveActivity[] = isStopped
                ? filtered
                : [
                    ...filtered,
                    {
                      id: 'smtc-media',
                      kind: 'Media',
                      title: media.title,
                      subtitle: media.artist,
                      isActive: true,
                      isPaused: media.status !== 'playing',
                    },
                  ];
              return {
                media,
                mediaLyrics: isStopped ? null : s.mediaLyrics,
                activities: nextActivities,
              };
            });
            syncPresentation();
            break;
          }
          case 'media:beat':
            publishMediaBeat(message.payload);
            break;
          case 'media:playerPresence':
            set({
              musicAppDetected: Boolean(message.payload.musicAppDetected),
              musicAppName: message.payload.appName ?? null,
            });
            break;
          case 'media:lyrics':
            set({ mediaLyrics: message.payload });
            break;
          case 'hud:transient':
            get().pushTransient(message.payload);
            break;
          case 'privacy:state':
            set({ privacy: message.payload });
            break;
          case 'system:pulse':
            set({ systemPulse: message.payload });
            break;
          case 'system:audioBrightness':
            applyAudioBrightness(message.payload);
            break;
          case 'system:audioOutputs':
            set({ audioOutputs: message.payload.devices });
            break;
          case 'system:bluetooth':
            set({ bluetoothDevices: message.payload.devices });
            break;
          case 'captions:state':
            set({
              liveCaptionsRunning: Boolean(message.payload.isRunning),
              liveCaptionsDetectedLang: message.payload.detectedLanguage || 'auto',
            });
            break;
          case 'app:updateState':
            set({ appUpdate: message.payload });
            break;
          case 'shelf:dragState': {
            const wasDragging = get().isDraggingOverDesktopTop;
            const over = message.payload.isDraggingOverDesktopTop;
            set({ isDraggingOverDesktopTop: over });
            if (over && get().mode !== 'hidden' && get().settings.moduleShelfClipboardEnabled) {
              get().expand('shelf');
            } else if (wasDragging && !over) {
              scheduleCollapseIfAllowed();
            }
            break;
          }
          case 'shelf:updated':
            set({ shelfItems: message.payload.items });
            break;
          case 'settings:updated':
            if (message.payload.key) {
              get().updateSettings({
                [message.payload.key]: message.payload.value,
              } as Partial<SettingsSnapshot>);
            }
            break;
          case 'clipboard:updated':
            set({ clipboardEntries: message.payload.items });
            break;
          case 'activities:updated':
            get().setActivities(mergeHostActivities(get().activities, message.payload.activities));
            break;
          case 'fullscreen:state':
            get().setFullscreen(message.payload.isFullscreen);
            break;
        }
      },

      dispose: () => {
        clearHoverTimer();
        clearLeaveTimer();
        clearTransientTimer();
        lastUserVolumeEditAt = 0;
        lastUserBrightnessEditAt = 0;
      },
    };
  });
}

export const islandStore = createIslandStore();

export function useIslandStore<T>(selector: (state: IslandStoreState) => T): T {
  return useStore(islandStore, selector);
}
