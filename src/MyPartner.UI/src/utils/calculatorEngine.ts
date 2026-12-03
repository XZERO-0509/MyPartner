export type CalcMode = 'standard' | 'scientific' | 'programmer';
export type AngleUnit = 'deg' | 'rad';
export type Radix = 16 | 10 | 8 | 2;
export type BitWidth = 64 | 32 | 16 | 8;
export type CalcErrorCode = 'DIV_ZERO' | 'INVALID' | 'OVERFLOW';

export interface CalcHistoryEntry {
  id: string;
  mode: CalcMode;
  expression: string;
  result: string;
  radix?: Radix;
  bitWidth?: BitWidth;
}

export interface RadixRepresentations {
  hex: string;
  dec: string;
  oct: string;
  bin: string;
  rawHex: string;
  rawDec: string;
  rawOct: string;
  rawBin: string;
  unsignedValue: bigint;
  signedValue: bigint;
}

export type FloatEvalResult =
  | { ok: true; value: number; formatted: string }
  | { ok: false; errorCode: CalcErrorCode };

export type ProgrammerEvalResult =
  | {
      ok: true;
      unsignedValue: bigint;
      signedValue: bigint;
      representations: RadixRepresentations;
      formattedInRadix: string;
    }
  | { ok: false; errorCode: CalcErrorCode };

const MAX_EXPRESSION_LENGTH = 256;

class CalcParseError extends Error {
  readonly code: CalcErrorCode;

  constructor(code: CalcErrorCode) {
    super(code);
    this.code = code;
  }
}

type FloatToken =
  | { kind: 'number'; value: number }
  | { kind: 'ident'; value: string }
  | { kind: 'op'; value: '+' | '-' | '*' | '/' | '^' | '%' | '!' }
  | { kind: 'lparen' }
  | { kind: 'rparen' };

function normalizeMathInput(raw: string): string {
  return raw
    .replace(/×/g, '*')
    .replace(/÷/g, '/')
    .replace(/−/g, '-')
    .replace(/π/g, 'pi')
    .replace(/√/g, 'sqrt')
    .trim();
}

function tokenizeFloat(expr: string): FloatToken[] {
  const normalized = normalizeMathInput(expr);
  if (normalized.length === 0 || normalized.length > MAX_EXPRESSION_LENGTH) {
    throw new CalcParseError('INVALID');
  }

  const rawTokens: FloatToken[] = [];
  let i = 0;

  while (i < normalized.length) {
    const ch = normalized[i]!;
    if (/\s/.test(ch)) {
      i++;
      continue;
    }

    if ((ch >= '0' && ch <= '9') || ch === '.') {
      let numStr = '';
      let seenDot = false;
      while (i < normalized.length) {
        const c = normalized[i]!;
        if (c >= '0' && c <= '9') {
          numStr += c;
          i++;
        } else if (c === '.' && !seenDot) {
          seenDot = true;
          numStr += c;
          i++;
        } else {
          break;
        }
      }
      // Support scientific notation like 1e-5 or 2.5E+3 (only when 'e' is followed by digits or +/- digits)
      if (
        i < normalized.length &&
        (normalized[i] === 'e' || normalized[i] === 'E')
      ) {
        const rest = normalized.slice(i + 1);
        const expMatch = /^[+-]?\d+/.exec(rest);
        if (expMatch) {
          numStr += normalized[i]! + expMatch[0];
          i += 1 + expMatch[0].length;
        }
      }

      if (numStr === '.') {
        throw new CalcParseError('INVALID');
      }
      const parsed = Number(numStr);
      if (!Number.isFinite(parsed)) {
        throw new CalcParseError('OVERFLOW');
      }
      rawTokens.push({ kind: 'number', value: parsed });
      continue;
    }

    if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) {
      let ident = '';
      while (
        i < normalized.length &&
        ((normalized[i]! >= 'a' && normalized[i]! <= 'z') ||
          (normalized[i]! >= 'A' && normalized[i]! <= 'Z'))
      ) {
        ident += normalized[i]!.toLowerCase();
        i++;
      }
      rawTokens.push({ kind: 'ident', value: ident });
      continue;
    }

    if (ch === '(') {
      rawTokens.push({ kind: 'lparen' });
      i++;
      continue;
    }
    if (ch === ')') {
      rawTokens.push({ kind: 'rparen' });
      i++;
      continue;
    }
    if (
      ch === '+' ||
      ch === '-' ||
      ch === '*' ||
      ch === '/' ||
      ch === '^' ||
      ch === '%' ||
      ch === '!'
    ) {
      rawTokens.push({ kind: 'op', value: ch });
      i++;
      continue;
    }

    throw new CalcParseError('INVALID');
  }

  // Insert implicit '*' (e.g. 2pi, 2(3+4), (2)(3), pi(2))
  const tokens: FloatToken[] = [];
  for (let idx = 0; idx < rawTokens.length; idx++) {
    const curr = rawTokens[idx]!;
    const prev = tokens[tokens.length - 1];
    if (prev) {
      const prevEndsValue =
        prev.kind === 'number' ||
        prev.kind === 'rparen' ||
        (prev.kind === 'op' && (prev.value === '%' || prev.value === '!')) ||
        (prev.kind === 'ident' && (prev.value === 'pi' || prev.value === 'e'));
      const currStartsFactor =
        curr.kind === 'lparen' || curr.kind === 'ident' || curr.kind === 'number';
      if (prevEndsValue && currStartsFactor) {
        tokens.push({ kind: 'op', value: '*' });
      }
    }
    tokens.push(curr);
  }

  return tokens;
}

