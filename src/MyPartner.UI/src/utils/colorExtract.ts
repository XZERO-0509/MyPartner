import type { MediaStatePayload } from '../bridge/types';

const HEX_6_RE = /^#[0-9a-fA-F]{6}$/;
const HEX_3_RE = /^#[0-9a-fA-F]{3}$/;
const SAFE_DATA_IMAGE_RE = /^data:image\/(png|jpeg|jpg|webp|bmp);base64,[a-zA-Z0-9+/=]+$/i;

export const DEFAULT_MEDIA_ACCENT = '#38bdf8';

/**
 * Validates and normalizes an external color string to a safe 6-digit hex color.
 */
export function normalizeAccentColor(
  rawColor?: string | null,
  fallback = DEFAULT_MEDIA_ACCENT,
): string {
  if (!rawColor) {
    return fallback;
  }
  const trimmed = rawColor.trim();
  if (HEX_6_RE.test(trimmed)) {
    return trimmed.toLowerCase();
  }
  if (HEX_3_RE.test(trimmed)) {
    const r = trimmed[1]!;
    const g = trimmed[2]!;
    const b = trimmed[3]!;
    return `#${r}${r}${g}${g}${b}${b}`.toLowerCase();
  }
  return fallback;
}

/**
 * Converts a normalized #rrggbb hex color into an rgba(...) string.
 */
export function hexToRgba(hex: string, alpha: number): string {
  const safeHex = normalizeAccentColor(hex, DEFAULT_MEDIA_ACCENT);
  const clampedAlpha = Math.max(0, Math.min(1, alpha));
  const r = Number.parseInt(safeHex.slice(1, 3), 16);
  const g = Number.parseInt(safeHex.slice(3, 5), 16);
  const b = Number.parseInt(safeHex.slice(5, 7), 16);
  return `rgba(${r}, ${g}, ${b}, ${clampedAlpha})`;
}

/**
 * Resolves the safe accent color for the current media payload.
 */
export function resolveMediaAccent(
  media: MediaStatePayload | null,
  fallback = DEFAULT_MEDIA_ACCENT,
): string {
  return normalizeAccentColor(media?.accentColor, fallback);
}

/**
 * Validates that an image URL is a safe raster data: or blob: URL (blocks SVG/remote HTTP).
 */
export function isSafeImageSrc(src?: string | null): src is string {
  if (!src) {
    return false;
  }
  const trimmed = src.trim();
  return SAFE_DATA_IMAGE_RE.test(trimmed) || trimmed.startsWith('blob:');
}

/**
 * Computes the soft ambient drop shadow for the Dynamic Island shell.
 */
export function getIslandShadow(
  accentColor: string,
  ambientGlow: boolean,
  isMediaPlaying: boolean,
): string {
  const baseShadow = '0 10px 30px rgba(0, 0, 0, 0.55), 0 2px 8px rgba(0, 0, 0, 0.45)';
  if (!ambientGlow || !isMediaPlaying) {
    return baseShadow;
  }
  return `${baseShadow}, 0 0 26px ${hexToRgba(accentColor, 0.34)}`;
}

/**
 * Extracts a vibrant dominant color from a safe raster data URL using an offscreen canvas.
 */
export async function extractDominantColorFromDataUrl(
  dataUrl: string,
  fallback = DEFAULT_MEDIA_ACCENT,
): Promise<string> {
  if (!isSafeImageSrc(dataUrl) || typeof document === 'undefined' || typeof Image === 'undefined') {
    return fallback;
  }

  return new Promise<string>((resolve) => {
    const img = new Image();
    img.onload = () => {
      try {
        const canvas = document.createElement('canvas');
        canvas.width = 16;
        canvas.height = 16;
        const ctx = canvas.getContext('2d');
        if (!ctx) {
          resolve(fallback);
          return;
        }
        ctx.drawImage(img, 0, 0, 16, 16);
        const pixels = ctx.getImageData(0, 0, 16, 16).data;
        let rSum = 0;
        let gSum = 0;
        let bSum = 0;
        let count = 0;

        for (let i = 0; i < pixels.length; i += 4) {
          const r = pixels[i] ?? 0;
          const g = pixels[i + 1] ?? 0;
          const b = pixels[i + 2] ?? 0;
          const max = Math.max(r, g, b);
          const min = Math.min(r, g, b);
          if (max < 35 || min > 230) {
            continue;
          }
          rSum += r;
          gSum += g;
          bSum += b;
          count += 1;
        }

        if (count === 0) {
          resolve(fallback);
          return;
        }

        const toHex = (n: number) =>
          Math.max(0, Math.min(255, Math.round(n / count)))
            .toString(16)
            .padStart(2, '0');
        resolve(`#${toHex(rSum)}${toHex(gSum)}${toHex(bSum)}`);
      } catch {
        resolve(fallback);
      }
    };
    img.onerror = () => resolve(fallback);
    img.src = dataUrl;
  });
}
