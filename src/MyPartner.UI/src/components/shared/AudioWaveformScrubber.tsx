import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { subscribeMediaBeat } from '../../state/mediaBeatBus';

const DEFAULT_BAR_COUNT = 36;

export interface AudioWaveformScrubberProps {
  positionSec: number;
  durationSec: number;
  playing: boolean;
  onSeek: (targetSec: number) => void;
  barCount?: number;
  className?: string;
}

/**
 * Deterministic musical waveform profile so bars look balanced and organic for every track.
 */
function buildWaveformProfile(count: number): number[] {
  const heights: number[] = [];
  for (let i = 0; i < count; i++) {
    const t = i / Math.max(1, count - 1);
    const envelope = 0.36 + 0.64 * Math.sin(t * Math.PI);
    const harmonicA = Math.abs(Math.sin(i * 0.62 + 0.4));
    const harmonicB = Math.abs(Math.cos(i * 1.18 + 0.9));
    const raw = (0.28 + 0.44 * harmonicA + 0.28 * harmonicB) * (0.55 + 0.45 * envelope);
    heights.push(Math.max(0.22, Math.min(1.0, raw)));
  }
  return heights;
}

/**
 * Drapeo-inspired interactive vertical audio waveform scrubber.
 * Pure GPU transform/opacity bars (zero backdrop-filter), click & pointer-drag seeking,
 * live beat reactivity only while playing, and an accessible hidden range input for keyboard users.
 */
export function AudioWaveformScrubber({
  positionSec,
  durationSec,
  playing,
  onSeek,
  barCount = DEFAULT_BAR_COUNT,
  className = '',
}: AudioWaveformScrubberProps) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const barRefs = useRef<Array<HTMLSpanElement | null>>([]);
  const [dragging, setDragging] = useState(false);

  const profile = useMemo(() => buildWaveformProfile(barCount), [barCount]);
  const safeDuration = Math.max(0, durationSec);
  const safePosition = safeDuration > 0 ? Math.max(0, Math.min(safeDuration, positionSec)) : 0;
  const progressRatio = safeDuration > 0 ? safePosition / safeDuration : 0;
  const playedCount = Math.round(progressRatio * barCount);

  useEffect(() => {
    if (!playing) {
      // Calm resting bars when paused.
      for (let i = 0; i < barCount; i++) {
        const el = barRefs.current[i];
        if (el) {
          el.style.transform = `scaleY(${(profile[i] ?? 0.4).toFixed(3)})`;
        }
      }
      return;
    }

    let smoothEnergy = 0.2;
    let rafId = 0;
    let targetEnergy = 0.2;
    let targetBass = 0.15;
    let phase = 0;

    const unsubscribe = subscribeMediaBeat((beat) => {
      targetEnergy = Math.max(targetEnergy, Math.min(1, beat.energy));
      targetBass = Math.max(targetBass, Math.min(1, beat.bass));
    });

    let lastTs = performance.now();
    const tick = (now: number) => {
      const dt = Math.min(0.05, Math.max(0.001, (now - lastTs) / 1000));
      lastTs = now;
      phase += dt * 4.8;

      const damp = 1 - Math.exp(-12 * dt);
      smoothEnergy += (targetEnergy - smoothEnergy) * damp;
      targetEnergy *= Math.exp(-4.5 * dt);
      targetBass *= Math.exp(-5.0 * dt);

      const activeCutoff = Math.round(progressRatio * barCount);
      for (let i = 0; i < barCount; i++) {
        const el = barRefs.current[i];
        if (!el) continue;
        const base = profile[i] ?? 0.4;
        if (i <= activeCutoff) {
          const wave = 0.88 + 0.16 * Math.sin(phase + i * 0.55);
          const lift = 1 + smoothEnergy * 0.22 + targetBass * 0.14;
          const next = Math.max(0.24, Math.min(1.08, base * wave * lift));
          el.style.transform = `scaleY(${next.toFixed(3)})`;
        } else {
          el.style.transform = `scaleY(${base.toFixed(3)})`;
        }
      }

      rafId = requestAnimationFrame(tick);
    };

    rafId = requestAnimationFrame(tick);
    return () => {
      cancelAnimationFrame(rafId);
      unsubscribe();
    };
  }, [barCount, playing, profile, progressRatio]);

  const computeSeekFromClientX = useCallback(
    (clientX: number): number | null => {
      const el = containerRef.current;
      if (!el || safeDuration <= 0) {
        return null;
      }
      const rect = el.getBoundingClientRect();
      if (rect.width <= 0) {
        return null;
      }
      const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      return ratio * safeDuration;
    },
    [safeDuration],
  );

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    if (safeDuration <= 0) return;
    setDragging(true);
    e.currentTarget.setPointerCapture?.(e.pointerId);
    const target = computeSeekFromClientX(e.clientX);
    if (target !== null) {
      onSeek(target);
    }
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!dragging || safeDuration <= 0) return;
    const target = computeSeekFromClientX(e.clientX);
    if (target !== null) {
      onSeek(target);
    }
  };

  const handlePointerUp = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!dragging) return;
    setDragging(false);
    e.currentTarget.releasePointerCapture?.(e.pointerId);
  };

  return (
    <div className={`relative w-full select-none ${className}`}>
      <input
        type="range"
        aria-label="Seek media position"
        min={0}
        max={Math.max(1, Math.round(safeDuration))}
        value={Math.round(safePosition)}
        onChange={(e) => onSeek(Number(e.target.value))}
        className="sr-only"
      />
      <div
        ref={containerRef}
        data-testid="audio-waveform-scrubber"
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerUp}
        onPointerCancel={handlePointerUp}
        className="flex items-center justify-between gap-[2px] h-7 w-full cursor-pointer touch-none group"
      >
        {profile.map((h, idx) => {
          const isPlayed = idx < playedCount;
          return (
            <span
              key={idx}
              ref={(node) => {
                barRefs.current[idx] = node;
              }}
              data-waveform-bar={idx}
              aria-hidden="true"
              className="flex-1 min-w-[2px] max-w-[3.5px] h-full rounded-full origin-center transition-colors duration-150"
              style={{
                transform: `scaleY(${h.toFixed(3)})`,
                backgroundColor: isPlayed
                  ? 'rgba(255, 255, 255, 0.96)'
                  : 'rgba(255, 255, 255, 0.22)',
                boxShadow: isPlayed && playing ? '0 0 6px rgba(255, 255, 255, 0.35)' : 'none',
              }}
            />
          );
        })}
      </div>
    </div>
  );
}
