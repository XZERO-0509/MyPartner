/**
 * Typed WebView2 JSON bridge contract matching MyPartner.Core (BridgeEnvelope, HostCommandDispatcher,
 * BridgeSecurityGuard, ActivityPriorityEngine, HitTestGeometry, and Repository Models).
 */

export const ALLOWED_BRIDGE_COMMANDS = [
  'island:setHitRects',
  'island:requestFocus',
  'island:releaseFocus',
  'media:control',
  'audio:setVolume',
  'audio:toggleMute',
  'display:setBrightness',
  'shelf:startDragOut',
  'shelf:openFile',
  'shelf:revealFile',
  'shelf:removeItem',
  'shelf:pickFiles',
  'clipboard:copyItem',
  'clipboard:togglePin',
  'clipboard:deleteItem',
  'clipboard:clearUnpinned',
  'data:crud',
  'calendar:importIcs',
  'calendar:scanDocument',
  'alarm:snooze',
  'alarm:dismiss',
  'app:openSettingsWindow',
  'app:setStartup',
  'app:exportBackup',
  'app:importBackup',
  'app:openExternalLink',
  'app:openAppLocation',
  'app:runUpdate',
] as const;

export type BridgeCommandType = (typeof ALLOWED_BRIDGE_COMMANDS)[number];

export const ALLOWED_BRIDGE_COMMAND_SET: ReadonlySet<string> = new Set<string>(
  ALLOWED_BRIDGE_COMMANDS,
);

export interface BridgeEnvelope<TPayload extends object = Record<string, unknown>> {
  id?: string;
  type: string;
  payload: TPayload;
}

export interface BridgeResponse<TData = unknown> {
  id?: string | null;
  type: string;
  ok: boolean;
  data?: TData;
  errorCode?: string | null;
  errorMessage?: string | null;
}

export interface HitRectDip {
  x: number;
  y: number;
  width: number;
  height: number;
  cornerRadius?: number;
}

export interface ChecklistItem {
  id: number;
  text: string;
  completed: boolean;
  isFocusTask: boolean;
  sortOrder: number;
  createdAt: string;
  completedAt?: string | null;
}

export interface PomodoroSession {
  id: number;
  taskId?: number | null;
  phase: string;
  durationSec: number;
  completed: boolean;
  startedAt: string;
  endedAt?: string | null;
}

export interface PomodoroStats {
  totalSessions: number;
  completedSessions: number;
  totalFocusSeconds: number;
  todayFocusSeconds: number;
  weekFocusSeconds: number;
}

export interface TimerAlarmItem {
  id: number;
  kind: 'timer' | 'alarm' | string;
  label: string;
  durationSec?: number | null;
  targetTime?: string | null;
  recurrenceJson?: string | null;
  enabled: boolean;
  createdAt: string;
}

export interface ScratchpadNote {
  id: number;
  title: string;
  content: string;
  pinned: boolean;
  updatedAt: string;
}

export interface CalendarEvent {
  id: number;
  title: string;
  notes: string;
  startAt: string;
  endAt: string;
  recurrence: string;
  reminderMinutes: number;
  source: 'local' | 'ics' | string;
  externalUid?: string | null;
  createdAt?: string | null;
}

export interface CalendarOccurrence {
  event: CalendarEvent;
  startAt: string;
  endAt: string;
}

export interface FileShelfItem {
  id: number;
  filePath: string;
  displayName: string;
  fileSize: number;
  addedAt: string;
}

export interface ClipboardEntry {
  id: number;
  contentType: 'text' | 'image' | string;
  textContent?: string | null;
  imagePath?: string | null;
  pinned: boolean;
  createdAt: string;
}

export interface ScannedScheduleCandidate {
  title: string;
  notes: string;
  startAt: string;
  endAt: string;
  recurrence: string;
}

export interface ScheduleScanResult {
  cancelled: boolean;
  fileName?: string | null;
  events: ScannedScheduleCandidate[];
  warnings: string[];
  truncated: boolean;
}

export interface BackupImportResult {
  success: boolean;
  importedSettings: number;
  importedCalendarEvents: number;
  importedChecklistItems: number;
  importedScratchpadNotes: number;
  importedTimersAlarms: number;
  importedShelfItems: number;
  skippedReasons: string[];
  errorMessage?: string | null;
}

export type LiveActivityKind =
  | 'Alarm'
  | 'Reminder'
  | 'Pomodoro'
  | 'Timer'
  | 'Stopwatch'
  | 'Media'
  | 'Agenda'
  | 'SystemPulse';

export interface LiveActivity {
  id: string;
  kind: LiveActivityKind;
  title: string;
  subtitle?: string | null;
  isActive: boolean;
  isPaused?: boolean;
  isActionableAlert?: boolean;
  triggerAt?: string | null;
  remainingSeconds?: number | null;
}

