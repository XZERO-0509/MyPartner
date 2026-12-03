import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Check, Copy, Delete, History, Trash2, X } from 'lucide-react';
import { useI18n } from '../i18n/translations';
import {
  evaluateFloatExpression,
  evaluateProgrammerExpression,
  formatFloatResult,
  formatProgrammerRepresentations,
  isDigitAllowedForRadix,
  parseSingleProgrammerValue,
  type AngleUnit,
  type BitWidth,
  type CalcErrorCode,
  type CalcHistoryEntry,
  type CalcMode,
  type Radix,
  type RadixRepresentations,
} from '../utils/calculatorEngine';

export interface CalculatorPanelProps {
  onClose: () => void;
}

const BIT_WIDTH_CYCLE: ReadonlyArray<{ width: BitWidth; label: string }> = [
  { width: 64, label: 'QWORD' },
  { width: 32, label: 'DWORD' },
  { width: 16, label: 'WORD' },
  { width: 8, label: 'BYTE' },
];

const ZERO_REPS = formatProgrammerRepresentations(0n, 64);

function formatRadixValue(reps: RadixRepresentations, radix: Radix): string {
  switch (radix) {
    case 16:
      return reps.rawHex;
    case 8:
      return reps.rawOct;
    case 2:
      return reps.rawBin;
    case 10:
    default:
      return reps.rawDec;
  }
}

async function writeClipboardText(text: string): Promise<boolean> {
  try {
    if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      return true;
    }
  } catch {
    // Ignore clipboard rejection in headless/sandbox environments.
  }
  return false;
}

