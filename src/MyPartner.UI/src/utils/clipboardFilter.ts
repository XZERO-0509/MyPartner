import type { ClipboardEntry } from '../bridge/types';

export type ClipboardFilterKind = 'all' | 'text' | 'links' | 'images';

export type ClipboardEntryCategory = 'text' | 'link' | 'image';

const HTTP_LINK_PATTERN = /^https?:\/\/\S+$/i;

export function classifyClipboardEntry(entry: ClipboardEntry): ClipboardEntryCategory {
  if (entry.contentType === 'image') {
    return 'image';
  }

  const trimmed = (entry.textContent ?? '').trim();
  if (trimmed.length > 0 && HTTP_LINK_PATTERN.test(trimmed)) {
    try {
      const parsed = new URL(trimmed);
      if (parsed.protocol === 'http:' || parsed.protocol === 'https:') {
        return 'link';
      }
    } catch {
      // Not a valid URL; treat as plain text.
    }
  }

  return 'text';
}

export function filterClipboardEntries(
  entries: readonly ClipboardEntry[],
  filter: ClipboardFilterKind,
): ClipboardEntry[] {
  if (filter === 'all') {
    return entries.slice();
  }

  return entries.filter((entry) => {
    const category = classifyClipboardEntry(entry);
    if (filter === 'images') {
      return category === 'image';
    }
    if (filter === 'links') {
      return category === 'link';
    }
    return category === 'text';
  });
}

export function countClipboardCategories(entries: readonly ClipboardEntry[]): Record<ClipboardFilterKind, number> {
  const counts: Record<ClipboardFilterKind, number> = {
    all: entries.length,
    text: 0,
    links: 0,
    images: 0,
  };

  for (const entry of entries) {
    const category = classifyClipboardEntry(entry);
    if (category === 'image') {
      counts.images += 1;
    } else if (category === 'link') {
      counts.links += 1;
    } else {
      counts.text += 1;
    }
  }

  return counts;
}
