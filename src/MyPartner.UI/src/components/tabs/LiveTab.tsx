import { useEffect, useState } from 'react';
import {
  AlarmClock,
  ArrowUpRight,
  Bluetooth,
  CalendarClock,
  Camera,
  Download,
  Maximize2,
  Mic,
  Music2,
  Pause,
  Play,
  SkipBack,
  SkipForward,
  Subtitles,
  Timer,
} from 'lucide-react';
import { WeatherConditionIcon } from '../../studio/WeatherWorkspaceView';
import { hostBridge } from '../../bridge/hostBridge';
import { useI18n } from '../../i18n/translations';
import { translateWeatherCondition, wt } from '../../i18n/workspaceTranslations';
import { islandStore, useIslandStore } from '../../state/islandStore';
import { hexToRgba } from '../../utils/colorExtract';
import { formatClockSeconds, formatCountdownShort } from '../../utils/formatters';
import {
  AlbumArtThumb,
  BluetoothBatteryGauge,
  useResolvedMediaAccent,
} from '../shared/IslandPrimitives';
import { AudioWaveformScrubber } from '../shared/AudioWaveformScrubber';
import { SyncedLyricsView } from './SyncedLyricsView';
import { isBriefingDismissedToday, MorningBriefingCard } from '../MorningBriefingCard';

function parseAlarmIdFromActivity(activityId: string): number | null {
  const match = /^(?:host-)?alarm-(\d+)$/.exec(activityId);
  if (!match) {
    return null;
  }
  const parsed = Number.parseInt(match[1]!, 10);
  return Number.isSafeInteger(parsed) && parsed > 0 ? parsed : null;
}

