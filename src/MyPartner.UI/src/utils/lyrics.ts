import type { MediaLyricLine } from '../bridge/types';

const SYNC_LEAD_TOLERANCE_SEC = 0.15;
const MAX_LINE_VOCAL_SPAN_SEC = 5.5;
const INTERLUDE_GAP_THRESHOLD_SEC = 5.5;
const INTERLUDE_DOTS_DELAY_SEC = 3.4;

export interface LyricTimingState {
  lineProgress: number;
  showIntroDots: boolean;
  showAfterActiveDots: boolean;
  dotProgress: number;
}

function clamp01(value: number): number {
  if (!Number.isFinite(value)) {
    return 0;
  }
  return Math.max(0, Math.min(1, value));
}

/**
 * Finds the active synced lyric line index for positionSec.
 * Returns -1 during intro instrumental gaps before the first line or when empty.
 */
export function findActiveLyricIndex(
  lines: readonly MediaLyricLine[] | undefined,
  positionSec: number,
): number {
  if (!lines || lines.length === 0 || !Number.isFinite(positionSec) || positionSec < 0) {
    return -1;
  }

  const effectivePos = positionSec + SYNC_LEAD_TOLERANCE_SEC;
  if (effectivePos < lines[0]!.timeSec) {
    return -1;
  }

  let low = 0;
  let high = lines.length - 1;
  let best = -1;

  while (low <= high) {
    const mid = low + ((high - low) >> 1);
    if (lines[mid]!.timeSec <= effectivePos) {
      best = mid;
      low = mid + 1;
    } else {
      high = mid - 1;
    }
  }

  return best;
}

/**
 * Computes smooth active-line vocal sweep progress and intro/mid-song interlude dot progress.
 */
export function computeLyricTiming(
  lines: readonly MediaLyricLine[] | undefined,
  activeIndex: number,
  positionSec: number,
  durationSec: number,
): LyricTimingState {
  if (!lines || lines.length === 0 || !Number.isFinite(positionSec) || positionSec < 0) {
    return {
      lineProgress: 1,
      showIntroDots: false,
      showAfterActiveDots: false,
      dotProgress: 0,
    };
  }

  if (activeIndex < 0) {
    const firstTime = Math.max(1, lines[0]!.timeSec);
    return {
      lineProgress: 0,
      showIntroDots: true,
      showAfterActiveDots: false,
      dotProgress: clamp01(positionSec / firstTime),
    };
  }

  const currTime = lines[activeIndex]!.timeSec;
  const nextLine = activeIndex + 1 < lines.length ? lines[activeIndex + 1] : null;
  const fallbackEnd = durationSec > currTime ? durationSec : currTime + 4.0;
  const nextTime = nextLine ? nextLine.timeSec : fallbackEnd;
  const gapSec = Math.max(0.5, nextTime - currTime);
  const vocalSpan = Math.min(MAX_LINE_VOCAL_SPAN_SEC, gapSec);
  const lineProgress = clamp01((positionSec - currTime + 0.05) / vocalSpan);

  const hasLongGapAfter = nextLine !== null && gapSec >= INTERLUDE_GAP_THRESHOLD_SEC;
  const interludeStart = currTime + INTERLUDE_DOTS_DELAY_SEC;
  const showAfterActiveDots = hasLongGapAfter && positionSec >= interludeStart;
  const dotProgress = showAfterActiveDots
    ? clamp01((positionSec - interludeStart) / Math.max(1, nextTime - interludeStart))
    : 0;

  return {
    lineProgress,
    showIntroDots: false,
    showAfterActiveDots,
    dotProgress,
  };
}
