import { useCallback, useEffect, useState, type CSSProperties } from 'react';
import {
  FileText,
  Languages,
  Layers,
  MessageSquare,
  Mic,
  Minus,
  Pin,
  PinOff,
  Settings,
  Sparkles,
  Square,
  Video,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import {
  DEFAULT_SETTINGS,
  type AiCitation,
  type AiMessageRecord,
  type AiProviderStatusSnapshot,
  type AiRoutingMode,
  type AiSessionSummary,
  type AiStudioBackdrop,
  type AiStudioView,
  type SettingsSnapshot,
} from '../bridge/types';
import { ChatResearchView } from './ChatResearchView';
import { DocumentStudioView } from './DocumentStudioView';
import { TranslatorStudioView } from './TranslatorStudioView';

export function AiStudioApp() {
  const [settings, setSettings] = useState<SettingsSnapshot>(() => ({ ...DEFAULT_SETTINGS }));
  const [aiStatus, setAiStatus] = useState<AiProviderStatusSnapshot | null>(null);
  const [activeView, setActiveView] = useState<AiStudioView>('chat');
  const [topmost, setTopmost] = useState(false);
  const [backdrop, setBackdrop] = useState<AiStudioBackdrop>('acrylic');
  const [opacityPercent, setOpacityPercent] = useState(78);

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
            setBackdrop(merged.aiStudioBackdrop);
            setOpacityPercent(merged.aiStudioOpacityPercent);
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

  const handleToggleTopmost = () => {
    const next = !topmost;
    setTopmost(next);
    void hostBridge.send('studio:windowControl', { action: 'setTopmost', enabled: next }).catch(() => {});
  };

  const handleToggleBackdrop = () => {
    const next: AiStudioBackdrop = backdrop === 'acrylic' ? 'mica' : 'acrylic';
    setBackdrop(next);
    void hostBridge.send('studio:windowControl', { action: 'setBackdrop', value: next }).catch(() => {});
  };

  const handleOpacityChange = (val: number) => {
    setOpacityPercent(val);
    void hostBridge
      .send('data:crud', {
        entity: 'settings',
        action: 'set',
        key: 'aiStudioOpacityPercent',
        value: val,
      })
      .catch(() => {});
  };

  const handleRoutingChange = (mode: AiRoutingMode) => {
    setSettings((prev) => ({ ...prev, aiRoutingMode: mode }));
    void hostBridge
      .send('data:crud', {
        entity: 'settings',
        action: 'set',
        key: 'aiRoutingMode',
        value: mode,
      })
      .catch(() => {});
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

    // Optimistic user bubble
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

  // Convert 55..100 slider into crisp obsidian glass alpha (0.36..0.92)
  const panelAlpha = Math.max(0.36, Math.min(0.92, (opacityPercent - 55) / 45 * 0.56 + 0.36));
  const surfaceAlpha = Math.max(0.28, panelAlpha - 0.14);

  const badgeOffline =
    aiStatus?.stateBadge === 'offlineFallback' ||
    aiStatus?.stateBadge === 'offlineLocal' ||
    aiStatus?.stateBadge === 'offlineUnavailable';

  return (
    <div
      data-testid="ai-studio-root"
      className="studio-shell h-screen w-screen flex flex-col select-none text-zinc-100 rounded-xl border border-white/15 overflow-hidden"
      style={
        {
          '--studio-panel-alpha': String(panelAlpha.toFixed(2)),
          '--studio-surface-alpha': String(surfaceAlpha.toFixed(2)),
        } as CSSProperties
      }
    >
      {/* Frameless Glassmorphism Title Bar */}
      <header
        onMouseDown={(e) => {
          if ((e.target as HTMLElement).closest('button, input, select')) {
            return;
          }
          if (e.button === 0) {
            void hostBridge.send('studio:windowControl', { action: 'dragMove' }).catch(() => {});
          }
        }}
        className="h-11 shrink-0 border-b border-white/10 px-3 flex items-center justify-between gap-2 bg-black/20"
      >
        <div className="flex items-center gap-2.5">
          <span className="inline-flex h-6 w-6 items-center justify-center rounded-lg bg-[#0A84FF]/25 border border-sky-400/40 text-sky-300">
            <Sparkles className="h-3.5 w-3.5" />
          </span>
          <span className="text-xs font-semibold tracking-tight text-white">
            MyPartner AI Studio
          </span>
          <span
            data-testid="studio-status-badge"
            className="inline-flex items-center gap-1.5 rounded-full border border-white/10 bg-white/[0.06] px-2.5 py-0.5 text-[10.5px] text-zinc-200"
          >
            <span
              className={`h-1.5 w-1.5 rounded-full ${badgeOffline ? 'bg-amber-400' : 'bg-emerald-400'}`}
            />
            <span>
              {aiStatus
                ? `${aiStatus.activeProvider === 'ollama' ? 'Ollama' : aiStatus.activeProvider === 'openaiCompat' ? 'OpenAI' : 'Gemini'} · ${aiStatus.activeModel}`
                : 'Gemini · Online'}
            </span>
          </span>
        </div>

        {/* Glass & Window Controls */}
        <div className="flex items-center gap-2">
          <select
            aria-label="AI routing mode"
            value={settings.aiRoutingMode}
            onChange={(e) => handleRoutingChange(e.target.value as AiRoutingMode)}
            className="rounded-lg border border-white/15 bg-zinc-900/90 px-2 py-1 text-[11px] text-zinc-200 focus:outline-none"
          >
            <option value="auto">Auto-Offline</option>
            <option value="cloudOnly">Cloud Only</option>
            <option value="offlineOnly">Offline Only</option>
          </select>

          <label className="hidden sm:inline-flex items-center gap-1.5 text-[10.5px] text-zinc-300">
            <span>Glass</span>
            <input
              type="range"
              aria-label="Glass opacity"
              min={55}
              max={100}
              value={opacityPercent}
              onChange={(e) => handleOpacityChange(Number(e.target.value))}
              className="w-16 accent-[#0A84FF]"
            />
          </label>

          <button
            type="button"
            onClick={handleToggleBackdrop}
            title="Switch Windows DWM Backdrop (Acrylic / Mica)"
            className="inline-flex items-center gap-1 rounded-lg border border-white/15 bg-white/[0.06] px-2 py-1 text-[10.5px] text-zinc-200 hover:bg-white/10"
          >
            <Layers className="h-3 w-3 text-sky-300" />
            <span>{backdrop === 'mica' ? 'Mica' : 'Acrylic'}</span>
          </button>

          <button
            type="button"
            aria-label={topmost ? 'Unpin always on top' : 'Pin always on top'}
            onClick={handleToggleTopmost}
            title="Pin Always on Top"
            className={`rounded-lg border p-1.5 transition-colors ${
              topmost
                ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                : 'border-white/10 bg-white/[0.06] text-zinc-300 hover:text-white'
            }`}
          >
            {topmost ? <Pin className="h-3.5 w-3.5" /> : <PinOff className="h-3.5 w-3.5" />}
          </button>

          <button
            type="button"
            aria-label="Open Settings"
            onClick={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
            className="rounded-lg border border-white/10 bg-white/[0.06] p-1.5 text-zinc-300 hover:text-white"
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

      {/* Main Workspace Rail + Active View */}
      <div className="flex-1 min-h-0 flex p-3 gap-3">
        <nav
          aria-label="AI Studio workspace"
          className="studio-pane w-44 shrink-0 rounded-2xl p-2 flex flex-col justify-between"
        >
          <div className="space-y-1">
            {(
              [
                { id: 'chat', label: 'Chat & Research', Icon: MessageSquare },
                { id: 'translate', label: 'Translator Studio', Icon: Languages },
                { id: 'document', label: 'Document Studio', Icon: FileText },
              ] as const
            ).map(({ id, label, Icon }) => {
              const active = activeView === id;
              return (
                <button
                  key={id}
                  type="button"
                  onClick={() => setActiveView(id)}
                  className={`w-full flex items-center gap-2 rounded-xl px-2.5 py-2 text-left text-xs font-medium transition-colors ${
                    active
                      ? 'bg-white/15 text-white border border-white/15'
                      : 'text-zinc-300 hover:bg-white/[0.06] border border-transparent'
                  }`}
                >
                  <Icon className={`h-4 w-4 shrink-0 ${active ? 'text-sky-400' : 'text-zinc-400'}`} />
                  <span className="truncate">{label}</span>
                </button>
              );
            })}
          </div>

          {/* Modular Hooks reserved for Phase 2B / 2C */}
          <div className="space-y-1 pt-2 border-t border-white/10 text-[10.5px] text-zinc-500">
            <div className="px-2 py-1 flex items-center justify-between opacity-75">
              <span className="inline-flex items-center gap-1.5">
                <Mic className="h-3 w-3" />
                <span>Live Subtitles</span>
              </span>
              <span className="rounded bg-white/10 px-1 py-0.2 text-[9px]">2B</span>
            </div>
            <div className="px-2 py-1 flex items-center justify-between opacity-75">
              <span className="inline-flex items-center gap-1.5">
                <Video className="h-3 w-3" />
                <span>Video Transcribe</span>
              </span>
              <span className="rounded bg-white/10 px-1 py-0.2 text-[9px]">2C</span>
            </div>
          </div>
        </nav>

        <main className="flex-1 min-w-0 min-h-0">
          {activeView === 'chat' && (
            <ChatResearchView
              sessions={sessions}
              activeSessionId={activeSessionId}
              messages={messages}
              streamingText={streamingText}
              streamingRequestId={streamingRequestId}
              streamingWebDegraded={streamingWebDegraded}
              privacyMode={settings.privacyMode}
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
    </div>
  );
}
