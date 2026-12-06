import { useCallback, useEffect, useState, type CSSProperties } from 'react';
import {
  ChevronDown,
  Eye,
  EyeOff,
  FileText,
  Languages,
  MessageSquare,
  Minus,
  Pin,
  PinOff,
  Settings,
  SlidersHorizontal,
  Square,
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
  type AiStudioView,
  type SettingsSnapshot,
} from '../bridge/types';
import { AiCapabilitiesPopover } from './AiCapabilitiesPopover';
import { ChatResearchView } from './ChatResearchView';
import { DocumentStudioView } from './DocumentStudioView';
import { GlassAppearancePopover } from './GlassAppearancePopover';
import { TranslatorStudioView } from './TranslatorStudioView';

export function AiStudioApp() {
  const [settings, setSettings] = useState<SettingsSnapshot>(() => ({ ...DEFAULT_SETTINGS }));
  const [aiStatus, setAiStatus] = useState<AiProviderStatusSnapshot | null>(null);
  const [activeView, setActiveView] = useState<AiStudioView>('chat');
  const [topmost, setTopmost] = useState(false);

  const [capabilitiesOpen, setCapabilitiesOpen] = useState(false);
  const [glassPopoverOpen, setGlassPopoverOpen] = useState(false);
  const [savedPreStealth, setSavedPreStealth] = useState<{
    windowOpacity: number;
    textOpacity: number;
    backdrop: AiStudioBackdrop;
  } | null>(null);

  const [sessions, setSessions] = useState<AiSessionSummary[]>([]);
  const [activeSessionId, setActiveSessionId] = useState<string | null>(null);
  const [messages, setMessages] = useState<AiMessageRecord[]>([]);
  const [streamingRequestId, setStreamingRequestId] = useState<string | null>(null);
  const [streamingText, setStreamingText] = useState('');
  const [streamingWebDegraded, setStreamingWebDegraded] = useState(false);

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
        if (d.requestId !== streamingRequestId) {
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
          setStreamingRequestId(null);
          setStreamingText('');
          setStreamingWebDegraded(false);
          if (targetSessId) {
            void loadSessionDetail(targetSessId);
            void refreshSessions();
          }
        }
      }
    });

    void hostBridge.send('ai:getProviderStatus', {}).then((res) => {
      if (res.ok && res.data) {
        setAiStatus(res.data);
      }
    }).catch(() => {});

    return () => unsub();
  }, [loadSessionDetail, refreshSessions, streamingRequestId]);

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

  const handleApplyGlassPreset = (
    windowOpacity: number,
    textOpacity: number,
    nextBackdrop: AiStudioBackdrop,
    stealth: boolean,
  ) => {
    updateStudioSetting('aiStudioOpacityPercent', windowOpacity);
    updateStudioSetting('aiStudioTextOpacityPercent', textOpacity);
    updateStudioSetting('aiStudioStealthMode', stealth);
    handleBackdropChange(nextBackdrop);
  };

  const handleToggleStealth = () => {
    if (!settings.aiStudioStealthMode) {
      setSavedPreStealth({
        windowOpacity: settings.aiStudioOpacityPercent,
        textOpacity: settings.aiStudioTextOpacityPercent,
        backdrop: settings.aiStudioBackdrop,
      });
      handleApplyGlassPreset(8, 45, 'clear', true);
    } else {
      const restore = savedPreStealth ?? { windowOpacity: 24, textOpacity: 90, backdrop: 'acrylic' as AiStudioBackdrop };
      handleApplyGlassPreset(restore.windowOpacity, restore.textOpacity, restore.backdrop, false);
    }
  };

  const handleSendChatMessage = async (payload: {
    prompt: string;
    snipId?: string | null;
    webSearch: boolean;
  }) => {
    const reqId = `st-${Date.now()}`;
    setStreamingRequestId(reqId);
    setStreamingText('');
    setStreamingWebDegraded(false);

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
      if (!activeSessionId && res.ok && res.data?.sessionId) {
        setActiveSessionId(res.data.sessionId);
        void refreshSessions();
      }
    } catch {
      setStreamingRequestId(null);
    }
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

  const activeProvider =
    settings.aiRoutingMode === 'offlineOnly' ? 'ollama' : settings.aiActiveCloudProvider;
  const activeModel =
    activeProvider === 'ollama'
      ? settings.aiOllamaModel
      : activeProvider === 'openaiCompat'
        ? settings.aiOpenAiModel
        : settings.aiGeminiModel;

  const badgeOffline =
    aiStatus?.stateBadge === 'offlineFallback' ||
    aiStatus?.stateBadge === 'offlineLocal' ||
    aiStatus?.stateBadge === 'offlineUnavailable' ||
    settings.aiRoutingMode === 'offlineOnly';

  // Map 0..100% Window Opacity cleanly down to transparent 0.00 glass
  const bgAlpha = Math.max(0, Math.min(0.9, (settings.aiStudioOpacityPercent / 100) * 0.9));
  const paneAlpha = Math.max(0, Math.min(0.55, (settings.aiStudioOpacityPercent / 100) * 0.42));
  const borderAlpha = Math.max(0.06, Math.min(0.18, 0.06 + (settings.aiStudioOpacityPercent / 100) * 0.1));
  const textOpacity = Math.max(0.15, Math.min(1, settings.aiStudioTextOpacityPercent / 100));

  return (
    <div
      data-testid="ai-studio-root"
      className="studio-shell relative h-screen w-screen flex flex-col select-none text-zinc-100 rounded-xl border overflow-hidden"
      style={
        {
          '--studio-bg-alpha': bgAlpha.toFixed(2),
          '--studio-pane-alpha': paneAlpha.toFixed(2),
          '--studio-border-alpha': borderAlpha.toFixed(2),
          '--studio-text-opacity': textOpacity.toFixed(2),
        } as CSSProperties
      }
    >
      {/* Compact 40px Glass Header */}
      <header
        onMouseDown={(e) => {
          if ((e.target as HTMLElement).closest('button, input, select')) {
            return;
          }
          if (e.button === 0) {
            void hostBridge.send('studio:windowControl', { action: 'dragMove' }).catch(() => {});
          }
        }}
        className="studio-content-layer h-10 shrink-0 border-b border-white/[0.08] px-3 flex items-center justify-between gap-2"
      >
        {/* Left: Discreet Title + Model/Capability Trigger */}
        <div className="flex items-center gap-2 min-w-0">
          <span className="text-[11.5px] font-semibold tracking-tight text-white/90 truncate">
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
            className="inline-flex items-center gap-1.5 rounded-full border border-white/15 bg-white/[0.06] px-2.5 py-0.5 text-[10.5px] text-zinc-200 hover:bg-white/10 transition-colors max-w-[205px]"
          >
            <span
              className={`h-1.5 w-1.5 shrink-0 rounded-full ${badgeOffline ? 'bg-amber-400' : 'bg-emerald-400'}`}
            />
            <span className="truncate">
              {activeProvider === 'ollama' ? 'Ollama' : activeProvider === 'openaiCompat' ? 'OpenAI' : 'Gemini'} · {activeModel}
            </span>
            <ChevronDown className="h-3 w-3 shrink-0 text-zinc-400" />
          </button>
        </div>

        {/* Center: Clean 3-Mode Pill Switcher */}
        <nav
          aria-label="AI Studio views"
          className="inline-flex items-center gap-0.5 rounded-full border border-white/10 bg-white/[0.05] p-0.5"
        >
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
                onClick={() => setActiveView(id)}
                className={`inline-flex items-center gap-1 rounded-full px-2.5 py-1 text-[11px] font-medium transition-colors ${
                  active
                    ? 'bg-white/15 text-white'
                    : 'text-zinc-300 hover:text-white'
                }`}
              >
                <Icon className="h-3 w-3" />
                <span>{label}</span>
              </button>
            );
          })}
        </nav>

        {/* Right: Stealth, Glass & Opacity Popover, Pin, Settings, Min/Max/Close */}
        <div className="flex items-center gap-1">
          <button
            type="button"
            aria-label={settings.aiStudioStealthMode ? 'Disable stealth glass' : 'Enable stealth glass'}
            title="Toggle Stealth Mode (discreet low-opacity glass)"
            onClick={handleToggleStealth}
            className={`rounded-lg p-1.5 transition-colors ${
              settings.aiStudioStealthMode
                ? 'bg-amber-500/20 text-amber-200'
                : 'text-zinc-300 hover:bg-white/10 hover:text-white'
            }`}
          >
            {settings.aiStudioStealthMode ? <EyeOff className="h-3.5 w-3.5" /> : <Eye className="h-3.5 w-3.5" />}
          </button>

          <button
            type="button"
            data-testid="glass-opacity-trigger"
            aria-label="Glass & Opacity settings"
            aria-expanded={glassPopoverOpen}
            title="Glass material, window opacity & text opacity"
            onClick={() => {
              setGlassPopoverOpen((v) => !v);
              setCapabilitiesOpen(false);
            }}
            className={`rounded-lg p-1.5 transition-colors ${
              glassPopoverOpen
                ? 'bg-sky-500/20 text-sky-200'
                : 'text-zinc-300 hover:bg-white/10 hover:text-white'
            }`}
          >
            <SlidersHorizontal className="h-3.5 w-3.5" />
          </button>

          <button
            type="button"
            aria-label={topmost ? 'Unpin always on top' : 'Pin always on top'}
            onClick={handleToggleTopmost}
            title="Pin Always on Top"
            className={`rounded-lg p-1.5 transition-colors ${
              topmost
                ? 'bg-sky-500/20 text-sky-200'
                : 'text-zinc-300 hover:bg-white/10 hover:text-white'
            }`}
          >
            {topmost ? <Pin className="h-3.5 w-3.5" /> : <PinOff className="h-3.5 w-3.5" />}
          </button>

          <button
            type="button"
            aria-label="Open Settings"
            onClick={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
            className="rounded-lg p-1.5 text-zinc-300 hover:bg-white/10 hover:text-white"
          >
            <Settings className="h-3.5 w-3.5" />
          </button>

          <div className="flex items-center gap-0.5 pl-1 border-l border-white/10">
            <button
              type="button"
              aria-label="Minimize"
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'minimize' }).catch(() => {})}
              className="rounded-lg p-1.5 text-zinc-300 hover:bg-white/10 hover:text-white"
            >
              <Minus className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              aria-label="Maximize or Restore"
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'toggleMaximize' }).catch(() => {})}
              className="rounded-lg p-1.5 text-zinc-300 hover:bg-white/10 hover:text-white"
            >
              <Square className="h-3 w-3" />
            </button>
            <button
              type="button"
              aria-label="Close AI Studio"
              onClick={() => void hostBridge.send('studio:windowControl', { action: 'close' }).catch(() => {})}
              className="rounded-lg p-1.5 text-zinc-300 hover:bg-rose-500/25 hover:text-rose-200"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>
      </header>

      {/* Floating Popovers (Opaque readable popups) */}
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
          windowOpacityPercent={settings.aiStudioOpacityPercent}
          textOpacityPercent={settings.aiStudioTextOpacityPercent}
          backdrop={settings.aiStudioBackdrop}
          stealthMode={settings.aiStudioStealthMode}
          onWindowOpacityChange={(val) => updateStudioSetting('aiStudioOpacityPercent', val)}
          onTextOpacityChange={(val) => updateStudioSetting('aiStudioTextOpacityPercent', val)}
          onBackdropChange={handleBackdropChange}
          onApplyPreset={handleApplyGlassPreset}
          onClose={() => setGlassPopoverOpen(false)}
        />
      )}

      {/* Main Content Area (Respects independent Text Opacity) */}
      <main className="studio-content-layer flex-1 min-h-0 p-2.5">
        {activeView === 'chat' && (
          <ChatResearchView
            sessions={sessions}
            activeSessionId={activeSessionId}
            messages={messages}
            streamingText={streamingText}
            streamingRequestId={streamingRequestId}
            streamingWebDegraded={streamingWebDegraded}
            privacyMode={settings.privacyMode}
            stealthMode={settings.aiStudioStealthMode}
            aiStatus={aiStatus}
            onSelectSession={(id) => void loadSessionDetail(id)}
            onNewSession={() => {
              setActiveSessionId(null);
              setMessages([]);
            }}
            onDeleteSession={(id) => void handleDeleteSession(id)}
            onRenameSession={(id, t, p) => void handleRenameSession(id, t, p)}
            onSendMessage={(p) => void handleSendChatMessage(p)}
            onCancelStream={() => {
              if (streamingRequestId) {
                void hostBridge.send('ai:cancelRequest', { requestId: streamingRequestId }).catch(() => {});
                setStreamingRequestId(null);
              }
            }}
            onSendToDocument={handleSendToDocument}
          />
        )}

        {activeView === 'translate' && (
          <TranslatorStudioView
            defaultTargetLanguage={settings.aiDefaultTargetLanguage}
            defaultTone={settings.aiDefaultTone}
            initialText={translatePrefill}
            onSendToDocument={(t, c) => handleSendToDocument(t, c)}
          />
        )}

        {activeView === 'document' && (
          <DocumentStudioView
            initialTitle={docTitle}
            initialContent={docContent}
            initialCitations={docCitations}
          />
        )}
      </main>
    </div>
  );
}