export function CalculatorPanel({ onClose }: CalculatorPanelProps) {
  const tr = useI18n();

  const [mode, setMode] = useState<CalcMode>('standard');
  const [angleUnit, setAngleUnit] = useState<AngleUnit>('deg');
  const [radix, setRadix] = useState<Radix>(10);
  const [bitWidth, setBitWidth] = useState<BitWidth>(64);

  const [floatExpr, setFloatExpr] = useState<string>('');
  const [floatResult, setFloatResult] = useState<string>('0');
  const [floatEvaluated, setFloatEvaluated] = useState<boolean>(false);

  const [progExpr, setProgExpr] = useState<string>('0');
  const [progResultReps, setProgResultReps] = useState<RadixRepresentations>(() =>
    formatProgrammerRepresentations(0n, 64),
  );
  const [progEvaluated, setProgEvaluated] = useState<boolean>(false);

  const [errorCode, setErrorCode] = useState<CalcErrorCode | null>(null);
  const [historyOpen, setHistoryOpen] = useState<boolean>(false);
  const [history, setHistory] = useState<CalcHistoryEntry[]>([]);
  const [copiedTarget, setCopiedTarget] = useState<string | null>(null);
  const copyTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    return () => {
      if (copyTimerRef.current !== null) {
        clearTimeout(copyTimerRef.current);
      }
    };
  }, []);

  const flashCopied = useCallback((target: string) => {
    setCopiedTarget(target);
    if (copyTimerRef.current !== null) {
      clearTimeout(copyTimerRef.current);
    }
    copyTimerRef.current = setTimeout(() => {
      copyTimerRef.current = null;
      setCopiedTarget(null);
    }, 1200);
  }, []);

  const copyText = useCallback(
    (target: string, value: string) => {
      void writeClipboardText(value).then(() => {
        flashCopied(target);
      });
    },
    [flashCopied],
  );

  // Compute live programmer representations whenever expression, radix, or bitWidth changes
  const liveProgReps = useMemo<RadixRepresentations>(() => {
    if (mode !== 'programmer') {
      return ZERO_REPS;
    }
    const evaluated = evaluateProgrammerExpression(progExpr || '0', radix, bitWidth);
    if (evaluated.ok) {
      return evaluated.representations;
    }
    return formatProgrammerRepresentations(progResultReps.unsignedValue, bitWidth);
  }, [mode, progExpr, radix, bitWidth, progResultReps.unsignedValue]);

  const errorText = useMemo(() => {
    if (!errorCode) return null;
    if (errorCode === 'DIV_ZERO') return tr('calc.errorDivZero');
    if (errorCode === 'OVERFLOW') return tr('calc.errorOverflow');
    return tr('calc.errorInvalid');
  }, [errorCode, tr]);

  const primaryDisplay = useMemo(() => {
    if (errorText) return errorText;
    if (mode === 'programmer') {
      return progEvaluated ? formatRadixValue(progResultReps, radix) : progExpr || '0';
    }
    if (floatEvaluated) {
      return floatResult;
    }
    return floatExpr || '0';
  }, [
    errorText,
    mode,
    progEvaluated,
    progResultReps,
    radix,
    progExpr,
    floatEvaluated,
    floatResult,
    floatExpr,
  ]);

  const pushHistory = useCallback((entry: Omit<CalcHistoryEntry, 'id'>) => {
    setHistory((prev) => [
      {
        ...entry,
        id: `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
      },
      ...prev.slice(0, 9),
    ]);
  }, []);

  const handleClear = useCallback(() => {
    setErrorCode(null);
    if (mode === 'programmer') {
      setProgExpr('0');
      setProgResultReps(formatProgrammerRepresentations(0n, bitWidth));
      setProgEvaluated(false);
    } else {
      setFloatExpr('');
      setFloatResult('0');
      setFloatEvaluated(false);
    }
  }, [mode, bitWidth]);

  const handleBackspace = useCallback(() => {
    setErrorCode(null);
    if (mode === 'programmer') {
      if (progEvaluated) {
        setProgEvaluated(false);
      }
      setProgExpr((prev) => {
        if (prev.length <= 1) return '0';
        const trimmed = prev.replace(/\s+$/, '');
        const sliced = trimmed.slice(0, -1).trimEnd();
        return sliced.length === 0 ? '0' : sliced;
      });
      return;
    }

    if (floatEvaluated) {
      setFloatEvaluated(false);
      setFloatExpr('');
      return;
    }
    setFloatExpr((prev) => prev.slice(0, -1));
  }, [mode, progEvaluated, floatEvaluated]);

  const handleFloatInputDigit = useCallback(
    (digit: string) => {
      setErrorCode(null);
      if (floatEvaluated) {
        setFloatEvaluated(false);
        if (digit === '.') {
          setFloatExpr('0.');
        } else {
          setFloatExpr(digit);
        }
        return;
      }

      setFloatExpr((prev) => {
        if (digit === '.') {
          const match = /([0-9.]+)$/.exec(prev);
          if (match?.[1]?.includes('.')) {
            return prev;
          }
          if (!prev || /[+\-×÷^(]$/.test(prev)) {
            return `${prev}0.`;
          }
        }
        if (prev === '0' && digit !== '.') {
          return digit;
        }
        return `${prev}${digit}`;
      });
    },
    [floatEvaluated],
  );

  const handleFloatOperator = useCallback(
    (op: '+' | '-' | '×' | '÷' | '^') => {
      setErrorCode(null);
      if (floatEvaluated) {
        const seed = errorCode ? '0' : floatResult;
        setFloatEvaluated(false);
        setFloatExpr(`${seed}${op}`);
        return;
      }

      setFloatExpr((prev) => {
        if (!prev) {
          return op === '-' ? '-' : `0${op}`;
        }
        if (/[+\-×÷^]$/.test(prev)) {
          return `${prev.slice(0, -1)}${op}`;
        }
        return `${prev}${op}`;
      });
    },
    [floatEvaluated, errorCode, floatResult],
  );

  const handleFloatToken = useCallback(
    (token: string) => {
      setErrorCode(null);
      if (floatEvaluated) {
        setFloatEvaluated(false);
        setFloatExpr(token);
        return;
      }
      setFloatExpr((prev) => (prev === '0' ? token : `${prev}${token}`));
    },
    [floatEvaluated],
  );

  const handleFloatUnaryAction = useCallback(
    (action: 'negate' | 'percent' | 'square' | 'inv' | 'fact' | 'sqrt' | 'abs' | 'func', funcName?: string) => {
      setErrorCode(null);
      const baseExpr = floatEvaluated ? floatResult : floatExpr || '0';

      if (action === 'func' && funcName) {
        if (floatEvaluated) {
          const res = evaluateFloatExpression(`${funcName}(${baseExpr})`, angleUnit);
          if (res.ok) {
            setFloatExpr(`${funcName}(${baseExpr})`);
            setFloatResult(res.formatted);
            pushHistory({
              mode,
              expression: `${funcName}(${baseExpr})`,
              result: res.formatted,
            });
          } else {
            setErrorCode(res.errorCode);
          }
          return;
        }
        handleFloatToken(`${funcName}(`);
        return;
      }

      if (action === 'percent') {
        if (floatEvaluated) {
          const res = evaluateFloatExpression(`(${baseExpr})%`, angleUnit);
          if (res.ok) {
            setFloatExpr(`(${baseExpr})%`);
            setFloatResult(res.formatted);
          } else {
            setErrorCode(res.errorCode);
          }
        } else {
          setFloatExpr((prev) => (prev && !/[+\-×÷^(%]$/.test(prev) ? `${prev}%` : prev));
        }
        return;
      }

      if (action === 'fact') {
        if (floatEvaluated) {
          const res = evaluateFloatExpression(`(${baseExpr})!`, angleUnit);
          if (res.ok) {
            setFloatExpr(`(${baseExpr})!`);
            setFloatResult(res.formatted);
          } else {
            setErrorCode(res.errorCode);
          }
        } else {
          setFloatExpr((prev) => (prev && !/[+\-×÷^(!]$/.test(prev) ? `${prev}!` : prev));
        }
        return;
      }

      if (action === 'negate') {
        const res = evaluateFloatExpression(baseExpr, angleUnit);
        if (res.ok) {
          const negated = formatFloatResult(-res.value);
          setFloatExpr(negated);
          setFloatResult(negated);
          setFloatEvaluated(false);
        } else if (baseExpr.startsWith('-')) {
          setFloatExpr(baseExpr.slice(1));
        } else {
          setFloatExpr(`-${baseExpr}`);
        }
        return;
      }

      const wrapped =
        action === 'square'
          ? `(${baseExpr})^2`
          : action === 'inv'
            ? `1/(${baseExpr})`
            : action === 'sqrt'
              ? `sqrt(${baseExpr})`
              : `abs(${baseExpr})`;

      const res = evaluateFloatExpression(wrapped, angleUnit);
      if (res.ok) {
        setFloatExpr(wrapped);
        setFloatResult(res.formatted);
        setFloatEvaluated(true);
        pushHistory({ mode, expression: wrapped, result: res.formatted });
      } else {
        setErrorCode(res.errorCode);
      }
    },
    [angleUnit, floatEvaluated, floatExpr, floatResult, handleFloatToken, mode, pushHistory],
  );

  const handleProgDigit = useCallback(
    (digit: string) => {
      const upper = digit.toUpperCase();
      if (!isDigitAllowedForRadix(upper, radix)) {
        return;
      }
      setErrorCode(null);
      if (progEvaluated) {
        setProgEvaluated(false);
        setProgExpr(upper);
        return;
      }
      setProgExpr((prev) => {
        if (prev === '0') {
          return upper;
        }
        return `${prev}${upper}`;
      });
    },
    [radix, progEvaluated],
  );

  const handleProgOperator = useCallback(
    (op: '+' | '-' | '×' | '÷' | 'MOD' | 'AND' | 'OR' | 'XOR' | '<<' | '>>') => {
      setErrorCode(null);
      const token =
        op === 'MOD' || op === 'AND' || op === 'OR' || op === 'XOR' || op === '<<' || op === '>>'
          ? ` ${op} `
          : op;

      if (progEvaluated) {
        const seed = formatRadixValue(progResultReps, radix);
        setProgEvaluated(false);
        setProgExpr(`${seed}${token}`);
        return;
      }

      setProgExpr((prev) => {
        const trimmed = prev.trimEnd();
        if (!trimmed) {
          return op === '-' ? '-' : `0${token}`;
        }
        return `${trimmed}${token}`;
      });
    },
    [progEvaluated, progResultReps, radix],
  );

  const handleProgParen = useCallback(
    (paren: '(' | ')') => {
      setErrorCode(null);
      if (progEvaluated && paren === '(') {
        setProgEvaluated(false);
        setProgExpr('(');
        return;
      }
      setProgEvaluated(false);
      setProgExpr((prev) => (prev === '0' && paren === '(' ? '(' : `${prev}${paren}`));
    },
    [progEvaluated],
  );

  const handleProgUnary = useCallback(
    (kind: 'NOT' | 'negate') => {
      setErrorCode(null);
      const sourceExpr = progEvaluated
        ? formatRadixValue(progResultReps, radix)
        : progExpr || '0';
      const wrapped = kind === 'NOT' ? `NOT (${sourceExpr})` : `-(${sourceExpr})`;
      const res = evaluateProgrammerExpression(wrapped, radix, bitWidth);
      if (res.ok) {
        setProgResultReps(res.representations);
        setProgExpr(formatRadixValue(res.representations, radix));
        setProgEvaluated(true);
        pushHistory({
          mode: 'programmer',
          expression: wrapped,
          result: res.formattedInRadix,
          radix,
          bitWidth,
        });
      } else {
        setErrorCode(res.errorCode);
      }
    },
    [bitWidth, progEvaluated, progExpr, progResultReps, pushHistory, radix],
  );

  const handleEvaluate = useCallback(() => {
    setErrorCode(null);
    if (mode === 'programmer') {
      const targetExpr = progExpr.trim() || '0';
      const res = evaluateProgrammerExpression(targetExpr, radix, bitWidth);
      if (res.ok) {
        setProgResultReps(res.representations);
        setProgEvaluated(true);
        pushHistory({
          mode: 'programmer',
          expression: targetExpr,
          result: res.formattedInRadix,
          radix,
          bitWidth,
        });
      } else {
        setErrorCode(res.errorCode);
      }
      return;
    }

    const targetExpr = floatExpr.trim() || floatResult || '0';
    const res = evaluateFloatExpression(targetExpr, angleUnit);
    if (res.ok) {
      setFloatResult(res.formatted);
      setFloatEvaluated(true);
      pushHistory({
        mode,
        expression: targetExpr,
        result: res.formatted,
      });
    } else {
      setErrorCode(res.errorCode);
    }
  }, [angleUnit, bitWidth, floatExpr, floatResult, mode, progExpr, pushHistory, radix]);

  const handleSwitchRadix = useCallback(
    (nextRadix: Radix) => {
      if (nextRadix === radix) {
        return;
      }
      setErrorCode(null);
      const evaluated = evaluateProgrammerExpression(progExpr || '0', radix, bitWidth);
      const reps = evaluated.ok
        ? evaluated.representations
        : formatProgrammerRepresentations(progResultReps.unsignedValue, bitWidth);
      setProgResultReps(reps);
      setProgExpr(formatRadixValue(reps, nextRadix));
      setProgEvaluated(false);
      setRadix(nextRadix);
    },
    [bitWidth, progExpr, progResultReps.unsignedValue, radix],
  );

  const handleCycleBitWidth = useCallback(() => {
    setErrorCode(null);
    const idx = BIT_WIDTH_CYCLE.findIndex((item) => item.width === bitWidth);
    const nextWidth = BIT_WIDTH_CYCLE[(idx + 1) % BIT_WIDTH_CYCLE.length]!.width;
    const evaluated = evaluateProgrammerExpression(progExpr || '0', radix, bitWidth);
    const currentUnsigned = evaluated.ok ? evaluated.unsignedValue : progResultReps.unsignedValue;
    const maskedReps = formatProgrammerRepresentations(currentUnsigned, nextWidth);
    setBitWidth(nextWidth);
    setProgResultReps(maskedReps);
    if (parseSingleProgrammerValue(progExpr, radix, bitWidth) !== null || progEvaluated) {
      setProgExpr(formatRadixValue(maskedReps, radix));
      setProgEvaluated(false);
    }
  }, [bitWidth, progEvaluated, progExpr, progResultReps.unsignedValue, radix]);

  const handleSwitchMode = useCallback(
    (nextMode: CalcMode) => {
      if (nextMode === mode) return;
      setErrorCode(null);
      if (nextMode === 'programmer' && mode !== 'programmer') {
        const res = evaluateFloatExpression(floatEvaluated ? floatResult : floatExpr || '0', angleUnit);
        const intVal = res.ok && Number.isFinite(res.value) ? BigInt(Math.trunc(res.value)) : 0n;
        const reps = formatProgrammerRepresentations(intVal, bitWidth);
        setProgResultReps(reps);
        setProgExpr(formatRadixValue(reps, radix));
        setProgEvaluated(false);
      } else if (nextMode !== 'programmer' && mode === 'programmer') {
        const decValue = liveProgReps.rawDec;
        setFloatExpr(decValue === '0' ? '' : decValue);
        setFloatResult(decValue);
        setFloatEvaluated(false);
      }
      setMode(nextMode);
    },
    [angleUnit, bitWidth, floatEvaluated, floatExpr, floatResult, liveProgReps.rawDec, mode, radix],
  );

  // Full keyboard & numpad input support
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.metaKey || e.altKey) {
        return;
      }
      if (e.ctrlKey) {
        if (e.key.toLowerCase() === 'c') {
          const selection = window.getSelection()?.toString();
          if (!selection) {
            e.preventDefault();
            copyText('main', primaryDisplay);
          }
        }
        return;
      }

      if (e.key === 'Backspace') {
        e.preventDefault();
        handleBackspace();
        return;
      }
      if (e.key === 'Delete') {
        e.preventDefault();
        handleClear();
        return;
      }
      if (e.key === 'Enter' || e.key === '=') {
        e.preventDefault();
        handleEvaluate();
        return;
      }

      if (mode === 'programmer') {
        const upper = e.key.toUpperCase();
        if (/^[0-9A-F]$/.test(upper)) {
          if (isDigitAllowedForRadix(upper, radix)) {
            e.preventDefault();
            handleProgDigit(upper);
          }
          return;
        }
        if (e.key === '+') {
          e.preventDefault();
          handleProgOperator('+');
        } else if (e.key === '-') {
          e.preventDefault();
          handleProgOperator('-');
        } else if (e.key === '*') {
          e.preventDefault();
          handleProgOperator('×');
        } else if (e.key === '/') {
          e.preventDefault();
          handleProgOperator('÷');
        } else if (e.key === '%') {
          e.preventDefault();
          handleProgOperator('MOD');
        } else if (e.key === '&') {
          e.preventDefault();
          handleProgOperator('AND');
        } else if (e.key === '|') {
          e.preventDefault();
          handleProgOperator('OR');
        } else if (e.key === '^') {
          e.preventDefault();
          handleProgOperator('XOR');
        } else if (e.key === '~') {
          e.preventDefault();
          handleProgUnary('NOT');
        } else if (e.key === '(' || e.key === ')') {
          e.preventDefault();
          handleProgParen(e.key);
        }
        return;
      }

      if (/^[0-9.]$/.test(e.key)) {
        e.preventDefault();
        handleFloatInputDigit(e.key);
      } else if (e.key === '+') {
        e.preventDefault();
        handleFloatOperator('+');
      } else if (e.key === '-') {
        e.preventDefault();
        handleFloatOperator('-');
      } else if (e.key === '*') {
        e.preventDefault();
        handleFloatOperator('×');
      } else if (e.key === '/') {
        e.preventDefault();
        handleFloatOperator('÷');
      } else if (e.key === '^') {
        e.preventDefault();
        handleFloatOperator('^');
      } else if (e.key === '%') {
        e.preventDefault();
        handleFloatUnaryAction('percent');
      } else if (e.key === '!') {
        e.preventDefault();
        handleFloatUnaryAction('fact');
      } else if (e.key === '(' || e.key === ')') {
        e.preventDefault();
        handleFloatToken(e.key);
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [
    copyText,
    handleBackspace,
    handleClear,
    handleEvaluate,
    handleFloatInputDigit,
    handleFloatOperator,
    handleFloatToken,
    handleFloatUnaryAction,
    handleProgDigit,
    handleProgOperator,
    handleProgParen,
    handleProgUnary,
    mode,
    primaryDisplay,
    radix,
  ]);

  const activeBitWidthLabel =
    BIT_WIDTH_CYCLE.find((item) => item.width === bitWidth)?.label ?? 'QWORD';

  const expressionPreview =
    mode === 'programmer'
      ? progEvaluated
        ? `${progExpr} =`
        : `${activeBitWidthLabel} · ${radix === 16 ? 'HEX' : radix === 10 ? 'DEC' : radix === 8 ? 'OCT' : 'BIN'}`
      : floatEvaluated
        ? `${floatExpr} =`
        : tr('calc.title');

  const btnBase =
    'rounded-lg text-[11px] font-medium transition-colors flex items-center justify-center select-none disabled:opacity-25 disabled:cursor-not-allowed';
  const btnNum = `${btnBase} bg-white/[0.08] hover:bg-white/[0.15] text-white`;
  const btnOp = `${btnBase} bg-white/[0.13] hover:bg-white/[0.22] text-[#64D2FF]`;
  const btnFn = `${btnBase} bg-white/[0.05] hover:bg-white/[0.12] text-white/80`;
  const btnEq = `${btnBase} bg-[#0A84FF] hover:bg-[#1E90FF] text-white font-semibold`;

  const radixRows: ReadonlyArray<{ radix: Radix; label: string; value: string; copyValue: string }> = [
    { radix: 16, label: 'HEX', value: liveProgReps.hex, copyValue: liveProgReps.rawHex },
    { radix: 10, label: 'DEC', value: liveProgReps.dec, copyValue: liveProgReps.rawDec },
    { radix: 8, label: 'OCT', value: liveProgReps.oct, copyValue: liveProgReps.rawOct },
    { radix: 2, label: 'BIN', value: liveProgReps.bin, copyValue: liveProgReps.rawBin },
  ];

  return (
    <div data-testid="calculator-panel" className="space-y-2 text-white">
      {/* Header Controls */}
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-0.5 rounded-full bg-white/[0.06] p-0.5 border border-white/10">
          {([
            { id: 'standard', label: tr('calc.std') },
            { id: 'scientific', label: tr('calc.sci') },
            { id: 'programmer', label: tr('calc.prog') },
          ] as const).map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => handleSwitchMode(item.id)}
              className={`rounded-full px-2.5 py-0.5 text-[10px] font-medium transition-colors ${
                mode === item.id ? 'bg-white text-black' : 'text-white/65 hover:text-white'
              }`}
            >
              {item.label}
            </button>
          ))}
        </div>

        <div className="flex items-center gap-1">
          {mode === 'scientific' && (
            <button
              type="button"
              onClick={() => setAngleUnit((prev) => (prev === 'deg' ? 'rad' : 'deg'))}
              className="rounded-full border border-white/15 bg-white/[0.06] px-2 py-0.5 text-[10px] font-semibold tracking-wide text-[#64D2FF] hover:bg-white/[0.14] transition-colors"
            >
              {angleUnit.toUpperCase()}
            </button>
          )}
          {mode === 'programmer' && (
            <button
              type="button"
              data-testid="calc-bitwidth-btn"
              onClick={handleCycleBitWidth}
              className="rounded-full border border-white/15 bg-white/[0.06] px-2 py-0.5 text-[10px] font-semibold tracking-wide text-[#64D2FF] hover:bg-white/[0.14] transition-colors"
            >
              {activeBitWidthLabel} {bitWidth}b
            </button>
          )}
          <button
            type="button"
            aria-label={tr('calc.history')}
            title={tr('calc.history')}
            onClick={() => setHistoryOpen((prev) => !prev)}
            className={`p-1 rounded-full transition-colors ${
              historyOpen
                ? 'bg-[#0A84FF]/25 text-[#64D2FF]'
                : 'text-white/60 hover:text-white hover:bg-white/10'
            }`}
          >
            <History className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            aria-label={tr('calc.close')}
            title={tr('calc.close')}
            onClick={onClose}
            className="p-1 rounded-full text-white/60 hover:text-white hover:bg-white/10 transition-colors"
          >
            <X className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* Display Box */}
      <div className="rounded-xl border border-white/10 bg-white/[0.04] px-2.5 py-1.5 space-y-1">
        <div className="flex items-center justify-between gap-2 text-[10px] text-white/45">
          <span className="truncate font-mono">{expressionPreview}</span>
          <button
            type="button"
            aria-label={tr('calc.copy')}
            title={copiedTarget === 'main' ? tr('calc.copied') : tr('calc.copy')}
            onClick={() => copyText('main', primaryDisplay)}
            className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-[9.5px] text-white/65 hover:text-white hover:bg-white/10 transition-colors shrink-0"
          >
            {copiedTarget === 'main' ? (
              <>
                <Check className="h-2.5 w-2.5 text-emerald-400" />
                <span className="text-emerald-300">{tr('calc.copied')}</span>
              </>
            ) : (
              <>
                <Copy className="h-2.5 w-2.5" />
                <span>{tr('calc.copy')}</span>
              </>
            )}
          </button>
        </div>

        <div
          data-testid="calculator-display"
          className={`text-right font-semibold tabular-nums tracking-tight truncate ${
            errorText ? 'text-rose-400 text-sm' : 'text-white text-lg'
          }`}
        >
          {primaryDisplay}
        </div>

        {mode === 'programmer' && (
          <div className="pt-1 border-t border-white/10 space-y-0.5">
            {radixRows.map((row) => {
              const active = radix === row.radix;
              const copyKey = `radix-${row.label}`;
              return (
                <div
                  key={row.label}
                  className={`group flex items-center justify-between gap-2 rounded px-1.5 py-[1px] text-[10px] transition-colors ${
                    active ? 'bg-[#0A84FF]/20 text-white' : 'text-white/60 hover:bg-white/[0.06]'
                  }`}
                >
                  <button
                    type="button"
                    data-testid={`calc-radix-${row.label.toLowerCase()}`}
                    onClick={() => handleSwitchRadix(row.radix)}
                    className="flex items-center gap-2 min-w-0 flex-1 text-left"
                  >
                    <span
                      className={`w-6 shrink-0 font-bold tracking-wider ${
                        active ? 'text-[#64D2FF]' : 'text-white/45'
                      }`}
                    >
                      {row.label}
                    </span>
                    <span className="font-mono tabular-nums truncate">{row.value}</span>
                  </button>
                  <button
                    type="button"
                    aria-label={`${tr('calc.copy')} ${row.label}`}
                    onClick={() => copyText(copyKey, row.copyValue)}
                    className="opacity-50 group-hover:opacity-100 p-0.5 text-white/70 hover:text-white transition-opacity shrink-0"
                  >
                    {copiedTarget === copyKey ? (
                      <Check className="h-2.5 w-2.5 text-emerald-400" />
                    ) : (
                      <Copy className="h-2.5 w-2.5" />
                    )}
                  </button>
                </div>
              );
            })}
          </div>
        )}
      </div>

      {/* History View or Active Mode Keypad */}
      {historyOpen ? (
        <div className="rounded-xl border border-white/10 bg-white/[0.03] p-2 space-y-1.5 h-[178px] flex flex-col">
          <div className="flex items-center justify-between text-[10px] text-white/60">
            <span className="font-semibold uppercase tracking-wider">{tr('calc.history')}</span>
            {history.length > 0 && (
              <button
                type="button"
                onClick={() => setHistory([])}
                className="inline-flex items-center gap-1 text-white/50 hover:text-rose-300 transition-colors"
              >
                <Trash2 className="h-2.5 w-2.5" />
                {tr('calc.clearHistory')}
              </button>
            )}
          </div>
          {history.length === 0 ? (
            <div className="flex-1 flex items-center justify-center text-[11px] text-white/40">
              {tr('calc.noHistory')}
            </div>
          ) : (
            <div className="flex-1 overflow-y-auto island-scroll space-y-1 pr-0.5">
              {history.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  onClick={() => {
                    setHistoryOpen(false);
                    if (item.mode === 'programmer') {
                      const targetRadix = item.radix ?? 10;
                      const targetWidth = item.bitWidth ?? 64;
                      setMode('programmer');
                      setRadix(targetRadix);
                      setBitWidth(targetWidth);
                      const parsed = parseSingleProgrammerValue(item.result, targetRadix, targetWidth);
                      if (parsed !== null) {
                        setProgResultReps(formatProgrammerRepresentations(parsed, targetWidth));
                      }
                      setProgExpr(item.result.replace(/\s+/g, ''));
                      setProgEvaluated(false);
                    } else {
                      setMode(item.mode);
                      setFloatExpr(item.result);
                      setFloatResult(item.result);
                      setFloatEvaluated(false);
                    }
                  }}
                  className="w-full rounded-lg bg-white/[0.04] hover:bg-white/[0.1] px-2 py-1 text-right transition-colors"
                >
                  <div className="text-[9.5px] text-white/45 truncate font-mono">
                    {item.expression} =
                  </div>
                  <div className="text-xs font-semibold tabular-nums text-white truncate">
                    {item.result}
                  </div>
                </button>
              ))}
            </div>
          )}
        </div>
      ) : mode === 'standard' ? (
        <div className="grid grid-cols-4 gap-1.5">
          <button type="button" onClick={handleClear} className={`${btnFn} h-8 text-rose-300`}>C</button>
          <button type="button" onClick={() => handleFloatToken('(')} className={`${btnFn} h-8`}>(</button>
          <button type="button" onClick={() => handleFloatToken(')')} className={`${btnFn} h-8`}>)</button>
          <button type="button" onClick={handleBackspace} aria-label="Backspace" className={`${btnFn} h-8`}>
            <Delete className="h-3.5 w-3.5" />
          </button>

          <button type="button" onClick={() => handleFloatInputDigit('7')} className={`${btnNum} h-8`}>7</button>
          <button type="button" onClick={() => handleFloatInputDigit('8')} className={`${btnNum} h-8`}>8</button>
          <button type="button" onClick={() => handleFloatInputDigit('9')} className={`${btnNum} h-8`}>9</button>
          <button type="button" onClick={() => handleFloatOperator('÷')} className={`${btnOp} h-8`}>÷</button>

          <button type="button" onClick={() => handleFloatInputDigit('4')} className={`${btnNum} h-8`}>4</button>
          <button type="button" onClick={() => handleFloatInputDigit('5')} className={`${btnNum} h-8`}>5</button>
          <button type="button" onClick={() => handleFloatInputDigit('6')} className={`${btnNum} h-8`}>6</button>
          <button type="button" onClick={() => handleFloatOperator('×')} className={`${btnOp} h-8`}>×</button>

          <button type="button" onClick={() => handleFloatInputDigit('1')} className={`${btnNum} h-8`}>1</button>
          <button type="button" onClick={() => handleFloatInputDigit('2')} className={`${btnNum} h-8`}>2</button>
          <button type="button" onClick={() => handleFloatInputDigit('3')} className={`${btnNum} h-8`}>3</button>
          <button type="button" onClick={() => handleFloatOperator('-')} className={`${btnOp} h-8`}>−</button>

          <button type="button" onClick={() => handleFloatUnaryAction('negate')} className={`${btnFn} h-8`}>±</button>
          <button type="button" onClick={() => handleFloatInputDigit('0')} className={`${btnNum} h-8`}>0</button>
          <button type="button" onClick={() => handleFloatInputDigit('.')} className={`${btnNum} h-8`}>.</button>
          <div className="grid grid-cols-2 gap-1 h-8">
            <button type="button" onClick={() => handleFloatOperator('+')} className={`${btnOp} h-8`}>+</button>
            <button type="button" onClick={handleEvaluate} className={`${btnEq} h-8`}>=</button>
          </div>
        </div>
      ) : mode === 'scientific' ? (
        <div className="grid grid-cols-6 gap-1">
          <button type="button" onClick={() => handleFloatUnaryAction('func', 'sin')} className={`${btnFn} h-[30px]`}>sin</button>
          <button type="button" onClick={() => handleFloatUnaryAction('func', 'cos')} className={`${btnFn} h-[30px]`}>cos</button>
          <button type="button" onClick={() => handleFloatUnaryAction('func', 'tan')} className={`${btnFn} h-[30px]`}>tan</button>
          <button type="button" onClick={() => handleFloatToken('π')} className={`${btnFn} h-[30px]`}>π</button>
          <button type="button" onClick={handleBackspace} aria-label="Backspace" className={`${btnFn} h-[30px]`}>
            <Delete className="h-3.5 w-3.5" />
          </button>
          <button type="button" onClick={handleClear} className={`${btnFn} h-[30px] text-rose-300`}>C</button>

          <button type="button" onClick={() => handleFloatUnaryAction('sqrt')} className={`${btnFn} h-[30px]`}>√</button>
          <button type="button" onClick={() => handleFloatUnaryAction('square')} className={`${btnFn} h-[30px]`}>x²</button>
          <button type="button" onClick={() => handleFloatInputDigit('7')} className={`${btnNum} h-[30px]`}>7</button>
          <button type="button" onClick={() => handleFloatInputDigit('8')} className={`${btnNum} h-[30px]`}>8</button>
          <button type="button" onClick={() => handleFloatInputDigit('9')} className={`${btnNum} h-[30px]`}>9</button>
          <button type="button" onClick={() => handleFloatOperator('÷')} className={`${btnOp} h-[30px]`}>÷</button>

          <button type="button" onClick={() => handleFloatOperator('^')} className={`${btnFn} h-[30px]`}>xʸ</button>
          <button type="button" onClick={() => handleFloatUnaryAction('func', 'log')} className={`${btnFn} h-[30px]`}>log</button>
          <button type="button" onClick={() => handleFloatInputDigit('4')} className={`${btnNum} h-[30px]`}>4</button>
          <button type="button" onClick={() => handleFloatInputDigit('5')} className={`${btnNum} h-[30px]`}>5</button>
          <button type="button" onClick={() => handleFloatInputDigit('6')} className={`${btnNum} h-[30px]`}>6</button>
          <button type="button" onClick={() => handleFloatOperator('×')} className={`${btnOp} h-[30px]`}>×</button>

          <button type="button" onClick={() => handleFloatUnaryAction('func', 'ln')} className={`${btnFn} h-[30px]`}>ln</button>
          <button type="button" onClick={() => handleFloatUnaryAction('fact')} className={`${btnFn} h-[30px]`}>n!</button>
          <button type="button" onClick={() => handleFloatInputDigit('1')} className={`${btnNum} h-[30px]`}>1</button>
          <button type="button" onClick={() => handleFloatInputDigit('2')} className={`${btnNum} h-[30px]`}>2</button>
          <button type="button" onClick={() => handleFloatInputDigit('3')} className={`${btnNum} h-[30px]`}>3</button>
          <button type="button" onClick={() => handleFloatOperator('-')} className={`${btnOp} h-[30px]`}>−</button>

          <button type="button" onClick={() => handleFloatUnaryAction('inv')} className={`${btnFn} h-[30px]`}>1/x</button>
          <button type="button" onClick={() => handleFloatToken('e')} className={`${btnFn} h-[30px]`}>e</button>
          <button type="button" onClick={() => handleFloatUnaryAction('percent')} className={`${btnFn} h-[30px]`}>%</button>
          <button type="button" onClick={() => handleFloatInputDigit('0')} className={`${btnNum} h-[30px]`}>0</button>
          <button type="button" onClick={() => handleFloatInputDigit('.')} className={`${btnNum} h-[30px]`}>.</button>
          <button type="button" onClick={() => handleFloatOperator('+')} className={`${btnOp} h-[30px]`}>+</button>

          <button type="button" onClick={() => handleFloatToken('(')} className={`${btnFn} h-[28px]`}>(</button>
          <button type="button" onClick={() => handleFloatToken(')')} className={`${btnFn} h-[28px]`}>)</button>
          <button type="button" onClick={() => handleFloatUnaryAction('abs')} className={`${btnFn} h-[28px]`}>|x|</button>
          <button type="button" onClick={() => handleFloatUnaryAction('negate')} className={`${btnFn} h-[28px]`}>±</button>
          <button type="button" onClick={handleEvaluate} className={`${btnEq} col-span-2 h-[28px]`}>=</button>
        </div>
      ) : (
        <div className="grid grid-cols-6 gap-1">
          {/* Bitwise Row */}
          {(['AND', 'OR', 'XOR', '<<', '>>'] as const).map((op) => (
            <button
              key={op}
              type="button"
              onClick={() => handleProgOperator(op)}
              className={`${btnOp} h-[24px] text-[10px]`}
            >
              {op}
            </button>
          ))}
          <button
            type="button"
            onClick={() => handleProgUnary('NOT')}
            className={`${btnOp} h-[24px] text-[10px]`}
          >
            NOT
          </button>

          {/* Hex Row */}
          {(['A', 'B', 'C', 'D', 'E', 'F'] as const).map((hexDigit) => (
            <button
              key={hexDigit}
              type="button"
              disabled={!isDigitAllowedForRadix(hexDigit, radix)}
              onClick={() => handleProgDigit(hexDigit)}
              className={`${btnNum} h-[24px] font-mono`}
            >
              {hexDigit}
            </button>
          ))}

          {/* Numeric + Operator Rows */}
          <button type="button" disabled={!isDigitAllowedForRadix('7', radix)} onClick={() => handleProgDigit('7')} className={`${btnNum} h-[24px]`}>7</button>
          <button type="button" disabled={!isDigitAllowedForRadix('8', radix)} onClick={() => handleProgDigit('8')} className={`${btnNum} h-[24px]`}>8</button>
          <button type="button" disabled={!isDigitAllowedForRadix('9', radix)} onClick={() => handleProgDigit('9')} className={`${btnNum} h-[24px]`}>9</button>
          <button type="button" onClick={() => handleProgOperator('÷')} className={`${btnOp} h-[24px]`}>÷</button>
          <button type="button" onClick={() => handleProgParen('(')} className={`${btnFn} h-[24px]`}>(</button>
          <button type="button" onClick={() => handleProgParen(')')} className={`${btnFn} h-[24px]`}>)</button>

          <button type="button" disabled={!isDigitAllowedForRadix('4', radix)} onClick={() => handleProgDigit('4')} className={`${btnNum} h-[24px]`}>4</button>
          <button type="button" disabled={!isDigitAllowedForRadix('5', radix)} onClick={() => handleProgDigit('5')} className={`${btnNum} h-[24px]`}>5</button>
          <button type="button" disabled={!isDigitAllowedForRadix('6', radix)} onClick={() => handleProgDigit('6')} className={`${btnNum} h-[24px]`}>6</button>
          <button type="button" onClick={() => handleProgOperator('×')} className={`${btnOp} h-[24px]`}>×</button>
          <button type="button" onClick={() => handleProgOperator('MOD')} className={`${btnOp} h-[24px] text-[10px]`}>MOD</button>
          <button type="button" onClick={handleBackspace} aria-label="Backspace" className={`${btnFn} h-[24px]`}>
            <Delete className="h-3 w-3" />
          </button>

          <button type="button" disabled={!isDigitAllowedForRadix('1', radix)} onClick={() => handleProgDigit('1')} className={`${btnNum} h-[24px]`}>1</button>
          <button type="button" disabled={!isDigitAllowedForRadix('2', radix)} onClick={() => handleProgDigit('2')} className={`${btnNum} h-[24px]`}>2</button>
          <button type="button" disabled={!isDigitAllowedForRadix('3', radix)} onClick={() => handleProgDigit('3')} className={`${btnNum} h-[24px]`}>3</button>
          <button type="button" onClick={() => handleProgOperator('-')} className={`${btnOp} h-[24px]`}>−</button>
          <button type="button" onClick={() => handleProgUnary('negate')} className={`${btnFn} h-[24px]`}>±</button>
          <button type="button" onClick={handleClear} className={`${btnFn} h-[24px] text-rose-300`}>C</button>

          <button type="button" onClick={() => handleProgDigit('0')} className={`${btnNum} col-span-3 h-[24px]`}>0</button>
          <button type="button" onClick={() => handleProgOperator('+')} className={`${btnOp} h-[24px]`}>+</button>
          <button type="button" onClick={handleEvaluate} className={`${btnEq} col-span-2 h-[24px]`}>=</button>
        </div>
      )}
    </div>
  );
}
