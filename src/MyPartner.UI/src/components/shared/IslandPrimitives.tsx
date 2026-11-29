import { useEffect, useState } from 'react';
import { motion } from 'framer-motion';
import { Disc3 } from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { MediaStatePayload, PrivacyStatePayload } from '../../bridge/types';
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

let cachedVolumeLevel = 0.5;

export function syncCachedVolume(volume: number | undefined): void {
  if (typeof volume === 'number' && Number.isFinite(volume)) {
    cachedVolumeLevel = Math.max(0, Math.min(1, volume));
  }
}

export function stepVolumeByWheel(deltaY: number): void {
  const step = deltaY < 0 ? 0.05 : -0.05;
  cachedVolumeLevel = Math.round(Math.max(0, Math.min(1, cachedVolumeLevel + step)) * 100) / 100;
  void hostBridge.send('audio:setVolume', { volume: cachedVolumeLevel }).catch(() => {});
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
