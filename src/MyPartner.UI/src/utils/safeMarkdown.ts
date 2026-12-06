/**
 * Pure AST/token Markdown parser for Scratchpad notes.
 * Raw HTML is disabled (kept as literal escaped text nodes) and links are
 * strictly allowlisted to http:// and https:// URLs with non-empty hosts.
 */

export type MarkdownInline =
  | { type: 'text'; text: string }
  | { type: 'bold'; children: MarkdownInline[] }
  | { type: 'italic'; children: MarkdownInline[] }
  | { type: 'code'; text: string }
  | { type: 'link'; label: string; href: string };

export type MarkdownBlock =
  | { type: 'heading'; level: 1 | 2 | 3 | 4 | 5 | 6; children: MarkdownInline[] }
  | { type: 'paragraph'; children: MarkdownInline[] }
  | { type: 'list'; ordered: boolean; items: MarkdownInline[][] }
  | { type: 'code'; language?: string; content: string }
  | { type: 'blockquote'; children: MarkdownInline[] }
  | { type: 'table'; headers: MarkdownInline[][]; rows: MarkdownInline[][][] };

const MAX_INPUT_CHARS = 65_536;
const MAX_INLINE_DEPTH = 4;

/**
 * Validates that a URL uses strictly `http:` or `https:` with a non-empty host
 * and contains no ASCII control characters or embedded credentials.
 */
export function isSafeExternalUrl(rawUrl: string): string | null {
  if (!rawUrl) {
    return null;
  }

  // Reject any ASCII control characters (including tabs/newlines used to obfuscate schemes).
  for (let i = 0; i < rawUrl.length; i += 1) {
    const code = rawUrl.charCodeAt(i);
    if (code <= 0x1f || code === 0x7f) {
      return null;
    }
  }

  const trimmed = rawUrl.trim();
  if (!trimmed) {
    return null;
  }

  try {
    const parsed = new URL(trimmed);
    const protocol = parsed.protocol.toLowerCase();
    if (protocol !== 'http:' && protocol !== 'https:') {
      return null;
    }
    if (!parsed.hostname) {
      return null;
    }
    if (parsed.username || parsed.password) {
      return null;
    }
    return parsed.toString();
  } catch {
    return null;
  }
}

function appendText(tokens: MarkdownInline[], value: string): void {
  if (!value) {
    return;
  }
  const last = tokens[tokens.length - 1];
  if (last && last.type === 'text') {
    last.text += value;
  } else {
    tokens.push({ type: 'text', text: value });
  }
}

function parseInline(input: string, depth = 0): MarkdownInline[] {
  const tokens: MarkdownInline[] = [];
  if (!input) {
    return tokens;
  }

  if (depth >= MAX_INLINE_DEPTH) {
    appendText(tokens, input);
    return tokens;
  }

  let i = 0;
  const len = input.length;

  while (i < len) {
    const ch = input[i]!;

    // Backslash escape for ASCII punctuation
    if (ch === '\\' && i + 1 < len) {
      appendText(tokens, input[i + 1]!);
      i += 2;
      continue;
    }

    // Inline code `...`
    if (ch === '`') {
      const closeIdx = input.indexOf('`', i + 1);
      if (closeIdx !== -1) {
        tokens.push({ type: 'code', text: input.slice(i + 1, closeIdx) });
        i = closeIdx + 1;
        continue;
      }
    }

    // Markdown link [label](url)
    if (ch === '[') {
      const closeBracket = input.indexOf(']', i + 1);
      if (closeBracket !== -1 && input[closeBracket + 1] === '(') {
        const closeParen = input.indexOf(')', closeBracket + 2);
        if (closeParen !== -1) {
          const label = input.slice(i + 1, closeBracket);
          const rawHref = input.slice(closeBracket + 2, closeParen);
          const safeHref = isSafeExternalUrl(rawHref);
          if (safeHref) {
            tokens.push({ type: 'link', label: label || safeHref, href: safeHref });
          } else {
            // Strip disallowed URL completely so dangerous schemes never persist in AST/UI.
            appendText(tokens, label);
          }
          i = closeParen + 1;
          continue;
        }
      }
    }

    // Bold **...** or __...__
    if ((ch === '*' || ch === '_') && input[i + 1] === ch) {
      const marker = ch + ch;
      const closeIdx = input.indexOf(marker, i + 2);
      if (closeIdx > i + 2) {
        const inner = input.slice(i + 2, closeIdx);
        tokens.push({ type: 'bold', children: parseInline(inner, depth + 1) });
        i = closeIdx + 2;
        continue;
      }
    }

    // Italic *...* or _..._
    if (ch === '*' || ch === '_') {
      const closeIdx = input.indexOf(ch, i + 1);
      if (closeIdx > i + 1) {
        const inner = input.slice(i + 1, closeIdx);
        tokens.push({ type: 'italic', children: parseInline(inner, depth + 1) });
        i = closeIdx + 1;
        continue;
      }
    }

    // Plain text run (including literal '<...>' raw HTML kept safely as text)
    let nextSpecial = i + 1;
    while (nextSpecial < len) {
      const c = input[nextSpecial]!;
      if (c === '\\' || c === '`' || c === '[' || c === '*' || c === '_') {
        break;
      }
      nextSpecial += 1;
    }
    appendText(tokens, input.slice(i, nextSpecial));
    i = nextSpecial;
  }

  return tokens;
}

