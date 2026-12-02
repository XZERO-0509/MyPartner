import type { MediaLyricLine } from '../bridge/types';

const SYNC_LEAD_TOLERANCE_SEC = 0.15;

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