function factorial(n: number): number {
  if (!Number.isInteger(n) || n < 0) {
    throw new CalcParseError('INVALID');
  }
  if (n > 170) {
    throw new CalcParseError('OVERFLOW');
  }
  let acc = 1;
  for (let i = 2; i <= n; i++) {
    acc *= i;
  }
  return acc;
}

function applyFloatFunction(name: string, arg: number, angleUnit: AngleUnit): number {
  const toRad = (deg: number) => (deg * Math.PI) / 180;
  const fromRad = (rad: number) => (rad * 180) / Math.PI;

  switch (name) {
    case 'sin': {
      if (angleUnit === 'deg') {
        const mod = ((arg % 360) + 360) % 360;
        if (mod === 0 || mod === 180) return 0;
        if (mod === 90) return 1;
        if (mod === 270) return -1;
        return Math.sin(toRad(arg));
      }
      return Math.sin(arg);
    }
    case 'cos': {
      if (angleUnit === 'deg') {
        const mod = ((arg % 360) + 360) % 360;
        if (mod === 90 || mod === 270) return 0;
        if (mod === 0) return 1;
        if (mod === 180) return -1;
        return Math.cos(toRad(arg));
      }
      return Math.cos(arg);
    }
    case 'tan': {
      if (angleUnit === 'deg') {
        const mod = ((arg % 360) + 360) % 360;
        if (mod === 90 || mod === 270) throw new CalcParseError('DIV_ZERO');
        if (mod === 0 || mod === 180) return 0;
        if (mod === 45 || mod === 225) return 1;
        if (mod === 135 || mod === 315) return -1;
        return Math.tan(toRad(arg));
      }
      const cosVal = Math.cos(arg);
      if (Math.abs(cosVal) < 1e-15) {
        throw new CalcParseError('DIV_ZERO');
      }
      return Math.tan(arg);
    }
    case 'asin': {
      if (arg < -1 || arg > 1) throw new CalcParseError('INVALID');
      const r = Math.asin(arg);
      return angleUnit === 'deg' ? fromRad(r) : r;
    }
    case 'acos': {
      if (arg < -1 || arg > 1) throw new CalcParseError('INVALID');
      const r = Math.acos(arg);
      return angleUnit === 'deg' ? fromRad(r) : r;
    }
    case 'atan': {
      const r = Math.atan(arg);
      return angleUnit === 'deg' ? fromRad(r) : r;
    }
    case 'sqrt':
      if (arg < 0) throw new CalcParseError('INVALID');
      return Math.sqrt(arg);
    case 'abs':
      return Math.abs(arg);
    case 'log':
      if (arg <= 0) throw new CalcParseError('INVALID');
      return Math.log10(arg);
    case 'ln':
      if (arg <= 0) throw new CalcParseError('INVALID');
      return Math.log(arg);
    default:
      throw new CalcParseError('INVALID');
  }
}

