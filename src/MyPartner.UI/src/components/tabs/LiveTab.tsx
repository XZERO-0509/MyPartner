import type { WheelEvent } from 'react';
import {
  CalendarClock,
  Camera,
  Mic,
  Pause,
  Play,
  SkipBack,
  SkipForward,
  Timer,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import { useIslandStore } from '../../state/islandStore';
import { hexToRgba } from '../../utils/colorExtract';
import { formatClockSeconds, formatCountdownShort } from '../../utils/formatters';
import {
  AlbumArtThumb,
  MediaWaveform,
  stepVolumeByWheel,
  useResolvedMediaAccent,
} from '../shared/IslandPrimitives';

export function LiveTab() {
  const media = useIslandStore((s) => s.media);
  const activities = useIslandStore((s) => s.activities);
  const privacy = useIslandStore((s) => s.privacy);
  const ambientGlow = useIslandStore((s) => s.settings.ambientGlow);
  const setActiveTab = useIslandStore((s) => s.setActiveTab);

  const accent = useResolvedMediaAccent(media);
  const isPlaying = media?.status === 'playing';
  const durationSec = Math.max(0, media?.durationSec ?? 0);
  const positionSec = Math.min(durationSec || Number.MAX_SAFE_INTEGER, Math.max(0, media?.positionSec ?? 0));

  const timeActivities = activities.filter(
    (a) => a.isActive && (a.kind === 'Pomodoro' || a.kind === 'Timer' || a.kind === 'Stopwatch' || a.kind === 'Alarm' || a.kind === 'Reminder'),
  );
  const agendaActivities = activities.filter((a) => a.isActive && a.kind === 'Agenda');

  const handleMediaWheel = (e: WheelEvent<HTMLDivElement>) => {
    e.stopPropagation();
    stepVolumeByWheel(e.deltaY);
  };

  return (
    <div className="space-y-3">
      {/* Now Playing Card */}
      <div
        onWheel={handleMediaWheel}
        className="rounded-2xl border border-white/10 p-3 transition-colors"
        style={{
          background:
            media && media.status !== 'stopped' && ambientGlow
              ? `linear-gradient(135deg, ${hexToRgba(accent, 0.2)}, rgba(255,255,255,0.03))`
              : 'rgba(255,255,255,0.04)',
        }}
      >
        {media && media.status !== 'stopped' ? (
          <div className="space-y-2.5">
            <div className="flex items-center justify-between gap-2.5">
              <div className="flex items-center gap-2.5 min-w-0">
                <AlbumArtThumb media={media} sizePx={42} />
                <div className="min-w-0">
                  <div className="text-[13px] font-semibold text-white truncate">
                    {media.title || 'Unknown Track'}
                  </div>
                  <div className="text-[11.5px] text-white/65 truncate">
                    {media.artist || 'Unknown Artist'}
                  </div>
                </div>
              </div>
              <MediaWaveform
                playing={isPlaying}
                accentColor={ambientGlow ? accent : '#e5e5ea'}
              />
            </div>

            {/* Scrub Bar */}
            <div className="space-y-1">
              <input
                type="range"
                aria-label="Seek media position"
                min={0}
                max={Math.max(1, Math.round(durationSec))}
                value={Math.round(positionSec)}
                onChange={(e) => {
                  const nextSec = Number(e.target.value);
                  void hostBridge.send('media:control', {
                    action: 'seek',
                    positionSec: nextSec,
                  });
                }}
                className="island-slider w-full"
              />
              <div className="flex justify-between text-[10.5px] text-white/55 tabular-nums">
                <span>{formatClockSeconds(positionSec)}</span>
                <span>{formatClockSeconds(durationSec)}</span>
              </div>
            </div>

            {/* Transport Controls */}
            <div className="flex items-center justify-center gap-4 pt-0.5">
              <button
                type="button"
                aria-label="Previous track"
                onClick={() => void hostBridge.send('media:control', { action: 'previous' })}
                className="p-1.5 rounded-full text-white/80 hover:text-white hover:bg-white/10 transition-colors"
              >
                <SkipBack className="h-4 w-4" />
              </button>
              <button
                type="button"
                aria-label={isPlaying ? 'Pause' : 'Play'}
                onClick={() => void hostBridge.send('media:control', { action: 'playPause' })}
                className="p-2 rounded-full bg-white text-black hover:bg-white/90 transition-colors"
              >
                {isPlaying ? <Pause className="h-4 w-4" /> : <Play className="h-4 w-4" />}
              </button>
              <button
                type="button"
                aria-label="Next track"
                onClick={() => void hostBridge.send('media:control', { action: 'next' })}
                className="p-1.5 rounded-full text-white/80 hover:text-white hover:bg-white/10 transition-colors"
              >
                <SkipForward className="h-4 w-4" />
              </button>
            </div>
          </div>
        ) : (
          <div className="flex items-center justify-between text-[12px] text-white/55 py-1">
            <span>No active media playback</span>
            <span className="text-[10.5px] text-white/40">SMTC Ready</span>
          </div>
        )}
      </div>

      {/* Active Timers / Focus & Imminent Agenda */}
      {(timeActivities.length > 0 || agendaActivities.length > 0) && (
        <div className="grid grid-cols-1 gap-2">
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

      {/* Privacy Sensor Summary */}
      <div className="rounded-xl border border-white/10 bg-white/[0.03] px-3 py-2 flex items-center justify-between gap-2 text-[11.5px]">
        <div className="flex items-center gap-3 min-w-0">
          <span className="inline-flex items-center gap-1.5 text-white/80 truncate">
            <Camera
              className={`h-3.5 w-3.5 shrink-0 ${privacy.cameraActive ? 'text-[#30D158]' : 'text-white/35'}`}
            />
            <span className="truncate">
              {privacy.cameraActive
                ? privacy.cameraApps.join(', ') || 'Camera Active'
                : 'Cam Off'}
            </span>
          </span>
          <span className="inline-flex items-center gap-1.5 text-white/80 truncate">
            <Mic
              className={`h-3.5 w-3.5 shrink-0 ${privacy.micActive ? 'text-[#FF9F0A]' : 'text-white/35'}`}
            />
            <span className="truncate">
              {privacy.micActive ? privacy.micApps.join(', ') || 'Mic Active' : 'Mic Off'}
            </span>
          </span>
        </div>
        <button
          type="button"
          onClick={() => setActiveTab('system')}
          className="text-[10.5px] text-white/50 hover:text-white shrink-0"
        >
          System →
        </button>
      </div>
    </div>
  );
}
