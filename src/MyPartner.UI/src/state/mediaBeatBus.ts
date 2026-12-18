import type { MediaBeatPayload } from '../bridge/types';

type BeatListener = (beat: MediaBeatPayload) => void;

const listeners = new Set<BeatListener>();
let latestBeat: MediaBeatPayload = { energy: 0, bass: 0, pulse: 0 };

/**
 * Publishes high-frequency audio beat telemetry directly to DOM-level subscribers
 * without triggering Zustand/React tree re-renders.
 */
export function publishMediaBeat(beat: MediaBeatPayload): void {
  const safe: MediaBeatPayload = {
    energy: Number.isFinite(beat.energy) ? Math.max(0, Math.min(1, beat.energy)) : 0,
    bass: Number.isFinite(beat.bass) ? Math.max(0, Math.min(1, beat.bass)) : 0,
    pulse: Number.isFinite(beat.pulse) ? Math.max(0, Math.min(1, beat.pulse)) : 0,
  };
  latestBeat = safe;
  for (const listener of listeners) {
    listener(safe);
  }
}

export function getLatestMediaBeat(): MediaBeatPayload {
  return latestBeat;
}

export function subscribeMediaBeat(listener: BeatListener): () => void {
  listeners.add(listener);
  listener(latestBeat);
  return () => {
    listeners.delete(listener);
  };
}
