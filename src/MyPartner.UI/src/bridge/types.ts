/**
 * Typed WebView2 JSON bridge contract matching MyPartner.Core (BridgeEnvelope, HostCommandDispatcher,
 * BridgeSecurityGuard, ActivityPriorityEngine, HitTestGeometry, and Repository Models).
 */

export const ALLOWED_BRIDGE_COMMANDS = [
  'island:setHitRects',
  'island:requestFocus',
  'island:releaseFocus',
  'media:control',
  'media:openLyricsStage',
  'audio:setVolume',
  'audio:toggleMute',
  'audio:listOutputs',
  'audio:setDefaultOutput',
  'audio:listAppSessions',
  'audio:setAppSessionVolume',
  'audio:setAppSessionMute',
  'system:quickAction',
  'display:setBrightness',
  'shelf:startDragOut',
  'shelf:openFile',
  'shelf:revealFile',
  'shelf:removeItem',
  'shelf:pickFiles',
  'shelf:startLanShare',
  'shelf:stopLanShare',
  'shelf:getLanShareStatus',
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
  'app:openAiStudio',
  'app:setStartup',
  'app:exportBackup',
  'app:importBackup',
  'app:openExternalLink',
  'app:openAppLocation',
  'app:runUpdate',
  'app:getUpdateState',
  'app:checkUpdate',
  'app:installUpdate',
  'app:deferUpdate',
  'ai:sendPrompt',
  'ai:translate',
  'ai:promoteToStudio',
  'ai:cancelRequest',
  'ai:captureSnip',
  'ai:listSessions',
  'ai:getSession',
  'ai:deleteSession',
  'ai:renameSession',
  'ai:exportDocument',
  'ai:getProviderStatus',
  'ai:listOllamaModels',
  'ai:listProviderModels',
  'ai:saveProviderSecret',
  'ai:deleteProviderSecret',
  'ai:testProviderConnection',
  'studio:windowControl',
  'weather:get',
  'weather:searchCities',
  'weather:setLocation',
  'notebook:list',
  'notebook:get',
  'notebook:create',
  'notebook:update',
  'notebook:delete',
  'notebook:pickFiles',
  'notebook:addNote',
  'notebook:updateNote',
  'notebook:addLink',
  'notebook:deleteSource',
  'notebook:openSource',
  'notebook:revealSource',
  'notebook:pickCover',
  'notebook:readPreview',
  'captions:getState',
  'captions:start',
  'captions:stop',
  'captions:updateConfig',
  'captions:downloadModel',
  'captions:deleteModel',
  'captions:saveApiKey',
  'captions:clearHistory',
  'captions:sendTest',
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
  flatTop?: boolean;
  notchEarDip?: number;
  isIdle?: boolean;
  isExpanded?: boolean;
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
  secondaryAccentColor?: string | null;
  positionSec: number;
  durationSec: number;
  isMusic?: boolean;
}

export interface MediaBeatPayload {
  energy: number;
  bass: number;
  pulse: number;
}

