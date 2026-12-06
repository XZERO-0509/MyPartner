import { useMemo, useState } from 'react';
import { ChevronDown, Globe, Search } from 'lucide-react';
import { QUICK_FAVORITE_LANGUAGES, WORLD_LANGUAGES } from '../../i18n/aiLanguages';

export interface WorldLanguagePickerProps {
  value: string;
  onChange: (nextLanguage: string) => void;
  allowAutoDetect?: boolean;
  compact?: boolean;
  ariaLabel?: string;
  surfaceTheme?: 'dark' | 'light';
}

export function WorldLanguagePicker({
  value,
  onChange,
  allowAutoDetect = false,
  compact = false,
  ariaLabel = 'Select language',
  surfaceTheme = 'dark',
}: WorldLanguagePickerProps) {
  const isLight = surfaceTheme === 'light';
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [customDraft, setCustomDraft] = useState('');

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) {
      return WORLD_LANGUAGES;
    }

    return WORLD_LANGUAGES.filter(
      (opt) =>
        opt.label.toLowerCase().includes(q) ||
        opt.code.toLowerCase().includes(q) ||
        (opt.nativeLabel?.toLowerCase().includes(q) ?? false),
    );
  }, [query]);

  const handleSelect = (nextValue: string) => {
    onChange(nextValue);
    setOpen(false);
    setQuery('');
  };

  const handleApplyCustom = () => {
    const trimmed = customDraft.trim();
    if (!trimmed) {
      return;
    }

    handleSelect(trimmed);
    setCustomDraft('');
  };

  return (
    <div className="relative">
      <button
        type="button"
        aria-label={ariaLabel}
        aria-expanded={open}
        onClick={() => setOpen((v) => !v)}
        className={`flex items-center justify-between gap-1.5 rounded-full border transition-colors ${
          isLight
            ? 'border-black/10 bg-white/70 text-zinc-900 hover:bg-white'
            : 'border-white/15 bg-white/[0.06] text-zinc-100 hover:bg-white/[0.1]'
        } ${compact ? 'px-2 py-1 text-[11px] max-w-[140px]' : 'px-3 py-1.5 text-xs min-w-[165px]'}`}
      >
        <span className="inline-flex items-center gap-1.5 truncate">
          <Globe className={`h-3 w-3 shrink-0 ${isLight ? 'text-sky-600' : 'text-sky-400'}`} />
          <span className="truncate">{value}</span>
        </span>
        <ChevronDown className={`h-3 w-3 shrink-0 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`} />
      </button>

      {open && (
        <div
          role="dialog"
          aria-label="World language selector"
          className="absolute left-0 top-full z-50 mt-1.5 w-64 rounded-xl border border-white/15 bg-[#11151f] p-2.5 shadow-2xl space-y-2"
        >
          <div className="relative">
            <Search className="pointer-events-none absolute left-2 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-zinc-500" />
            <input
              type="text"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Search any language..."
              aria-label="Search languages"
              className="w-full rounded-lg border border-white/10 bg-black/40 pl-7 pr-2 py-1 text-xs text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
            />
          </div>

          <div className="flex flex-wrap gap-1">
            {allowAutoDetect && (
              <button
                type="button"
                onClick={() => handleSelect('Auto-Detect')}
                className={`rounded-md px-1.5 py-0.5 text-[10px] font-medium border ${
                  value === 'Auto-Detect'
                    ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                    : 'border-white/10 bg-white/5 text-zinc-300 hover:bg-white/10'
                }`}
              >
                Auto-Detect
              </button>
            )}
            {QUICK_FAVORITE_LANGUAGES.map((fav) => (
              <button
                key={fav}
                type="button"
                onClick={() => handleSelect(fav)}
                className={`rounded-md px-1.5 py-0.5 text-[10px] font-medium border ${
                  value === fav
                    ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                    : 'border-white/10 bg-white/5 text-zinc-300 hover:bg-white/10'
                }`}
              >
                {fav}
              </button>
            ))}
          </div>

          <div className="max-h-36 overflow-y-auto studio-scroll space-y-0.5 border-t border-b border-white/10 py-1">
            {filtered.map((opt) => (
              <button
                key={opt.code}
                type="button"
                onClick={() => handleSelect(opt.label)}
                className={`w-full flex items-center justify-between rounded-md px-2 py-1 text-left text-[11px] transition-colors ${
                  value === opt.label
                    ? 'bg-sky-500/20 text-sky-200'
                    : 'text-zinc-200 hover:bg-white/10'
                }`}
              >
                <span className="truncate">{opt.label}</span>
                {opt.nativeLabel && (
                  <span className="ml-2 text-[10px] text-zinc-400 truncate">{opt.nativeLabel}</span>
                )}
              </button>
            ))}
            {filtered.length === 0 && (
              <p className="px-2 py-1.5 text-[11px] text-zinc-400">
                No preset match — enter custom language below.
              </p>
            )}
          </div>

          <div className="flex items-center gap-1">
            <input
              type="text"
              value={customDraft}
              onChange={(e) => setCustomDraft(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  handleApplyCustom();
                }
              }}
              placeholder="Custom (e.g. Osaka-ben, Latin)..."
              aria-label="Custom target language"
              className="flex-1 rounded-md border border-white/10 bg-black/40 px-2 py-1 text-[11px] text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
            />
            <button
              type="button"
              onClick={handleApplyCustom}
              className="rounded-md bg-sky-500/25 px-2 py-1 text-[10px] font-medium text-sky-200 hover:bg-sky-500/35"
            >
              Use
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
