import { useCallback, useEffect, useRef, useState, type CSSProperties } from 'react';
import {
  Camera,
  ChevronDown,
  Eye,
  EyeOff,
  FileText,
  History,
  Languages,
  MessageSquare,
  Minus,
  Moon,
  Pin,
  PinOff,
  Plus,
  Settings,
  SlidersHorizontal,
  Sparkles,
  Square,
  Sun,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import {
  DEFAULT_SETTINGS,
  type AiCitation,
  type AiMessageRecord,
  type AiProviderStatusSnapshot,
  type AiSessionSummary,
  type AiStudioBackdrop,
  type AiStudioTheme,
  type AiStudioView,
  type SettingsSnapshot,
} from '../bridge/types';
import { AiCapabilitiesPopover } from './AiCapabilitiesPopover';
import { ChatResearchView } from './ChatResearchView';
import { DocumentStudioView } from './DocumentStudioView';
import { GlassAppearancePopover } from './GlassAppearancePopover';
import { TranslatorStudioView } from './TranslatorStudioView';

const TIER_SHORT_LABELS: Record<string, string> = {
  auto: 'Otomatis',
  everyday: 'Sehari-hari',
  deep: 'Analisis',
  complex: 'Kompleks',
  custom: 'Kustom',
};

export function AiStudioApp() {
  const [settings, setSettings] = useState<SettingsSnapshot>(() => ({ ...DEFAULT_SETTINGS }));
  const [aiStatus, setAiStatus] = useState<AiProviderStatusSnapshot | null>(null);
  const [activeView, setActiveView] = useState<AiStudioView>('chat');
  const [topmost, setTopmost] = useState(false);

  const [capabilitiesOpen, setCapabilitiesOpen] = useState(false);
  const [glassPopoverOpen, setGlassPopoverOpen] = useState(false);
  const [historyOpen, setHistoryOpen] = useState(false);
  const [quickPromptDraft, setQuickPromptDraft] = useState('');
  const [pendingChatSnipTrigger, setPendingChatSnipTrigger] = useState(0);

  const [savedPreStealth, setSavedPreStealth] = useState<{
    windowOpacity: number;
    textOpacity: number;
    backdrop: AiStudioBackdrop;
    theme: AiStudioTheme;
  } | null>(null);

  const [sessions, setSessions] = useState<AiSessionSummary[]>([]);
  const [activeSessionId, setActiveSessionId] = useState<string | null>(null);
  const [messages, setMessages] = useState<AiMessageRecord[]>([]);
  const [streamingRequestId, setStreamingRequestId] = useState<string | null>(null);
  const activeRequestIdRef = useRef<string | null>(null);
  const [streamingText, setStreamingText] = useState('');
  const [streamingWebDegraded, setStreamingWebDegraded] = useState(false);
  const [chatError, setChatError] = useState<{ code?: string | null; message: string } | null>(null);

  const [translatePrefill, setTranslatePrefill] = useState('');
  const [docTitle, setDocTitle] = useState('Study & Work Summary');
  const [docContent, setDocContent] = useState('');
  const [docCitations, setDocCitations] = useState<AiCitation[]>([]);

  const loadSessionDetail = useCallback(async (sessionId: string) => {
    try {
      const res = await hostBridge.send('ai:getSession', { sessionId });
      if (res.ok && res.data) {
        setActiveSessionId(res.data.session.id);
        setMessages(res.data.messages);
        if (res.data.session.mode === 'translate') {
          setActiveView('translate');
        } else if (res.data.session.mode === 'document') {
          setActiveView('document');
        } else {
          setActiveView('chat');
        }
      }
    } catch {
      // Ignore missing session cleanly.
    }
  }, []);

  const refreshSessions = useCallback(async () => {
    try {
      const res = await hostBridge.send('ai:listSessions', {});
      if (res.ok && Array.isArray(res.data)) {
        setSessions(res.data);
      }
    } catch {
      // Ignore standalone fallback.
    }
  }, []);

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
        if (p.aiStatus !== undefined) {
          setAiStatus(p.aiStatus ?? null);
        }
        if (Array.isArray(p.sessions)) {
          setSessions(p.sessions);
        }
        if (p.initialView) {
          setActiveView(p.initialView);
        }
        if (p.initialText) {
          setTranslatePrefill(p.initialText);
        }
        if (p.initialSessionId) {
          void loadSessionDetail(p.initialSessionId);
        }
      } else if (msg.type === 'studio:handoff') {
        const h = msg.payload;
        if (h.initialView) {
          setActiveView(h.initialView);
        }
        if (h.initialText) {
          setTranslatePrefill(h.initialText);
        }
        if (h.initialSessionId) {
          void refreshSessions();
          void loadSessionDetail(h.initialSessionId);
        }
      } else if (msg.type === 'ai:status') {
        setAiStatus(msg.payload);
      } else if (msg.type === 'island:command') {
        if (msg.payload.command === 'setPrivacyMode' && typeof msg.payload.enabled === 'boolean') {
          const enabled = msg.payload.enabled;
          setSettings((prev) => ({ ...prev, privacyMode: enabled }));
        }
      } else if (msg.type === 'ai:streamDelta') {
        const d = msg.payload;
        if (!activeRequestIdRef.current || d.requestId !== activeRequestIdRef.current) {
          return;
        }
        if (d.deltaText) {
          setStreamingText((prev) => prev + d.deltaText);
        }
        if (d.webSearchDegraded) {
          setStreamingWebDegraded(true);
        }
        if (d.done) {
          const targetSessId = d.sessionId;
          activeRequestIdRef.current = null;
          setStreamingRequestId(null);
          setStreamingText('');
          setStreamingWebDegraded(false);
          if ((d.errorCode || d.errorMessage) && d.errorCode !== 'cancelled') {
            setChatError({
              code: d.errorCode ?? 'ai_error',
              message: d.errorMessage || 'AI gagal memberikan respons.',
            });
          }
          if (targetSessId) {
            void loadSessionDetail(targetSessId);
            void refreshSessions();
          }
        }
      }
    });

    void hostBridge
      .send('ai:getProviderStatus', {})
      .then((res) => {
        if (res.ok && res.data) {
          setAiStatus(res.data);
        }
      })
      .catch(() => {});

    return () => unsub();
  }, [loadSessionDetail, refreshSessions]);

  const updateStudioSetting = useCallback(
    <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => {
      setSettings((prev) => ({ ...prev, [key]: value }));
      void hostBridge
        .send('data:crud', {
          entity: 'settings',
          action: 'set',
          key,
          value,
        })
        .catch(() => {});
    },
    [],
  );

  const handleToggleTopmost = () => {
    const next = !topmost;
    setTopmost(next);
    setSettings((prev) => ({ ...prev, aiStudioTopmost: next }));
    void hostBridge.send('studio:windowControl', { action: 'setTopmost', enabled: next }).catch(() => {});
  };

  const handleBackdropChange = (next: AiStudioBackdrop) => {
    setSettings((prev) => ({ ...prev, aiStudioBackdrop: next }));
    void hostBridge.send('studio:windowControl', { action: 'setBackdrop', value: next }).catch(() => {});
  };

  const handleThemeChange = (next: AiStudioTheme) => {
    setSettings((prev) => ({ ...prev, aiStudioTheme: next }));
    void hostBridge.send('studio:windowControl', { action: 'setTheme', value: next }).catch(() => {});
  };

  const handleApplyGlassPreset = (
    windowOpacity: number,
    textOpacity: number,
    nextBackdrop: AiStudioBackdrop,
    stealth: boolean,
    nextTheme?: AiStudioTheme,
  ) => {
    updateStudioSetting('aiStudioOpacityPercent', windowOpacity);
    updateStudioSetting('aiStudioTextOpacityPercent', textOpacity);
    updateStudioSetting('aiStudioStealthMode', stealth);
    handleBackdropChange(nextBackdrop);
    if (nextTheme && nextTheme !== settings.aiStudioTheme) {
      handleThemeChange(nextTheme);
    }
  };

  const handleToggleStealth = () => {
    if (!settings.aiStudioStealthMode) {
      setSavedPreStealth({
        windowOpacity: settings.aiStudioOpacityPercent,
        textOpacity: settings.aiStudioTextOpacityPercent,
        backdrop: settings.aiStudioBackdrop,
        theme: settings.aiStudioTheme,
      });
      handleApplyGlassPreset(8, 45, 'clear', true, settings.aiStudioTheme);
    } else {
      const restore = savedPreStealth ?? {
        windowOpacity: settings.aiStudioTheme === 'light' ? 34 : 24,
        textOpacity: 94,
        backdrop: 'clear' as AiStudioBackdrop,
        theme: settings.aiStudioTheme,
      };
      handleApplyGlassPreset(
        restore.windowOpacity,
        restore.textOpacity,
        restore.backdrop,
        false,
        restore.theme,
      );
    }
  };

  const handleSendChatMessage = async (payload: {
    prompt: string;
    snipId?: string | null;
    webSearch: boolean;
  }) => {
    const reqId = `st-${Date.now()}`;
    activeRequestIdRef.current = reqId;
    setStreamingRequestId(reqId);
    setStreamingText('');
    setStreamingWebDegraded(false);
    setChatError(null);

    setMessages((prev) => [
      ...prev,
      {
        id: `local-${reqId}`,
        sessionId: activeSessionId || 'temp',
        role: 'user',
        content: payload.prompt || '[Screen-Snip Attached]',
        citations: [],
        proposedActions: [],
        createdAt: new Date().toISOString(),
      },
    ]);

    try {
      const res = await hostBridge.send('ai:sendPrompt', {
        requestId: reqId,
        sessionId: activeSessionId,
        mode: 'chat',
        prompt: payload.prompt,
        snipId: payload.snipId ?? null,
        webSearch: payload.webSearch,
        callerWindow: 'aiStudio',
      });
      if (!res.ok) {
        activeRequestIdRef.current = null;
        setStreamingRequestId(null);
        setChatError({
          code: res.errorCode ?? 'request_failed',
          message: res.errorMessage || 'Gagal mengirim permintaan ke Host AI.',
        });
        return;
      }
      if (!activeSessionId && res.data?.sessionId) {
        setActiveSessionId(res.data.sessionId);
        void refreshSessions();
      }
    } catch (err) {
      activeRequestIdRef.current = null;
      setStreamingRequestId(null);
      setChatError({
        code: 'bridge_error',
        message: err instanceof Error ? err.message : 'Koneksi ke Host MyPartner gagal.',
      });
    }
  };

  const handleQuickAskSubmit = () => {
    const trimmed = quickPromptDraft.trim();
    if (!trimmed) {
      return;
    }

    setQuickPromptDraft('');
    setActiveView('chat');
    void handleSendChatMessage({ prompt: trimmed, webSearch: false });
  };

  const handleDeleteSession = async (sessionId: string) => {
    await hostBridge.send('ai:deleteSession', { sessionId }).catch(() => {});
    if (activeSessionId === sessionId) {
      setActiveSessionId(null);
      setMessages([]);
    }
    void refreshSessions();
  };

  const handleRenameSession = async (sessionId: string, title?: string, pinned?: boolean) => {
    await hostBridge.send('ai:renameSession', { sessionId, title, pinned }).catch(() => {});
    void refreshSessions();
  };

  const handleSendToDocument = (title: string, content: string, citations: AiCitation[] = []) => {
    setDocTitle(title);
    setDocContent(content);
    setDocCitations(citations);
    setActiveView('document');
  };

  const handleNewChatSession = () => {
    setActiveView('chat');
    setActiveSessionId(null);
    setMessages([]);
    setChatError(null);
  };

  const isLight = settings.aiStudioTheme === 'light';
  const activeProvider =
    settings.aiRoutingMode === 'offlineOnly' ? 'ollama' : settings.aiActiveCloudProvider;
  const activeTierObj = aiStatus?.tiers?.find((t) => t.tierId === settings.aiModelTier);
  const configuredModel =
    activeProvider === 'ollama'
      ? settings.aiOllamaModel
      : activeProvider === 'openaiCompat'
        ? settings.aiOpenAiModel
        : settings.aiGeminiModel;
  const activeModelDisplay =
    settings.aiModelTier === 'custom'
      ? configuredModel
      : activeTierObj?.modelId || aiStatus?.activeModel || configuredModel;
  const activeTierLabel = TIER_SHORT_LABELS[settings.aiModelTier] ?? 'Otomatis';

  const badgeOffline =
    aiStatus?.stateBadge === 'offlineFallback' ||
    aiStatus?.stateBadge === 'offlineLocal' ||
    aiStatus?.stateBadge === 'offlineUnavailable' ||
    settings.aiRoutingMode === 'offlineOnly';

  // Map 0..100% Window Opacity by texture mode: 'clear' preserves crystal-clear 0%, while 'bubble'/'acrylic'/'mica' provide richer frosted density.
  const opacityFactor = Math.max(0, Math.min(1, settings.aiStudioOpacityPercent / 100));
  const backdrop = settings.aiStudioBackdrop;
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
  const textOpacity = Math.max(0.15, Math.min(1, settings.aiStudioTextOpacityPercent / 100));

  return (
    <div
      data-testid="ai-studio-root"
      data-studio-theme={settings.aiStudioTheme}
      data-studio-backdrop={settings.aiStudioBackdrop}
      className="studio-shell relative h-screen w-screen flex flex-col gap-2.5 p-3 select-none overflow-hidden"
      style={
        {
          '--studio-outer-alpha': '0',
          '--studio-bg-alpha': bgAlpha.toFixed(2),
          '--studio-card-alpha': cardAlpha.toFixed(2),
          '--studio-border-alpha': borderAlpha.toFixed(2),
          '--studio-text-opacity': textOpacity.toFixed(2),
        } as CSSProperties
      }
    >
      {/* Floating Spatial Top Capsule Bar (matches Image 1 top pill) */}
      <header
        onMouseDown={(e) => {
          if ((e.target as HTMLElement).closest('button, input, select')) {
            return;
          }
          if (e.button === 0) {
            void hostBridge.send('studio:windowControl', { action: 'dragMove' }).catch(() => {});
          }
        }}
        className="studio-content-layer studio-pill h-12 shrink-0 rounded-full px-3 flex items-center justify-between gap-2.5"
      >
        {/* Left: Avatar Orb + Title + Tiered AI Selector Pill */}
        <div className="flex items-center gap-2 min-w-0">
          <div className="h-7 w-7 shrink-0 rounded-full bg-gradient-to-br from-sky-400 to-indigo-500 flex items-center justify-center text-white shadow-sm">
            <Sparkles className="h-3.5 w-3.5" />
          </div>
          <span
            className={`text-[12.5px] font-semibold tracking-tight truncate ${
              isLight ? 'text-zinc-900' : 'text-white'
            }`}
          >
            {settings.aiStudioStealthMode ? 'Workspace' : 'AI Studio'}
          </span>

          <button
            type="button"
            data-testid="model-capabilities-trigger"
            aria-expanded={capabilitiesOpen}
            onClick={() => {
              setCapabilitiesOpen((v) => !v);
              setGlassPopoverOpen(false);
            }}
            className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-[11px] font-medium transition-colors max-w-[235px] ${
              isLight
                ? 'border-black/10 bg-white/60 text-zinc-800 hover:bg-white/90'
                : 'border-white/15 bg-white/[0.08] text-zinc-100 hover:bg-white/[0.14]'
            }`}
          >
            <span
              className={`h-1.5 w-1.5 shrink-0 rounded-full ${badgeOffline ? 'bg-amber-400' : 'bg-emerald-500'}`}
            />
            <span className="truncate">
              {activeTierLabel} · {activeModelDisplay}
            </span>
            <ChevronDown className="h-3 w-3 shrink-0 opacity-65" />
          </button>
        </div>

        {/* Center: Floating Quick Ask Search Pill (inspired by Image 1 center orb bar) */}
        <div
          className={`hidden sm:flex items-center gap-2 flex-1 max-w-xs rounded-full border px-2.5 py-1 ${
            isLight
              ? 'border-black/10 bg-white/50 text-zinc-900'
              : 'border-white/12 bg-black/25 text-zinc-100'
          }`}
        >
          <span className="h-5 w-5 shrink-0 rounded-full bg-gradient-to-tr from-sky-400 via-cyan-300 to-indigo-400 flex items-center justify-center shadow-sm">
            <Sparkles className="h-2.5 w-2.5 text-white" />
          </span>
          <input
            type="text"
            aria-label="Quick ask AI"
            value={quickPromptDraft}
            onChange={(e) => setQuickPromptDraft(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                handleQuickAskSubmit();
              }
            }}
            placeholder="Tanyakan apa saja..."
            className={`w-full bg-transparent text-[11.5px] focus:outline-none ${
              isLight
                ? 'text-zinc-900 placeholder:text-zinc-500'
                : 'text-zinc-100 placeholder:text-zinc-400'
            }`}
          />
        </div>

        {/* Right: Light | Dark Segmented Pill + Stealth + Opacity + Min/Max/Close */}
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
              data-testid="studio-theme-light"
              aria-pressed={isLight}
              onClick={() => handleThemeChange('light')}
              className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10.5px] font-medium transition-colors ${
                isLight
                  ? 'studio-active-pill'
                  : 'text-zinc-300 hover:text-white'
              }`}
            >
              <Sun className="h-3 w-3" />
              <span>Light</span>
            </button>
            <button
              type="button"
              data-testid="studio-theme-dark"
              aria-pressed={!isLight}
              onClick={() => handleThemeChange('dark')}
              className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10.5px] font-medium transition-colors ${
                !isLight
                  ? 'studio-active-pill'
                  : 'text-zinc-600 hover:text-zinc-900'
              }`}
            >
              <Moon className="h-3 w-3" />
              <span>Dark</span>
            </button>
          </div>

          <button
            type="button"
            aria-label={settings.aiStudioStealthMode ? 'Disable stealth glass' : 'Enable stealth glass'}
            title="Toggle Stealth Mode (low-opacity discreet glass)"
            onClick={handleToggleStealth}
            className={`rounded-full p-1.5 transition-colors ${
              settings.aiStudioStealthMode
                ? 'bg-amber-500/25 text-amber-500'
                : isLight
                  ? 'text-zinc-700 hover:bg-black/10'
                  : 'text-zinc-300 hover:bg-white/10'
            }`}
          >
            {settings.aiStudioStealthMode ? <EyeOff className="h-3.5 w-3.5" /> : <Eye className="h-3.5 w-3.5" />}
          </button>

          <button
            type="button"
            data-testid="glass-opacity-trigger"
            aria-label="Glass & Opacity settings"
            aria-expanded={glassPopoverOpen}
            title="Window opacity, text opacity & glass material"
            onClick={() => {
              setGlassPopoverOpen((v) => !v);
              setCapabilitiesOpen(false);
            }}
            className={`rounded-full p-1.5 transition-colors ${
              glassPopoverOpen
                ? 'bg-sky-500/25 text-sky-500'
                : isLight
                  ? 'text-zinc-700 hover:bg-black/10'
                  : 'text-zinc-300 hover:bg-white/10'
            }`}
          >
            <SlidersHorizontal className="h-3.5 w-3.5" />
          </button>

          <div
            className={`flex items-center gap-0.5 pl-1 border-l ${
              isLight ? 'border-black/10' : 'border-white/12'
            }`}
          >
            <button
              type="button"
              aria-label="Minimize"
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'minimize' }).catch(() => {})}
              className={`rounded-full p-1.5 transition-colors ${
                isLight ? 'text-zinc-700 hover:bg-black/10' : 'text-zinc-300 hover:bg-white/10'
              }`}
            >
              <Minus className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              aria-label="Maximize or Restore"
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'toggleMaximize' }).catch(() => {})}
              className={`rounded-full p-1.5 transition-colors ${
                isLight ? 'text-zinc-700 hover:bg-black/10' : 'text-zinc-300 hover:bg-white/10'
              }`}
            >
              <Square className="h-3 w-3" />
            </button>
            <button
              type="button"
              aria-label="Close AI Studio"
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'close' }).catch(() => {})}
              className={`rounded-full p-1.5 transition-colors ${
                isLight
                  ? 'text-zinc-700 hover:bg-rose-500/20 hover:text-rose-700'
                  : 'text-zinc-300 hover:bg-rose-500/25 hover:text-rose-200'
              }`}
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>
      </header>

      {/* Floating Elevated Popovers (outside content-layer so always legible) */}
      {capabilitiesOpen && (
        <AiCapabilitiesPopover
          settings={settings}
          aiStatus={aiStatus}
          onUpdateSetting={updateStudioSetting}
          onClose={() => setCapabilitiesOpen(false)}
        />
      )}

      {glassPopoverOpen && (
        <GlassAppearancePopover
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
      <div className="studio-content-layer flex-1 min-h-0 flex gap-2.5 items-stretch">
        <aside
          aria-label="Workspace quick rail"
          className="studio-pill w-12 shrink-0 rounded-full py-2.5 flex flex-col items-center justify-between gap-2"
        >
          <div className="flex flex-col items-center gap-1.5">
            {(
              [
                { id: 'chat', label: 'Chat', Icon: MessageSquare },
                { id: 'translate', label: 'Translate', Icon: Languages },
                { id: 'document', label: 'Document', Icon: FileText },
              ] as const
            ).map(({ id, label, Icon }) => {
              const active = activeView === id;
              return (
                <button
                  key={id}
                  type="button"
                  title={label}
                  aria-label={`${label} rail tab`}
                  onClick={() => setActiveView(id)}
                  className={`h-8 w-8 rounded-full flex items-center justify-center transition-colors ${
                    active
                      ? 'studio-active-pill'
                      : isLight
                        ? 'text-zinc-700 hover:bg-black/10'
                        : 'text-zinc-300 hover:bg-white/10'
                  }`}
                >
                  <Icon className="h-4 w-4" />
                </button>
              );
            })}

            <button
              type="button"
              title="Toggle History Drawer"
              aria-label="Rail history drawer"
              onClick={() => {
                setActiveView('chat');
                setHistoryOpen((v) => !v);
              }}
              className={`h-8 w-8 rounded-full flex items-center justify-center transition-colors ${
                historyOpen && activeView === 'chat'
                  ? 'bg-sky-500/25 text-sky-600 dark:text-sky-300'
                  : isLight
                    ? 'text-zinc-700 hover:bg-black/10'
                    : 'text-zinc-300 hover:bg-white/10'
              }`}
            >
              <History className="h-4 w-4" />
            </button>

            <button
              type="button"
              title="Capture Screen-Snip Vision"
              aria-label="Rail screen snip"
              onClick={() => {
                setActiveView('chat');
                setPendingChatSnipTrigger((c) => c + 1);
              }}
              className={`h-8 w-8 rounded-full flex items-center justify-center transition-colors ${
                isLight ? 'text-zinc-700 hover:bg-black/10' : 'text-zinc-300 hover:bg-white/10'
              }`}
            >
              <Camera className="h-4 w-4" />
            </button>
          </div>

          <div className="flex flex-col items-center gap-1.5">
            <button
              type="button"
              aria-label={topmost ? 'Unpin always on top' : 'Pin always on top'}
              title="Pin Always on Top"
              onClick={handleToggleTopmost}
              className={`h-8 w-8 rounded-full flex items-center justify-center transition-colors ${
                topmost
                  ? 'bg-sky-500/25 text-sky-600'
                  : isLight
                    ? 'text-zinc-700 hover:bg-black/10'
                    : 'text-zinc-300 hover:bg-white/10'
              }`}
            >
              {topmost ? <Pin className="h-3.5 w-3.5" /> : <PinOff className="h-3.5 w-3.5" />}
            </button>

            <button
              type="button"
              aria-label="Open Settings"
              title="Settings"
              onClick={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
              className={`h-8 w-8 rounded-full flex items-center justify-center transition-colors ${
                isLight ? 'text-zinc-700 hover:bg-black/10' : 'text-zinc-300 hover:bg-white/10'
              }`}
            >
              <Settings className="h-3.5 w-3.5" />
            </button>
          </div>
        </aside>

        {/* Central Frosted Glass Canvas (28px VisionOS rounded glass container) */}
        <main className="studio-canvas flex-1 min-w-0 rounded-[28px] p-3 flex flex-col min-h-0 overflow-hidden">
          {activeView === 'chat' && (
            <ChatResearchView
              surfaceTheme={settings.aiStudioTheme}
              activeTier={settings.aiModelTier}
              activeModelDisplay={activeModelDisplay}
              activeProviderLabel={
                activeProvider === 'ollama'
                  ? 'Ollama Lokal'
                  : activeProvider === 'openaiCompat'
                    ? 'OpenAI-Compat'
                    : 'Google Gemini'
              }
              reasoningLabel={
                settings.aiThinkingLevel === 'high'
                  ? 'Tinggi'
                  : settings.aiThinkingLevel === 'medium'
                    ? 'Menengah'
                    : settings.aiThinkingLevel === 'off'
                      ? 'Off'
                      : 'Rendah'
              }
              sessions={sessions}
              activeSessionId={activeSessionId}
              messages={messages}
              streamingText={streamingText}
              streamingRequestId={streamingRequestId}
              streamingWebDegraded={streamingWebDegraded}
              chatError={chatError}
              privacyMode={settings.privacyMode}
              stealthMode={settings.aiStudioStealthMode}
              aiStatus={aiStatus}
              historyOpen={historyOpen}
              snipTriggerCount={pendingChatSnipTrigger}
              onSnipTriggerConsumed={() => setPendingChatSnipTrigger(0)}
              onToggleHistory={() => setHistoryOpen((v) => !v)}
              onOpenCapabilities={() => {
                setCapabilitiesOpen(true);
                setGlassPopoverOpen(false);
              }}
              onOpenGlass={() => {
                setGlassPopoverOpen(true);
                setCapabilitiesOpen(false);
              }}
              onSwitchView={(v) => setActiveView(v)}
              onSelectSession={(id) => void loadSessionDetail(id)}
              onNewSession={handleNewChatSession}
              onDeleteSession={(id) => void handleDeleteSession(id)}
              onRenameSession={(id, t, p) => void handleRenameSession(id, t, p)}
              onSendMessage={(p) => void handleSendChatMessage(p)}
              onDismissError={() => setChatError(null)}
              onOpenSettings={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
              onCancelStream={() => {
                if (streamingRequestId) {
                  void hostBridge.send('ai:cancelRequest', { requestId: streamingRequestId }).catch(() => {});
                  activeRequestIdRef.current = null;
                  setStreamingRequestId(null);
                }
              }}
              onSendToDocument={handleSendToDocument}
            />
          )}

          {activeView === 'translate' && (
            <TranslatorStudioView
              surfaceTheme={settings.aiStudioTheme}
              defaultTargetLanguage={settings.aiDefaultTargetLanguage}
              defaultTone={settings.aiDefaultTone}
              initialText={translatePrefill}
              onSendToDocument={(t, c) => handleSendToDocument(t, c)}
            />
          )}

          {activeView === 'document' && (
            <DocumentStudioView
              surfaceTheme={settings.aiStudioTheme}
              initialTitle={docTitle}
              initialContent={docContent}
              initialCitations={docCitations}
            />
          )}
        </main>
      </div>

      {/* Floating Bottom Segmented Pill Switcher + "+" Button (matching Image 1 bottom bar) */}
      <footer className="studio-content-layer shrink-0 flex items-center justify-center">
        <nav
          aria-label="AI Studio views"
          className="studio-pill inline-flex items-center gap-1 rounded-full p-1"
        >
          {(
            [
              { id: 'chat', label: 'Chat' },
              { id: 'translate', label: 'Translate' },
              { id: 'document', label: 'Document' },
            ] as const
          ).map(({ id, label }) => {
            const active = activeView === id;
            return (
              <button
                key={id}
                type="button"
                onClick={() => setActiveView(id)}
                className={`rounded-full px-4 py-1 text-[11.5px] font-medium transition-colors ${
                  active
                    ? 'studio-active-pill'
                    : isLight
                      ? 'text-zinc-700 hover:text-zinc-950'
                      : 'text-zinc-300 hover:text-white'
                }`}
              >
                {label}
              </button>
            );
          })}

          <button
            type="button"
            aria-label="New session"
            title="Start New Chat Session"
            onClick={handleNewChatSession}
            className={`ml-0.5 h-7 w-7 rounded-full flex items-center justify-center border transition-colors ${
              isLight
                ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white'
                : 'border-white/15 bg-white/10 text-zinc-100 hover:bg-white/20'
            }`}
          >
            <Plus className="h-3.5 w-3.5" />
          </button>
        </nav>
      </footer>
    </div>
  );
}