export type IslandMode =
  | 'hidden'
  | 'idle'
  | 'compact'
  | 'split'
  | 'transient'
  | 'expanded';

export type IslandTabId = 'live' | 'focus' | 'agenda' | 'notes' | 'shelf' | 'system';

export type TransientHudKind =
  | 'volume'
  | 'brightness'
  | 'battery'
  | 'bluetooth'
  | 'keyState'
  | 'wellness'
  | 'notification'
  | 'alarm';

export interface TransientHudItem {
  kind: TransientHudKind;
  label?: string;
  value?: number;
  muted?: boolean;
  charging?: boolean;
  deviceName?: string;
  appName?: string;
  title?: string;
  body?: string;
  durationMs?: number;
  alarmId?: number;
}

export interface MediaStatePayload {
  status: 'playing' | 'paused' | 'stopped' | string;
  title: string;
  artist: string;
  albumTitle?: string | null;
  albumArtDataUrl?: string | null;
  accentColor?: string | null;
  positionSec: number;
  durationSec: number;
  isMusic?: boolean;
}

export interface MediaLyricLine {
  timeSec: number;
  text: string;
}

export interface MediaLyricsPayload {
  trackKey: string;
  status: 'none' | 'loading' | 'ready' | 'notFound' | 'offline' | string;
  isSynced: boolean;
  lines: MediaLyricLine[];
  source: string;
}

export interface PrivacyStatePayload {
  cameraActive: boolean;
  cameraApps: string[];
  micActive: boolean;
  micApps: string[];
}

export interface SystemPulsePayload {
  cpuPercent: number;
  ramUsedGb: number;
  ramTotalGb: number;
  batteryPercent: number;
  isCharging: boolean;
  netUpKbps: number;
  netDownKbps: number;
}

export type IslandStyle = 'pill' | 'notch';
export type IdleDisplayMode = 'minimal' | 'clock' | 'clockPulse';
export type AnimationFeel = 'snappy' | 'balanced' | 'soft';
export type TriggerMode = 'hoverAndClick' | 'clickOnly';
export type AppLanguage = 'en' | 'id' | 'ja' | 'ko' | 'zh' | 'vi' | 'es' | 'fr' | 'de';

export interface SettingsSnapshot {
  style: IslandStyle;
  scalePercent: number;
  topMarginPx: number;
  rimIntensity: number;
  ambientGlow: boolean;
  idleDisplay: IdleDisplayMode;
  activeOpacityPercent: number;
  idleFadeEnabled: boolean;
  idleOpacityPercent: number;
  language: AppLanguage;
  animationFeel: AnimationFeel;
  targetMonitorId: string;
  triggerMode: TriggerMode;
  hoverOpenDelayMs: number;
  leaveCollapseDelayMs: number;
  fullscreenAutoHide: boolean;
  wakeOnAlarm: boolean;
  privacyMode: boolean;
  dndMode: boolean;
  clipboardCapturePaused: boolean;
  clipboardMaxUnpinned: number;
  clipboardClearOnLock: boolean;
  pomodoroFocusMinutes: number;
  pomodoroShortBreakMinutes: number;
  pomodoroLongBreakMinutes: number;
  pomodoroCyclesBeforeLongBreak: number;
  pomodoroAutoPauseMedia: boolean;
  wellnessWaterMinutes: number;
  wellnessEyeBreakMinutes: number;
  wellnessStretchMinutes: number;
  notificationsBridgeEnabled: boolean;
  mutedNotificationApps: string[];
  startupEnabled: boolean;
  hotkeyToggleExpand: string;
  hotkeyToggleHide: string;
  hotkeyToggleFocus: string;
  hotkeyQuickNote: string;
  hotkeyPrivacyMode: string;
  hotkeyCalculator: string;
  moduleMediaEnabled: boolean;
  lyricsEnabled: boolean;
  modulePomodoroEnabled: boolean;
  moduleTimersAlarmsEnabled: boolean;
  moduleCalendarEnabled: boolean;
  moduleNotesEnabled: boolean;
  moduleShelfClipboardEnabled: boolean;
  moduleCalculatorEnabled: boolean;
  wellnessWaterEnabled: boolean;
  wellnessEyeBreakEnabled: boolean;
  wellnessStretchEnabled: boolean;
  systemHudEnabled: boolean;
  privacyIndicatorEnabled: boolean;
}

