import { useCallback, useEffect, useRef, useState } from 'react';
import {
  ArrowUpRight,
  Camera,
  Check,
  Copy,
  Eye,
  FilePlus2,
  Globe,
  Languages,
  Send,
  Sparkles,
  Square,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiCitation,
  AiOverlayMode,
  AiProposedAction,
  AiTranslateTone,
} from '../bridge/types';
import { TRANSLATE_TONES } from '../i18n/aiLanguages';
import { useIslandStore } from '../state/islandStore';
import { SafeMarkdownView } from './ai/SafeMarkdownView';
import { WorldLanguagePicker } from './ai/WorldLanguagePicker';

export interface AiQuickOverlayProps {
  onClose: () => void;
}

export function AiQuickOverlay({ onClose }: AiQuickOverlayProps) {
  const settings = useIslandStore((s) => s.settings);
  const privacyMode = useIslandStore((s) => s.privacyMode);
  const aiStatus = useIslandStore((s) => s.aiStatus);
  const mode = useIslandStore((s) => s.aiOverlayMode);
  const setMode = useIslandStore((s) => s.setAiOverlayMode);
  const prefillText = useIslandStore((s) => s.aiOverlayPrefillText);
  const snip = useIslandStore((s) => s.aiOverlaySnip);
  const setSnip = useIslandStore((s) => s.setAiOverlaySnip);
  const autoRunToken = useIslandStore((s) => s.aiOverlayAutoRunToken);

  const [prompt, setPrompt] = useState(prefillText);
  const [sourceLang, setSourceLang] = useState('Auto-Detect');
  const [targetLang, setTargetLang] = useState(settings.aiDefaultTargetLanguage || 'Indonesian');
  const [tone, setTone] = useState<AiTranslateTone>(settings.aiDefaultTone || 'natural');
  const [webSearch, setWebSearch] = useState(false);

  const [responseText, setResponseText] = useState('');
  const [citations, setCitations] = useState<AiCitation[]>([]);
  const [proposedActions, setProposedActions] = useState<AiProposedAction[]>([]);
  const [webSearchDegraded, setWebSearchDegraded] = useState(false);
  const [usedProvider, setUsedProvider] = useState<string>('');
  const [usedModel, setUsedModel] = useState<string>('');
  const [isOfflineFallback, setIsOfflineFallback] = useState(false);
  const [streaming, setStreaming] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);
  const [savedNote, setSavedNote] = useState(false);
  const [revealedInPrivacy, setRevealedInPrivacy] = useState(false);

  const activeRequestIdRef = useRef<string | null>(null);
  const lastHandledTokenRef = useRef<number>(0);

  useEffect(() => {
    setRevealedInPrivacy(false);
  }, [privacyMode]);

  useEffect(() => {
    const unsubscribe = hostBridge.subscribe((msg) => {
      if (msg.type !== 'ai:streamDelta') {
        return;
      }

      const d = msg.payload;
      if (d.sessionId || d.requestId !== activeRequestIdRef.current) {
        return;
      }

      if (d.deltaText) {
        setResponseText((prev) => prev + d.deltaText);
      }

      if (d.usedProvider) {
        setUsedProvider(d.usedProvider);
      }

      if (d.usedModel) {
        setUsedModel(d.usedModel);
      }

      setIsOfflineFallback(Boolean(d.isOfflineFallback));
      if (d.webSearchDegraded) {
        setWebSearchDegraded(true);
      }

      if (d.citations && d.citations.length > 0) {
        setCitations(d.citations);
      }

      if (d.proposedActions && d.proposedActions.length > 0) {
        setProposedActions(d.proposedActions);
      }

      if (d.done) {
        setStreaming(false);
        activeRequestIdRef.current = null;
        if (d.errorCode && d.errorCode !== 'cancelled' && d.errorMessage) {
          setErrorMsg(d.errorMessage);
        }
      }
    });

    return () => unsubscribe();
  }, []);

  const executePrompt = useCallback(
    async (overrideMode?: AiOverlayMode, overridePrompt?: string, overrideSnipId?: string | null) => {
      const effectiveMode = overrideMode ?? mode;
      const effectivePrompt = (overridePrompt ?? prompt).trim();
      const effectiveSnipId = overrideSnipId !== undefined ? overrideSnipId : snip?.snipId ?? null;
      if (!effectivePrompt && !effectiveSnipId) {
        return;
      }

      const reqId = `ov-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
      activeRequestIdRef.current = reqId;
      setStreaming(true);
      setErrorMsg(null);
      setResponseText('');
      setCitations([]);
      setProposedActions([]);
      setWebSearchDegraded(false);
      setSavedNote(false);

      try {
        const res =
          effectiveMode === 'translate'
            ? await hostBridge.send('ai:translate', {
                requestId: reqId,
                text: effectivePrompt || 'Translate all visible text in this captured image cleanly.',
                snipId: effectiveSnipId,
                sourceLanguage: sourceLang,
                targetLanguage: targetLang,
                tone,
                includeNuance: false,
              })
            : await hostBridge.send('ai:sendPrompt', {
                requestId: reqId,
                mode: 'chat',
                prompt:
                  effectivePrompt ||
                  'Inspect this screen snip, extract visible text, and summarize key points concisely.',
                snipId: effectiveSnipId,
                webSearch: effectiveMode === 'ai' && webSearch,
              });
        if (!res.ok) {
          setStreaming(false);
          activeRequestIdRef.current = null;
          setErrorMsg(res.errorMessage || 'Permintaan AI gagal.');
        }
      } catch (err) {
        setStreaming(false);
        activeRequestIdRef.current = null;
        setErrorMsg(err instanceof Error ? err.message : 'Failed to start AI request.');
      }
    },
    [mode, prompt, snip?.snipId, sourceLang, targetLang, tone, webSearch],
  );

  // Triggered automatically when hotkey Ctrl+Alt+T captures selection or Ctrl+Alt+S captures snip
  useEffect(() => {
    if (autoRunToken > 0 && autoRunToken !== lastHandledTokenRef.current) {
      lastHandledTokenRef.current = autoRunToken;
      if (prefillText) {
        setPrompt(prefillText);
      }
      if (prefillText.trim()) {
        void executePrompt(mode, prefillText, snip?.snipId ?? null);
      }
    }
  }, [autoRunToken, prefillText, mode, snip?.snipId, executePrompt]);

  const handleCaptureSnip = async () => {
    try {
      const res = await hostBridge.send('ai:captureSnip', { callerWindow: 'island' });
      if (res.ok && res.data && !res.data.cancelled) {
        setSnip(res.data);
        setMode('snip');
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : 'Screen-Snip capture failed.');
    }
  };

  const handleCancel = () => {
    const reqId = activeRequestIdRef.current;
    if (reqId) {
      void hostBridge.send('ai:cancelRequest', { requestId: reqId }).catch(() => {});
      activeRequestIdRef.current = null;
      setStreaming(false);
    }
  };

  const handlePromoteToStudio = async () => {
    await hostBridge
      .send('ai:promoteToStudio', {
        mode: mode === 'translate' ? 'translate' : 'chat',
        prompt: prompt.trim(),
        response: responseText.trim(),
        citations,
        proposedActions,
        providerId: usedProvider || aiStatus?.activeProvider,
        modelName: usedModel || aiStatus?.activeModel,
      })
      .catch(() => {});
  };

  const handleSaveToNotes = async () => {
    if (!responseText.trim()) {
      return;
    }

    await hostBridge
      .send('data:crud', {
        entity: 'scratchpad',
        action: 'create',
        title: prompt.trim().slice(0, 40) || 'AI Quick Result',
        content: responseText.trim(),
        pinned: false,
      })
      .then(() => setSavedNote(true))
      .catch(() => {});
  };

  const handleCopy = () => {
    if (!responseText.trim() || !navigator.clipboard?.writeText) {
      return;
    }

    void navigator.clipboard.writeText(responseText).catch(() => {});
    setCopied(true);
    setTimeout(() => setCopied(false), 1500);
  };

  const statusLabel = (() => {
    if (!aiStatus) {
      return settings.aiRoutingMode === 'offlineOnly' ? 'Ollama · Offline' : 'Gemini · Ready';
    }
    if (aiStatus.stateBadge === 'offlineFallback') {
      return `Auto-Offline · ${aiStatus.activeModel}`;
    }
    if (aiStatus.stateBadge === 'offlineLocal') {
      return `Ollama · Offline`;
    }
    if (aiStatus.stateBadge === 'offlineUnavailable') {
      return 'Offline (OCR ready)';
    }
    const provName = aiStatus.activeProvider === 'openaiCompat' ? 'OpenAI' : 'Gemini';
    return `${provName} · Online`;
  })();

  const isStatusOffline =
    aiStatus?.stateBadge === 'offlineFallback' ||
    aiStatus?.stateBadge === 'offlineLocal' ||
    aiStatus?.stateBadge === 'offlineUnavailable';

  const maskOutput = privacyMode && !revealedInPrivacy && (Boolean(responseText) || streaming);

  return (
    <div data-testid="ai-quick-overlay" className="space-y-2 text-zinc-100">
      {/* Compact Header */}
      <div className="flex items-center justify-between gap-2">
        <div className="flex items-center gap-1">
          {(
            [
              { id: 'ai', label: 'AI', Icon: Sparkles },
              { id: 'translate', label: 'Translate', Icon: Languages },
              { id: 'snip', label: 'Snip', Icon: Camera },
            ] as const
          ).map(({ id, label, Icon }) => {
            const active = mode === id;
            return (
              <button
                key={id}
                type="button"
                onClick={() => setMode(id)}
                className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10.5px] font-medium transition-colors ${
                  active ? 'bg-white text-black' : 'bg-white/10 text-white/70 hover:text-white'
                }`}
              >
                <Icon className="h-3 w-3" />
                <span>{label}</span>
              </button>
            );
          })}
        </div>

        <div className="flex items-center gap-1.5">
          <span
            data-testid="ai-overlay-status-pill"
            className="inline-flex items-center gap-1 rounded-full border border-white/10 bg-white/[0.06] px-2 py-0.5 text-[9.5px] text-zinc-300"
          >
            <span
              className={`h-1.5 w-1.5 rounded-full ${
                isStatusOffline ? 'bg-amber-400' : 'bg-emerald-400'
              }`}
            />
            <span className="max-w-[105px] truncate">{statusLabel}</span>
          </span>
          <button
            type="button"
            onClick={() => void handlePromoteToStudio()}
            title="Open in AI Studio"
            className="inline-flex items-center gap-0.5 rounded-full border border-sky-400/30 bg-sky-500/15 px-2 py-0.5 text-[10px] font-medium text-sky-200 hover:bg-sky-500/25"
          >
            <span>Studio</span>
            <ArrowUpRight className="h-3 w-3" />
          </button>
          <button
            type="button"
            aria-label="Close AI overlay"
            onClick={onClose}
            className="rounded-full p-1 text-white/55 hover:bg-white/10 hover:text-white"
          >
            <X className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* Mode controls */}
      {mode === 'translate' && (
        <div className="flex flex-wrap items-center gap-1.5">
          <WorldLanguagePicker
            value={sourceLang}
            onChange={setSourceLang}
            allowAutoDetect
            compact
            ariaLabel="Source language"
          />
          <span className="text-[10px] text-zinc-500">→</span>
          <WorldLanguagePicker
            value={targetLang}
            onChange={setTargetLang}
            compact
            ariaLabel="Target language"
          />
          <select
            aria-label="Translation tone"
            value={tone}
            onChange={(e) => setTone(e.target.value as AiTranslateTone)}
            className="rounded-lg border border-white/15 bg-zinc-900 px-2 py-1 text-[10.5px] text-zinc-200 focus:outline-none"
          >
            {TRANSLATE_TONES.map((t) => (
              <option key={t.id} value={t.id}>
                {t.label}
              </option>
            ))}
          </select>
        </div>
      )}

      {mode === 'snip' && (
        <div className="flex items-center justify-between gap-2 rounded-lg border border-white/10 bg-white/[0.04] px-2.5 py-1.5">
          {snip?.previewDataUrl ? (
            <div className="flex items-center gap-2 min-w-0">
              <img
                src={snip.previewDataUrl}
                alt="Screen snip preview"
                className="h-9 w-14 rounded object-cover border border-white/15"
              />
              <span className="text-[10.5px] text-zinc-300 truncate">
                {snip.width}×{snip.height}px ready
              </span>
            </div>
          ) : (
            <span className="text-[11px] text-zinc-400">Capture region ({settings.hotkeyScreenSnip})</span>
          )}
          <button
            type="button"
            onClick={() => void handleCaptureSnip()}
            className="inline-flex items-center gap-1 rounded-md bg-sky-500/20 px-2 py-1 text-[10.5px] font-medium text-sky-200 hover:bg-sky-500/30"
          >
            <Camera className="h-3 w-3" />
            <span>{snip?.previewDataUrl ? 'Re-snip' : 'Capture Snip'}</span>
          </button>
        </div>
      )}

      {/* Prompt Box */}
      <div className="flex items-end gap-1.5">
        <textarea
          rows={2}
          value={prompt}
          onChange={(e) => setPrompt(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.shiftKey) {
              e.preventDefault();
              void executePrompt();
            }
          }}
          placeholder={
            mode === 'translate'
              ? 'Paste or select text to translate...'
              : mode === 'snip'
                ? 'Optional question (e.g. Translate or Solve)...'
                : 'Ask AI anything...'
          }
          className="flex-1 resize-none rounded-xl border border-white/15 bg-black/45 px-2.5 py-1.5 text-[11.5px] text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
        />
        <div className="flex flex-col gap-1">
          {mode === 'ai' && (
            <button
              type="button"
              aria-pressed={webSearch}
              title="Toggle Web Research"
              onClick={() => setWebSearch((w) => !w)}
              className={`inline-flex items-center justify-center rounded-lg border p-1.5 transition-colors ${
                webSearch
                  ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                  : 'border-white/10 bg-white/[0.06] text-zinc-400 hover:text-white'
              }`}
            >
              <Globe className="h-3.5 w-3.5" />
            </button>
          )}
          {streaming ? (
            <button
              type="button"
              aria-label="Stop generation"
              onClick={handleCancel}
              className="inline-flex items-center justify-center rounded-lg bg-rose-500/25 p-1.5 text-rose-200 hover:bg-rose-500/35"
            >
              <Square className="h-3.5 w-3.5" />
            </button>
          ) : (
            <button
              type="button"
              aria-label="Send AI prompt"
              onClick={() => void executePrompt()}
              className="inline-flex items-center justify-center rounded-lg bg-[#0A84FF] p-1.5 text-white hover:bg-[#1b8eff]"
            >
              <Send className="h-3.5 w-3.5" />
            </button>
          )}
        </div>
      </div>

      {errorMsg && (
        <div className="rounded-lg border border-rose-500/35 bg-rose-500/10 px-2.5 py-1.5 text-[11px] text-rose-200">
          {errorMsg}
        </div>
      )}

      {/* Response Stream */}
      {(responseText || streaming) && (
        <div className="rounded-xl border border-white/10 bg-white/[0.04] p-2.5 space-y-2 max-h-40 overflow-y-auto island-scroll">
          {maskOutput ? (
            <div className="flex items-center justify-between text-[11px] text-amber-200">
              <span>Output hidden while Privacy Mode is active.</span>
              <button
                type="button"
                onClick={() => setRevealedInPrivacy(true)}
                className="inline-flex items-center gap-1 rounded-md bg-white/10 px-2 py-0.5 text-[10.5px] text-white hover:bg-white/20"
              >
                <Eye className="h-3 w-3" />
                <span>Reveal</span>
              </button>
            </div>
          ) : (
            <SafeMarkdownView
              content={responseText || (streaming ? '...' : '')}
              citations={citations}
              proposedActions={proposedActions}
              webSearchDegraded={webSearchDegraded}
              compact
            />
          )}

          {!maskOutput && responseText && (
            <div className="flex items-center justify-between pt-1 border-t border-white/10 text-[10px] text-zinc-400">
              <span className="truncate">
                {isOfflineFallback ? 'Auto-Offline · ' : ''}
                {usedModel || aiStatus?.activeModel || ''}
              </span>
              <div className="flex items-center gap-1.5">
                <button
                  type="button"
                  onClick={handleCopy}
                  className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 hover:bg-white/10 hover:text-white"
                >
                  {copied ? <Check className="h-3 w-3 text-emerald-400" /> : <Copy className="h-3 w-3" />}
                  <span>{copied ? 'Copied' : 'Copy'}</span>
                </button>
                <button
                  type="button"
                  onClick={() => void handleSaveToNotes()}
                  className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 hover:bg-white/10 hover:text-white"
                >
                  <FilePlus2 className="h-3 w-3" />
                  <span>{savedNote ? 'Saved' : 'Save Note'}</span>
                </button>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
