import { useEffect, useState } from 'react';
import { motion } from 'framer-motion';
import { Disc3 } from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { MediaStatePayload, PrivacyStatePayload } from '../../bridge/types';
import { islandStore } from '../../state/islandStore';
import {
  DEFAULT_MEDIA_ACCENT,
  extractDominantColorFromDataUrl,
  hexToRgba,
  isSafeImageSrc,
  resolveMediaAccent,
} from '../../utils/colorExtract';

export function useResolvedMediaAccent(media: MediaStatePayload | null): string {
  const direct = media?.accentColor ? resolveMediaAccent(media) : null;
  const [extracted, setExtracted] = useState<string>(DEFAULT_MEDIA_ACCENT);

  useEffect(() => {
    if (direct || !media?.albumArtDataUrl) {
      return;
    }
    let cancelled = false;
    void extractDominantColorFromDataUrl(media.albumArtDataUrl).then((color) => {
      if (!cancelled) {
        setExtracted(color);
      }
    });
    return () => {
      cancelled = true;
    };
  }, [direct, media?.albumArtDataUrl]);

  return direct ?? (media?.albumArtDataUrl ? extracted : DEFAULT_MEDIA_ACCENT);
}

export function stepVolumeByWheel(deltaY: number): void {
  const stepPct = deltaY < 0 ? 5 : -5;
  const currentPct = islandStore.getState().volumePercent;
  const nextPct = Math.round(Math.max(0, Math.min(100, currentPct + stepPct)));
  islandStore.getState().setVolumeState(nextPct, false);
  void hostBridge.send('audio:setVolume', { volume: nextPct / 100 }).catch(() => {});
}

export function PrivacyDots({
  privacy,
  size = 'sm',
}: {
  privacy: PrivacyStatePayload;
  size?: 'sm' | 'md';
}) {
  if (!privacy.cameraActive && !privacy.micActive) {
    return null;
  }

  const dim = size === 'sm' ? 'h-1.5 w-1.5' : 'h-2 w-2';
  const cameraTitle =
    privacy.cameraApps.length > 0 ? `Camera: ${privacy.cameraApps.join(', ')}` : 'Camera active';
  const micTitle =
    privacy.micApps.length > 0 ? `Microphone: ${privacy.micApps.join(', ')}` : 'Microphone active';

  return (
    <span className="inline-flex items-center gap-1 shrink-0" aria-label="Privacy sensors">
      {privacy.cameraActive && (
        <span
          data-testid="privacy-dot-camera"
          title={cameraTitle}
          aria-label="Camera active"
          className={`${dim} rounded-full bg-[#30D158] shadow-[0_0_6px_rgba(48,209,88,0.85)]`}
        />
      )}
      {privacy.micActive && (
        <span
          data-testid="privacy-dot-mic"
          title={micTitle}
          aria-label="Microphone active"
          className={`${dim} rounded-full bg-[#FF9F0A] shadow-[0_0_6px_rgba(255,159,10,0.85)]`}
        />
      )}
    </span>
  );
}

export function getBluetoothBatteryColor(percent: number): string {
  if (percent <= 20) {
    return '#FF453A';
  }
  if (percent <= 49) {
    return '#FFD60A';
  }
  return '#30D158';
}

export function BluetoothBatteryGauge({
  percent,
  compact = false,
}: {
  percent: number;
  compact?: boolean;
}) {
  const clamped = Math.max(0, Math.min(100, Math.round(percent)));
  const color = getBluetoothBatteryColor(clamped);

  return (
    <span className="inline-flex items-center gap-1.5 shrink-0">
      <span
        aria-hidden="true"
        className={`relative inline-flex items-center rounded-[3px] border border-white/25 p-[1.5px] ${
          compact ? 'h-2.5 w-4' : 'h-3 w-5'
        }`}
      >
        <span
          className="h-full rounded-[1.5px] transition-all"
          style={{ width: `${clamped}%`, backgroundColor: color }}
        />
        <span className="absolute -right-[3px] top-1/2 -translate-y-1/2 h-1.5 w-[2px] rounded-r-sm bg-white/30" />
      </span>
      <span
        className="font-semibold tabular-nums"
        style={{ color }}
      >
        {clamped}%
      </span>
    </span>
  );
}

const WAVE_HEIGHTS: readonly number[][] = [
  [0.35, 0.95, 0.45, 0.8],
  [0.85, 0.4, 1.0, 0.5],
  [0.5, 0.9, 0.35, 0.95],
  [0.75, 0.35, 0.85, 0.4],
];

export function MediaWaveform({
  playing,
  accentColor,
  compact = false,
}: {
  playing: boolean;
  accentColor: string;
  compact?: boolean;
}) {
  const heightPx = compact ? 14 : 18;
  const barWidth = compact ? 2.5 : 3;

  return (
    <div
      className="inline-flex items-center gap-[2px] shrink-0"
      style={{ height: `${heightPx}px` }}
      aria-hidden="true"
    >
      {WAVE_HEIGHTS.map((keyframes, idx) => (
        <motion.span
          key={idx}
          className="rounded-full origin-center"
          style={{
            width: `${barWidth}px`,
            height: `${heightPx}px`,
            backgroundColor: accentColor,
            boxShadow: playing ? `0 0 6px ${hexToRgba(accentColor, 0.5)}` : 'none',
          }}
          animate={
            playing
              ? { scaleY: keyframes }
              : { scaleY: 0.25 }
          }
          transition={
            playing
              ? {
                  duration: 0.72 + idx * 0.11,
                  repeat: Infinity,
                  repeatType: 'mirror',
                  ease: 'easeInOut',
                }
              : { duration: 0.2 }
          }
        />
      ))}
    </div>
  );
}

export function AlbumArtThumb({
  media,
  sizePx = 22,
}: {
  media: MediaStatePayload | null;
  sizePx?: number;
}) {
  const accent = resolveMediaAccent(media);
  const safeSrc = isSafeImageSrc(media?.albumArtDataUrl) ? media.albumArtDataUrl : null;

  if (safeSrc) {
    return (
      <img
        src={safeSrc}
        alt={media?.title ? `${media.title} cover` : 'Album art'}
        className="rounded-md object-cover shrink-0 border border-white/10"
        style={{ width: `${sizePx}px`, height: `${sizePx}px` }}
      />
    );
  }

  return (
    <span
      className="inline-flex items-center justify-center rounded-md shrink-0 border border-white/10"
      style={{
        width: `${sizePx}px`,
        height: `${sizePx}px`,
        background: `radial-gradient(circle at 30% 30%, ${hexToRgba(accent, 0.45)}, rgba(255,255,255,0.06))`,
      }}
    >
      <Disc3 className="text-white/90" style={{ width: `${Math.round(sizePx * 0.6)}px`, height: `${Math.round(sizePx * 0.6)}px` }} />
    </span>
  );
}