export function formatFloatResult(value: number): string {
  if (!Number.isFinite(value)) {
    return 'Error';
  }
  const normalizedZero = Object.is(value, -0) || value === 0 ? 0 : value;
  const cleaned = Number(normalizedZero.toPrecision(12));
  return String(Object.is(cleaned, -0) ? 0 : cleaned);
}

export function evaluateFloatExpression(
  expr: string,
  angleUnit: AngleUnit = 'deg',
): FloatEvalResult {
  try {
    const tokens = tokenizeFloat(expr);
    let pos = 0;

    const peek = (): FloatToken | undefined => tokens[pos];
    const consume = (): FloatToken => tokens[pos++]!;

    const parseExpr = (): number => parseAddSub();

    const parseAddSub = (): number => {
      let left = parseMulDiv();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && (t.value === '+' || t.value === '-')) {
          consume();
          const right = parseMulDiv();
          left = t.value === '+' ? left + right : left - right;
        } else {
          break;
        }
      }
      return left;
    };

    const parseMulDiv = (): number => {
      let left = parseUnary();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && (t.value === '*' || t.value === '/')) {
          consume();
          const right = parseUnary();
          if (t.value === '/') {
            if (right === 0) {
              throw new CalcParseError('DIV_ZERO');
            }
            left = left / right;
          } else {
            left = left * right;
          }
        } else {
          break;
        }
      }
      return left;
    };

    const parseUnary = (): number => {
      const t = peek();
      if (t?.kind === 'op' && (t.value === '+' || t.value === '-')) {
        consume();
        const val = parseUnary();
        return t.value === '-' ? -val : val;
      }
      return parsePower();
    };

    const parsePower = (): number => {
      const base = parsePostfix();
      const t = peek();
      if (t?.kind === 'op' && t.value === '^') {
        consume();
        const exp = parseUnary();
        const res = Math.pow(base, exp);
        if (Number.isNaN(res)) {
          throw new CalcParseError('INVALID');
        }
        return res;
      }
      return base;
    };

    const parsePostfix = (): number => {
      let val = parsePrimary();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && t.value === '%') {
          consume();
          val = val / 100;
        } else if (t?.kind === 'op' && t.value === '!') {
          consume();
          val = factorial(val);
        } else {
          break;
        }
      }
      return val;
    };

    const parsePrimary = (): number => {
      const t = peek();
      if (!t) {
        throw new CalcParseError('INVALID');
      }

      if (t.kind === 'number') {
        consume();
        return t.value;
      }

      if (t.kind === 'ident') {
        consume();
        if (t.value === 'pi') return Math.PI;
        if (t.value === 'e') return Math.E;

        const next = peek();
        if (next?.kind === 'lparen') {
          consume();
          const inner = parseExpr();
          const closing = peek();
          if (closing?.kind !== 'rparen') {
            throw new CalcParseError('INVALID');
          }
          consume();
          return applyFloatFunction(t.value, inner, angleUnit);
        }

        // Allow unary function without parens e.g. sqrt 9
        const arg = parseUnary();
        return applyFloatFunction(t.value, arg, angleUnit);
      }

      if (t.kind === 'lparen') {
        consume();
        const inner = parseExpr();
        const closing = peek();
        if (closing?.kind !== 'rparen') {
          throw new CalcParseError('INVALID');
        }
        consume();
        return inner;
      }

      throw new CalcParseError('INVALID');
    };

    const value = parseExpr();
    if (pos !== tokens.length) {
      throw new CalcParseError('INVALID');
    }
    if (!Number.isFinite(value)) {
      throw new CalcParseError(Number.isNaN(value) ? 'INVALID' : 'OVERFLOW');
    }

    return {
      ok: true,
      value,
      formatted: formatFloatResult(value),
    };
  } catch (err) {
    if (err instanceof CalcParseError) {
      return { ok: false, errorCode: err.code };
    }
    return { ok: false, errorCode: 'INVALID' };
  }
}

