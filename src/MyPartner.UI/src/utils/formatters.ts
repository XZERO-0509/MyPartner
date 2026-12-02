/**
 * Shared formatting helpers for Dynamic Island views and expanded tabs.
 */

export function formatClockSeconds(totalSeconds: number | null | undefined): string {
  const safe = Math.max(0, Math.floor(totalSeconds ?? 0));
  const hours = Math.floor(safe / 3600);
  const mins = Math.floor((safe % 3600) / 60);
  const secs = safe % 60;
  if (hours > 0) {
    return `${hours}:${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
  }
  return `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
}

export function formatFocusMinutesLabel(totalSeconds: number): string {
  const mins = Math.round(Math.max(0, totalSeconds) / 60);
  if (mins >= 60) {
    const h = Math.floor(mins / 60);
    const m = mins % 60;
    return m > 0 ? `${h}h ${m}m` : `${h}h`;
  }
  return `${mins}m`;
}

export function formatCountdownShort(remainingSeconds: number | null | undefined): string {
  if (remainingSeconds === null || remainingSeconds === undefined) {
    return '';
  }
  const safe = Math.max(0, Math.round(remainingSeconds));
  if (safe < 60) {
    return `${safe}s`;
  }
  const mins = Math.ceil(safe / 60);
  if (mins < 60) {
    return `in ${mins}m`;
  }
  const h = Math.floor(mins / 60);
  const m = mins % 60;
  return m > 0 ? `in ${h}h ${m}m` : `in ${h}h`;
}

export function formatFileSize(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return '0 B';
  }
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  const kb = bytes / 1024;
  if (kb < 1024) {
    return `${kb.toFixed(kb >= 10 ? 0 : 1)} KB`;
  }
  const mb = kb / 1024;
  if (mb < 1024) {
    return `${mb.toFixed(1)} MB`;
  }
  return `${(mb / 1024).toFixed(2)} GB`;
}

export function formatThroughputKbps(kbps: number): string {
  if (!Number.isFinite(kbps) || kbps <= 0) {
    return '0 KB/s';
  }
  if (kbps >= 1024) {
    return `${(kbps / 1024).toFixed(1)} MB/s`;
  }
  return `${Math.round(kbps)} KB/s`;
}

export function formatClockHHmm(date: Date): string {
  if (Number.isNaN(date.getTime())) {
    return '';
  }
  const hh = String(date.getHours()).padStart(2, '0');
  const mm = String(date.getMinutes()).padStart(2, '0');
  return `${hh}:${mm}`;
}

export function formatTimeShort(isoString: string): string {
  return formatClockHHmm(new Date(isoString));
}

export function formatLocalDateKey(date: Date): string {
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}
