import { useEffect, useRef, useState, type CSSProperties } from 'react';
import {
  BookOpen,
  CalendarDays,
  CloudSun,
  Eye,
  EyeOff,
  FileText,
  Languages,
  Minus,
  Moon,
  Pin,
  PinOff,
  Search,
  Settings,
  SlidersHorizontal,
  Square,
  Subtitles,
  Sun,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import {
  DEFAULT_SETTINGS,
  type AiCitation,
  type AiStudioBackdrop,
  type AiStudioTheme,
  type AiStudioView,
  type SettingsSnapshot,
  type WeatherSnapshot,
} from '../bridge/types';
import { AgendaWorkspaceView } from './AgendaWorkspaceView';
import { DocumentStudioView } from './DocumentStudioView';
import { GlassAppearancePopover } from './GlassAppearancePopover';
import { NotebooksWorkspaceView } from './NotebooksWorkspaceView';
import { LiveCaptionsWorkspaceView } from './LiveCaptionsWorkspaceView';
import { TranslatorStudioView } from './TranslatorStudioView';
import { WeatherConditionIcon, WeatherWorkspaceView } from './WeatherWorkspaceView';
import { wt } from '../i18n/workspaceTranslations';
import { useSmoothWheelScroll } from '../utils/smoothScroll';

type WorkspaceTabId = 'weather' | 'notebooks' | 'agenda' | 'translate' | 'captions' | 'document';

function normalizeWorkspaceView(view?: string | null): WorkspaceTabId {
  switch (view) {
    case 'weather':
    case 'notebooks':
    case 'agenda':
    case 'translate':
    case 'captions':
    case 'document':
      return view;
    case 'chat':
      return 'notebooks';
    default:
      return 'weather';
  }
}

export function AiStudioApp() {
  useSmoothWheelScroll('.studio-scroll');
  const [settings, setSettings] = useState<SettingsSnapshot>(() => ({ ...DEFAULT_SETTINGS }));
  const [weather, setWeather] = useState<WeatherSnapshot | null>(null);
  const [activeView, setActiveView] = useState<WorkspaceTabId>('weather');
  const [topmost, setTopmost] = useState(false);

  const [glassPopoverOpen, setGlassPopoverOpen] = useState(false);
  const [quickSearchDraft, setQuickSearchDraft] = useState('');
  const [notebookSearchFilter, setNotebookSearchFilter] = useState('');
  const searchInputRef = useRef<HTMLInputElement | null>(null);

  const [savedPreStealth, setSavedPreStealth] = useState<{
    windowOpacity: number;
    textOpacity: number;
    backdrop: AiStudioBackdrop;
    theme: AiStudioTheme;
  } | null>(null);

  const [translatePrefill, setTranslatePrefill] = useState('');
  const [docTitle, setDocTitle] = useState('');
  const [docContent, setDocContent] = useState('');
  const [docCitations, setDocCitations] = useState<AiCitation[]>([]);

  useEffect(() => {
    document.documentElement.lang = settings.language || 'en';
  }, [settings.language]);

  useEffect(() => {
    const tabOrder: WorkspaceTabId[] = ['weather', 'notebooks', 'agenda', 'translate', 'captions', 'document'];
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && glassPopoverOpen) {
        setGlassPopoverOpen(false);
        return;
      }
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey) {
        if (e.key.toLowerCase() === 'k') {
          e.preventDefault();
          searchInputRef.current?.focus();
          return;
        }
        const digit = Number.parseInt(e.key, 10);
        if (digit >= 1 && digit <= 6) {
          const target = tabOrder[digit - 1];
          if (target) {
            e.preventDefault();
            setActiveView(target);
          }
        }
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [glassPopoverOpen]);

  useEffect(() => {
    const unsub = hostBridge.subscribe((msg) => {
      if (msg.type === 'app:bootstrap') {
        const p = msg.payload;
        if (p.settings) {
          setSettings((prev) => {
            const merged = { ...prev, ...p.settings };
            setTopmost(merged.aiStudioTopmost);
            return merged;
          });
        }
        if (p.weather !== undefined) {
          setWeather(p.weather ?? null);
        }
        if (p.initialView) {
          setActiveView(normalizeWorkspaceView(p.initialView));
        }
        if (p.initialText) {
          setTranslatePrefill(p.initialText);
        }
      } else if (msg.type === 'weather:state') {
        setWeather(msg.payload);
      } else if (msg.type === 'studio:handoff') {
        const p = msg.payload;
        if (p.initialView) {
          setActiveView(normalizeWorkspaceView(p.initialView));
        }
        if (p.initialText) {
          setTranslatePrefill(p.initialText);
        }
      }
    });

    void hostBridge.send('weather:get', {}).then((res) => {
      if (res.ok && res.data) {
        setWeather(res.data);
      }
    }).catch(() => {});

    return () => unsub();
  }, []);

  const updateStudioSetting = <K extends keyof SettingsSnapshot>(
    key: K,
    value: SettingsSnapshot[K],
  ) => {
    setSettings((prev) => ({ ...prev, [key]: value }));
    void hostBridge
      .send('data:crud', {
        entity: 'settings',
        action: 'set',
        key,
        value,
      })
      .catch(() => {});
  };

  const handleThemeChange = (theme: AiStudioTheme) => {
    updateStudioSetting('aiStudioTheme', theme);
    void hostBridge.send('studio:windowControl', { action: 'setTheme', value: theme }).catch(() => {});
  };

  const handleBackdropChange = (backdrop: AiStudioBackdrop) => {
    updateStudioSetting('aiStudioBackdrop', backdrop);
    void hostBridge.send('studio:windowControl', { action: 'setBackdrop', value: backdrop }).catch(() => {});
  };

  const handleToggleStealthMode = () => {
    if (!settings.aiStudioStealthMode) {
      setSavedPreStealth({
        windowOpacity: settings.aiStudioOpacityPercent,
        textOpacity: settings.aiStudioTextOpacityPercent,
        backdrop: settings.aiStudioBackdrop,
        theme: settings.aiStudioTheme,
      });
      updateStudioSetting('aiStudioStealthMode', true);
      updateStudioSetting('aiStudioOpacityPercent', 12);
      updateStudioSetting('aiStudioTextOpacityPercent', 65);
      handleBackdropChange('clear');
    } else {
      updateStudioSetting('aiStudioStealthMode', false);
      if (savedPreStealth) {
        updateStudioSetting('aiStudioOpacityPercent', savedPreStealth.windowOpacity);
        updateStudioSetting('aiStudioTextOpacityPercent', savedPreStealth.textOpacity);
        handleBackdropChange(savedPreStealth.backdrop);
        handleThemeChange(savedPreStealth.theme);
      } else {
        updateStudioSetting('aiStudioOpacityPercent', 24);
        updateStudioSetting('aiStudioTextOpacityPercent', 90);
      }
    }
  };

  const handleApplyGlassPreset = (
    windowOpacity: number,
    textOpacity: number,
    nextBackdrop: AiStudioBackdrop,
    stealth: boolean,
    nextTheme?: AiStudioTheme,
  ) => {
    updateStudioSetting('aiStudioStealthMode', stealth);
    updateStudioSetting('aiStudioOpacityPercent', windowOpacity);
    updateStudioSetting('aiStudioTextOpacityPercent', textOpacity);
    handleBackdropChange(nextBackdrop);
    if (nextTheme) {
      handleThemeChange(nextTheme);
    }
  };

  const handleToggleTopmost = () => {
    const next = !topmost;
    setTopmost(next);
    updateStudioSetting('aiStudioTopmost', next);
    void hostBridge
      .send('studio:windowControl', { action: 'setTopmost', enabled: next })
      .catch(() => {});
  };

  const handleQuickBarSubmit = () => {
    const trimmed = quickSearchDraft.trim();
    if (!trimmed) {
      return;
    }
    setNotebookSearchFilter(trimmed);
    setActiveView('notebooks');
  };

  const handleSendToDocument = (title: string, content: string, citations: AiCitation[] = []) => {
    setDocTitle(title);
    setDocContent(content);
    setDocCitations(citations);
    setActiveView('document');
  };

  const isLight = settings.aiStudioTheme === 'light';
  const tempDisplay = weather
    ? `${Math.round(settings.weatherUnit === 'F' ? weather.temperatureC * 1.8 + 32 : weather.temperatureC)}°${settings.weatherUnit}`
    : '--°';

  const effectiveOpacityPercent = settings.aiStudioStealthMode
    ? Math.min(settings.aiStudioOpacityPercent, 14)
    : settings.aiStudioOpacityPercent;
  const effectiveTextOpacityPercent = settings.aiStudioStealthMode
    ? Math.min(settings.aiStudioTextOpacityPercent, 68)
    : settings.aiStudioTextOpacityPercent;
  const opacityFactor = Math.max(0, Math.min(1, effectiveOpacityPercent / 100));
  const backdrop = settings.aiStudioStealthMode ? 'clear' : settings.aiStudioBackdrop;
  const bgAlpha =
    backdrop === 'bubble'
      ? Math.max(0.42, Math.min(0.94, 0.42 + opacityFactor * 0.52))
      : backdrop === 'acrylic' || backdrop === 'mica'
        ? Math.max(0.34, Math.min(0.94, 0.34 + opacityFactor * 0.6))
        : Math.max(0, Math.min(0.92, opacityFactor * (isLight ? 0.92 : 0.88)));
  const cardAlpha =
    backdrop === 'bubble'
      ? Math.max(0.36, Math.min(0.88, 0.36 + opacityFactor * 0.52))
      : backdrop === 'acrylic' || backdrop === 'mica'
        ? Math.max(0.28, Math.min(0.86, 0.28 + opacityFactor * 0.58))
        : Math.max(0, Math.min(0.84, opacityFactor * (isLight ? 0.84 : 0.62)));
  const borderAlpha = isLight
    ? Math.max(0.14, Math.min(0.58, 0.16 + opacityFactor * 0.36))
    : Math.max(0.08, Math.min(0.24, 0.08 + opacityFactor * 0.14));
  const textOpacity = Math.max(0.15, Math.min(1, effectiveTextOpacityPercent / 100));
  const chromeAlpha = settings.aiStudioStealthMode
    ? Math.max(isLight ? 0.62 : 0.60, bgAlpha)
    : Math.max(isLight ? 0.80 : 0.74, bgAlpha);
  const chromeOpacity = settings.aiStudioStealthMode
    ? Math.max(0.88, textOpacity)
    : Math.max(0.94, textOpacity);
  const isLowAlpha = bgAlpha < 0.38;

  const navItems: ReadonlyArray<{
    id: WorkspaceTabId;
    label: string;
    Icon: typeof CloudSun;
  }> = [
    { id: 'weather', label: wt(settings.language, 'ws.tab.weather'), Icon: CloudSun },
    { id: 'notebooks', label: wt(settings.language, 'ws.tab.notebooks'), Icon: BookOpen },
    { id: 'agenda', label: wt(settings.language, 'ws.tab.agenda'), Icon: CalendarDays },
    { id: 'translate', label: wt(settings.language, 'ws.tab.translate'), Icon: Languages },
    { id: 'captions', label: wt(settings.language, 'ws.tab.captions'), Icon: Subtitles },
    { id: 'document', label: wt(settings.language, 'ws.tab.documents'), Icon: FileText },
  ];

  return (
    <div
      data-testid="ai-studio-root"
      data-studio-theme={settings.aiStudioTheme}
      data-studio-backdrop={settings.aiStudioBackdrop}
      data-studio-low-alpha={isLowAlpha ? 'true' : 'false'}
      className="studio-shell relative h-screen w-screen flex flex-col gap-3 p-3.5 select-none overflow-hidden"
      style={
        {
          '--studio-outer-alpha': '0',
          '--studio-bg-alpha': bgAlpha.toFixed(2),
          '--studio-chrome-alpha': chromeAlpha.toFixed(2),
          '--studio-chrome-opacity': chromeOpacity.toFixed(2),
          '--studio-card-alpha': cardAlpha.toFixed(2),
          '--studio-border-alpha': borderAlpha.toFixed(2),
          '--studio-text-opacity': textOpacity.toFixed(2),
        } as CSSProperties
      }
    >
      {/* Floating Spatial Top Capsule Bar */}
      <header
        onMouseDown={(e) => {
          if (e.button === 0 && !(e.target as HTMLElement).closest('button, input')) {
            void hostBridge.send('studio:windowControl', { action: 'dragMove' }).catch(() => {});
          }
        }}
        className="studio-chrome-layer studio-pill h-[52px] shrink-0 rounded-full px-3.5 flex items-center justify-between gap-3"
      >
        {/* Brand + Live Weather Summary Chip */}
        <div className="flex items-center gap-2.5 min-w-0">
          <div className="h-7 w-7 shrink-0 rounded-full bg-gradient-to-br from-sky-400 via-blue-500 to-indigo-500 ring-1 ring-white/25 flex items-center justify-center text-white shadow-sm">
            <BookOpen className="h-3.5 w-3.5" />
          </div>
          <span
            className={`text-[13px] font-semibold tracking-tight truncate ${
              isLight ? 'text-zinc-900' : 'text-zinc-50'
            }`}
          >
            MP Workspace
          </span>

          <button
            type="button"
            data-testid="weather-header-pill"
            onClick={() => setActiveView('weather')}
            className={`cursor-pointer inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-[11px] font-medium transition-all duration-150 active:scale-[0.98] max-w-[235px] ${
              isLight
                ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white shadow-sm'
                : 'border-white/15 bg-white/[0.07] text-zinc-100 hover:bg-white/[0.12]'
            }`}
          >
            <WeatherConditionIcon
              kind={weather?.conditionKind ?? 'partlyCloudy'}
              isDay={weather?.isDay ?? true}
              className="h-3.5 w-3.5 shrink-0"
            />
            <span className="truncate tabular-nums">
              {tempDisplay} · {weather ? `${weather.location.city}` : wt(settings.language, 'ws.weather.liveChip')}
            </span>
          </button>
        </div>

        {/* Center Notebook / Quick Search Bar */}
        <div
          className={`hidden sm:flex items-center gap-2 flex-1 max-w-xs rounded-full border px-3 py-1 transition-colors ${
            isLight
              ? 'border-black/10 bg-white/60 text-zinc-900 focus-within:bg-white/85 focus-within:border-sky-500/45'
              : 'border-white/15 bg-white/[0.06] text-zinc-100 focus-within:bg-white/[0.1] focus-within:border-sky-400/50'
          }`}
        >
          <Search className="h-3.5 w-3.5 shrink-0 opacity-60" />
          <input
            ref={searchInputRef}
            type="text"
            aria-label={wt(settings.language, 'ws.searchAria')}
            value={quickSearchDraft}
            onChange={(e) => {
              setQuickSearchDraft(e.target.value);
              setNotebookSearchFilter(e.target.value);
            }}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                handleQuickBarSubmit();
              }
            }}
            placeholder={wt(settings.language, 'ws.searchPlaceholder')}
            className={`w-full bg-transparent text-[11.5px] focus:outline-none ${
              isLight ? 'text-zinc-900 placeholder:text-zinc-500' : 'text-zinc-100 placeholder:text-zinc-400'
            }`}
          />
          <kbd
            className={`hidden lg:inline-flex shrink-0 rounded px-1.5 py-0.5 text-[9.5px] font-medium ${
              isLight ? 'bg-black/[0.06] text-zinc-500' : 'bg-white/10 text-zinc-400'
            }`}
          >
            Ctrl+K
          </kbd>
        </div>

        {/* Right Polarity, Stealth, Glass & Window Controls */}
        <div className="flex items-center gap-1.5">
          <div
            role="group"
            aria-label="Glass surface theme"
            className={`inline-flex items-center rounded-full border p-0.5 ${
              isLight ? 'border-black/10 bg-black/[0.06]' : 'border-white/15 bg-white/[0.06]'
            }`}
          >
            <button
              type="button"
              aria-label="Light glass"
              aria-pressed={isLight}
              onClick={() => handleThemeChange('light')}
              className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10.5px] font-medium transition-colors ${
                isLight
                  ? 'studio-active-pill'
                  : 'text-zinc-100 hover:text-white'
              }`}
            >
              <Sun className="h-3 w-3" />
              <span>{wt(settings.language, 'ws.theme.light')}</span>
            </button>
            <button
              type="button"
              aria-label="Dark glass"
              aria-pressed={!isLight}
              onClick={() => handleThemeChange('dark')}
              className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10.5px] font-medium transition-colors ${
                !isLight
                  ? 'studio-active-pill'
                  : 'text-zinc-900 hover:text-black'
              }`}
            >
              <Moon className="h-3 w-3" />
              <span>{wt(settings.language, 'ws.theme.dark')}</span>
            </button>
          </div>

          <button
            type="button"
            data-testid="stealth-mode-toggle"
            aria-label="Toggle stealth opacity mode"
            aria-pressed={settings.aiStudioStealthMode}
            title={wt(settings.language, 'ws.stealthTooltip')}
            onClick={handleToggleStealthMode}
            className={`cursor-pointer rounded-full p-1.5 transition-colors ${
              settings.aiStudioStealthMode
                ? isLight
                  ? 'bg-sky-500/20 text-sky-700'
                  : 'bg-sky-500/25 text-sky-300'
                : isLight
                  ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12]'
                  : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16]'
            }`}
          >
            {settings.aiStudioStealthMode ? <EyeOff className="h-3.5 w-3.5" /> : <Eye className="h-3.5 w-3.5" />}
          </button>

          <button
            type="button"
            data-testid="glass-opacity-trigger"
            aria-label="Glass & Opacity settings"
            aria-expanded={glassPopoverOpen}
            title={wt(settings.language, 'ws.glassTooltip')}
            onClick={() => setGlassPopoverOpen((v) => !v)}
            className={`cursor-pointer rounded-full p-1.5 transition-colors ${
              glassPopoverOpen
                ? isLight
                  ? 'bg-sky-500/20 text-sky-700'
                  : 'bg-sky-500/25 text-sky-300'
                : isLight
                  ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12]'
                  : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16]'
            }`}
          >
            <SlidersHorizontal className="h-3.5 w-3.5" />
          </button>

          <div
            className={`flex items-center gap-0.5 pl-1 border-l ${
              isLight ? 'border-black/20' : 'border-white/20'
            }`}
          >
            <button
              type="button"
              aria-label={wt(settings.language, 'ws.minimize')}
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'minimize' }).catch(() => {})}
              className={`cursor-pointer rounded-full p-1.5 transition-colors ${
                isLight
                  ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12]'
                  : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16]'
              }`}
            >
              <Minus className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              aria-label={wt(settings.language, 'ws.maximize')}
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'toggleMaximize' }).catch(() => {})}
              className={`cursor-pointer rounded-full p-1.5 transition-colors ${
                isLight
                  ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12]'
                  : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16]'
              }`}
            >
              <Square className="h-3 w-3" />
            </button>
            <button
              type="button"
              aria-label={wt(settings.language, 'ws.close')}
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'close' }).catch(() => {})}
              className={`cursor-pointer rounded-full p-1.5 transition-colors ${
                isLight
                  ? 'text-zinc-900 bg-black/[0.045] hover:bg-rose-500/20 hover:text-rose-700'
                  : 'text-zinc-100 bg-white/[0.06] hover:bg-rose-500/25 hover:text-rose-200'
              }`}
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>
      </header>

      {/* Floating Glass & Opacity Popover */}
      {glassPopoverOpen && (
        <GlassAppearancePopover
          language={settings.language}
          theme={settings.aiStudioTheme}
          windowOpacityPercent={settings.aiStudioOpacityPercent}
          textOpacityPercent={settings.aiStudioTextOpacityPercent}
          backdrop={settings.aiStudioBackdrop}
          stealthMode={settings.aiStudioStealthMode}
          onThemeChange={handleThemeChange}
          onWindowOpacityChange={(val) => updateStudioSetting('aiStudioOpacityPercent', val)}
          onTextOpacityChange={(val) => updateStudioSetting('aiStudioTextOpacityPercent', val)}
          onBackdropChange={handleBackdropChange}
          onApplyPreset={handleApplyGlassPreset}
          onClose={() => setGlassPopoverOpen(false)}
        />
      )}

      {/* Spatial Middle Row: Floating Left Vertical Capsule Rail + Central Frosted Canvas */}
      <div className="flex-1 min-h-0 flex gap-3 items-stretch">
        <aside
          aria-label="Workspace quick rail"
          className="studio-chrome-layer studio-pill w-12 shrink-0 rounded-full py-2.5 flex flex-col items-center justify-between gap-2"
        >
          <div className="flex flex-col items-center gap-1.5">
            {navItems.map(({ id, label, Icon }, idx) => {
              const active = activeView === id;
              return (
                <button
                  key={id}
                  type="button"
                  title={`${label} (Ctrl+${idx + 1})`}
                  aria-label={`${label} rail tab`}
                  aria-current={active ? 'page' : undefined}
                  onClick={() => setActiveView(id)}
                  className={`cursor-pointer h-8 w-8 rounded-full flex items-center justify-center transition-all duration-150 active:scale-95 ${
                    active
                      ? 'studio-active-pill'
                      : isLight
                        ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12] hover:text-black'
                        : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16] hover:text-white'
                  }`}
                >
                  <Icon className="h-4 w-4" />
                </button>
              );
            })}
          </div>

          <div className="flex flex-col items-center gap-1.5">
            <button
              type="button"
              aria-label={topmost ? wt(settings.language, 'ws.unpinAria') : wt(settings.language, 'ws.pinAria')}
              title={wt(settings.language, 'ws.pinTooltip')}
              onClick={handleToggleTopmost}
              className={`cursor-pointer h-8 w-8 rounded-full flex items-center justify-center transition-all duration-150 active:scale-95 ${
                topmost
                  ? isLight
                    ? 'bg-sky-500/20 text-sky-700'
                    : 'bg-sky-500/25 text-sky-300'
                  : isLight
                    ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12]'
                    : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16]'
              }`}
            >
              {topmost ? <Pin className="h-3.5 w-3.5" /> : <PinOff className="h-3.5 w-3.5" />}
            </button>

            <button
              type="button"
              aria-label={wt(settings.language, 'ws.settingsTitle')}
              title={wt(settings.language, 'ws.settingsTitle')}
              onClick={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
              className={`cursor-pointer h-8 w-8 rounded-full flex items-center justify-center transition-all duration-150 active:scale-95 ${
                isLight
                  ? 'text-zinc-900 bg-black/[0.045] hover:bg-black/[0.12]'
                  : 'text-zinc-100 bg-white/[0.06] hover:bg-white/[0.16]'
              }`}
            >
              <Settings className="h-3.5 w-3.5" />
            </button>
          </div>
        </aside>

        {/* Central Frosted Glass Canvas */}
        <main className="studio-content-layer studio-canvas flex-1 min-w-0 rounded-[28px] p-3.5 flex flex-col min-h-0 overflow-hidden">
          <div key={activeView} className="studio-view-enter h-full min-h-0 flex flex-col">
            {activeView === 'weather' && (
              <WeatherWorkspaceView
                language={settings.language}
                surfaceTheme={settings.aiStudioTheme}
                weather={weather}
                weatherUnit={settings.weatherUnit}
                onWeatherChange={setWeather}
                onChangeUnit={(u) => updateStudioSetting('weatherUnit', u)}
              />
            )}

            {activeView === 'notebooks' && (
              <NotebooksWorkspaceView
                language={settings.language}
                surfaceTheme={settings.aiStudioTheme}
                externalSearchQuery={notebookSearchFilter}
                onSendToDocument={(t, c) => handleSendToDocument(t, c)}
              />
            )}

            {activeView === 'agenda' && (
              <AgendaWorkspaceView
                language={settings.language}
                surfaceTheme={settings.aiStudioTheme}
              />
            )}

            {activeView === 'translate' && (
              <TranslatorStudioView
                language={settings.language}
                surfaceTheme={settings.aiStudioTheme}
                defaultTargetLanguage={settings.aiDefaultTargetLanguage}
                defaultTone={settings.aiDefaultTone}
                initialText={translatePrefill}
                onSendToDocument={(t, c) => handleSendToDocument(t, c)}
              />
            )}

            {activeView === 'captions' && (
              <LiveCaptionsWorkspaceView
                language={settings.language}
                surfaceTheme={settings.aiStudioTheme}
                onSendToDocument={(t, c) => handleSendToDocument(t, c)}
              />
            )}

            {activeView === 'document' && (
              <DocumentStudioView
                language={settings.language}
                surfaceTheme={settings.aiStudioTheme}
                initialTitle={docTitle || wt(settings.language, 'ws.doc.defaultTitle')}
                initialContent={docContent}
                initialCitations={docCitations}
              />
            )}
          </div>
        </main>
      </div>

      {/* Floating Bottom Segmented Pill Switcher */}
      <footer className="studio-chrome-layer shrink-0 flex items-center justify-center">
        <nav
          aria-label="MP Workspace views"
          className="studio-pill inline-flex items-center gap-1 rounded-full p-1"
        >
          {navItems.map(({ id, label, Icon }) => {
            const active = activeView === id;
            return (
              <button
                key={id}
                type="button"
                aria-current={active ? 'page' : undefined}
                onClick={() => setActiveView(id as Exclude<AiStudioView, 'chat'>)}
                className={`cursor-pointer inline-flex items-center gap-1.5 rounded-full px-3.5 py-1.5 text-[11.5px] font-medium transition-all duration-150 active:scale-[0.97] ${
                  active
                    ? 'studio-active-pill'
                    : isLight
                      ? 'text-zinc-900 hover:bg-black/[0.08] hover:text-black'
                      : 'text-zinc-100 hover:bg-white/[0.12] hover:text-white'
                }`}
              >
                <Icon className="h-3.5 w-3.5 shrink-0" />
                <span>{label}</span>
              </button>
            );
          })}
        </nav>
      </footer>
    </div>
  );
}
