import type { WheelEvent } from 'react';
import {
  Activity,
  AlarmClock,
  BellRing,
  CalendarClock,
  Timer,
} from 'lucide-react';
import type {
  LiveActivity,
  MediaStatePayload,
  PrivacyStatePayload,
} from '../bridge/types';
import { formatClockSeconds, formatCountdownShort } from '../utils/formatters';
import {
  AlbumArtThumb,
  MediaWaveform,
  PrivacyDots,
  stepVolumeByWheel,
  useResolvedMediaAccent,
} from './shared/IslandPrimitives';

export interface CompactViewProps {
  activity: LiveActivity | null;
  media: MediaStatePayload | null;
  privacy: PrivacyStatePayload;
  ambientGlow?: boolean;
  activeLyricText?: string | null;
}

export function CompactView({
  activity,
  media,
  privacy,
  ambientGlow = true,
  activeLyricText,
}: CompactViewProps) {
  const kind = activity?.kind ?? 'Media';
  const accent = useResolvedMediaAccent(media);
  const isMedia = kind === 'Media';

  const handleWheel = (e: WheelEvent<HTMLDivElement>) => {
    if (isMedia) {
      e.stopPropagation();
      stepVolumeByWheel(e.deltaY);
    }
  };

  if (isMedia) {
    const isPlaying = media ? media.status === 'playing' : !activity?.isPaused;
    const title = media?.title || activity?.title || 'Now Playing';
    const displayText = isPlaying && activeLyricText ? activeLyricText : title;

    return (
      <div
        onWheel={handleWheel}
        className="flex items-center justify-between gap-3 px-2.5 h-[36px] min-w-[216px] max-w-[300px]"
        title={media?.artist ? `${title} — ${media.artist}` : title}
      >
        <div className="flex items-center gap-2 min-w-0">
          <AlbumArtThumb media={media} sizePx={22} />
          <span
            className={`text-[12px] font-medium truncate max-w-[162px] ${
              isPlaying && activeLyricText ? 'text-white' : 'text-white/95'
            }`}
          >
            {displayText}
          </span>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <MediaWaveform
            playing={isPlaying}
            accentColor={ambientGlow ? accent : '#e5e5ea'}
            compact
          />
          <PrivacyDots privacy={privacy} size="sm" />
        </div>
      </div>
    );
  }

  if (kind === 'Pomodoro' || kind === 'Timer' || kind === 'Stopwatch') {
    const ringColor =
      kind === 'Pomodoro'
        ? '#FF453A'
        : kind === 'Timer'
          ? '#FF9F0A'
          : '#38BDF8';

    return (
      <div
        className="flex items-center justify-between gap-3 px-3 h-[36px] min-w-[210px] max-w-[270px]"
        title={activity?.subtitle ? `${activity.title} (${activity.subtitle})` : activity?.title}
      >
        <div className="flex items-center gap-2 min-w-0">
          <Timer className="h-4 w-4 shrink-0" style={{ color: ringColor }} />
          <span className="text-[12px] font-medium text-white/90 truncate max-w-[118px]">
            {activity?.title ?? kind}
          </span>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <span
            className="text-[13px] font-semibold tabular-nums tracking-tight"
            style={{ color: ringColor }}
          >
            {formatClockSeconds(activity?.remainingSeconds)}
          </span>
          <PrivacyDots privacy={privacy} size="sm" />
        </div>
      </div>
    );
  }

  if (kind === 'Alarm' || kind === 'Reminder') {
    return (
      <div className="flex items-center justify-between gap-3 px-3 h-[36px] min-w-[214px] max-w-[280px]">
        <div className="flex items-center gap-2 min-w-0">
          {kind === 'Alarm' ? (
            <AlarmClock className="h-4 w-4 shrink-0 text-[#FF453A] animate-pulse" />
          ) : (
            <BellRing className="h-4 w-4 shrink-0 text-[#FF9F0A] animate-pulse" />
          )}
          <span className="text-[12px] font-semibold text-white truncate max-w-[140px]">
            {activity?.title ?? kind}
          </span>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <span className="text-[11px] font-medium text-[#FF9F0A] tabular-nums">
            {activity?.remainingSeconds !== null && activity?.remainingSeconds !== undefined
              ? formatCountdownShort(activity.remainingSeconds)
              : 'Alert'}
          </span>
          <PrivacyDots privacy={privacy} size="sm" />
        </div>
      </div>
    );
  }

  if (kind === 'Agenda') {
    return (
      <div className="flex items-center justify-between gap-3 px-3 h-[36px] min-w-[216px] max-w-[280px]">
        <div className="flex items-center gap-2 min-w-0">
          <CalendarClock className="h-4 w-4 shrink-0 text-[#0A84FF]" />
          <span className="text-[12px] font-medium text-white/95 truncate max-w-[138px]">
            {activity?.title ?? 'Upcoming'}
          </span>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <span className="text-[11.5px] font-semibold text-[#64D2FF] tabular-nums">
            {formatCountdownShort(activity?.remainingSeconds) || 'Soon'}
          </span>
          <PrivacyDots privacy={privacy} size="sm" />
        </div>
      </div>
    );
  }

  return (
    <div className="flex items-center justify-between gap-3 px-3 h-[36px] min-w-[208px] max-w-[260px]">
      <div className="flex items-center gap-2 min-w-0">
        <Activity className="h-4 w-4 shrink-0 text-emerald-400" />
        <span className="text-[12px] font-medium text-white/90 truncate">
          {activity?.title ?? 'System Pulse'}
        </span>
      </div>
      <div className="flex items-center gap-2 shrink-0">
        {activity?.subtitle && (
          <span className="text-[11.5px] text-white/75 tabular-nums">{activity.subtitle}</span>
        )}
        <PrivacyDots privacy={privacy} size="sm" />
      </div>
    </div>
  );
}