export const DEFAULT_SETTINGS: SettingsSnapshot = {
  style: 'pill',
  scalePercent: 100,
  topMarginPx: 10,
  rimIntensity: 12,
  ambientGlow: true,
  idleDisplay: 'minimal',
  activeOpacityPercent: 100,
  idleFadeEnabled: true,
  idleOpacityPercent: 18,
  language: 'en',
  animationFeel: 'balanced',
  targetMonitorId: 'primary',
  triggerMode: 'hoverAndClick',
  hoverOpenDelayMs: 220,
  leaveCollapseDelayMs: 300,
  fullscreenAutoHide: true,
  wakeOnAlarm: false,
  privacyMode: false,
  dndMode: false,
  clipboardCapturePaused: false,
  clipboardMaxUnpinned: 20,
  clipboardClearOnLock: false,
  pomodoroFocusMinutes: 25,
  pomodoroShortBreakMinutes: 5,
  pomodoroLongBreakMinutes: 15,
  pomodoroCyclesBeforeLongBreak: 4,
  pomodoroAutoPauseMedia: false,
  wellnessWaterMinutes: 45,
  wellnessEyeBreakMinutes: 20,
  wellnessStretchMinutes: 60,
  notificationsBridgeEnabled: true,
  mutedNotificationApps: [],
  startupEnabled: false,
  hotkeyToggleExpand: 'Ctrl+Alt+Space',
  hotkeyToggleHide: 'Ctrl+Alt+H',
  hotkeyToggleFocus: 'Ctrl+Alt+F',
  hotkeyQuickNote: 'Ctrl+Alt+N',
  hotkeyPrivacyMode: 'Ctrl+Alt+P',
  hotkeyCalculator: 'Ctrl+Alt+C',
  moduleMediaEnabled: true,
  lyricsEnabled: true,
  modulePomodoroEnabled: true,
  moduleTimersAlarmsEnabled: true,
  moduleCalendarEnabled: true,
  moduleNotesEnabled: true,
  moduleShelfClipboardEnabled: true,
  moduleCalculatorEnabled: true,
  wellnessWaterEnabled: true,
  wellnessEyeBreakEnabled: true,
  wellnessStretchEnabled: true,
  systemHudEnabled: true,
  privacyIndicatorEnabled: true,
};

export type DataCrudPayload =
  | { entity: 'settings'; action: 'getAll' }
  | { entity: 'settings'; action: 'get' | 'delete'; key: string }
  | { entity: 'settings'; action: 'set'; key: string; value: unknown }
  | { entity: 'checklist'; action: 'list' }
  | { entity: 'checklist'; action: 'create' | 'add'; text: string; sortOrder?: number }
  | {
      entity: 'checklist';
      action: 'update';
      id: number;
      text: string;
      completed: boolean;
      sortOrder: number;
    }
  | { entity: 'checklist'; action: 'delete' | 'setFocus'; id: number }
  | { entity: 'pomodoro'; action: 'list' }
  | { entity: 'pomodoro'; action: 'stats'; now?: string }
  | {
      entity: 'pomodoro';
      action: 'log' | 'create';
      phase: string;
      durationSec: number;
      completed: boolean;
      taskId?: number | null;
      startedAt?: string;
      endedAt?: string;
    }
  | { entity: 'timerAlarm' | 'timersAlarms'; action: 'list' }
  | { entity: 'timerAlarm' | 'timersAlarms'; action: 'get' | 'delete'; id: number }
  | {
      entity: 'timerAlarm' | 'timersAlarms';
      action: 'create';
      kind: string;
      label?: string;
      durationSec?: number | null;
      targetTime?: string | null;
      recurrenceJson?: string | null;
      enabled?: boolean;
    }
  | {
      entity: 'timerAlarm' | 'timersAlarms';
      action: 'update';
      id: number;
      label?: string;
      durationSec?: number | null;
      targetTime?: string | null;
      recurrenceJson?: string | null;
      enabled?: boolean;
    }
  | { entity: 'scratchpad'; action: 'list' }
  | { entity: 'scratchpad'; action: 'get' | 'delete'; id: number }
  | {
      entity: 'scratchpad';
      action: 'create';
      title?: string;
      content?: string;
      pinned?: boolean;
    }
  | {
      entity: 'scratchpad';
      action: 'update';
      id: number;
      title?: string;
      content?: string;
      pinned?: boolean;
    }
  | { entity: 'calendar'; action: 'list' | 'occurrences'; from?: string; to?: string }
  | { entity: 'calendar'; action: 'get' | 'delete'; id: number }
  | {
      entity: 'calendar';
      action: 'create' | 'update' | 'upsert';
      id?: number;
      title: string;
      notes?: string;
      startAt: string;
      endAt: string;
      recurrence?: string;
      reminderMinutes?: number;
      source?: string;
      externalUid?: string | null;
    }
  | { entity: 'shelf'; action: 'list' }
  | { entity: 'clipboard'; action: 'list' };