export function isDigitAllowedForRadix(digit: string, radix: Radix): boolean {
  const upper = digit.toUpperCase();
  const code = upper.charCodeAt(0);
  if (Number.isNaN(code)) return false;

  let val = -1;
  if (code >= 48 && code <= 57) {
    val = code - 48;
  } else if (code >= 65 && code <= 70) {
    val = 10 + (code - 65);
  }
  return val >= 0 && val < radix;
}

function getBitMask(bitWidth: BitWidth): bigint {
  return (1n << BigInt(bitWidth)) - 1n;
}

export function maskUnsigned(value: bigint, bitWidth: BitWidth): bigint {
  return value & getBitMask(bitWidth);
}

export function toSignedInt(unsignedOrSigned: bigint, bitWidth: BitWidth): bigint {
  const masked = maskUnsigned(unsignedOrSigned, bitWidth);
  const signBit = 1n << BigInt(bitWidth - 1);
  if ((masked & signBit) !== 0n) {
    return masked - (1n << BigInt(bitWidth));
  }
  return masked;
}

function groupDigits(digits: string, groupSize: number, padNibble = false): string {
  if (digits === '0') {
    return '0';
  }
  let s = digits;
  if (padNibble) {
    const rem = s.length % groupSize;
    if (rem !== 0) {
      s = '0'.repeat(groupSize - rem) + s;
    }
  }
  const parts: string[] = [];
  for (let i = s.length; i > 0; i -= groupSize) {
    const start = Math.max(0, i - groupSize);
    parts.unshift(s.slice(start, i));
  }
  return parts.join(' ');
}

export function formatProgrammerRepresentations(
  value: bigint,
  bitWidth: BitWidth = 64,
): RadixRepresentations {
  const unsignedValue = maskUnsigned(value, bitWidth);
  const signedValue = toSignedInt(unsignedValue, bitWidth);

  const rawHex = unsignedValue.toString(16).toUpperCase();
  const rawDec = signedValue.toString(10);
  const rawOct = unsignedValue.toString(8);
  const rawBin = unsignedValue.toString(2);

  return {
    hex: groupDigits(rawHex, 4),
    dec: rawDec,
    oct: groupDigits(rawOct, 3),
    bin: groupDigits(rawBin, 4, rawBin !== '0'),
    rawHex,
    rawDec,
    rawOct,
    rawBin,
    unsignedValue,
    signedValue,
  };
}

export function parseRadixBigInt(token: string, radix: Radix): bigint {
  let clean = token.trim().replace(/\s+/g, '');
  let targetRadix: Radix = radix;

  if (/^0x/i.test(clean)) {
    targetRadix = 16;
    clean = clean.slice(2);
  } else if (/^0b/i.test(clean)) {
    targetRadix = 2;
    clean = clean.slice(2);
  } else if (/^0o/i.test(clean)) {
    targetRadix = 8;
    clean = clean.slice(2);
  }

  if (clean.length === 0) {
    throw new CalcParseError('INVALID');
  }

  let acc = 0n;
  const base = BigInt(targetRadix);
  for (let i = 0; i < clean.length; i++) {
    const ch = clean[i]!.toUpperCase();
    if (!isDigitAllowedForRadix(ch, targetRadix)) {
      throw new CalcParseError('INVALID');
    }
    const digitVal =
      ch >= '0' && ch <= '9' ? ch.charCodeAt(0) - 48 : 10 + (ch.charCodeAt(0) - 65);
    acc = acc * base + BigInt(digitVal);
  }

  return acc;
}

export function parseSingleProgrammerValue(
  input: string,
  radix: Radix,
  bitWidth: BitWidth = 64,
): bigint | null {
  const trimmed = normalizeMathInput(input).replace(/\s+/g, '');
  if (!trimmed) {
    return null;
  }
  try {
    let negative = false;
    let body = trimmed;
    if (body.startsWith('-')) {
      negative = true;
      body = body.slice(1);
    }
    const raw = parseRadixBigInt(body, radix);
    const signedOrRaw = negative ? -raw : raw;
    return maskUnsigned(signedOrRaw, bitWidth);
  } catch {
    return null;
  }
}