/**
 * Parses lightweight Markdown into a pure structured AST with raw HTML disabled
 * and link targets filtered strictly to `http:` / `https:`.
 */
export function parseSafeMarkdown(rawInput: string): MarkdownBlock[] {
  if (!rawInput) {
    return [];
  }

  const bounded = rawInput.length > MAX_INPUT_CHARS ? rawInput.slice(0, MAX_INPUT_CHARS) : rawInput;
  const lines = bounded.replace(/\r\n?/g, '\n').split('\n');
  const blocks: MarkdownBlock[] = [];

  let i = 0;
  while (i < lines.length) {
    const line = lines[i]!;
    const trimmed = line.trim();

    if (!trimmed) {
      i += 1;
      continue;
    }

    // Fenced code block ```lang
    if (trimmed.startsWith('```')) {
      const language = trimmed.slice(3).trim() || undefined;
      const codeLines: string[] = [];
      i += 1;
      while (i < lines.length && !lines[i]!.trim().startsWith('```')) {
        codeLines.push(lines[i]!);
        i += 1;
      }
      if (i < lines.length) {
        i += 1;
      }
      blocks.push({
        type: 'code',
        ...(language ? { language } : {}),
        content: codeLines.join('\n'),
      });
      continue;
    }

    // ATX Headings # .. ######
    const headingMatch = /^(#{1,6})\s+(.+)$/.exec(trimmed);
    if (headingMatch) {
      const level = headingMatch[1]!.length as 1 | 2 | 3 | 4 | 5 | 6;
      blocks.push({
        type: 'heading',
        level,
        children: parseInline(headingMatch[2]!.trim()),
      });
      i += 1;
      continue;
    }

    // Markdown pipe table | Col1 | Col2 |
    const nextLine = lines[i + 1]?.trim() ?? '';
    if (
      trimmed.includes('|') &&
      /^\|?[\s:-]+(?:\|[\s:-]+)+\|?$/.test(nextLine)
    ) {
      const splitCells = (rowLine: string): string[] =>
        rowLine
          .trim()
          .replace(/^\|/, '')
          .replace(/\|$/, '')
          .split('|')
          .map((c) => c.trim());
      const headersRaw = splitCells(trimmed);
      const headers = headersRaw.map((h) => parseInline(h));
      const rows: MarkdownInline[][][] = [];
      i += 2;
      while (i < lines.length && lines[i]!.trim().includes('|')) {
        const rawCells = splitCells(lines[i]!);
        const normalized: MarkdownInline[][] = [];
        for (let c = 0; c < headers.length; c += 1) {
          normalized.push(parseInline(rawCells[c] ?? ''));
        }
        rows.push(normalized);
        i += 1;
      }
      blocks.push({ type: 'table', headers, rows });
      continue;
    }

    // Blockquote > ...
    if (trimmed.startsWith('>')) {
      const quoteLines: string[] = [];
      while (i < lines.length && lines[i]!.trim().startsWith('>')) {
        quoteLines.push(lines[i]!.trim().replace(/^>\s?/, ''));
        i += 1;
      }
      blocks.push({
        type: 'blockquote',
        children: parseInline(quoteLines.join(' ')),
      });
      continue;
    }

    // Unordered list (- / * / +)
    if (/^[-*+]\s+/.test(trimmed)) {
      const items: MarkdownInline[][] = [];
      while (i < lines.length && /^[-*+]\s+/.test(lines[i]!.trim())) {
        items.push(parseInline(lines[i]!.trim().replace(/^[-*+]\s+/, '')));
        i += 1;
      }
      blocks.push({ type: 'list', ordered: false, items });
      continue;
    }

    // Ordered list (1. ...)
    if (/^\d+\.\s+/.test(trimmed)) {
      const items: MarkdownInline[][] = [];
      while (i < lines.length && /^\d+\.\s+/.test(lines[i]!.trim())) {
        items.push(parseInline(lines[i]!.trim().replace(/^\d+\.\s+/, '')));
        i += 1;
      }
      blocks.push({ type: 'list', ordered: true, items });
      continue;
    }

    // Paragraph (join contiguous non-empty lines until next block syntax)
    const paraLines: string[] = [trimmed];
    i += 1;
    while (i < lines.length) {
      const next = lines[i]!.trim();
      if (
        !next ||
        next.startsWith('```') ||
        next.startsWith('>') ||
        /^(#{1,6})\s+/.test(next) ||
        /^[-*+]\s+/.test(next) ||
        /^\d+\.\s+/.test(next)
      ) {
        break;
      }
      paraLines.push(next);
      i += 1;
    }
    blocks.push({
      type: 'paragraph',
      children: parseInline(paraLines.join(' ')),
    });
  }

  return blocks;
}
