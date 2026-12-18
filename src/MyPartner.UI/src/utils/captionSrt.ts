import type { CaptionLineEntry } from '../bridge/types';

function pad2(n: number): string {
  return String(n).padStart(2, '0');
}

function pad3(n: number): string {
  return String(n).padStart(3, '0');
}

export function formatSrtTime(totalMs: number): string {
  const safe = Math.max(0, Math.round(totalMs));
  const hours = Math.floor(safe / 3_600_000);
  const minutes = Math.floor((safe % 3_600_000) / 60_000);
  const seconds = Math.floor((safe % 60_000) / 1000);
  const millis = safe % 1000;
  return `${pad2(hours)}:${pad2(minutes)}:${pad2(seconds)},${pad3(millis)}`;
}

export function formatCaptionsToSrt(lines: readonly CaptionLineEntry[]): string {
  const finals = lines
    .filter((l) => l.isFinal && l.originalText.trim().length > 0)
    .slice()
    .sort((a, b) => a.timestampMs - b.timestampMs);

  const source =
    finals.length > 0
      ? finals
      : lines
          .filter((l) => l.originalText.trim().length > 0)
          .slice()
          .sort((a, b) => a.timestampMs - b.timestampMs);

  if (source.length === 0) {
    return '';
  }

  const baseTs = source[0]!.timestampMs;
  const blocks: string[] = [];

  for (let i = 0; i < source.length; i++) {
    const item = source[i]!;
    const startMs = Math.max(0, item.timestampMs - baseTs);
    const dur = Math.min(12000, Math.max(800, item.durationMs || 2500));
    let endMs = startMs + dur;

    if (i + 1 < source.length) {
      const nextStart = Math.max(startMs + 500, source[i + 1]!.timestampMs - baseTs);
      if (endMs > nextStart) {
        endMs = nextStart;
      }
    }

    const linesOut = [
      String(i + 1),
      `${formatSrtTime(startMs)} --> ${formatSrtTime(endMs)}`,
      item.originalText.trim(),
    ];
    if (item.translatedText && item.translatedText.trim().length > 0) {
      linesOut.push(item.translatedText.trim());
    }
    blocks.push(linesOut.join('\r\n'));
  }

  return `${blocks.join('\r\n\r\n')}\r\n`;
}

export function downloadTextFile(filename: string, content: string): void {
  const blob = new Blob([content], { type: 'text/plain;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

const LANG_NAME_MAP: Record<string, string> = {
  auto: 'Auto-Detect (99+ Languages)',
  id: 'Indonesian (Bahasa)',
  en: 'English',
  ja: 'Japanese (日本語)',
  ko: 'Korean (한국어)',
  zh: 'Chinese (中文)',
  'zh-CN': 'Chinese Simplified',
  'zh-TW': 'Chinese Traditional',
  ms: 'Malay (Bahasa Melayu)',
  jv: 'Javanese',
  su: 'Sundanese',
  vi: 'Vietnamese',
  th: 'Thai',
  tl: 'Tagalog / Filipino',
  es: 'Spanish',
  fr: 'French',
  de: 'German',
  ar: 'Arabic',
  pt: 'Portuguese',
  ru: 'Russian',
  hi: 'Hindi',
};

export function getLanguageDisplayName(code: string | undefined | null): string {
  if (!code) {
    return LANG_NAME_MAP.auto!;
  }
  return LANG_NAME_MAP[code] ?? LANG_NAME_MAP[code.toLowerCase()] ?? code.toUpperCase();
}