export interface BridgeCommandPayloadMap {
  'island:setHitRects': { rects: HitRectDip[] };
  'island:requestFocus': Record<string, never>;
  'island:releaseFocus': Record<string, never>;
  'media:control':
    | { action: 'playPause' | 'next' | 'previous' }
    | { action: 'seek'; positionSec: number };
  'audio:setVolume': { volume: number };
  'audio:toggleMute': Record<string, never>;
  'display:setBrightness': { brightness: number };
  'shelf:startDragOut': { itemId: number };
  'shelf:openFile': { itemId: number };
  'shelf:revealFile': { itemId: number };
  'shelf:removeItem': { itemId: number };
  'shelf:pickFiles': Record<string, never>;
  'clipboard:copyItem': { itemId: number };
  'clipboard:togglePin': { itemId: number };
  'clipboard:deleteItem': { itemId: number };
  'clipboard:clearUnpinned': Record<string, never>;
  'data:crud': DataCrudPayload;
  'calendar:importIcs': { icsContent?: string };
  'calendar:scanDocument': Record<string, never>;
  'alarm:snooze': { alarmId: number; snoozeMinutes?: number };
  'alarm:dismiss': { alarmId: number };
  'app:openSettingsWindow': Record<string, never>;
  'app:setStartup': { enabled: boolean };
  'app:exportBackup': Record<string, never>;
  'app:importBackup': { json?: string };
  'app:openExternalLink': { url: string };
  'app:openAppLocation': { target: 'install' | 'data' };
  'app:runUpdate': Record<string, never>;
}

export interface BridgeCommandResponseMap {
  'island:setHitRects': { count: number };
  'island:requestFocus': undefined;
  'island:releaseFocus': undefined;
  'media:control': undefined;
  'audio:setVolume': { volume: number };
  'audio:toggleMute': undefined;
  'display:setBrightness': { brightness: number; supported?: boolean };
  'shelf:startDragOut': undefined;
  'shelf:openFile': { action: string };
  'shelf:revealFile': undefined;
  'shelf:removeItem': { removed: boolean };
  'shelf:pickFiles': { items: FileShelfItem[]; skipped: string[] };
  'clipboard:copyItem': undefined;
  'clipboard:togglePin': ClipboardEntry;
  'clipboard:deleteItem': { deleted: boolean };
  'clipboard:clearUnpinned': { deleted: number };
  'data:crud': unknown;
  'calendar:importIcs': {
    importedCount: number;
    truncated?: boolean;
    warnings?: string[];
    cancelled?: boolean;
  };
  'calendar:scanDocument': ScheduleScanResult;
  'alarm:snooze': { alarmId: number; snoozeMinutes: number };
  'alarm:dismiss': { alarmId: number };
  'app:openSettingsWindow': undefined;
  'app:setStartup': { enabled: boolean };
  'app:exportBackup': { savedPath?: string | null; cancelled?: boolean; json?: string };
  'app:importBackup': BackupImportResult | { cancelled: true };
  'app:openExternalLink': undefined;
  'app:openAppLocation': { target: 'install' | 'data'; path: string; hasUpdater: boolean };
  'app:runUpdate': { started: boolean; reason: string; repoPath?: string | null };
}

export type IslandHostCommandName =
  | 'toggleExpand'
  | 'toggleHide'
  | 'openTab'
  | 'setDnd'
  | 'setPrivacyMode'
  | 'summonOverFullscreen'
  | 'toggleCalculator';

export interface SystemAudioBrightnessPayload {
  volumePercent?: number | null;
  isMuted?: boolean | null;
  brightnessPercent?: number | null;
  brightnessSupported: boolean;
}

export type HostPushMessage =
  | {
      type: 'app:bootstrap';
      payload: {
        settings?: Partial<SettingsSnapshot>;
        monitors?: Array<{ id: string; name: string; isPrimary: boolean }>;
        activities?: LiveActivity[];
        shelfItems?: FileShelfItem[];
        clipboardEntries?: ClipboardEntry[];
        timersAlarms?: TimerAlarmItem[];
        audioBrightness?: SystemAudioBrightnessPayload | null;
      };
    }
  | {
      type: 'island:command';
      payload: {
        command: IslandHostCommandName;
        tab?: IslandTabId;
        enabled?: boolean;
      };
    }
  | { type: 'media:state'; payload: MediaStatePayload }
  | { type: 'media:lyrics'; payload: MediaLyricsPayload }
  | { type: 'hud:transient'; payload: TransientHudItem }
  | { type: 'privacy:state'; payload: PrivacyStatePayload }
  | { type: 'system:pulse'; payload: SystemPulsePayload }
  | { type: 'system:audioBrightness'; payload: SystemAudioBrightnessPayload }
  | { type: 'shelf:dragState'; payload: { isDraggingOverDesktopTop: boolean } }
  | { type: 'shelf:updated'; payload: { items: FileShelfItem[] } }
  | { type: 'clipboard:updated'; payload: { items: ClipboardEntry[] } }
  | { type: 'activities:updated'; payload: { activities: LiveActivity[] } }
  | { type: 'fullscreen:state'; payload: { isFullscreen: boolean } };