type ProgOp =
  | '+'
  | '-'
  | '*'
  | '/'
  | 'MOD'
  | 'AND'
  | 'OR'
  | 'XOR'
  | 'NOT'
  | '<<'
  | '>>';

type ProgToken =
  | { kind: 'num'; value: bigint }
  | { kind: 'op'; value: ProgOp }
  | { kind: 'lparen' }
  | { kind: 'rparen' };

function tokenizeProgrammer(expr: string, radix: Radix): ProgToken[] {
  const normalized = normalizeMathInput(expr);
  if (normalized.length === 0 || normalized.length > MAX_EXPRESSION_LENGTH) {
    throw new CalcParseError('INVALID');
  }

  const tokens: ProgToken[] = [];
  let i = 0;

  while (i < normalized.length) {
    const ch = normalized[i]!;
    if (/\s/.test(ch)) {
      i++;
      continue;
    }

    if (ch === '(') {
      tokens.push({ kind: 'lparen' });
      i++;
      continue;
    }
    if (ch === ')') {
      tokens.push({ kind: 'rparen' });
      i++;
      continue;
    }

    // Two-character shifts
    if (ch === '<' && normalized[i + 1] === '<') {
      tokens.push({ kind: 'op', value: '<<' });
      i += 2;
      continue;
    }
    if (ch === '>' && normalized[i + 1] === '>') {
      tokens.push({ kind: 'op', value: '>>' });
      i += 2;
      continue;
    }

    if (ch === '+') {
      tokens.push({ kind: 'op', value: '+' });
      i++;
      continue;
    }
    if (ch === '-') {
      tokens.push({ kind: 'op', value: '-' });
      i++;
      continue;
    }
    if (ch === '*') {
      tokens.push({ kind: 'op', value: '*' });
      i++;
      continue;
    }
    if (ch === '/') {
      tokens.push({ kind: 'op', value: '/' });
      i++;
      continue;
    }
    if (ch === '%') {
      tokens.push({ kind: 'op', value: 'MOD' });
      i++;
      continue;
    }
    if (ch === '&') {
      tokens.push({ kind: 'op', value: 'AND' });
      i++;
      continue;
    }
    if (ch === '|') {
      tokens.push({ kind: 'op', value: 'OR' });
      i++;
      continue;
    }
    if (ch === '^') {
      tokens.push({ kind: 'op', value: 'XOR' });
      i++;
      continue;
    }
    if (ch === '~') {
      tokens.push({ kind: 'op', value: 'NOT' });
      i++;
      continue;
    }

    // Alphanumeric chunk: number literal (0x..., digits, A-F) OR keyword operator (AND/OR/XOR/NOT/MOD)
    if (/[0-9a-zA-Z]/.test(ch)) {
      let word = '';
      while (i < normalized.length && /[0-9a-zA-Z]/.test(normalized[i]!)) {
        word += normalized[i]!;
        i++;
      }

      const upper = word.toUpperCase();
      if (upper === 'AND' || upper === 'OR' || upper === 'XOR' || upper === 'NOT' || upper === 'MOD') {
        tokens.push({ kind: 'op', value: upper });
        continue;
      }

      tokens.push({ kind: 'num', value: parseRadixBigInt(word, radix) });
      continue;
    }

    throw new CalcParseError('INVALID');
  }

  return tokens;
}