export interface MusicPlayerPresencePayload {
  musicAppDetected: boolean;
  appName?: string | null;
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

export type UpdateMode = 'ask' | 'auto';

export interface AppUpdateStateSnapshot {
  currentVersion: string;
  status: 'idle' | 'checking' | 'upToDate' | 'available' | 'downloading' | 'installing' | 'error';
  latestVersion?: string | null;
  releaseName?: string | null;
  releaseNotes?: string | null;
  downloadUrl?: string | null;
  releasePageUrl?: string | null;
  assetSizeBytes?: number | null;
  downloadProgress?: number | null;
  errorMessage?: string | null;
  updateMode: UpdateMode;
  deferredVersion?: string | null;
  deferredUntilUtcMs?: number | null;
  lastCheckedUtcMs?: number | null;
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

export interface AudioOutputDeviceInfo {
  id: string;
  name: string;
  isDefault: boolean;
  kind: 'bluetooth' | 'headphones' | 'hdmi' | 'speaker' | string;
}

export interface AppAudioSessionInfo {
  sessionId: string;
  processId: number;
  displayName: string;
  processName: string;
  volumePercent: number;
  isMuted: boolean;
  isActive: boolean;
  accentColor: string;
}

export interface LanShareStatus {
  active: boolean;
  shareId?: string | null;
  fileName?: string | null;
  fileSize: number;
  url?: string | null;
  lanIp?: string | null;
  port: number;
  expiresAtUtc?: string | null;
  maxDownloads: number;
  downloadsUsed: number;
  qrSize: number;
  qrModules?: string | null;
}

export type DesktopWidgetTheme =
  | 'minimalGlass'
  | 'midnightCyber'
  | 'cozyLofi'
  | 'pixelRetro'
  | 'cleanLight';

export type LyricsStageLayout =
  | 'kineticPoster'
  | 'appleSing'
  | 'minimalStudio'
  | 'vinylAmbient';

export type LyricsStageAnimation =
  | 'kineticPop'
  | 'wordGlow'
  | 'typewriter'
  | 'cinematicFade';

export interface BluetoothDevicePayload {
  id: string;
  name: string;
  isConnected: boolean;
  batteryPercent?: number | null;
}

export type QuickSystemActionKind = 'lockPc' | 'sleepPc' | 'toggleDarkMode' | 'openSoundSettings';

export interface QuickSystemActionResult {
  executed: boolean;
  action: QuickSystemActionKind | string;
  message: string;
  darkModeEnabled?: boolean | null;
}

export type IslandStyle = 'pill' | 'notch';
export type IdleDisplayMode = 'minimal' | 'clock' | 'clockPulse';
export type RgbHaloMode = 'off' | 'idleAndMusic' | 'musicOnly' | 'always';
export type AnimationFeel = 'snappy' | 'balanced' | 'soft';
export type TriggerMode = 'hoverAndClick' | 'clickOnly';
export type AppLanguage = 'en' | 'id' | 'ja' | 'ko' | 'zh' | 'vi' | 'es' | 'fr' | 'de';

export type AiProviderId = 'gemini' | 'openaiCompat' | 'ollama';
export type AiRoutingMode = 'auto' | 'cloudOnly' | 'offlineOnly';
export type AiTranslateTone = 'natural' | 'formal' | 'casual' | 'academic' | 'concise';
export type AiStudioBackdrop = 'clear' | 'bubble' | 'acrylic' | 'mica';
export type AiStudioTheme = 'light' | 'dark';
export type AiModelTier = 'auto' | 'everyday' | 'deep' | 'complex' | 'custom';
export type AiThinkingLevel = 'off' | 'low' | 'medium' | 'high';
export type AiSystemPersona = 'default' | 'concise' | 'tutor' | 'coder' | 'academic' | 'japanese';
export type AiOverlayMode = 'ai' | 'translate' | 'snip';
export type AiStudioView = 'weather' | 'notebooks' | 'agenda' | 'translate' | 'captions' | 'document' | 'chat';

export type CaptionEngineKind = 'whisperLocal' | 'groqCloud' | 'deepgramCloud';
export type CaptionAudioSourceKind = 'mic' | 'system' | 'both';
export type CaptionOverlayTheme = 'spotify' | 'karaoke' | 'minimal';
export type CaptionDisplayMode = 'sentence' | 'words';

export interface CaptionOverlayStyle {
  theme: CaptionOverlayTheme;
  fontSizePx: number;
  maxVisibleLines: number;
  highlightColor: string;
  accentColor: string;
  translationColor: string;
  backgroundOpacity: number;
  verticalPosition: 'bottom' | 'center' | 'top';
  textAlign: 'center' | 'left' | 'right';
  showLanguageBadge: boolean;
  showTranslation: boolean;
  fontFamily: string;
  textShadowIntensity: number;
  displayMode: CaptionDisplayMode;
  wordsPerChunk: number;
  autoHideAfterSec: number;
}

export interface CaptionConfig {
  engine: CaptionEngineKind;
  whisperModel: string;
  audioSource: CaptionAudioSourceKind;
  inputDeviceId?: string | null;
  languageMode: string;
  bilingualEnabled: boolean;
  targetLanguage: string;
  customVocabularyPrompt: string;
  silenceThresholdDb: number;
  chunkPauseMs: number;
  maxSegmentSeconds: number;
  overlayPort: number;
  style: CaptionOverlayStyle;
}

export interface CaptionWhisperModelInfo {
  id: string;
  displayName: string;
  approxSizeMb: number;
  recommended: boolean;
  installed: boolean;
  fileSizeBytes: number;
}

export interface CaptionAudioInputDevice {
  id: string;
  name: string;
  isDefault: boolean;
}

export interface CaptionLineEntry {
  id: string;
  timestampMs: number;
  originalText: string;
  translatedText?: string | null;
  detectedLanguage: string;
  detectedLanguageLabel: string;
  isFinal: boolean;
  durationMs: number;
  confidence: number;
}

export interface CaptionStatusSnapshot {
  isRunning: boolean;
  state: 'idle' | 'starting' | 'downloadingModel' | 'listening' | 'transcribing' | 'error' | string;
  statusMessage?: string | null;
  engine: CaptionEngineKind | string;
  activeBackend: string;
  audioSource: CaptionAudioSourceKind | string;
  audioLevel: number;
  detectedLanguage: string;
  overlayUrl: string;
  overlayConnectedClients: number;
  modelDownloadProgress?: number | null;
  modelDownloadingId?: string | null;
  hasGroqApiKey: boolean;
  hasDeepgramApiKey: boolean;
  config: CaptionConfig;
  models: CaptionWhisperModelInfo[];
  inputDevices: CaptionAudioInputDevice[];
  recentLines: CaptionLineEntry[];
}

export type WeatherConditionKind =
  | 'clear'
  | 'partlyCloudy'
  | 'cloudy'
  | 'fog'
  | 'drizzle'
  | 'rain'
  | 'snow'
  | 'thunderstorm';

export interface WeatherLocation {
  city: string;
  region: string;
  country: string;
  latitude: number;
  longitude: number;
  timezone: string;
  isAutoDetected?: boolean;
}

export interface WeatherHourlyPoint {
  timeIso: string;
  temperatureC: number;
  weatherCode: number;
  conditionKind: WeatherConditionKind | string;
  isDay: boolean;
  precipitationProbability: number;
}

export interface WeatherDailyPoint {
  dateIso: string;
  weatherCode: number;
  conditionKind: WeatherConditionKind | string;
  conditionLabel: string;
  tempMaxC: number;
  tempMinC: number;
  precipitationProbabilityMax: number;
  uvIndexMax: number;
  sunriseIso: string;
  sunsetIso: string;
}

export interface WeatherSnapshot {
  location: WeatherLocation;
  temperatureC: number;
  apparentTemperatureC: number;
  tempMaxC: number;
  tempMinC: number;
  weatherCode: number;
  conditionKind: WeatherConditionKind | string;
  conditionLabel: string;
  isDay: boolean;
  humidityPercent: number;
  cloudCoverPercent: number;
  windSpeedKmh: number;
  windDirectionDeg: number;
  windGustsKmh: number;
  pressureHpa: number;
  precipitationMm: number;
  rainMm: number;
  visibilityKm: number;
  uvIndex: number;
  usAqi?: number | null;
  pm25?: number | null;
  pm10?: number | null;
  sunriseIso: string;
  sunsetIso: string;
  hourly: WeatherHourlyPoint[];
  daily: WeatherDailyPoint[];
  updatedAt: string;
  isFallbackData?: boolean;
  errorMessage?: string | null;
}

export interface NotebookSummary {
  id: string;
  title: string;
  emoji: string;
  coverImageDataUrl?: string | null;
  colorAccent?: string | null;
  pinned: boolean;
  sourceCount: number;
  createdAt: string;
  updatedAt: string;
}

export interface NotebookSourceRecord {
  id: string;
  notebookId: string;
  kind: 'file' | 'note' | 'link' | string;
  title: string;
  filePath?: string | null;
  fileSize: number;
  fileExt?: string | null;
  url?: string | null;
  noteContent?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface NotebookDetail {
  notebook: NotebookSummary;
  sources: NotebookSourceRecord[];
}

export interface NotebookFilePreview {
  sourceId: string;
  title: string;
  content?: string | null;
  supported: boolean;
  truncated: boolean;
  message?: string | null;
}

export interface AiCitation {
  title: string;
  url: string;
}

export interface AiProposedAction {
  kind: 'saveNote' | 'addAgenda' | 'addChecklist' | 'startPomodoro' | string;
  label: string;
  params: Record<string, string>;
}

export interface AiMessageMetadata {
  providerId: string;
  modelName: string;
  usedWebSearch: boolean;
  webSearchDegraded: boolean;
  usedOfflineFallback: boolean;
  hasImageSnip: boolean;
}

export interface AiSessionSummary {
  id: string;
  title: string;
  mode: 'chat' | 'translate' | 'document' | string;
  providerId: string;
  modelName: string;
  pinned: boolean;
  createdAt: string;
  updatedAt: string;
  preview?: string | null;
}

export interface AiMessageRecord {
  id: string;
  sessionId: string;
  role: 'user' | 'assistant' | 'system' | string;
  content: string;
  citations: AiCitation[];
  proposedActions: AiProposedAction[];
  metadata?: AiMessageMetadata | null;
  createdAt: string;
}

export interface AiSessionDetail {
  session: AiSessionSummary;
  messages: AiMessageRecord[];
}

export interface AiProviderSecretInfo {
  providerId: string;
  hasKey: boolean;
  keyHint: string;
}

export interface AiTierAvailability {
  tierId: 'auto' | 'everyday' | 'deep' | 'complex' | string;
  modelId: string;
  displayModel: string;
  providerId: string;
  unlocked: boolean;
  lockReason?: string | null;
}

export interface AiProviderStatusSnapshot {
  networkOnline: boolean;
  activeProvider: string;
  activeModel: string;
  routingMode: AiRoutingMode | string;
  ollamaRunning: boolean;
  ollamaModels: string[];
  geminiSecret: AiProviderSecretInfo;
  openAiSecret: AiProviderSecretInfo;
  stateBadge: 'online' | 'offlineLocal' | 'offlineFallback' | 'offlineUnavailable' | string;
  activeTier?: AiModelTier | string;
  detectedCloudModels?: string[];
  tiers?: AiTierAvailability[];
}

export interface AiSnipCaptureResult {
  cancelled: boolean;
  snipId?: string | null;
  previewDataUrl?: string | null;
  width: number;
  height: number;
}

export interface AiExportSheet {
  name: string;
  headers: string[];
  rows: string[][];
}

export interface AiExportResult {
  cancelled: boolean;
  success: boolean;
  savedPath?: string | null;
  format: string;
  errorMessage?: string | null;
}

export interface AiStreamDeltaPayload {
  requestId: string;
  sessionId?: string | null;
  deltaText: string;
  done: boolean;
  citations?: AiCitation[] | null;
  proposedActions?: AiProposedAction[] | null;
  usedProvider: string;
  usedModel: string;
  isOfflineFallback: boolean;
  webSearchDegraded?: boolean;
  errorCode?: string | null;
  errorMessage?: string | null;
}

export interface SettingsSnapshot {
  style: IslandStyle;
  scalePercent: number;
  topMarginPx: number;
  rimIntensity: number;
  ambientGlow: boolean;
  musicBeatAuraEnabled: boolean;
  rgbHaloMode: RgbHaloMode;
  idleDisplay: IdleDisplayMode;
  idleShowWeather: boolean;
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
  hotkeyAiQuickOverlay: string;
  hotkeySelectTranslate: string;
  hotkeyScreenSnip: string;
  moduleMediaEnabled: boolean;
  lyricsEnabled: boolean;
  modulePomodoroEnabled: boolean;
  moduleTimersAlarmsEnabled: boolean;
  moduleCalendarEnabled: boolean;
  moduleNotesEnabled: boolean;
  moduleShelfClipboardEnabled: boolean;
  moduleCalculatorEnabled: boolean;
  moduleAiEnabled: boolean;
  wellnessWaterEnabled: boolean;
  wellnessEyeBreakEnabled: boolean;
  wellnessStretchEnabled: boolean;
  systemHudEnabled: boolean;
  privacyIndicatorEnabled: boolean;
  aiActiveCloudProvider: 'gemini' | 'openaiCompat';
  aiRoutingMode: AiRoutingMode;
  aiGeminiModel: string;
  aiOpenAiBaseUrl: string;
  aiOpenAiModel: string;
  aiOpenAiSupportsVision: boolean;
  aiOllamaPort: number;
  aiOllamaModel: string;
  aiDefaultTargetLanguage: string;
  aiDefaultTone: AiTranslateTone;
  aiThinkingLevel: AiThinkingLevel;
  aiTemperaturePercent: number;
  aiMaxOutputTokens: number;
  aiSystemPersona: AiSystemPersona;
  aiCustomSystemPrompt: string;
  aiModelTier: AiModelTier;
  aiStudioTheme: AiStudioTheme;
  aiStudioBackdrop: AiStudioBackdrop;
  aiStudioOpacityPercent: number;
  aiStudioTextOpacityPercent: number;
  aiStudioStealthMode: boolean;
  aiStudioTopmost: boolean;
  weatherUnit: 'C' | 'F';
  weatherLocationMode: 'auto' | 'custom';
  weatherCustomCity: string;
  weatherCustomRegion: string;
  weatherCustomCountry: string;
  weatherCustomLat?: number | null;
  weatherCustomLon?: number | null;
  weatherCustomTimezone: string;
  updateMode: UpdateMode;
  desktopWidgetsEnabled: boolean;
  desktopWidgetsLocked: boolean;
  desktopWidgetClockEnabled: boolean;
  desktopWidgetMusicEnabled: boolean;
  desktopWidgetStatsEnabled: boolean;
  desktopWidgetTheme: DesktopWidgetTheme;
  desktopWidgetsOpacityPercent: number;
  desktopWidgetsLayoutJson: string;
  lyricsStageLayout: LyricsStageLayout;
  lyricsStageAnimation: LyricsStageAnimation;
  lyricsStageVisualizerEnabled: boolean;
  lyricsStageUppercase: boolean;
  lyricsStageFontScalePercent: number;
}

export const DEFAULT_SETTINGS: SettingsSnapshot = {
  style: 'pill',
  scalePercent: 100,
  topMarginPx: 10,
  rimIntensity: 12,
  ambientGlow: true,
  musicBeatAuraEnabled: true,
  rgbHaloMode: 'idleAndMusic',
  idleDisplay: 'minimal',
  idleShowWeather: false,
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
  hotkeyAiQuickOverlay: 'Ctrl+Alt+A',
  hotkeySelectTranslate: 'Ctrl+Alt+T',
  hotkeyScreenSnip: 'Ctrl+Alt+S',
  moduleMediaEnabled: true,
  lyricsEnabled: true,
  modulePomodoroEnabled: true,
  moduleTimersAlarmsEnabled: true,
  moduleCalendarEnabled: true,
  moduleNotesEnabled: true,
  moduleShelfClipboardEnabled: true,
  moduleCalculatorEnabled: true,
  moduleAiEnabled: true,
  wellnessWaterEnabled: true,
  wellnessEyeBreakEnabled: true,
  wellnessStretchEnabled: true,
  systemHudEnabled: true,
  privacyIndicatorEnabled: true,
  aiActiveCloudProvider: 'gemini',
  aiRoutingMode: 'auto',
  aiGeminiModel: 'gemini-3.5-flash',
  aiOpenAiBaseUrl: 'https://api.openai.com/v1',
  aiOpenAiModel: 'gpt-4o-mini',
  aiOpenAiSupportsVision: false,
  aiOllamaPort: 11434,
  aiOllamaModel: 'gemma3:4b',
  aiDefaultTargetLanguage: 'Indonesian',
  aiDefaultTone: 'natural',
  aiThinkingLevel: 'low',
  aiTemperaturePercent: 70,
  aiMaxOutputTokens: 4096,
  aiSystemPersona: 'default',
  aiCustomSystemPrompt: '',
  aiModelTier: 'auto',
  aiStudioTheme: 'light',
  aiStudioBackdrop: 'clear',
  aiStudioOpacityPercent: 24,
  aiStudioTextOpacityPercent: 90,
  aiStudioStealthMode: false,
  aiStudioTopmost: false,
  weatherUnit: 'C',
  weatherLocationMode: 'auto',
  weatherCustomCity: '',
  weatherCustomRegion: '',
  weatherCustomCountry: '',
  weatherCustomLat: null,
  weatherCustomLon: null,
  weatherCustomTimezone: 'auto',
  updateMode: 'ask',
  desktopWidgetsEnabled: false,
  desktopWidgetsLocked: true,
  desktopWidgetClockEnabled: true,
  desktopWidgetMusicEnabled: true,
  desktopWidgetStatsEnabled: true,
  desktopWidgetTheme: 'minimalGlass',
  desktopWidgetsOpacityPercent: 88,
  desktopWidgetsLayoutJson: '',
  lyricsStageLayout: 'kineticPoster',
  lyricsStageAnimation: 'kineticPop',
  lyricsStageVisualizerEnabled: true,
  lyricsStageUppercase: true,
  lyricsStageFontScalePercent: 100,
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
  | { entity: 'scratchpad' | 'notes'; action: 'list' }
  | { entity: 'scratchpad' | 'notes'; action: 'get' | 'delete'; id: number }
  | {
      entity: 'scratchpad' | 'notes';
      action: 'create';
      title?: string;
      content?: string;
      pinned?: boolean;
    }
  | {
      entity: 'scratchpad' | 'notes';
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
  'media:openLyricsStage': Record<string, never>;
  'audio:setVolume': { volume: number };
  'audio:toggleMute': Record<string, never>;
  'audio:listOutputs': Record<string, never>;
  'audio:setDefaultOutput': { deviceId: string };
  'audio:listAppSessions': Record<string, never>;
  'audio:setAppSessionVolume': { sessionId: string; volume: number };
  'audio:setAppSessionMute': { sessionId: string; muted: boolean };
  'system:quickAction': { action: QuickSystemActionKind };
  'display:setBrightness': { brightness: number };
  'shelf:startDragOut': { itemId: number };
  'shelf:openFile': { itemId: number };
  'shelf:revealFile': { itemId: number };
  'shelf:removeItem': { itemId: number };
  'shelf:pickFiles': Record<string, never>;
  'shelf:startLanShare': { itemId: number };
  'shelf:stopLanShare': Record<string, never>;
  'shelf:getLanShareStatus': Record<string, never>;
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
  'app:openAiStudio': { initialView?: AiStudioView; sessionId?: string; initialText?: string };
  'app:setStartup': { enabled: boolean };
  'app:exportBackup': Record<string, never>;
  'app:importBackup': { json?: string };
  'app:openExternalLink': { url: string };
  'app:openAppLocation': { target: 'install' | 'data' };
  'app:runUpdate': Record<string, never>;
  'app:getUpdateState': Record<string, never>;
  'app:checkUpdate': { manual?: boolean };
  'app:installUpdate': Record<string, never>;
  'app:deferUpdate': { version?: string | null; deferHours?: number };
  'ai:sendPrompt': {
    requestId?: string;
    sessionId?: string | null;
    mode?: 'chat' | 'translate' | 'document';
    prompt?: string;
    snipId?: string | null;
    webSearch?: boolean;
    sourceLanguage?: string;
    targetLanguage?: string;
    tone?: string;
    includeNuance?: boolean;
    formatPreset?: string;
    callerWindow?: 'island' | 'aiStudio';
  };
  'ai:translate': {
    requestId?: string;
    sessionId?: string | null;
    text?: string;
    prompt?: string;
    snipId?: string | null;
    sourceLanguage?: string;
    targetLanguage?: string;
    tone?: string;
    includeNuance?: boolean;
    callerWindow?: 'island' | 'aiStudio';
  };
  'ai:promoteToStudio': {
    mode: string;
    prompt: string;
    response: string;
    title?: string;
    citations?: AiCitation[];
    proposedActions?: AiProposedAction[];
    providerId?: string;
    modelName?: string;
  };
  'ai:cancelRequest': { requestId: string };
  'ai:captureSnip': { callerWindow?: string };
  'ai:listSessions': Record<string, never>;
  'ai:getSession': { sessionId: string };
  'ai:deleteSession': { sessionId: string };
  'ai:renameSession': { sessionId: string; title?: string; pinned?: boolean };
  'ai:exportDocument': {
    format: 'pdf' | 'docx' | 'xlsx' | 'srt';
    title: string;
    content: string;
    citations?: AiCitation[];
    sheets?: AiExportSheet[];
  };
  'ai:getProviderStatus': Record<string, never>;
  'ai:listOllamaModels': Record<string, never>;
  'ai:listProviderModels': { providerId: AiProviderId };
  'ai:saveProviderSecret': { providerId: 'gemini' | 'openaiCompat'; apiKey: string };
  'ai:deleteProviderSecret': { providerId: 'gemini' | 'openaiCompat' };
  'ai:testProviderConnection': { providerId: AiProviderId };
  'studio:windowControl': {
    action: 'dragMove' | 'minimize' | 'toggleMaximize' | 'close' | 'setTopmost' | 'setBackdrop' | 'setTheme';
    value?: string;
    enabled?: boolean;
  };
  'weather:get': { forceRefresh?: boolean };
  'weather:searchCities': { query: string };
  'weather:setLocation':
    | { mode: 'auto' }
    | {
        mode?: 'custom';
        city: string;
        region?: string;
        country?: string;
        latitude: number;
        longitude: number;
        timezone?: string;
      };
  'notebook:list': Record<string, never>;
  'notebook:get': { notebookId: string };
  'notebook:create': { title?: string; emoji?: string; colorAccent?: string };
  'notebook:update': {
    notebookId: string;
    title?: string;
    emoji?: string;
    clearCover?: boolean;
    pinned?: boolean;
  };
  'notebook:delete': { notebookId: string };
  'notebook:pickFiles': { notebookId: string };
  'notebook:addNote': { notebookId: string; title?: string; content?: string };
  'notebook:updateNote': { sourceId: string; title?: string; content?: string };
  'notebook:addLink': { notebookId: string; title?: string; url: string };
  'notebook:deleteSource': { sourceId: string };
  'notebook:openSource': { sourceId: string };
  'notebook:revealSource': { sourceId: string };
  'notebook:pickCover': { notebookId: string };
  'notebook:readPreview': { sourceId: string };
  'captions:getState': Record<string, never>;
  'captions:start': Record<string, never>;
  'captions:stop': Record<string, never>;
  'captions:updateConfig': { config: CaptionConfig };
  'captions:downloadModel': { modelId: string };
  'captions:deleteModel': { modelId: string };
  'captions:saveApiKey': { provider: 'groq' | 'deepgram'; apiKey: string };
  'captions:clearHistory': Record<string, never>;
  'captions:sendTest': Record<string, never>;
}

export interface BridgeCommandResponseMap {
  'island:setHitRects': { count: number };
  'island:requestFocus': undefined;
  'island:releaseFocus': undefined;
  'media:control': undefined;
  'media:openLyricsStage': undefined;
  'audio:setVolume': { volume: number };
  'audio:toggleMute': undefined;
  'audio:listOutputs': { devices: AudioOutputDeviceInfo[] };
  'audio:setDefaultOutput': { switched: boolean; devices: AudioOutputDeviceInfo[] };
  'audio:listAppSessions': { sessions: AppAudioSessionInfo[] };
  'audio:setAppSessionVolume': { updated: boolean; sessionId: string; volume: number };
  'audio:setAppSessionMute': { updated: boolean; sessionId: string; muted: boolean };
  'system:quickAction': QuickSystemActionResult;
  'display:setBrightness': { brightness: number; supported?: boolean };
  'shelf:startDragOut': undefined;
  'shelf:openFile': { action: string };
  'shelf:revealFile': undefined;
  'shelf:removeItem': { removed: boolean };
  'shelf:pickFiles': { items: FileShelfItem[]; skipped: string[] };
  'shelf:startLanShare': LanShareStatus;
  'shelf:stopLanShare': LanShareStatus;
  'shelf:getLanShareStatus': LanShareStatus;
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
  'app:openAiStudio': undefined;
  'app:setStartup': { enabled: boolean };
  'app:exportBackup': { savedPath?: string | null; cancelled?: boolean; json?: string };
  'app:importBackup': BackupImportResult | { cancelled: true };
  'app:openExternalLink': undefined;
  'app:openAppLocation': { target: 'install' | 'data'; path: string; hasUpdater: boolean };
  'app:runUpdate': { started: boolean; reason: string; repoPath?: string | null };
  'app:getUpdateState': AppUpdateStateSnapshot;
  'app:checkUpdate': AppUpdateStateSnapshot;
  'app:installUpdate': AppUpdateStateSnapshot;
  'app:deferUpdate': AppUpdateStateSnapshot;
  'ai:sendPrompt': { requestId: string; sessionId?: string | null; started: boolean };
  'ai:translate': { requestId: string; sessionId?: string | null; started: boolean };
  'ai:promoteToStudio': { sessionId: string | null };
  'ai:cancelRequest': { requestId: string };
  'ai:captureSnip': AiSnipCaptureResult;
  'ai:listSessions': AiSessionSummary[];
  'ai:getSession': AiSessionDetail;
  'ai:deleteSession': { deleted: boolean };
  'ai:renameSession': AiSessionSummary;
  'ai:exportDocument': AiExportResult;
  'ai:getProviderStatus': AiProviderStatusSnapshot;
  'ai:listOllamaModels': string[];
  'ai:listProviderModels': string[];
  'ai:saveProviderSecret': AiProviderSecretInfo;
  'ai:deleteProviderSecret': { deleted: boolean; providerId: string };
  'ai:testProviderConnection': { providerId: string; ok: boolean; message: string };
  'studio:windowControl': undefined;
  'weather:get': WeatherSnapshot;
  'weather:searchCities': WeatherLocation[];
  'weather:setLocation': WeatherSnapshot;
  'notebook:list': NotebookSummary[];
  'notebook:get': NotebookDetail;
  'notebook:create': NotebookSummary;
  'notebook:update': NotebookSummary;
  'notebook:delete': { deleted: boolean };
  'notebook:pickFiles': NotebookSourceRecord[];
  'notebook:addNote': NotebookSourceRecord;
  'notebook:updateNote': NotebookSourceRecord;
  'notebook:addLink': NotebookSourceRecord;
  'notebook:deleteSource': { deleted: boolean };
  'notebook:openSource': { action: string };
  'notebook:revealSource': undefined;
  'notebook:pickCover': NotebookSummary | null;
  'notebook:readPreview': NotebookFilePreview;
  'captions:getState': CaptionStatusSnapshot;
  'captions:start': CaptionStatusSnapshot;
  'captions:stop': CaptionStatusSnapshot;
  'captions:updateConfig': CaptionStatusSnapshot;
  'captions:downloadModel': CaptionStatusSnapshot;
  'captions:deleteModel': CaptionStatusSnapshot;
  'captions:saveApiKey': CaptionStatusSnapshot;
  'captions:clearHistory': CaptionStatusSnapshot;
  'captions:sendTest': CaptionLineEntry;
}

export type IslandHostCommandName =
  | 'toggleExpand'
  | 'toggleHide'
  | 'openTab'
  | 'setDnd'
  | 'setPrivacyMode'
  | 'summonOverFullscreen'
  | 'toggleCalculator'
  | 'toggleAiOverlay'
  | 'openAiOverlay'
  | 'toggleCommandPalette'
  | 'pointerLeave'
  | 'hostFocusLost';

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
        aiStatus?: AiProviderStatusSnapshot | null;
        sessions?: AiSessionSummary[];
        weather?: WeatherSnapshot | null;
        initialView?: AiStudioView | null;
        initialSessionId?: string | null;
        initialText?: string | null;
      };
    }
  | {
      type: 'island:command';
      payload: {
        command: IslandHostCommandName;
        tab?: IslandTabId;
        enabled?: boolean;
        mode?: AiOverlayMode;
        text?: string;
        snip?: AiSnipCaptureResult;
      };
    }
  | { type: 'ai:status'; payload: AiProviderStatusSnapshot }
  | { type: 'ai:streamDelta'; payload: AiStreamDeltaPayload }
  | { type: 'weather:state'; payload: WeatherSnapshot }
  | {
      type: 'studio:handoff';
      payload: {
        initialView?: AiStudioView | null;
        initialSessionId?: string | null;
        initialText?: string | null;
      };
    }
  | { type: 'data:updated'; payload: { entity: string } }
  | { type: 'media:state'; payload: MediaStatePayload }
  | { type: 'media:beat'; payload: MediaBeatPayload }
  | { type: 'media:playerPresence'; payload: MusicPlayerPresencePayload }
  | { type: 'media:lyrics'; payload: MediaLyricsPayload }
  | { type: 'hud:transient'; payload: TransientHudItem }
  | { type: 'privacy:state'; payload: PrivacyStatePayload }
  | { type: 'system:pulse'; payload: SystemPulsePayload }
  | { type: 'system:audioBrightness'; payload: SystemAudioBrightnessPayload }
  | { type: 'system:audioOutputs'; payload: { devices: AudioOutputDeviceInfo[] } }
  | { type: 'system:bluetooth'; payload: { devices: BluetoothDevicePayload[] } }
  | { type: 'captions:state'; payload: CaptionStatusSnapshot }
  | { type: 'captions:line'; payload: CaptionLineEntry }
  | { type: 'captions:level'; payload: { audioLevel: number } }
  | { type: 'app:updateState'; payload: AppUpdateStateSnapshot }
  | { type: 'shelf:dragState'; payload: { isDraggingOverDesktopTop: boolean } }
  | { type: 'shelf:updated'; payload: { items: FileShelfItem[] } }
  | { type: 'shelf:lanShareStatus'; payload: LanShareStatus }
  | { type: 'settings:updated'; payload: { key: keyof SettingsSnapshot | string; value: unknown } }
  | { type: 'clipboard:updated'; payload: { items: ClipboardEntry[] } }
  | { type: 'activities:updated'; payload: { activities: LiveActivity[] } }
  | { type: 'fullscreen:state'; payload: { isFullscreen: boolean } };
