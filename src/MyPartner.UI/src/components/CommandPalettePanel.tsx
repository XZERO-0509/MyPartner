import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import {
  ArrowRightLeft,
  BookOpen,
  CalendarClock,
  Check,
  CloudSun,
  Copy,
  FileText,
  Lock,
  Moon,
  Power,
  ScanText,
  Search,
  Sparkles,
  Volume2,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { CalendarOccurrence, NotebookSummary, ScratchpadNote } from '../bridge/types';
import { useI18n } from '../i18n/translations';
import { islandStore, useIslandStore } from '../state/islandStore';
import { evaluateQuickConversion, filterCommandItems, type SearchableCommandItem } from '../utils/commandPaletteEngine';
import { formatTimeShort } from '../utils/formatters';

interface PaletteActionItem extends SearchableCommandItem {
  badge: string;
  icon: 'note' | 'notebook' | 'agenda' | 'tab' | 'lock' | 'sleep' | 'dark' | 'snip' | 'sound' | 'briefing';
  run: () => void | Promise<void>;
}

const BRIEFING_DISMISS_STORAGE_KEY = 'mypartner:briefingDismissedDate';

export function CommandPalettePanel({ onClose }: { onClose: () => void }) {
  const tr = useI18n();
  const setActiveTab = useIslandStore((s) => s.setActiveTab);
  const setTyping = useIslandStore((s) => s.setTyping);
  const moduleAiEnabled = useIslandStore((s) => s.settings.moduleAiEnabled);

  const [query, setQuery] = useState('');
  const [selectedIndex, setSelectedIndex] = useState(0);
  const [notes, setNotes] = useState<ScratchpadNote[]>([]);
  const [notebooks, setNotebooks] = useState<NotebookSummary[]>([]);
  const [occurrences, setOccurrences] = useState<CalendarOccurrence[]>([]);
  const [copiedConversion, setCopiedConversion] = useState(false);
  const [feedback, setFeedback] = useState<string | null>(null);
  const inputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    setTyping(true);
    inputRef.current?.focus();

    let cancelled = false;
    const now = new Date();
    const weekLater = new Date(now);
    weekLater.setDate(now.getDate() + 7);

    const loadSources = async () => {
      try {
        const [notesRes, nbRes, calRes] = await Promise.all([
          hostBridge.send('data:crud', { entity: 'notes', action: 'list' }).catch(() => null),
          hostBridge.send('notebook:list', {}).catch(() => null),
          hostBridge
            .send('data:crud', {
              entity: 'calendar',
              action: 'occurrences',
              from: now.toISOString(),
              to: weekLater.toISOString(),
            })
            .catch(() => null),
        ]);

        if (cancelled) {
          return;
        }
        if (notesRes?.ok && Array.isArray(notesRes.data)) {
          setNotes(notesRes.data as ScratchpadNote[]);
        }
        if (nbRes?.ok && Array.isArray(nbRes.data)) {
          setNotebooks(nbRes.data as NotebookSummary[]);
        }
        if (calRes?.ok && Array.isArray(calRes.data)) {
          setOccurrences(calRes.data as CalendarOccurrence[]);
        }
      } catch {
        // Offline/test fallback stays clean.
      }
    };

    void loadSources();
    return () => {
      cancelled = true;
      if (islandStore.getState().isTyping) {
        setTyping(false);
      }
    };
  }, [setTyping]);

  const conversion = useMemo(() => evaluateQuickConversion(query), [query]);

  const allItems = useMemo<PaletteActionItem[]>(() => {
    const items: PaletteActionItem[] = [
      {
        id: 'action-dark-mode',
        title: tr('palette.actionDarkMode'),
        subtitle: tr('palette.quickActions'),
        keywords: 'dark light theme windows appearance mode gelap',
        badge: 'Win',
        icon: 'dark',
        run: async () => {
          const res = await hostBridge.send('system:quickAction', { action: 'toggleDarkMode' }).catch(() => null);
          if (res?.ok && res.data?.message) {
            setFeedback(res.data.message);
          } else {
            onClose();
          }
        },
      },
      {
        id: 'action-lock',
        title: tr('palette.actionLock'),
        subtitle: tr('palette.quickActions'),
        keywords: 'lock workstation security kunci pc',
        badge: 'Win',
        icon: 'lock',
        run: async () => {
          await hostBridge.send('system:quickAction', { action: 'lockPc' }).catch(() => {});
          onClose();
        },
      },
      {
        id: 'action-sleep',
        title: tr('palette.actionSleep'),
        subtitle: tr('palette.quickActions'),
        keywords: 'sleep suspend power tidur',
        badge: 'Win',
        icon: 'sleep',
        run: async () => {
          await hostBridge.send('system:quickAction', { action: 'sleepPc' }).catch(() => {});
          onClose();
        },
      },
      {
        id: 'action-sound',
        title: tr('palette.actionSound'),
        subtitle: tr('palette.quickActions'),
        keywords: 'audio speaker headphones sound settings suara',
        badge: 'Audio',
        icon: 'sound',
        run: async () => {
          await hostBridge.send('system:quickAction', { action: 'openSoundSettings' }).catch(() => {});
          onClose();
        },
      },
      {
        id: 'action-briefing',
        title: tr('palette.actionBriefing'),
        subtitle: tr('briefing.title'),
        keywords: 'morning briefing summary daily cuaca ringkasan',
        badge: 'Live',
        icon: 'briefing',
        run: () => {
          try {
            window.localStorage?.removeItem(BRIEFING_DISMISS_STORAGE_KEY);
          } catch {
            // Ignore restricted storage.
          }
          setActiveTab('live');
          onClose();
        },
      },
      {
        id: 'open-weather-workspace',
        title: 'MP Workspace — Weather',
        subtitle: tr('tab.live'),
        keywords: 'weather forecast rain aqi cuaca',
        badge: 'App',
        icon: 'tab',
        run: async () => {
          await hostBridge.send('app:openAiStudio', { initialView: 'weather' }).catch(() => {});
          onClose();
        },
      },
      {
        id: 'open-live-captions',
        title: tr('palette.actionCaptions'),
        subtitle: 'OBS · TikTok LIVE · Spotify Subtitle',
        keywords: 'subtitle transcript caption obs tiktok live spotify whisper transkrip',
        badge: 'OBS',
        icon: 'tab',
        run: async () => {
          await hostBridge.send('app:openAiStudio', { initialView: 'captions' }).catch(() => {});
          onClose();
        },
      },
    ];

    if (moduleAiEnabled) {
      items.splice(3, 0, {
        id: 'action-snip',
        title: tr('palette.actionSnip'),
        subtitle: tr('palette.quickActions'),
        keywords: 'screenshot ocr translate snip tangkap layar',
        badge: 'OCR',
        icon: 'snip',
        run: async () => {
          const res = await hostBridge.send('ai:captureSnip', { callerWindow: 'island' }).catch(() => null);
          if (res?.ok && res.data && !res.data.cancelled) {
            islandStore.getState().openAiOverlay('snip', '', res.data);
          }
        },
      });
    }

    for (const note of notes) {
      const preview = (note.content || '').replace(/\s+/g, ' ').trim().slice(0, 56);
      items.push({
        id: `note-${note.id}`,
        title: note.title || tr('notes.quickNoteTitle'),
        subtitle: preview || tr('tab.notes'),
        keywords: `note catatan ${note.content ?? ''}`,
        badge: tr('tab.notes'),
        icon: 'note',
        run: () => {
          setActiveTab('notes');
          onClose();
        },
      });
    }

    for (const nb of notebooks) {
      items.push({
        id: `notebook-${nb.id}`,
        title: `${nb.emoji || '📘'} ${nb.title}`,
        subtitle: `${nb.sourceCount} sources`,
        keywords: 'notebook topic workspace folder',
        badge: 'Notebook',
        icon: 'notebook',
        run: async () => {
          await hostBridge.send('app:openAiStudio', { initialView: 'notebooks' }).catch(() => {});
          onClose();
        },
      });
    }

    for (const occ of occurrences) {
      items.push({
        id: `agenda-${occ.event.id}-${occ.startAt}`,
        title: occ.event.title,
        subtitle: `${formatTimeShort(occ.startAt)} · ${occ.event.notes || tr('tab.agenda')}`,
        keywords: `agenda calendar schedule event jadwal`,
        badge: tr('tab.agenda'),
        icon: 'agenda',
        run: () => {
          setActiveTab('agenda');
          onClose();
        },
      });
    }

    return items;
  }, [moduleAiEnabled, notebooks, notes, occurrences, onClose, setActiveTab, tr]);

  const filtered = useMemo(() => filterCommandItems(allItems, query).slice(0, 8), [allItems, query]);

  useEffect(() => {
    setSelectedIndex(0);
  }, [query]);

  const handleCopyConversion = async () => {
    if (!conversion) {
      return;
    }
    try {
      await navigator.clipboard?.writeText(conversion.copyValue);
    } catch {
      // Ignore restricted clipboard contexts.
    }
    setCopiedConversion(true);
    setTimeout(() => setCopiedConversion(false), 1200);
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      onClose();
      return;
    }
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      setSelectedIndex((prev) => (filtered.length > 0 ? (prev + 1) % filtered.length : 0));
      return;
    }
    if (e.key === 'ArrowUp') {
      e.preventDefault();
      setSelectedIndex((prev) =>
        filtered.length > 0 ? (prev - 1 + filtered.length) % filtered.length : 0,
      );
      return;
    }
    if (e.key === 'Enter') {
      e.preventDefault();
      const target = filtered[selectedIndex];
      if (target) {
        void target.run();
      } else if (conversion) {
        void handleCopyConversion();
      }
    }
  };

  const renderIcon = (kind: PaletteActionItem['icon']) => {
    switch (kind) {
      case 'note':
        return <FileText className="h-3.5 w-3.5 text-[#30D158]" />;
      case 'notebook':
        return <BookOpen className="h-3.5 w-3.5 text-[#64D2FF]" />;
      case 'agenda':
        return <CalendarClock className="h-3.5 w-3.5 text-[#0A84FF]" />;
      case 'lock':
        return <Lock className="h-3.5 w-3.5 text-[#FF9F0A]" />;
      case 'sleep':
        return <Power className="h-3.5 w-3.5 text-[#BF5AF2]" />;
      case 'dark':
        return <Moon className="h-3.5 w-3.5 text-amber-300" />;
      case 'snip':
        return <ScanText className="h-3.5 w-3.5 text-sky-300" />;
      case 'sound':
        return <Volume2 className="h-3.5 w-3.5 text-emerald-300" />;
      case 'briefing':
        return <CloudSun className="h-3.5 w-3.5 text-sky-300" />;
      default:
        return <Sparkles className="h-3.5 w-3.5 text-sky-400" />;
    }
  };

  return (
    <div data-testid="command-palette-panel" className="space-y-2.5">
      <div className="flex items-center justify-between gap-2">
        <div className="inline-flex items-center gap-1.5 text-[11px] font-semibold text-white/85">
          <Search className="h-3.5 w-3.5 text-[#64D2FF]" />
          <span>{tr('palette.title')}</span>
        </div>
        <button
          type="button"
          aria-label="Close command palette"
          onClick={onClose}
          className="rounded-full p-1 text-white/55 hover:text-white hover:bg-white/10"
        >
          <X className="h-3.5 w-3.5" />
        </button>
      </div>

      <div className="relative">
        <Search className="pointer-events-none absolute left-2.5 top-1/2 -translate-y-1/2 h-3.5 w-3.5 text-white/45" />
        <input
          ref={inputRef}
          type="text"
          aria-label={tr('palette.title')}
          placeholder={tr('palette.placeholder')}
          value={query}
          onFocus={() => setTyping(true)}
          onChange={(e) => setQuery(e.target.value)}
          onKeyDown={handleKeyDown}
          className="w-full rounded-xl bg-black/60 border border-white/15 pl-8 pr-3 py-1.5 text-[12px] text-white placeholder:text-white/40 focus:outline-none focus:border-[#0A84FF]"
        />
      </div>

      {conversion && (
        <div
          data-testid="palette-conversion-result"
          className="flex items-center justify-between gap-2 rounded-xl border border-sky-400/35 bg-sky-500/15 px-3 py-2"
        >
          <div className="flex items-center gap-2 min-w-0">
            <ArrowRightLeft className="h-3.5 w-3.5 text-[#64D2FF] shrink-0" />
            <div className="min-w-0">
              <div className="text-[10px] text-sky-200/75 uppercase tracking-wide">
                {tr('palette.conversion')} · {conversion.inputLabel}
              </div>
              <div className="text-[13px] font-semibold text-white truncate tabular-nums">
                {conversion.outputLabel}
              </div>
            </div>
          </div>
          <button
            type="button"
            onClick={() => void handleCopyConversion()}
            className="inline-flex items-center gap-1 rounded-lg bg-white/15 hover:bg-white/25 px-2 py-1 text-[10.5px] font-medium text-white shrink-0"
          >
            {copiedConversion ? (
              <>
                <Check className="h-3 w-3 text-[#30D158]" />
                <span>{tr('palette.copied')}</span>
              </>
            ) : (
              <>
                <Copy className="h-3 w-3" />
                <span>{tr('palette.copy')}</span>
              </>
            )}
          </button>
        </div>
      )}

      {feedback && (
        <div className="rounded-lg bg-emerald-500/15 border border-emerald-400/30 px-2.5 py-1 text-[11px] text-emerald-200">
          {feedback}
        </div>
      )}

      <div className="space-y-1 max-h-[195px] overflow-y-auto island-scroll pr-0.5">
        {filtered.length > 0 ? (
          filtered.map((item, idx) => {
            const active = idx === selectedIndex;
            return (
              <button
                key={item.id}
                type="button"
                onMouseEnter={() => setSelectedIndex(idx)}
                onClick={() => void item.run()}
                className={`w-full flex items-center justify-between gap-2 rounded-xl px-2.5 py-1.5 text-left transition-colors ${
                  active
                    ? 'bg-white/15 border border-white/20 text-white'
                    : 'bg-white/[0.03] border border-transparent text-white/85 hover:bg-white/[0.08]'
                }`}
              >
                <div className="flex items-center gap-2 min-w-0">
                  <span className="shrink-0">{renderIcon(item.icon)}</span>
                  <div className="min-w-0">
                    <div className="text-[11.5px] font-medium truncate">{item.title}</div>
                    {item.subtitle && (
                      <div className="text-[10px] text-white/50 truncate">{item.subtitle}</div>
                    )}
                  </div>
                </div>
                <span className="rounded-md bg-white/10 px-1.5 py-0.5 text-[9.5px] font-medium text-white/65 shrink-0">
                  {item.badge}
                </span>
              </button>
            );
          })
        ) : (
          <div className="py-4 text-center text-[11.5px] text-white/45">{tr('palette.empty')}</div>
        )}
      </div>
    </div>
  );
}