export function LiveTab() {
  const tr = useI18n();
  const media = useIslandStore((s) => s.media);
  const mediaLyrics = useIslandStore((s) => s.mediaLyrics);
  const activities = useIslandStore((s) => s.activities);
  const privacy = useIslandStore((s) => s.privacy);
  const bluetoothDevices = useIslandStore((s) => s.bluetoothDevices);
  const ambientGlow = useIslandStore((s) => s.settings.ambientGlow);
  const lyricsEnabled = useIslandStore((s) => s.settings.lyricsEnabled);
  const weather = useIslandStore((s) => s.weather);
  const weatherUnit = useIslandStore((s) => s.settings.weatherUnit);
  const language = useIslandStore((s) => s.settings.language);
  const liveCaptionsRunning = useIslandStore((s) => s.liveCaptionsRunning);
  const liveCaptionsDetectedLang = useIslandStore((s) => s.liveCaptionsDetectedLang);
  const appUpdate = useIslandStore((s) => s.appUpdate);
  const setActiveTab = useIslandStore((s) => s.setActiveTab);

  const [showLyrics, setShowLyrics] = useState(false);
  const [briefingVisible, setBriefingVisible] = useState(() => !isBriefingDismissedToday());
  const [livePositionSec, setLivePositionSec] = useState(() => Math.max(0, media?.positionSec ?? 0));

  const accent = useResolvedMediaAccent(media);
  const isPlaying = media?.status === 'playing';
  const showLyricsFeature = lyricsEnabled && media?.isMusic !== false;
  const durationSec = Math.max(0, media?.durationSec ?? 0);
  const basePositionSec = Math.min(durationSec || Number.MAX_SAFE_INTEGER, Math.max(0, media?.positionSec ?? 0));

  useEffect(() => {
    setLivePositionSec(basePositionSec);
    if (!isPlaying) {
      return;
    }

    const startedAt = Date.now();
    const tickMs = showLyrics && showLyricsFeature ? 200 : 1000;
    const timer = setInterval(() => {
      const elapsedSec = (Date.now() - startedAt) / 1000;
      const next = basePositionSec + elapsedSec;
      setLivePositionSec(durationSec > 0 ? Math.min(durationSec, next) : next);
    }, tickMs);

    return () => clearInterval(timer);
  }, [basePositionSec, durationSec, isPlaying, media?.title, media?.artist, showLyrics, showLyricsFeature]);

  const positionSec = isPlaying ? livePositionSec : basePositionSec;

  const alarmActivities = activities.filter((a) => a.isActive && a.kind === 'Alarm');
  const timeActivities = activities.filter(
    (a) => a.isActive && (a.kind === 'Pomodoro' || a.kind === 'Timer' || a.kind === 'Stopwatch' || a.kind === 'Reminder'),
  );
  const agendaActivities = activities.filter((a) => a.isActive && a.kind === 'Agenda');

  const removeAlarmActivityOptimistically = (activityId: string) => {
    islandStore.getState().setActivities(
      islandStore.getState().activities.filter((a) => a.id !== activityId),
    );
  };

  const handleSnoozeAlarm = (activityId: string, alarmId: number) => {
    removeAlarmActivityOptimistically(activityId);
    void hostBridge.send('alarm:snooze', { alarmId, snoozeMinutes: 5 }).catch(() => {});
  };

  const handleDismissAlarm = (activityId: string, alarmId: number) => {
    removeAlarmActivityOptimistically(activityId);
    void hostBridge.send('alarm:dismiss', { alarmId }).catch(() => {});
  };

  return (
    <div className="space-y-3">
      {appUpdate &&
        (appUpdate.status === 'available' ||
          appUpdate.status === 'downloading' ||
          appUpdate.status === 'installing') && (
          <div
            data-testid="island-update-banner"
            className="rounded-2xl border border-sky-400/35 bg-sky-500/12 p-2.5 space-y-2"
          >
            <div className="flex items-start justify-between gap-2">
              <div className="min-w-0">
                <div className="inline-flex items-center gap-1.5 text-[11.5px] font-semibold text-sky-100">
                  <Download className="h-3.5 w-3.5 text-[#64D2FF] shrink-0" />
                  <span>
                    {tr('update.availableTitle')}
                    {appUpdate.latestVersion ? ` · v${appUpdate.latestVersion}` : ''}
                  </span>
                </div>
                {appUpdate.status === 'downloading' ? (
                  <p className="text-[10.5px] text-sky-200/80 mt-0.5 tabular-nums">
                    {tr('update.downloading')} {Math.round((appUpdate.downloadProgress ?? 0) * 100)}%
                  </p>
                ) : appUpdate.status === 'installing' ? (
                  <p className="text-[10.5px] text-emerald-200 mt-0.5">{tr('update.installing')}</p>
                ) : (
                  appUpdate.releaseNotes && (
                    <p className="text-[10.5px] text-white/70 truncate mt-0.5">{appUpdate.releaseNotes}</p>
                  )
                )}
              </div>
            </div>

            {appUpdate.status === 'downloading' && (
              <div className="h-1.5 rounded-full bg-white/10 overflow-hidden">
                <div
                  className="h-full rounded-full bg-[#64D2FF] transition-all"
                  style={{ width: `${Math.round((appUpdate.downloadProgress ?? 0) * 100)}%` }}
                />
              </div>
            )}

            {appUpdate.status === 'available' && (
              <div className="flex items-center gap-1.5">
                <button
                  type="button"
                  onClick={() => void hostBridge.send('app:installUpdate', {}).catch(() => {})}
                  className="cursor-pointer rounded-lg bg-[#0A84FF] hover:bg-[#0A84FF]/90 px-2.5 py-1 text-[10.5px] font-semibold text-white transition-colors"
                >
                  {tr('update.updateNow')}
                </button>
                <button
                  type="button"
                  onClick={() =>
                    void hostBridge
                      .send('app:deferUpdate', {
                        version: appUpdate.latestVersion ?? null,
                        deferHours: 24,
                      })
                      .catch(() => {})
                  }
                  className="cursor-pointer rounded-lg bg-white/10 hover:bg-white/20 px-2.5 py-1 text-[10.5px] font-medium text-white/85 transition-colors"
                >
                  {tr('update.askLater')}
                </button>
              </div>
            )}
          </div>
        )}

      {/* Glanceable Daily Briefing */}
      <MorningBriefingCard onVisibilityChange={setBriefingVisible} />

      {/* Now Playing Card (Drapeo-inspired glass waveform media card) */}
      <div
        className="rounded-[20px] border border-white/[0.12] p-3 transition-colors"
        style={{
          background:
            media && media.status !== 'stopped' && ambientGlow
              ? `radial-gradient(circle at 12% 18%, ${hexToRgba(accent, 0.22)}, transparent 58%), linear-gradient(180deg, rgba(255,255,255,0.06) 0%, rgba(255,255,255,0.025) 100%)`
              : 'linear-gradient(180deg, rgba(255,255,255,0.055) 0%, rgba(255,255,255,0.02) 100%)',
          boxShadow: 'inset 0 1px 0 rgba(255,255,255,0.14), 0 10px 26px rgba(0,0,0,0.3)',
        }}
      >
        {media && media.status !== 'stopped' ? (
          <div className="space-y-2.5">
            <div className="flex items-stretch gap-3">
              {/* Large Rounded-Square Album Art */}
              <div className="rounded-[14px] overflow-hidden border border-white/10 shadow-[0_8px_22px_rgba(0,0,0,0.42)] shrink-0 self-center">
                <AlbumArtThumb media={media} sizePx={74} />
              </div>

              {/* Right Column: Title/Actions + 36-Bar Waveform + Timestamps/Transport */}
              <div className="flex flex-col justify-between min-w-0 flex-1 py-0.5 gap-1.5">
                <div className="flex items-start justify-between gap-2">
                  <div className="min-w-0">
                    <div className="text-[13.5px] font-semibold tracking-[-0.01em] text-white truncate leading-tight">
                      {media.title || 'Unknown Track'}
                    </div>
                    <div className="text-[11px] text-white/60 truncate mt-0.5 leading-tight">
                      {media.artist || 'Unknown Artist'}
                    </div>
                  </div>
                  {showLyricsFeature && (
                    <div className="flex items-center gap-1 shrink-0">
                      <button
                        type="button"
                        aria-label="Toggle synced lyrics"
                        aria-pressed={showLyrics}
                        title={tr('live.lyricsButton')}
                        onClick={() => setShowLyrics((v) => !v)}
                        className={`cursor-pointer inline-flex items-center justify-center rounded-full p-1.5 border transition-all active:scale-95 ${
                          showLyrics
                            ? 'bg-white/20 text-white border-white/30'
                            : 'bg-white/[0.06] text-white/65 border-white/10 hover:bg-white/15 hover:text-white'
                        }`}
                      >
                        <Music2 className="h-3 w-3" />
                      </button>
                      <button
                        type="button"
                        aria-label={tr('live.lyricsStage')}
                        title={tr('live.lyricsStage')}
                        onClick={() => void hostBridge.send('media:openLyricsStage', {}).catch(() => {})}
                        className="cursor-pointer inline-flex items-center justify-center rounded-full p-1.5 text-white/65 border border-white/10 bg-white/[0.06] hover:bg-white/15 hover:text-white transition-all active:scale-95"
                      >
                        <Maximize2 className="h-3 w-3" />
                      </button>
                    </div>
                  )}
                </div>

                {/* Drapeo 36-bar Interactive Vertical Audio Waveform Scrubber */}
                <AudioWaveformScrubber
                  positionSec={positionSec}
                  durationSec={durationSec}
                  playing={isPlaying}
                  onSeek={(nextSec) => {
                    void hostBridge
                      .send('media:control', {
                        action: 'seek',
                        positionSec: nextSec,
                      })
                      .catch(() => {});
                  }}
                />

                {/* Timestamps flanking sleek monochrome transport buttons */}
                <div className="flex items-center justify-between gap-2">
                  <span className="text-[10px] text-white/55 tabular-nums w-8">
                    {formatClockSeconds(positionSec)}
                  </span>

                  <div className="flex items-center gap-1.5">
                    <button
                      type="button"
                      aria-label="Previous track"
                      onClick={() => void hostBridge.send('media:control', { action: 'previous' }).catch(() => {})}
                      className="cursor-pointer p-1 rounded-full text-white/75 hover:text-white hover:bg-white/12 transition-all active:scale-95"
                    >
                      <SkipBack className="h-3.5 w-3.5" />
                    </button>
                    <button
                      type="button"
                      aria-label={isPlaying ? 'Pause' : 'Play'}
                      onClick={() => void hostBridge.send('media:control', { action: 'playPause' }).catch(() => {})}
                      className="cursor-pointer p-1.5 rounded-full bg-white/[0.14] border border-white/15 text-white hover:bg-white/25 transition-all active:scale-95"
                    >
                      {isPlaying ? <Pause className="h-3.5 w-3.5" /> : <Play className="h-3.5 w-3.5" />}
                    </button>
                    <button
                      type="button"
                      aria-label="Next track"
                      onClick={() => void hostBridge.send('media:control', { action: 'next' }).catch(() => {})}
                      className="cursor-pointer p-1 rounded-full text-white/75 hover:text-white hover:bg-white/12 transition-all active:scale-95"
                    >
                      <SkipForward className="h-3.5 w-3.5" />
                    </button>
                  </div>

                  <span className="text-[10px] text-white/55 tabular-nums w-8 text-right">
                    {formatClockSeconds(durationSec)}
                  </span>
                </div>
              </div>
            </div>

            {showLyricsFeature && showLyrics && (
              <SyncedLyricsView
                mediaLyrics={mediaLyrics}
                positionSec={positionSec}
                durationSec={durationSec}
                onCollapse={() => setShowLyrics(false)}
                onSeek={(targetSec) => {
                  void hostBridge
                    .send('media:control', {
                      action: 'seek',
                      positionSec: targetSec,
                    })
                    .catch(() => {});
                }}
              />
            )}
          </div>
        ) : (
          <div className="flex items-center justify-between text-[12px] text-white/55 py-1">
            <span>{tr('live.noMedia')}</span>
            <span className="text-[10.5px] text-white/40">SMTC Ready</span>
          </div>
        )}
      </div>

      {/* Ringing Alarms & Active Timers / Focus & Imminent Agenda */}
      {(alarmActivities.length > 0 || timeActivities.length > 0 || agendaActivities.length > 0) && (
        <div className="grid grid-cols-1 gap-2">
          {alarmActivities.map((act) => {
            const alarmId = parseAlarmIdFromActivity(act.id);
            return (
              <div
                key={act.id}
                className="flex items-center justify-between gap-2 rounded-xl border border-[#FF453A]/40 bg-[#FF453A]/15 px-3 py-2"
              >
                <div className="flex items-center gap-2 min-w-0">
                  <AlarmClock className="h-4 w-4 text-[#FF453A] animate-pulse shrink-0" />
                  <div className="min-w-0">
                    <div className="text-[12px] font-semibold text-white truncate">
                      {act.title}
                    </div>
                    <div className="text-[10.5px] text-white/70 truncate">
                      {act.subtitle ?? tr('live.alarmRinging')}
                    </div>
                  </div>
                </div>
                {alarmId !== null ? (
                  <div className="flex items-center gap-1.5 shrink-0">
                    <button
                      type="button"
                      aria-label={`Snooze alarm ${act.title}`}
                      onClick={() => handleSnoozeAlarm(act.id, alarmId)}
                      className="rounded-lg bg-white/15 hover:bg-white/25 px-2 py-1 text-[10.5px] font-medium text-white transition-colors"
                    >
                      {tr('live.snooze5m')}
                    </button>
                    <button
                      type="button"
                      aria-label={`Dismiss alarm ${act.title}`}
                      onClick={() => handleDismissAlarm(act.id, alarmId)}
                      className="rounded-lg bg-[#FF453A] hover:bg-[#ff5a50] px-2 py-1 text-[10.5px] font-semibold text-white transition-colors"
                    >
                      {tr('common.dismiss')}
                    </button>
                  </div>
                ) : (
                  <button
                    type="button"
                    onClick={() => setActiveTab('focus')}
                    className="rounded-lg bg-white/15 hover:bg-white/25 px-2 py-1 text-[10.5px] font-medium text-white shrink-0"
                  >
                    {tr('live.alarms')}
                  </button>
                )}
              </div>
            );
          })}

          {timeActivities.map((act) => (
            <button
              key={act.id}
              type="button"
              onClick={() => setActiveTab('focus')}
              className="flex items-center justify-between rounded-xl border border-white/10 bg-white/[0.04] hover:bg-white/[0.08] px-3 py-2 text-left transition-colors"
            >
              <div className="flex items-center gap-2 min-w-0">
                <Timer className="h-4 w-4 text-[#FF9F0A] shrink-0" />
                <div className="min-w-0">
                  <div className="text-[12px] font-medium text-white truncate">{act.title}</div>
                  {act.subtitle && (
                    <div className="text-[10.5px] text-white/55 truncate">{act.subtitle}</div>
                  )}
                </div>
              </div>
              <span className="text-[13px] font-semibold text-[#FF9F0A] tabular-nums shrink-0">
                {formatClockSeconds(act.remainingSeconds)}
              </span>
            </button>
          ))}

          {agendaActivities.map((act) => (
            <button
              key={act.id}
              type="button"
              onClick={() => setActiveTab('agenda')}
              className="flex items-center justify-between rounded-xl border border-white/10 bg-white/[0.04] hover:bg-white/[0.08] px-3 py-2 text-left transition-colors"
            >
              <div className="flex items-center gap-2 min-w-0">
                <CalendarClock className="h-4 w-4 text-[#0A84FF] shrink-0" />
                <span className="text-[12px] font-medium text-white truncate">{act.title}</span>
              </div>
              <span className="text-[11.5px] font-semibold text-[#64D2FF] tabular-nums shrink-0">
                {formatCountdownShort(act.remainingSeconds) || 'Soon'}
              </span>
            </button>
          ))}
        </div>
      )}

      {/* Compact Live Weather (shown when Morning Briefing is hidden) + MP Workspace Shortcuts */}
      {briefingVisible ? (
        <div className="grid grid-cols-2 gap-2">
          <button
            type="button"
            data-testid="live-captions-shortcut"
            onClick={() =>
              void hostBridge.send('app:openAiStudio', { initialView: 'captions' }).catch(() => {})
            }
            className={`cursor-pointer inline-flex items-center justify-center gap-1.5 rounded-xl border px-3 py-2 text-[11px] font-medium transition-colors ${
              liveCaptionsRunning
                ? 'bg-emerald-500/20 border-emerald-400/40 text-emerald-300 hover:bg-emerald-500/30'
                : 'bg-white/[0.04] border-white/10 text-white/85 hover:border-white/20 hover:bg-white/[0.08]'
            }`}
          >
            {liveCaptionsRunning && <span className="h-1.5 w-1.5 rounded-full bg-emerald-400 animate-pulse" />}
            <Subtitles className="h-3.5 w-3.5 shrink-0" />
            <span className="truncate">
              {tr('live.captions')}
              {liveCaptionsRunning && liveCaptionsDetectedLang !== 'auto'
                ? ` · ${liveCaptionsDetectedLang.toUpperCase()}`
                : ''}
            </span>
          </button>

          <button
            type="button"
            onClick={() =>
              void hostBridge.send('app:openAiStudio', { initialView: 'notebooks' }).catch(() => {})
            }
            className="cursor-pointer inline-flex items-center justify-center gap-1.5 rounded-xl bg-[#0A84FF]/20 border border-[#0A84FF]/35 px-3 py-2 text-[11px] font-medium text-[#64D2FF] hover:bg-[#0A84FF]/30 transition-colors"
          >
            <span className="truncate">MP Workspace</span>
            <ArrowUpRight className="h-3.5 w-3.5 shrink-0" />
          </button>
        </div>
      ) : (
        <div className="rounded-xl border border-white/10 bg-white/[0.04] hover:border-white/20 hover:bg-white/[0.065] transition-colors px-3 py-2 flex items-center justify-between gap-2">
          <button
            type="button"
            data-testid="live-weather-summary"
            onClick={() =>
              void hostBridge.send('app:openAiStudio', { initialView: 'weather' }).catch(() => {})
            }
            className="cursor-pointer flex items-center gap-2.5 min-w-0 text-left hover:opacity-95"
          >
            <WeatherConditionIcon
              kind={weather?.conditionKind ?? 'partlyCloudy'}
              isDay={weather?.isDay ?? true}
              className="h-4 w-4 shrink-0"
            />
            <div className="min-w-0">
              <div className="text-[12px] font-semibold text-white truncate tabular-nums">
                {weather
                  ? `${Math.round(weatherUnit === 'F' ? weather.temperatureC * 1.8 + 32 : weather.temperatureC)}°${weatherUnit} · ${translateWeatherCondition(language, weather.conditionKind, weather.isDay, weather.conditionLabel)}`
                  : wt(language, 'ws.weather.liveChip')}
              </div>
              <div className="text-[10px] text-white/55 truncate">
                {weather?.location.city ?? wt(language, 'ws.weather.openDashboardHint')}
              </div>
            </div>
          </button>

          <div className="flex items-center gap-1.5 shrink-0">
            <button
              type="button"
              data-testid="live-captions-shortcut"
              onClick={() =>
                void hostBridge.send('app:openAiStudio', { initialView: 'captions' }).catch(() => {})
              }
              className={`cursor-pointer inline-flex items-center gap-1 rounded-lg border px-2 py-1 text-[10.5px] font-medium transition-colors ${
                liveCaptionsRunning
                  ? 'bg-emerald-500/20 border-emerald-400/40 text-emerald-300 hover:bg-emerald-500/30'
                  : 'bg-white/[0.06] border-white/15 text-white/85 hover:bg-white/12'
              }`}
            >
              {liveCaptionsRunning && <span className="h-1.5 w-1.5 rounded-full bg-emerald-400 animate-pulse" />}
              <Subtitles className="h-3 w-3" />
              <span>
                {tr('live.captions')}
                {liveCaptionsRunning && liveCaptionsDetectedLang !== 'auto'
                  ? ` · ${liveCaptionsDetectedLang.toUpperCase()}`
                  : ''}
              </span>
            </button>

            <button
              type="button"
              onClick={() =>
                void hostBridge.send('app:openAiStudio', { initialView: 'notebooks' }).catch(() => {})
              }
              className="inline-flex items-center gap-1 rounded-lg bg-[#0A84FF]/20 border border-[#0A84FF]/35 px-2 py-1 text-[10.5px] font-medium text-[#64D2FF] hover:bg-[#0A84FF]/30 shrink-0"
            >
              <span>MP Workspace</span>
              <ArrowUpRight className="h-3 w-3" />
            </button>
          </div>
        </div>
      )}

      {/* Privacy Sensor Summary */}
      <div className="rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2 flex items-center justify-between gap-2 text-[11.5px]">
        <div className="flex items-center gap-3 min-w-0">
          <span className="inline-flex items-center gap-1.5 text-white/80 truncate">
            <Camera
              className={`h-3.5 w-3.5 shrink-0 ${privacy.cameraActive ? 'text-[#30D158]' : 'text-white/35'}`}
            />
            <span className="truncate">
              {privacy.cameraActive
                ? privacy.cameraApps.join(', ') || tr('live.camActive')
                : tr('live.camOff')}
            </span>
          </span>
          <span className="inline-flex items-center gap-1.5 text-white/80 truncate">
            <Mic
              className={`h-3.5 w-3.5 shrink-0 ${privacy.micActive ? 'text-[#FF9F0A]' : 'text-white/35'}`}
            />
            <span className="truncate">
              {privacy.micActive ? privacy.micApps.join(', ') || tr('live.micActive') : tr('live.micOff')}
            </span>
          </span>
          {bluetoothDevices.length > 0 && (() => {
            const btWithBattery = bluetoothDevices.find((b) => typeof b.batteryPercent === 'number');
            const primaryBt = btWithBattery ?? bluetoothDevices[0]!;
            return (
              <button
                type="button"
                data-testid="live-bluetooth-battery-pill"
                title={primaryBt.name}
                onClick={() => setActiveTab('system')}
                className="inline-flex items-center gap-1.5 rounded-full border border-sky-400/25 bg-sky-500/10 px-2 py-0.5 text-[10.5px] text-sky-100 hover:bg-sky-500/20 transition-colors shrink-0"
              >
                <Bluetooth className="h-3 w-3 text-[#64D2FF] shrink-0" />
                <span className="truncate max-w-[78px]">{primaryBt.name}</span>
                {typeof primaryBt.batteryPercent === 'number' ? (
                  <BluetoothBatteryGauge percent={primaryBt.batteryPercent} compact />
                ) : (
                  <span className="h-1.5 w-1.5 rounded-full bg-[#30D158]" />
                )}
              </button>
            );
          })()}
        </div>
        <button
          type="button"
          onClick={() => setActiveTab('system')}
          className="text-[10.5px] text-white/50 hover:text-white shrink-0"
        >
          {tr('live.systemLink')}
        </button>
      </div>
    </div>
  );
}
