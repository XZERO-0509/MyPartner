import { useEffect, useState, type KeyboardEvent, type ReactNode } from 'react';
import {
  hotkeyFromKeyboardEvent,
  isDuplicateHotkey,
  normalizeHotkey,
} from '../hotkeyUtils';

export interface SectionHeaderProps {
  title: string;
  description: string;
}

export function SectionHeader({ title, description }: SectionHeaderProps) {
  return (
    <header className="mb-5">
      <h2 className="text-xl font-semibold tracking-tight text-zinc-50">{title}</h2>
      <p className="mt-1 text-xs leading-relaxed text-zinc-400">{description}</p>
    </header>
  );
}

export interface SettingCardProps {
  title?: string;
  description?: string;
  children: ReactNode;
}

export function SettingCard({ title, description, children }: SettingCardProps) {
  return (
    <section className="rounded-2xl border border-white/[0.08] bg-zinc-900/75 p-5 shadow-[inset_0_1px_0_rgba(255,255,255,0.05),0_8px_24px_rgba(0,0,0,0.22)] space-y-4">
      {(title || description) && (
        <div className="border-b border-white/[0.06] pb-3">
          {title && <h3 className="text-xs font-semibold uppercase tracking-wider text-zinc-200">{title}</h3>}
          {description && <p className="mt-0.5 text-xs text-zinc-400">{description}</p>}
        </div>
      )}
      <div className="space-y-3.5">{children}</div>
    </section>
  );
}

export interface ToggleRowProps {
  id: string;
  label: string;
  description?: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
}

export function ToggleRow({
  id,
  label,
  description,
  checked,
  onChange,
  disabled = false,
}: ToggleRowProps) {
  return (
    <div className="flex items-center justify-between gap-4 rounded-xl -mx-2 px-2 py-1.5 hover:bg-white/[0.025] transition-colors">
      <div className="min-w-0 flex-1">
        <label htmlFor={id} className="block text-sm font-medium text-zinc-100 cursor-pointer">
          {label}
        </label>
        {description && <p className="text-xs text-zinc-400 mt-0.5">{description}</p>}
      </div>
      <label className="relative inline-flex shrink-0 cursor-pointer items-center">
        <input
          id={id}
          type="checkbox"
          checked={checked}
          disabled={disabled}
          onChange={(e) => onChange(e.target.checked)}
          className="peer sr-only"
        />
        <span
          aria-hidden="true"
          className="h-6 w-11 rounded-full bg-zinc-700 transition-colors peer-checked:bg-emerald-500 peer-focus-visible:ring-2 peer-focus-visible:ring-sky-400 peer-disabled:opacity-50 after:absolute after:left-0.5 after:top-0.5 after:h-5 after:w-5 after:rounded-full after:bg-white after:shadow-sm after:transition-transform peer-checked:after:translate-x-5"
        />
      </label>
    </div>
  );
}

export interface SliderRowProps {
  id: string;
  label: string;
  description?: string;
  value: number;
  min: number;
  max: number;
  step?: number;
  unit?: string;
  valueDisplay?: string;
  disabled?: boolean;
  onChange: (value: number) => void;
}

export function SliderRow({
  id,
  label,
  description,
  value,
  min,
  max,
  step = 1,
  unit = '',
  valueDisplay,
  disabled = false,
  onChange,
}: SliderRowProps) {
  const span = Math.max(1, max - min);
  const pct = Math.max(0, Math.min(100, ((value - min) / span) * 100));

  return (
    <div className="space-y-2">
      <div className="flex items-center justify-between gap-4">
        <div>
          <label htmlFor={id} className="block text-sm font-medium text-zinc-100">
            {label}
          </label>
          {description && <p className="text-xs text-zinc-400">{description}</p>}
        </div>
        <span className="rounded-lg border border-white/[0.08] bg-white/[0.06] px-2.5 py-0.5 text-xs font-semibold text-zinc-100 tabular-nums">
          {valueDisplay ?? `${value}${unit}`}
        </span>
      </div>
      <input
        id={id}
        type="range"
        min={min}
        max={max}
        step={step}
        value={value}
        disabled={disabled}
        onChange={(e) => onChange(Number(e.target.value))}
        style={{
          background: `linear-gradient(to right, #0A84FF 0%, #38BDF8 ${pct}%, rgba(255,255,255,0.14) ${pct}%, rgba(255,255,255,0.14) 100%)`,
        }}
        className="settings-slider w-full"
      />
    </div>
  );
}

export interface SegmentedOption<T extends string> {
  value: T;
  label: string;
  hint?: string;
}

export interface SegmentedGroupProps<T extends string> {
  label: string;
  value: T;
  options: ReadonlyArray<SegmentedOption<T>>;
  onChange: (value: T) => void;
}

