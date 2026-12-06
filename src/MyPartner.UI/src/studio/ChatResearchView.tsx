import { useState } from 'react';
import {
  Camera,
  Check,
  Edit2,
  FileOutput,
  Globe,
  MessageSquarePlus,
  Pin,
  PinOff,
  Send,
  Square,
  Trash2,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiMessageRecord,
  AiProviderStatusSnapshot,
  AiSessionSummary,
  AiSnipCaptureResult,
} from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';

export interface ChatResearchViewProps {
  sessions: AiSessionSummary[];
  activeSessionId: string | null;
  messages: AiMessageRecord[];
  streamingText: string;
  streamingRequestId: string | null;
  streamingWebDegraded: boolean;
  privacyMode: boolean;
  aiStatus: AiProviderStatusSnapshot | null;
  onSelectSession: (sessionId: string) => void;
  onNewSession: () => void;
  onDeleteSession: (sessionId: string) => void;
  onRenameSession: (sessionId: string, title?: string, pinned?: boolean) => void;
  onSendMessage: (payload: { prompt: string; snipId?: string | null; webSearch: boolean }) => void;
  onCancelStream: () => void;
  onSendToDocument: (title: string, content: string, citations?: AiMessageRecord['citations']) => void;
}

export function ChatResearchView({
  sessions,
  activeSessionId,
  messages,
  streamingText,
  streamingRequestId,
  streamingWebDegraded,
  privacyMode,
  aiStatus,
  onSelectSession,
  onNewSession,
  onDeleteSession,
  onRenameSession,
  onSendMessage,
  onCancelStream,
  onSendToDocument,
}: ChatResearchViewProps) {
  const [promptInput, setPromptInput] = useState('');
  const [webSearch, setWebSearch] = useState(false);
  const [pendingSnip, setPendingSnip] = useState<AiSnipCaptureResult | null>(null);
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [renameDraft, setRenameDraft] = useState('');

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

  return (
    <div className="flex h-full min-h-0 gap-3">
      {/* Left Session History Sidebar */}
      <aside className="studio-pane w-56 shrink-0 rounded-2xl p-2.5 flex flex-col min-h-0">
        <button
          type="button"
          onClick={onNewSession}
          className="w-full inline-flex items-center justify-center gap-1.5 rounded-xl bg-white/10 px-3 py-2 text-xs font-medium text-white hover:bg-white/15 transition-colors"
        >
          <MessageSquarePlus className="h-3.5 w-3.5 text-sky-400" />
          <span>New Chat</span>
        </button>

        <div className="mt-2.5 flex-1 min-h-0 overflow-y-auto studio-scroll space-y-1">
          {sessions.map((session) => {
            const active = session.id === activeSessionId;
            const displayTitle = privacyMode ? '•••• Private Session' : session.title;
            return (
              <div
                key={session.id}
                className={`group rounded-xl px-2.5 py-2 text-xs transition-colors border ${
                  active
                    ? 'border-sky-400/35 bg-sky-500/15 text-white'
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
                      className="flex-1 min-w-0 rounded bg-black/50 px-1.5 py-0.5 text-[11px] text-white border border-sky-400/50 focus:outline-none"
                    />
                    <button
                      type="button"
                      aria-label="Confirm rename"
                      onClick={() => commitRename(session.id)}
                      className="p-0.5 text-emerald-300"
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
                        className="rounded p-1 hover:bg-white/10"
                      >
                        {session.pinned ? (
                          <Pin className="h-3 w-3 text-sky-300" />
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
                        className="rounded p-1 hover:bg-white/10"
                      >
                        <Edit2 className="h-3 w-3" />
                      </button>
                      <button
                        type="button"
                        aria-label="Delete session"
                        onClick={() => onDeleteSession(session.id)}
                        className="rounded p-1 hover:bg-rose-500/20 hover:text-rose-300"
                      >
                        <Trash2 className="h-3 w-3" />
                      </button>
                    </div>
                  </div>
                )}
                <div className="mt-0.5 text-[10px] text-zinc-400 truncate">
                  {session.mode} · {session.modelName}
                </div>
              </div>
            );
          })}
          {sessions.length === 0 && (
            <p className="px-2 py-4 text-center text-[11px] text-zinc-400">
              Start a conversation or research topic. Sessions are DPAPI-encrypted locally.
            </p>
          )}
        </div>
      </aside>

      {/* Main Conversation Stream */}
      <section className="studio-pane flex-1 min-w-0 rounded-2xl flex flex-col min-h-0 overflow-hidden">
        <div className="flex-1 min-h-0 overflow-y-auto studio-scroll p-4 space-y-4">
          {messages.length === 0 && !streamingRequestId && (
            <div className="h-full flex flex-col items-center justify-center text-center space-y-2 py-12">
              <div className="text-base font-semibold text-white">
                MyPartner AI & Web Research Studio
              </div>
              <p className="max-w-md text-xs text-zinc-300 leading-relaxed">
                Ask deep study or work questions, toggle <strong className="text-sky-300">Web Search</strong> for cited live sources, or capture a <strong className="text-sky-300">Screen-Snip</strong> of slides, code, or Japanese kanji.
              </p>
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
                  className={`max-w-[88%] rounded-2xl px-3.5 py-2.5 border ${
                    isUser
                      ? 'border-sky-400/30 bg-[#0A84FF]/20 text-white'
                      : 'border-white/10 bg-white/[0.04] text-zinc-100'
                  }`}
                >
                  {isUser ? (
                    <p className="whitespace-pre-wrap text-[13px]">{msg.content}</p>
                  ) : (
                    <SafeMarkdownView
                      content={msg.content}
                      citations={msg.citations}
                      proposedActions={msg.proposedActions}
                      webSearchDegraded={msg.metadata?.webSearchDegraded}
                    />
                  )}
                </div>

                {!isUser && msg.content.trim() && (
                  <div className="mt-1 flex items-center gap-2 text-[10.5px] text-zinc-400">
                    <span>
                      {msg.metadata?.usedOfflineFallback ? 'Auto-Offline · ' : ''}
                      {msg.metadata?.modelName || aiStatus?.activeModel || ''}
                    </span>
                    <button
                      type="button"
                      onClick={() =>
                        onSendToDocument('AI Studio Summary', msg.content, msg.citations)
                      }
                      className="inline-flex items-center gap-1 rounded-md px-1.5 py-0.5 text-sky-300 hover:bg-white/10"
                    >
                      <FileOutput className="h-3 w-3" />
                      <span>Send to Document Studio</span>
                    </button>
                  </div>
                )}
              </div>
            );
          })}

          {streamingRequestId && (
            <div className="flex flex-col items-start">
              <div className="max-w-[88%] rounded-2xl border border-sky-400/25 bg-white/[0.05] px-3.5 py-2.5">
                <SafeMarkdownView
                  content={streamingText || 'Thinking...'}
                  webSearchDegraded={streamingWebDegraded}
                />
              </div>
            </div>
          )}
        </div>

        {/* Composer */}
        <div className="border-t border-white/10 p-3 space-y-2 bg-black/25">
          {pendingSnip?.previewDataUrl && (
            <div className="flex items-center justify-between rounded-xl border border-white/15 bg-white/[0.05] px-2.5 py-1.5">
              <div className="flex items-center gap-2.5">
                <img
                  src={pendingSnip.previewDataUrl}
                  alt="Attached screen snip"
                  className="h-10 w-16 rounded object-cover border border-white/15"
                />
                <span className="text-xs text-zinc-200">
                  Attached Screen-Snip ({pendingSnip.width}×{pendingSnip.height}px)
                </span>
              </div>
              <button
                type="button"
                aria-label="Remove attached snip"
                onClick={() => setPendingSnip(null)}
                className="rounded-full p-1 text-zinc-400 hover:bg-white/10 hover:text-white"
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
              placeholder="Ask anything, paste lecture notes, or explain a screenshot..."
              className="flex-1 resize-none rounded-xl border border-white/15 bg-black/45 px-3 py-2 text-xs text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
            />
            <div className="flex items-center gap-1.5">
              <button
                type="button"
                aria-pressed={webSearch}
                onClick={() => setWebSearch((w) => !w)}
                title="Toggle Online Web Research (Gemini Grounding)"
                className={`inline-flex items-center gap-1 rounded-xl border px-2.5 py-2 text-xs font-medium transition-colors ${
                  webSearch
                    ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                    : 'border-white/15 bg-white/[0.06] text-zinc-300 hover:bg-white/10'
                }`}
              >
                <Globe className="h-3.5 w-3.5" />
                <span>Web</span>
              </button>
              <button
                type="button"
                onClick={() => void handleCaptureSnip()}
                title="Attach Screen-Snip Vision"
                className="inline-flex items-center gap-1 rounded-xl border border-white/15 bg-white/[0.06] px-2.5 py-2 text-xs font-medium text-zinc-200 hover:bg-white/10"
              >
                <Camera className="h-3.5 w-3.5 text-sky-300" />
                <span>Snip</span>
              </button>
              {streamingRequestId ? (
                <button
                  type="button"
                  onClick={onCancelStream}
                  className="inline-flex items-center gap-1 rounded-xl bg-rose-500/25 px-3 py-2 text-xs font-medium text-rose-200 hover:bg-rose-500/35"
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
