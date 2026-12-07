import { useEffect, useRef, useState } from 'react';
import {
  AlertTriangle,
  Camera,
  Check,
  Edit2,
  ExternalLink,
  FileOutput,
  FileText,
  Globe,
  History,
  Languages,
  MessageSquarePlus,
  Pin,
  PinOff,
  Send,
  Settings,
  SlidersHorizontal,
  Sparkles,
  Square,
  Trash2,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiMessageRecord,
  AiModelTier,
  AiProviderStatusSnapshot,
  AiSessionSummary,
  AiSnipCaptureResult,
  AiStudioTheme,
  AiStudioView,
} from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';

export interface ChatResearchViewProps {
  surfaceTheme: AiStudioTheme;
  activeTier: AiModelTier;
  activeModelDisplay: string;
  activeProviderLabel: string;
  reasoningLabel: string;
  sessions: AiSessionSummary[];
  activeSessionId: string | null;
  messages: AiMessageRecord[];
  streamingText: string;
  streamingRequestId: string | null;
  streamingWebDegraded: boolean;
  chatError?: { code?: string | null; message: string } | null;
  privacyMode: boolean;
  stealthMode: boolean;
  aiStatus: AiProviderStatusSnapshot | null;
  historyOpen: boolean;
  snipTriggerCount: number;
  onSnipTriggerConsumed?: () => void;
  onToggleHistory: () => void;
  onOpenCapabilities: () => void;
  onOpenGlass: () => void;
  onSwitchView: (view: AiStudioView) => void;
  onSelectSession: (sessionId: string) => void;
  onNewSession: () => void;
  onDeleteSession: (sessionId: string) => void;
  onRenameSession: (sessionId: string, title?: string, pinned?: boolean) => void;
  onSendMessage: (payload: { prompt: string; snipId?: string | null; webSearch: boolean }) => void;
  onCancelStream: () => void;
  onDismissError?: () => void;
  onOpenSettings?: () => void;
  onSendToDocument: (title: string, content: string, citations?: AiMessageRecord['citations']) => void;
}