export function evaluateProgrammerExpression(
  expr: string,
  radix: Radix = 10,
  bitWidth: BitWidth = 64,
): ProgrammerEvalResult {
  try {
    const tokens = tokenizeProgrammer(expr, radix);
    let pos = 0;

    const peek = (): ProgToken | undefined => tokens[pos];
    const consume = (): ProgToken => tokens[pos++]!;

    const parseOr = (): bigint => {
      let left = parseXor();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && t.value === 'OR') {
          consume();
          const right = parseXor();
          left = maskUnsigned(left | right, bitWidth);
        } else {
          break;
        }
      }
      return left;
    };

    const parseXor = (): bigint => {
      let left = parseAnd();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && t.value === 'XOR') {
          consume();
          const right = parseAnd();
          left = maskUnsigned(left ^ right, bitWidth);
        } else {
          break;
        }
      }
      return left;
    };

    const parseAnd = (): bigint => {
      let left = parseShift();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && t.value === 'AND') {
          consume();
          const right = parseShift();
          left = maskUnsigned(left & right, bitWidth);
        } else {
          break;
        }
      }
      return left;
    };

    const parseShift = (): bigint => {
      let left = parseAddSub();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && (t.value === '<<' || t.value === '>>')) {
          consume();
          const right = parseAddSub();
          const shiftCount = toSignedInt(right, bitWidth);
          if (shiftCount < 0n) {
            throw new CalcParseError('INVALID');
          }
          if (t.value === '<<') {
            left =
              shiftCount >= BigInt(bitWidth)
                ? 0n
                : maskUnsigned(left << shiftCount, bitWidth);
          } else {
            const signedLeft = toSignedInt(left, bitWidth);
            const shifted =
              shiftCount >= BigInt(bitWidth)
                ? signedLeft < 0n
                  ? -1n
                  : 0n
                : signedLeft >> shiftCount;
            left = maskUnsigned(shifted, bitWidth);
          }
        } else {
          break;
        }
      }
      return left;
    };

    const parseAddSub = (): bigint => {
      let left = parseMulDiv();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && (t.value === '+' || t.value === '-')) {
          consume();
          const right = parseMulDiv();
          left =
            t.value === '+'
              ? maskUnsigned(left + right, bitWidth)
              : maskUnsigned(left - right, bitWidth);
        } else {
          break;
        }
      }
      return left;
    };

    const parseMulDiv = (): bigint => {
      let left = parseUnary();
      while (true) {
        const t = peek();
        if (t?.kind === 'op' && (t.value === '*' || t.value === '/' || t.value === 'MOD')) {
          consume();
          const right = parseUnary();
          if (t.value === '*') {
            left = maskUnsigned(left * right, bitWidth);
          } else {
            const signedRight = toSignedInt(right, bitWidth);
            if (signedRight === 0n) {
              throw new CalcParseError('DIV_ZERO');
            }
            const signedLeft = toSignedInt(left, bitWidth);
            left =
              t.value === '/'
                ? maskUnsigned(signedLeft / signedRight, bitWidth)
                : maskUnsigned(signedLeft % signedRight, bitWidth);
          }
        } else {
          break;
        }
      }
      return left;
    };

    const parseUnary = (): bigint => {
      const t = peek();
      if (
        t?.kind === 'op' &&
        (t.value === '+' || t.value === '-' || t.value === 'NOT')
      ) {
        consume();
        const val = parseUnary();
        if (t.value === '-') {
          return maskUnsigned(-val, bitWidth);
        }
        if (t.value === 'NOT') {
          return maskUnsigned(~val, bitWidth);
        }
        return maskUnsigned(val, bitWidth);
      }
      return parsePrimary();
    };

    const parsePrimary = (): bigint => {
      const t = peek();
      if (!t) {
        throw new CalcParseError('INVALID');
      }
      if (t.kind === 'num') {
        consume();
        return maskUnsigned(t.value, bitWidth);
      }
      if (t.kind === 'lparen') {
        consume();
        const inner = parseOr();
        if (peek()?.kind !== 'rparen') {
          throw new CalcParseError('INVALID');
        }
        consume();
        return inner;
      }
      throw new CalcParseError('INVALID');
    };

    const unsignedValue = maskUnsigned(parseOr(), bitWidth);
    if (pos !== tokens.length) {
      throw new CalcParseError('INVALID');
    }

    const representations = formatProgrammerRepresentations(unsignedValue, bitWidth);
    const formattedInRadix =
      radix === 16
        ? representations.hex
        : radix === 8
          ? representations.oct
          : radix === 2
            ? representations.bin
            : representations.dec;

    return {
      ok: true,
      unsignedValue: representations.unsignedValue,
      signedValue: representations.signedValue,
      representations,
      formattedInRadix,
    };
  } catch (err) {
    if (err instanceof CalcParseError) {
      return { ok: false, errorCode: err.code };
    }
    return { ok: false, errorCode: 'INVALID' };
  }
}
