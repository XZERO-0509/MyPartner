import { useEffect, useRef, useState } from 'react';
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
import { useI18n } from '../i18n/translations';
import { formatClockSeconds, formatCountdownShort } from '../utils/formatters';
import {
  AlbumArtThumb,
  MediaWaveform,
  PrivacyDots,
  useResolvedMediaAccent,
} from './shared/IslandPrimitives';

export interface CompactViewProps {
  activity: LiveActivity | null;
  media: MediaStatePayload | null;
  privacy: PrivacyStatePayload;
  ambientGlow?: boolean;
  activeLyricText?: string | null;
  activeLyricDurationSec?: number;
}

function splitGraphemes(text: string): string[] {
  if (!text) {
    return [];
  }
  const intlWithSegmenter = Intl as typeof Intl & {
    Segmenter?: new (
      locales?: string | string[],
      options?: { granularity: 'grapheme' | 'word' | 'sentence' },
    ) => { segment: (input: string) => Iterable<{ segment: string }> };
  };
  if (typeof intlWithSegmenter.Segmenter === 'function') {
    const segmenter = new intlWithSegmenter.Segmenter(undefined, { granularity: 'grapheme' });
    return Array.from(segmenter.segment(text), (part) => part.segment);
  }
  return Array.from(text);
}

function TypingLyricLine({
  text,
  lineDurationSec,
}: {
  text: string;
  lineDurationSec?: number;
}) {
  const graphemes = splitGraphemes(text);
  const totalUnits = graphemes.length;
  const [visibleCount, setVisibleCount] = useState(1);
  const viewportRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    setVisibleCount(Math.min(1, totalUnits));
    if (totalUnits <= 1) {
      return;
    }

    const budgetMs = Math.min(2400, Math.max(800, (lineDurationSec ?? 3.5) * 1000 * 0.65));
    const stepMs = Math.max(18, Math.min(45, Math.round(budgetMs / totalUnits)));
    const timer = setInterval(() => {
      setVisibleCount((prev) => {
        if (prev >= totalUnits) {
          clearInterval(timer);
          return prev;
        }
        return prev + 1;
      });
    }, stepMs);

    return () => clearInterval(timer);
  }, [text, totalUnits, lineDurationSec]);

  useEffect(() => {
    const el = viewportRef.current;
    if (el) {
      el.scrollLeft = el.scrollWidth;
    }
  }, [visibleCount, text]);

  const isTyping = visibleCount < totalUnits;

  return (
    <div
      ref={viewportRef}
      data-testid="compact-typing-lyric"
      title={text}
      className="lyric-typing-viewport overflow-hidden whitespace-nowrap max-w-[320px] text-[12px] font-medium text-white"
    >
      <span>{graphemes.slice(0, visibleCount).join('')}</span>
      {isTyping && <span className="lyric-typing-cursor" aria-hidden="true" />}
    </div>
  );
}

export function CompactView({
  activity,
  media,
  privacy,
  ambientGlow = true,
  activeLyricText,
  activeLyricDurationSec,
}: CompactViewProps) {
  const tr = useI18n();
  const kind = activity?.kind ?? 'Media';
  const accent = useResolvedMediaAccent(media);
  const isMedia = kind === 'Media';

  if (isMedia) {
    const isPlaying = media ? media.status === 'playing' : !activity?.isPaused;
    const title = media?.title || activity?.title || tr('compact.nowPlaying');
    const showTypingLyric = Boolean(isPlaying && activeLyricText);

    return (
      <div
        className={`flex items-center justify-between gap-3 px-2.5 h-[36px] ${
          showTypingLyric ? 'min-w-[230px] max-w-[440px]' : 'min-w-[216px] max-w-[300px]'
        }`}
        title={media?.artist ? `${title} — ${media.artist}` : title}
      >
        <div className="flex items-center gap-2 min-w-0">
          <AlbumArtThumb media={media} sizePx={22} />
          {showTypingLyric && activeLyricText ? (
            <TypingLyricLine text={activeLyricText} lineDurationSec={activeLyricDurationSec} />
          ) : (
            <span className="text-[12px] font-medium truncate max-w-[172px] text-white/95">
              {title}
            </span>
          )}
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
              : tr('compact.alert')}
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
            {activity?.title ?? tr('compact.upcoming')}
          </span>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <span className="text-[11.5px] font-semibold text-[#64D2FF] tabular-nums">
            {formatCountdownShort(activity?.remainingSeconds) || tr('compact.soon')}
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
          {activity?.title ?? tr('compact.systemPulse')}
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