export function ChatResearchView({
  surfaceTheme,
  activeTier,
  activeModelDisplay,
  activeProviderLabel,
  reasoningLabel,
  sessions,
  activeSessionId,
  messages,
  streamingText,
  streamingRequestId,
  streamingWebDegraded,
  chatError,
  privacyMode,
  stealthMode,
  aiStatus,
  historyOpen,
  snipTriggerCount,
  onSnipTriggerConsumed,
  onToggleHistory,
  onOpenCapabilities,
  onOpenGlass,
  onSwitchView,
  onSelectSession,
  onNewSession,
  onDeleteSession,
  onRenameSession,
  onSendMessage,
  onCancelStream,
  onDismissError,
  onOpenSettings,
  onSendToDocument,
}: ChatResearchViewProps) {
  const isLight = surfaceTheme === 'light';
  const [promptInput, setPromptInput] = useState('');
  const [webSearch, setWebSearch] = useState(false);
  const [pendingSnip, setPendingSnip] = useState<AiSnipCaptureResult | null>(null);
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [renameDraft, setRenameDraft] = useState('');

  const lastConsumedSnipTriggerRef = useRef(0);

  const handleCaptureSnip = async () => {
    try {
      const res = await hostBridge.send('ai:captureSnip', { callerWindow: 'aiStudio' });
      if (res.ok && res.data && !res.data.cancelled) {
        setPendingSnip(res.data);
      }
    } catch {
      // Ignore capture errors cleanly.
    }
  };

  useEffect(() => {
    if (snipTriggerCount > 0 && snipTriggerCount !== lastConsumedSnipTriggerRef.current) {
      lastConsumedSnipTriggerRef.current = snipTriggerCount;
      onSnipTriggerConsumed?.();
      void handleCaptureSnip();
    }
  }, [snipTriggerCount, onSnipTriggerConsumed]);

  const handleSend = () => {
    const trimmed = promptInput.trim();
    if (!trimmed && !pendingSnip?.snipId) {
      return;
    }

    onSendMessage({
      prompt: trimmed,
      snipId: pendingSnip?.snipId ?? null,
      webSearch,
    });
    setPromptInput('');
    setPendingSnip(null);
  };

  const commitRename = (sessionId: string) => {
    const trimmed = renameDraft.trim();
    if (trimmed) {
      onRenameSession(sessionId, trimmed, undefined);
    }
    setRenamingId(null);
    setRenameDraft('');
  };

  const unlockedTiersCount = aiStatus?.tiers?.filter((t) => t.tierId !== 'auto' && t.unlocked).length ?? 0;

  return (
    <div className="flex h-full min-h-0 gap-2.5">
      {/* Collapsible Glass Session History Drawer */}
      {historyOpen && (
        <aside className="studio-card w-56 shrink-0 rounded-[20px] p-2.5 flex flex-col min-h-0">
          <div className="flex items-center justify-between gap-1.5">
            <button
              type="button"
              onClick={onNewSession}
              className={`flex-1 inline-flex items-center justify-center gap-1.5 rounded-xl px-2.5 py-1.5 text-xs font-medium transition-colors ${
                isLight
                  ? 'bg-black/[0.06] text-zinc-900 hover:bg-black/10'
                  : 'bg-white/10 text-white hover:bg-white/15'
              }`}
            >
              <MessageSquarePlus className="h-3.5 w-3.5 text-sky-500" />
              <span>New Chat</span>
            </button>
            <button
              type="button"
              aria-label="Close history"
              onClick={onToggleHistory}
              className={`rounded-lg p-1.5 ${
                isLight ? 'text-zinc-600 hover:bg-black/10' : 'text-zinc-400 hover:bg-white/10 hover:text-white'
              }`}
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>

          <div className="mt-2.5 flex-1 min-h-0 overflow-y-auto studio-scroll space-y-1">
            {sessions.map((session) => {
              const active = session.id === activeSessionId;
              const displayTitle = privacyMode ? '•••• Private' : session.title;
              return (
                <div
                  key={session.id}
                  className={`group rounded-xl px-2.5 py-1.5 text-xs transition-colors border ${
                    active
                      ? isLight
                        ? 'border-sky-500/35 bg-sky-500/15 text-zinc-950'
                        : 'border-sky-400/35 bg-sky-500/15 text-white'
                      : isLight
                        ? 'border-transparent hover:bg-black/[0.05] text-zinc-800'
                        : 'border-transparent hover:bg-white/[0.06] text-zinc-300'
                  }`}
                >
                  {renamingId === session.id ? (
                    <div className="flex items-center gap-1">
                      <input
                        type="text"
                        value={renameDraft}
                        onChange={(e) => setRenameDraft(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            commitRename(session.id);
                          } else if (e.key === 'Escape') {
                            setRenamingId(null);
                          }
                        }}
                        className={`flex-1 min-w-0 rounded px-1.5 py-0.5 text-[11px] border border-sky-400/50 focus:outline-none ${
                          isLight ? 'bg-white text-zinc-900' : 'bg-white/10 text-white'
                        }`}
                      />
                      <button
                        type="button"
                        aria-label="Confirm rename"
                        onClick={() => commitRename(session.id)}
                        className="p-0.5 text-emerald-500"
                      >
                        <Check className="h-3 w-3" />
                      </button>
                    </div>
                  ) : (
                    <div className="flex items-center justify-between gap-1">
                      <button
                        type="button"
                        onClick={() => onSelectSession(session.id)}
                        className="flex-1 min-w-0 text-left truncate font-medium"
                      >
                        {displayTitle}
                      </button>
                      <div className="flex items-center gap-0.5 opacity-60 group-hover:opacity-100">
                        <button
                          type="button"
                          aria-label={session.pinned ? 'Unpin session' : 'Pin session'}
                          onClick={() => onRenameSession(session.id, undefined, !session.pinned)}
                          className="rounded p-1 hover:bg-black/10"
                        >
                          {session.pinned ? (
                            <Pin className="h-3 w-3 text-sky-500" />
                          ) : (
                            <PinOff className="h-3 w-3" />
                          )}
                        </button>
                        <button
                          type="button"
                          aria-label="Rename session"
                          onClick={() => {
                            setRenamingId(session.id);
                            setRenameDraft(session.title);
                          }}
                          className="rounded p-1 hover:bg-black/10"
                        >
                          <Edit2 className="h-3 w-3" />
                        </button>
                        <button
                          type="button"
                          aria-label="Delete session"
                          onClick={() => onDeleteSession(session.id)}
                          className="rounded p-1 hover:bg-rose-500/20 hover:text-rose-500"
                        >
                          <Trash2 className="h-3 w-3" />
                        </button>
                      </div>
                    </div>
                  )}
                  <div className={`mt-0.5 text-[10px] truncate ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                    {session.modelName}
                  </div>
                </div>
              );
            })}
            {sessions.length === 0 && (
              <p className={`px-2 py-4 text-center text-[11px] ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                Belum ada riwayat percakapan.
              </p>
            )}
          </div>
        </aside>
      )}

      {/* Main Frosted Glass Chat & Bento Space */}
      <section className="flex-1 min-w-0 flex flex-col min-h-0 overflow-hidden gap-2.5">
        {/* Compact Subbar */}
        <div className="flex items-center justify-between px-1">
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              aria-label="Toggle chat history"
              onClick={onToggleHistory}
              className={`inline-flex items-center gap-1 rounded-full px-2.5 py-1 text-[11px] font-medium transition-colors ${
                historyOpen
                  ? 'studio-active-pill'
                  : isLight
                    ? 'bg-white/50 text-zinc-800 hover:bg-white/80'
                    : 'bg-white/10 text-zinc-200 hover:bg-white/15'
              }`}
            >
              <History className="h-3 w-3" />
              <span>History ({sessions.length})</span>
            </button>
            <button
              type="button"
              onClick={onNewSession}
              className={`inline-flex items-center gap-1 rounded-full px-2.5 py-1 text-[11px] font-medium transition-colors ${
                isLight
                  ? 'bg-white/50 text-zinc-800 hover:bg-white/80'
                  : 'bg-white/10 text-zinc-200 hover:bg-white/15'
              }`}
            >
              <MessageSquarePlus className="h-3 w-3 text-sky-500" />
              <span>New</span>
            </button>
          </div>

          {stealthMode && (
            <span
              className={`text-[10px] tracking-wide uppercase ${
                isLight ? 'text-zinc-600' : 'text-zinc-400'
              }`}
            >
              Stealth Glass
            </span>
          )}
        </div>

        {/* Scrollable Messages OR VisionOS Bento Dashboard */}
        <div className="flex-1 min-h-0 overflow-y-auto studio-scroll pr-0.5 space-y-3">
          {messages.length === 0 && !streamingRequestId && (
            <div className="grid grid-cols-1 md:grid-cols-3 gap-2.5 pt-1">
              {/* Bento Card 1: AI Tier & Subscription Status */}
              <button
                type="button"
                onClick={onOpenCapabilities}
                className="studio-card rounded-[20px] p-3.5 text-left transition-colors hover:brightness-105 space-y-2"
              >
                <div className="flex items-center justify-between">
                  <span className="inline-flex items-center gap-1.5 text-[11px] font-semibold">
                    <Sparkles className="h-3.5 w-3.5 text-sky-500" />
                    <span>Tingkatan AI</span>
                  </span>
                  <span
                    className={`rounded-full px-2 py-0.5 text-[10px] font-medium ${
                      isLight ? 'bg-black/[0.06] text-zinc-700' : 'bg-white/10 text-zinc-200'
                    }`}
                  >
                    {activeTier === 'auto' ? 'Auto' : activeTier}
                  </span>
                </div>
                <div>
                  <div className="text-sm font-semibold truncate">{activeModelDisplay}</div>
                  <div className={`text-[11px] mt-0.5 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
                    {activeProviderLabel} · Penalaran {reasoningLabel}
                  </div>
                </div>
                <div className={`text-[10.5px] ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                  {unlockedTiersCount > 0
                    ? `${unlockedTiersCount}/3 tingkatan aktif di perangkat`
                    : 'Klik untuk pilih model atau deteksi perangkat'}
                </div>
              </button>

              {/* Bento Card 2: Quick Starter Prompts */}
              <div className="studio-card rounded-[20px] p-3.5 space-y-2 md:col-span-2">
                <div className="flex items-center justify-between">
                  <span className="text-[11px] font-semibold">Mulai Cepat</span>
                  <span className={`text-[10.5px] ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                    1-klik langsung kirim
                  </span>
                </div>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-1.5">
                  {[
                    {
                      label: 'Ringkas materi kuliah / catatan',
                      prompt: 'Bantu ringkas topik berikut menjadi poin-poin inti yang mudah dipelajari:',
                      web: false,
                    },
                    {
                      label: 'Riset topik terbaru + sumber web',
                      prompt: 'Cari informasi terbaru dan kredibel beserta ringkasan poin pentingnya tentang ',
                      web: true,
                    },
                    {
                      label: 'Review & debug kode',
                      prompt: 'Analisis kode berikut, temukan potensi bug, dan berikan perbaikan bersih:\n```\n\n```',
                      web: false,
                    },
                    {
                      label: 'Latihan percakapan & kanji Jepang',
                      prompt: 'Ajarkan frasa alami bahasa Jepang (lengkap dengan furigana & nuansa) untuk situasi: ',
                      web: false,
                    },
                  ].map((starter) => (
                    <button
                      key={starter.label}
                      type="button"
                      onClick={() => {
                        setPromptInput(starter.prompt);
                        setWebSearch(starter.web);
                      }}
                      className={`rounded-xl border px-2.5 py-2 text-left text-[11px] font-medium transition-colors ${
                        isLight
                          ? 'border-black/10 bg-white/55 text-zinc-800 hover:bg-white/85'
                          : 'border-white/10 bg-white/[0.04] text-zinc-200 hover:bg-white/[0.09]'
                      }`}
                    >
                      {starter.label}
                    </button>
                  ))}
                </div>
              </div>

              {/* Bento Card 3: Quick Actions (Vision Snip, Translate, Document) */}
              <div className="studio-card rounded-[20px] p-3.5 space-y-2 md:col-span-2">
                <div className="text-[11px] font-semibold">Alat Studio</div>
                <div className="grid grid-cols-3 gap-2">
                  <button
                    type="button"
                    onClick={() => void handleCaptureSnip()}
                    className={`rounded-xl border p-2.5 text-left transition-colors ${
                      isLight
                        ? 'border-black/10 bg-white/55 text-zinc-900 hover:bg-white/85'
                        : 'border-white/10 bg-white/[0.05] text-zinc-100 hover:bg-white/[0.1]'
                    }`}
                  >
                    <Camera className="h-4 w-4 text-sky-500 mb-1" />
                    <div className="text-[11.5px] font-semibold">Screen Snip</div>
                    <div className={`text-[10px] ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                      Baca layar / OCR
                    </div>
                  </button>
                  <button
                    type="button"
                    onClick={() => onSwitchView('translate')}
                    className={`rounded-xl border p-2.5 text-left transition-colors ${
                      isLight
                        ? 'border-black/10 bg-white/55 text-zinc-900 hover:bg-white/85'
                        : 'border-white/10 bg-white/[0.05] text-zinc-100 hover:bg-white/[0.1]'
                    }`}
                  >
                    <Languages className="h-4 w-4 text-indigo-500 mb-1" />
                    <div className="text-[11.5px] font-semibold">Translator</div>
                    <div className={`text-[10px] ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                      Semua bahasa dunia
                    </div>
                  </button>
                  <button
                    type="button"
                    onClick={() => onSwitchView('document')}
                    className={`rounded-xl border p-2.5 text-left transition-colors ${
                      isLight
                        ? 'border-black/10 bg-white/55 text-zinc-900 hover:bg-white/85'
                        : 'border-white/10 bg-white/[0.05] text-zinc-100 hover:bg-white/[0.1]'
                    }`}
                  >
                    <FileText className="h-4 w-4 text-emerald-500 mb-1" />
                    <div className="text-[11.5px] font-semibold">Export Doc</div>
                    <div className={`text-[10px] ${isLight ? 'text-zinc-500' : 'text-zinc-400'}`}>
                      PDF / Word / Excel
                    </div>
                  </button>
                </div>
              </div>

              {/* Bento Card 4: Glass & Stealth Controls */}
              <button
                type="button"
                onClick={onOpenGlass}
                className="studio-card rounded-[20px] p-3.5 text-left transition-colors hover:brightness-105 space-y-2"
              >
                <div className="flex items-center justify-between">
                  <span className="inline-flex items-center gap-1.5 text-[11px] font-semibold">
                    <SlidersHorizontal className="h-3.5 w-3.5 text-sky-500" />
                    <span>Kaca &amp; Opacity</span>
                  </span>
                </div>
                <div className="text-sm font-semibold">
                  {isLight ? 'Light Glass' : 'Dark Glass'}
                </div>
                <div className={`text-[11px] ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
                  Atur transparansi jendela, opasitas teks, atau Stealth Mode.
                </div>
              </button>
            </div>
          )}

          {messages.map((msg) => {
            const isUser = msg.role === 'user';
            return (
              <div
                key={msg.id}
                className={`flex flex-col ${isUser ? 'items-end' : 'items-start'}`}
              >
                <div
                  className={`max-w-[90%] rounded-2xl px-3.5 py-2 border ${
                    isUser
                      ? isLight
                        ? 'border-sky-500/30 bg-sky-500/20 text-zinc-950'
                        : 'border-sky-400/25 bg-sky-500/15 text-white'
                      : isLight
                        ? 'border-black/10 bg-white/65 text-zinc-900'
                        : 'border-white/10 bg-white/[0.06] text-zinc-100'
                  }`}
                >
                  {isUser ? (
                    <p className="whitespace-pre-wrap text-[12.5px]">{msg.content}</p>
                  ) : (
                    <SafeMarkdownView
                      surfaceTheme={surfaceTheme}
                      content={msg.content}
                      citations={msg.citations}
                      proposedActions={msg.proposedActions}
                      webSearchDegraded={msg.metadata?.webSearchDegraded}
                    />
                  )}
                </div>

                {!isUser && msg.content.trim() && (
                  <div
                    className={`mt-1 flex items-center gap-2 text-[10px] ${
                      isLight ? 'text-zinc-600' : 'text-zinc-400'
                    }`}
                  >
                    <span>
                      {msg.metadata?.usedOfflineFallback ? 'Auto-Offline · ' : ''}
                      {msg.metadata?.modelName || aiStatus?.activeModel || ''}
                    </span>
                    <button
                      type="button"
                      onClick={() =>
                        onSendToDocument('Summary', msg.content, msg.citations)
                      }
                      className={`inline-flex items-center gap-1 rounded px-1.5 py-0.5 ${
                        isLight ? 'text-sky-700 hover:bg-black/10' : 'text-sky-300 hover:bg-white/10'
                      }`}
                    >
                      <FileOutput className="h-3 w-3" />
                      <span>To Document</span>
                    </button>
                  </div>
                )}
              </div>
            );
          })}

          {streamingRequestId && (
            <div className="flex flex-col items-start">
              <div
                className={`max-w-[90%] rounded-2xl border px-3.5 py-2 ${
                  isLight
                    ? 'border-sky-500/30 bg-white/70'
                    : 'border-sky-400/25 bg-white/[0.06]'
                }`}
              >
                <SafeMarkdownView
                  surfaceTheme={surfaceTheme}
                  content={streamingText || 'Thinking...'}
                  webSearchDegraded={streamingWebDegraded}
                />
              </div>
            </div>
          )}

          {chatError && (
            <div
              role="alert"
              className={`rounded-2xl border px-3.5 py-2.5 text-xs space-y-2 ${
                isLight
                  ? 'border-rose-500/40 bg-rose-500/15 text-rose-950'
                  : 'border-rose-400/40 bg-rose-500/15 text-rose-100'
              }`}
            >
              <div className="flex items-start justify-between gap-2">
                <div className="flex items-start gap-2">
                  <AlertTriangle className="h-4 w-4 shrink-0 text-amber-500 mt-0.5" />
                  <div className="space-y-0.5">
                    <div className="font-semibold">AI gagal merespons</div>
                    <p className="whitespace-pre-wrap leading-relaxed opacity-90">{chatError.message}</p>
                  </div>
                </div>
                {onDismissError && (
                  <button
                    type="button"
                    aria-label="Tutup pesan error"
                    onClick={onDismissError}
                    className="rounded-full p-1 opacity-70 hover:opacity-100"
                  >
                    <X className="h-3.5 w-3.5" />
                  </button>
                )}
              </div>
              <div className="flex flex-wrap items-center gap-2 pl-6">
                {onOpenSettings && (
                  <button
                    type="button"
                    onClick={onOpenSettings}
                    className="inline-flex items-center gap-1 rounded-full bg-sky-500/25 px-2.5 py-1 text-[11px] font-medium hover:bg-sky-500/35"
                  >
                    <Settings className="h-3 w-3" />
                    <span>Buka Settings</span>
                  </button>
                )}
                <button
                  type="button"
                  onClick={() =>
                    void hostBridge
                      .send('app:openExternalLink', { url: 'https://aistudio.google.com/apikey' })
                      .catch(() => {})
                  }
                  className="inline-flex items-center gap-1 rounded-full bg-emerald-500/25 px-2.5 py-1 text-[11px] font-medium hover:bg-emerald-500/35"
                >
                  <ExternalLink className="h-3 w-3" />
                  <span>Ambil API Key Gratis</span>
                </button>
              </div>
            </div>
          )}
        </div>

        {/* Floating Frosted Glass Composer */}
        <div className="studio-card rounded-[20px] p-2.5 space-y-2 shrink-0">
          {pendingSnip?.previewDataUrl && (
            <div
              className={`flex items-center justify-between rounded-xl border px-2.5 py-1.5 ${
                isLight ? 'border-black/10 bg-white/60' : 'border-white/15 bg-white/[0.05]'
              }`}
            >
              <div className="flex items-center gap-2.5">
                <img
                  src={pendingSnip.previewDataUrl}
                  alt="Attached screen snip"
                  className="h-9 w-14 rounded object-cover border border-white/15"
                />
                <span className="text-[11px]">
                  Snip ({pendingSnip.width}×{pendingSnip.height}px)
                </span>
              </div>
              <button
                type="button"
                aria-label="Remove attached snip"
                onClick={() => setPendingSnip(null)}
                className="rounded-full p-1 opacity-70 hover:opacity-100"
              >
                <X className="h-3.5 w-3.5" />
              </button>
            </div>
          )}

          <div className="flex items-end gap-2">
            <textarea
              rows={2}
              value={promptInput}
              onChange={(e) => setPromptInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && !e.shiftKey) {
                  e.preventDefault();
                  handleSend();
                }
              }}
              placeholder="Tulis prompt atau tempel catatan di sini..."
              className={`flex-1 resize-none rounded-xl border px-3 py-2 text-xs focus:border-sky-400/60 focus:outline-none ${
                isLight
                  ? 'border-black/10 bg-white/55 text-zinc-900 placeholder:text-zinc-500'
                  : 'border-white/12 bg-white/[0.05] text-zinc-100 placeholder:text-zinc-400/70'
              }`}
            />
            <div className="flex items-center gap-1.5">
              <button
                type="button"
                aria-pressed={webSearch}
                onClick={() => setWebSearch((w) => !w)}
                title="Toggle Online Web Research (Gemini Grounding)"
                className={`inline-flex items-center gap-1 rounded-xl border px-2.5 py-2 text-xs font-medium transition-colors ${
                  webSearch
                    ? isLight
                      ? 'border-sky-500/45 bg-sky-500/20 text-sky-900'
                      : 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                    : isLight
                      ? 'border-black/10 bg-white/60 text-zinc-700 hover:bg-white'
                      : 'border-white/15 bg-white/[0.05] text-zinc-300 hover:bg-white/10'
                }`}
              >
                <Globe className="h-3.5 w-3.5" />
                <span>Web</span>
              </button>
              <button
                type="button"
                onClick={() => void handleCaptureSnip()}
                title="Attach Screen-Snip Vision"
                className={`inline-flex items-center gap-1 rounded-xl border px-2.5 py-2 text-xs font-medium transition-colors ${
                  isLight
                    ? 'border-black/10 bg-white/60 text-zinc-800 hover:bg-white'
                    : 'border-white/15 bg-white/[0.05] text-zinc-200 hover:bg-white/10'
                }`}
              >
                <Camera className="h-3.5 w-3.5 text-sky-500" />
                <span>Snip</span>
              </button>
              {streamingRequestId ? (
                <button
                  type="button"
                  onClick={onCancelStream}
                  className="inline-flex items-center gap-1 rounded-xl bg-rose-500/25 px-3 py-2 text-xs font-medium text-rose-500 hover:bg-rose-500/35"
                >
                  <Square className="h-3.5 w-3.5" />
                  <span>Stop</span>
                </button>
              ) : (
                <button
                  type="button"
                  onClick={handleSend}
                  className="inline-flex items-center gap-1 rounded-xl bg-[#0A84FF] px-3.5 py-2 text-xs font-medium text-white hover:bg-[#1b8eff]"
                >
                  <Send className="h-3.5 w-3.5" />
                  <span>Send</span>
                </button>
              )}
            </div>
          </div>
        </div>
      </section>
    </div>
  );
}
