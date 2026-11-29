const MODIFIER_ORDER = ['Ctrl', 'Alt', 'Shift', 'Win'] as const;

const MODIFIER_ALIASES: Record<string, (typeof MODIFIER_ORDER)[number]> = {
  ctrl: 'Ctrl',
  control: 'Ctrl',
  alt: 'Alt',
  option: 'Alt',
  shift: 'Shift',
  win: 'Win',
  windows: 'Win',
  meta: 'Win',
  super: 'Win',
  cmd: 'Win',
};

const NAMED_KEYS: Record<string, string> = {
  ' ': 'Space',
  space: 'Space',
  spacebar: 'Space',
  tab: 'Tab',
  enter: 'Enter',
  return: 'Enter',
  esc: 'Escape',
  escape: 'Escape',
  backspace: 'Backspace',
  delete: 'Delete',
  del: 'Delete',
  insert: 'Insert',
  ins: 'Insert',
  home: 'Home',
  end: 'End',
  pageup: 'PageUp',
  pgup: 'PageUp',
  pagedown: 'PageDown',
  pgdn: 'PageDown',
  arrowup: 'Up',
  up: 'Up',
  arrowdown: 'Down',
  down: 'Down',
  arrowleft: 'Left',
  left: 'Left',
  arrowright: 'Right',
  right: 'Right',
};

const BARE_MODIFIER_KEYS = new Set([
  'control',
  'ctrl',
  'alt',
  'shift',
  'meta',
  'os',
  'win',
  'super',
]);

function normalizeKeyToken(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed) {
    return null;
  }
  const lower = trimmed.toLowerCase();
  if (BARE_MODIFIER_KEYS.has(lower)) {
    return null;
  }
  if (NAMED_KEYS[lower]) {
    return NAMED_KEYS[lower];
  }
  if (/^f([1-9]|1[0-2])$/i.test(trimmed)) {
    return trimmed.toUpperCase();
  }
  if (trimmed.length === 1 && /^[a-z0-9`\-=[\]\\;',./]$/i.test(trimmed)) {
    return trimmed.toUpperCase();
  }
  return null;
}

/**
 * Parses and normalizes a hotkey string (e.g. "ctrl + alt + space" -> "Ctrl+Alt+Space").
 * Requires at least one modifier (Ctrl, Alt, Shift, Win) and one non-modifier key.
 */
export function normalizeHotkey(raw: string): string | null {
  const parts = raw
    .split('+')
    .map((p) => p.trim())
    .filter((p) => p.length > 0);

  if (parts.length < 2) {
    return null;
  }

  const modifiers = new Set<(typeof MODIFIER_ORDER)[number]>();
  let mainKey: string | null = null;

  for (const part of parts) {
    const mod = MODIFIER_ALIASES[part.toLowerCase()];
    if (mod) {
      modifiers.add(mod);
      continue;
    }
    const normalizedKey = normalizeKeyToken(part);
    if (!normalizedKey || mainKey !== null) {
      return null;
    }
    mainKey = normalizedKey;
  }

  if (modifiers.size === 0 || mainKey === null) {
    return null;
  }

  const orderedMods = MODIFIER_ORDER.filter((m) => modifiers.has(m));
  return [...orderedMods, mainKey].join('+');
}

export interface ShortcutKeyboardEventLike {
  key: string;
  ctrlKey: boolean;
  altKey: boolean;
  shiftKey: boolean;
  metaKey: boolean;
}

/**
 * Extracts a normalized shortcut string from a keyboard event when at least one
 * modifier and one non-modifier key are pressed.
 */
export function hotkeyFromKeyboardEvent(e: ShortcutKeyboardEventLike): string | null {
  const modifiers: Array<(typeof MODIFIER_ORDER)[number]> = [];
  if (e.ctrlKey) modifiers.push('Ctrl');
  if (e.altKey) modifiers.push('Alt');
  if (e.shiftKey) modifiers.push('Shift');
  if (e.metaKey) modifiers.push('Win');

  if (modifiers.length === 0) {
    return null;
  }

  const normalizedKey = normalizeKeyToken(e.key);
  if (!normalizedKey) {
    return null;
  }

  return [...modifiers, normalizedKey].join('+');
}

export function isDuplicateHotkey(
  candidate: string,
  otherHotkeys: ReadonlyArray<string>,
): boolean {
  const normalizedCandidate = normalizeHotkey(candidate) ?? candidate.trim();
  return otherHotkeys.some((other) => {
    const normalizedOther = normalizeHotkey(other) ?? other.trim();
    return normalizedOther.toLowerCase() === normalizedCandidate.toLowerCase();
  });
}