export function SegmentedGroup<T extends string>({
  label,
  value,
  options,
  onChange,
}: SegmentedGroupProps<T>) {
  return (
    <div className="space-y-2">
      <div className="text-sm font-medium text-zinc-100">{label}</div>
      <div className="grid gap-2" style={{ gridTemplateColumns: `repeat(${options.length}, minmax(0, 1fr))` }}>
        {options.map((opt) => {
          const active = opt.value === value;
          return (
            <button
              key={opt.value}
              type="button"
              aria-pressed={active}
              onClick={() => onChange(opt.value)}
              className={`cursor-pointer rounded-xl border px-3 py-2.5 text-left transition-all duration-150 active:scale-[0.985] ${
                active
                  ? 'border-sky-400/70 bg-sky-500/15 text-white shadow-[inset_0_1px_0_rgba(125,211,252,0.2)]'
                  : 'border-white/10 bg-zinc-950/60 text-zinc-300 hover:border-white/25 hover:bg-zinc-800/60'
              }`}
            >
              <div className="text-xs font-semibold">{opt.label}</div>
              {opt.hint && <div className="mt-0.5 text-[11px] text-zinc-400">{opt.hint}</div>}
            </button>
          );
        })}
      </div>
    </div>
  );
}

export interface HotkeyFieldProps {
  id: string;
  label: string;
  value: string;
  defaultValue: string;
  otherHotkeys?: ReadonlyArray<string>;
  onChange: (value: string) => void;
}

export function HotkeyField({
  id,
  label,
  value,
  defaultValue,
  otherHotkeys = [],
  onChange,
}: HotkeyFieldProps) {
  const [draft, setDraft] = useState(value);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setDraft(value);
    setError(null);
  }, [value]);

  const commitCandidate = (candidateRaw: string) => {
    const trimmed = candidateRaw.trim();
    if (trimmed === value) {
      setDraft(value);
      setError(null);
      return;
    }

    const normalized = normalizeHotkey(trimmed);
    if (!normalized) {
      setError('Use Modifier+Key (e.g. Ctrl+Alt+H).');
      return;
    }

    if (isDuplicateHotkey(normalized, otherHotkeys)) {
      setError(`"${normalized}" is already assigned to another action.`);
      return;
    }

    setDraft(normalized);
    setError(null);
    if (normalized !== value) {
      onChange(normalized);
    }
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      setDraft(value);
      setError(null);
      return;
    }

    if (e.key === 'Enter' && !e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey) {
      e.preventDefault();
      commitCandidate(draft);
      return;
    }

    const captured = hotkeyFromKeyboardEvent(e);
    if (captured) {
      e.preventDefault();
      setDraft(captured);
      commitCandidate(captured);
    }
  };

  const handleReset = () => {
    if (isDuplicateHotkey(defaultValue, otherHotkeys)) {
      setError(`Default "${defaultValue}" conflicts with another hotkey.`);
      return;
    }
    setDraft(defaultValue);
    setError(null);
    if (value !== defaultValue) {
      onChange(defaultValue);
    }
  };

  const isDirty = draft.trim() !== value;
  const showReset = value !== defaultValue || draft !== defaultValue;

  return (
    <div className="space-y-1">
      <div className="flex items-center justify-between gap-3">
        <label htmlFor={id} className="text-sm text-zinc-200">
          {label}
        </label>
        <div className="flex items-center gap-1.5">
          <input
            id={id}
            type="text"
            value={draft}
            aria-invalid={error ? true : undefined}
            onChange={(e) => {
              setDraft(e.target.value);
              if (error) {
                setError(null);
              }
            }}
            onKeyDown={handleKeyDown}
            onBlur={() => commitCandidate(draft)}
            placeholder={defaultValue}
            className={`w-40 rounded-lg border bg-zinc-950 px-2.5 py-1.5 text-xs font-mono text-zinc-100 focus:outline-none ${
              error
                ? 'border-red-500/70 focus:border-red-400'
                : 'border-white/10 focus:border-sky-400'
            }`}
          />
          {isDirty && (
            <button
              type="button"
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => commitCandidate(draft)}
              className="rounded-lg border border-sky-400/40 bg-sky-500/15 px-2 py-1 text-[11px] font-medium text-sky-200 hover:bg-sky-500/25"
            >
              Apply
            </button>
          )}
          {showReset && (
            <button
              type="button"
              onMouseDown={(e) => e.preventDefault()}
              onClick={handleReset}
              className="rounded-lg border border-white/10 px-2 py-1 text-[11px] text-zinc-400 hover:text-zinc-200"
            >
              Reset
            </button>
          )}
        </div>
      </div>
      {error && (
        <p role="alert" className="text-right text-[11px] text-red-400">
          {error}
        </p>
      )}
    </div>
  );
}
