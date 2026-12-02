import { useEffect, useRef, type CSSProperties } from 'react';
import { ChevronUp } from 'lucide-react';
import type { MediaLyricsPayload } from '../../bridge/types';
import { useI18n } from '../../i18n/translations';
import { computeLyricTiming, findActiveLyricIndex } from '../../utils/lyrics';

export interface SyncedLyricsViewProps {
  mediaLyrics: MediaLyricsPayload | null;
  positionSec: number;
  durationSec: number;
  onCollapse: () => void;
  onSeek: (positionSec: number) => void;
}

const DOT_THRESHOLDS = [0.05, 0.38, 0.7] as const;

function InterludeDots({ progress }: { progress: number }) {
  return (
    <div
      data-testid="lyrics-intro-dots"
      className="flex items-center gap-2 py-1"
      aria-label="Instrumental interlude"
    >
      {DOT_THRESHOLDS.map((threshold, idx) => {
        const active = progress >= threshold;
        return (
          <span
            key={idx}
            className={`h-2 w-2 rounded-full transition-all duration-500 ease-out ${
              active
                ? 'bg-white scale-110 opacity-100 -translate-y-0.5 shadow-[0_0_10px_rgba(255,255,255,0.55)]'
                : 'bg-white/45 scale-90 opacity-45 translate-y-0'
            }`}
          />
        );
      })}
    </div>
  );
}

export function SyncedLyricsView({
  mediaLyrics,
  positionSec,
  durationSec,
  onCollapse,
  onSeek,
}: SyncedLyricsViewProps) {
  const tr = useI18n();
  const activeLineRef = useRef<HTMLButtonElement | null>(null);

  const lines = mediaLyrics?.status === 'ready' ? mediaLyrics.lines : [];
  const isSynced = mediaLyrics?.status === 'ready' && mediaLyrics.isSynced;
  const activeLyricIndex = isSynced ? findActiveLyricIndex(lines, positionSec) : -1;
  const timing = isSynced
    ? computeLyricTiming(lines, activeLyricIndex, positionSec, durationSec)
    : {
        lineProgress: 1,
        showIntroDots: false,
        showAfterActiveDots: false,
        dotProgress: 0,
      };

  useEffect(() => {
    if (!isSynced || activeLyricIndex < 0) {
      return;
    }

    const el = activeLineRef.current;
    if (el && typeof el.scrollIntoView === 'function') {
      el.scrollIntoView({ block: 'center', behavior: 'smooth' });
    }
  }, [activeLyricIndex, isSynced]);

  return (
    <div className="pt-2 border-t border-white/10">
      {/* Minimalist Header */}
      <div className="flex items-center justify-between px-1 pb-1">
        <span className="text-[11px] font-semibold tracking-wide text-white/85">
          {tr('live.lyricsButton')}
        </span>
        <button
          type="button"
          aria-label="Collapse lyrics"
          onClick={onCollapse}
          className="h-6 w-6 rounded-full border border-white/15 bg-white/[0.06] hover:bg-white/15 flex items-center justify-center text-white/75 hover:text-white transition-colors"
        >
          <ChevronUp className="h-3.5 w-3.5" />
        </button>
      </div>

      {/* Elegantly masked lyrics viewport */}
      <div
        data-testid="live-lyrics-pane"
        className="h-[172px] overflow-y-auto lyrics-fade-mask px-1 py-5 space-y-2.5"
      >
        {mediaLyrics?.status === 'loading' && (
          <p className="text-[12px] text-white/60 text-center py-8">
            {tr('lyrics.searching')}
          </p>
        )}

        {mediaLyrics?.status === 'offline' && (
          <p className="text-[12px] text-amber-200/75 text-center py-8">
            {tr('lyrics.unreachable')}
          </p>
        )}

        {(!mediaLyrics || mediaLyrics.status === 'none' || mediaLyrics.status === 'notFound') && (
          <p className="text-[12px] text-white/45 text-center py-8">
            {tr('lyrics.notFound')}
          </p>
        )}

        {mediaLyrics?.status === 'ready' && (
          <div className="space-y-2.5">
            {isSynced && timing.showIntroDots && (
              <InterludeDots progress={timing.dotProgress} />
            )}

            {lines.map((line, index) => {
              const isActive = isSynced && index === activeLyricIndex;
              const distance =
                isSynced && activeLyricIndex >= 0 ? Math.abs(index - activeLyricIndex) : 0;

              let lineStyleClass = 'text-white/80 text-[13.5px] font-medium';
              if (isSynced) {
                if (isActive) {
                  lineStyleClass =
                    'text-[15.5px] font-semibold tracking-tight scale-100 opacity-100 lyric-active-glow lyric-sweep-text';
                } else if (distance <= 1) {
                  lineStyleClass =
                    'text-[14px] font-medium text-white/45 blur-[0.55px] scale-[0.96] hover:blur-none hover:text-white/85';
                } else {
                  lineStyleClass =
                    'text-[13.5px] font-medium text-white/25 blur-[1.1px] scale-[0.94] hover:blur-none hover:text-white/75';
                }
              }

              const sweepStyle: CSSProperties | undefined = isActive
                ? ({
                    '--lyric-progress': `${Math.round(timing.lineProgress * 100)}%`,
                  } as CSSProperties)
                : undefined;

              return (
                <div key={`${line.timeSec}-${index}`} className="space-y-2">
                  <button
                    type="button"
                    ref={isActive ? activeLineRef : undefined}
                    onClick={() => {
                      if (isSynced) {
                        onSeek(line.timeSec);
                      }
                    }}
                    className={`block w-full text-left origin-left leading-snug transition-all duration-500 ease-out ${
                      isSynced ? 'cursor-pointer' : 'cursor-default'
                    } ${lineStyleClass}`}
                    style={sweepStyle}
                  >
                    {line.text}
                  </button>

                  {isActive && timing.showAfterActiveDots && (
                    <InterludeDots progress={timing.dotProgress} />
                  )}
                </div>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
}
