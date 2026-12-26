import { useEffect, useMemo, useRef, useState } from 'react';
import {
  Check,
  Copy,
  Download,
  ExternalLink,
  FileText,
  KeyRound,
  Languages,
  Mic,
  Monitor,
  Play,
  Radio,
  SlidersHorizontal,
  Sparkles,
  Square,
  Subtitles,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiStudioTheme,
  AppLanguage,
  CaptionAudioSourceKind,
  CaptionConfig,
  CaptionEngineKind,
  CaptionLineEntry,
  CaptionOverlayStyle,
  CaptionOverlayTheme,
  CaptionStatusSnapshot,
} from '../bridge/types';
import { wt } from '../i18n/workspaceTranslations';
import { downloadTextFile, formatCaptionsToSrt, getLanguageDisplayName, splitCaptionWordGroups } from '../utils/captionSrt';

export interface LiveCaptionsWorkspaceViewProps {
  language: AppLanguage;
  surfaceTheme: AiStudioTheme;
  onSendToDocument?: (title: string, content: string) => void;
}

type ConfigSubTab = 'engine' | 'audio' | 'style';

const DEFAULT_STYLE: CaptionOverlayStyle = {
  theme: 'spotify',
  fontSizePx: 38,
  maxVisibleLines: 2,
  highlightColor: '#ffffff',
  accentColor: '#38bdf8',
  translationColor: '#e0f2fe',
  backgroundOpacity: 0,
  verticalPosition: 'bottom',
  textAlign: 'center',
  showLanguageBadge: true,
  showTranslation: true,
  fontFamily: 'Plus Jakarta Sans',
  textShadowIntensity: 85,
  displayMode: 'sentence',
  wordsPerChunk: 3,
  autoHideAfterSec: 10,
};

const DEFAULT_CONFIG: CaptionConfig = {
  engine: 'whisperLocal',
  whisperModel: 'large-v3-turbo-q5_0',
  audioSource: 'mic',
  inputDeviceId: null,
  languageMode: 'auto',
  bilingualEnabled: true,
  targetLanguage: 'en',
  customVocabularyPrompt: '',
  silenceThresholdDb: -42,
  chunkPauseMs: 650,
  maxSegmentSeconds: 8,
  overlayPort: 18765,
  style: DEFAULT_STYLE,
};

const SPOKEN_LANG_OPTIONS = [
  { code: 'auto', labelKey: 'ws.captions.autoDetect' as const },
  { code: 'id', label: 'Indonesian (Bahasa)' },
  { code: 'en', label: 'English' },
  { code: 'ja', label: 'Japanese (日本語)' },
  { code: 'ko', label: 'Korean (한국어)' },
  { code: 'zh', label: 'Chinese (中文)' },
  { code: 'ms', label: 'Malay' },
  { code: 'jv', label: 'Javanese' },
  { code: 'es', label: 'Spanish' },
  { code: 'fr', label: 'French' },
  { code: 'de', label: 'German' },
  { code: 'ar', label: 'Arabic' },
  { code: 'vi', label: 'Vietnamese' },
  { code: 'th', label: 'Thai' },
];

const TARGET_LANG_OPTIONS = [
  { code: 'en', label: 'English' },
  { code: 'id', label: 'Indonesian (Bahasa)' },
  { code: 'ja', label: 'Japanese (日本語)' },
  { code: 'ko', label: 'Korean (한국어)' },
  { code: 'zh-CN', label: 'Chinese Simplified' },
  { code: 'zh-TW', label: 'Chinese Traditional' },
  { code: 'ms', label: 'Malay' },
  { code: 'es', label: 'Spanish' },
  { code: 'fr', label: 'French' },
  { code: 'de', label: 'German' },
  { code: 'ar', label: 'Arabic' },
  { code: 'vi', label: 'Vietnamese' },
  { code: 'th', label: 'Thai' },
];

const COLOR_PRESETS = ['#ffffff', '#38bdf8', '#fde047', '#4ade80', '#f472b6', '#e0f2fe'] as const;

export function LiveCaptionsWorkspaceView({
  language,
  surfaceTheme,
  onSendToDocument,
}: LiveCaptionsWorkspaceViewProps) {
  const isLight = surfaceTheme === 'light';

  const [snapshot, setSnapshot] = useState<CaptionStatusSnapshot | null>(null);
  const [config, setConfig] = useState<CaptionConfig>(DEFAULT_CONFIG);
  const [lines, setLines] = useState<CaptionLineEntry[]>([]);
  const [audioLevel, setAudioLevel] = useState(0);
  const [activeSubTab, setActiveSubTab] = useState<ConfigSubTab>('engine');
  const [busyAction, setBusyAction] = useState<string | null>(null);
  const [errorBanner, setErrorBanner] = useState<string | null>(null);
  const [copiedUrl, setCopiedUrl] = useState(false);
  const [copiedFeed, setCopiedFeed] = useState(false);
  const [exportedSrt, setExportedSrt] = useState(false);
  const [groqKeyDraft, setGroqKeyDraft] = useState('');
  const [deepgramKeyDraft, setDeepgramKeyDraft] = useState('');
  const [vocabDraft, setVocabDraft] = useState('');
  const configRevisionRef = useRef(0);

  const applySnapshot = (next: CaptionStatusSnapshot) => {
    setSnapshot(next);
    setConfig(next.config);
    setLines(next.recentLines ?? []);
    setAudioLevel(next.audioLevel ?? 0);
    setVocabDraft(next.config.customVocabularyPrompt ?? '');
    if (next.statusMessage && next.state === 'error') {
      setErrorBanner(next.statusMessage);
    } else if (next.state !== 'error') {
      setErrorBanner(null);
    }
  };

  useEffect(() => {
    let cancelled = false;
    void hostBridge
      .send('captions:getState', {})
      .then((res) => {
        if (!cancelled && res.ok && res.data) {
          applySnapshot(res.data);
        }
      })
      .catch(() => {});

    const unsub = hostBridge.subscribe((msg) => {
      if (msg.type === 'captions:state') {
        const incoming = msg.payload;
        setSnapshot(incoming);
        setConfig(incoming.config);
        setAudioLevel(incoming.audioLevel ?? 0);
        if (incoming.recentLines) {
          setLines(incoming.recentLines);
        }
        if (incoming.state === 'error' && incoming.statusMessage) {
          setErrorBanner(incoming.statusMessage);
        } else if (incoming.state !== 'error') {
          setErrorBanner(null);
        }
      } else if (msg.type === 'captions:level') {
        setAudioLevel(msg.payload.audioLevel ?? 0);
      } else if (msg.type === 'captions:line') {
        const entry = msg.payload;
        setLines((prev) => {
          const idx = prev.findIndex((l) => l.id === entry.id);
          if (idx >= 0) {
            const copy = prev.slice();
            copy[idx] = entry;
            return copy;
          }
          return [...prev.slice(-79), entry];
        });
      }
    });

    return () => {
      cancelled = true;
      unsub();
    };
  }, []);

  const persistConfig = async (patch: Partial<CaptionConfig>) => {
    const rev = ++configRevisionRef.current;
    const nextConfig: CaptionConfig = {
      ...config,
      ...patch,
      style: patch.style ? { ...config.style, ...patch.style } : config.style,
    };
    setConfig(nextConfig);
    try {
      const res = await hostBridge.send('captions:updateConfig', { config: nextConfig });
      if (rev !== configRevisionRef.current) {
        return;
      }
      if (res.ok && res.data) {
        applySnapshot(res.data);
      } else if (!res.ok && res.errorMessage) {
        setErrorBanner(res.errorMessage);
      }
    } catch (err) {
      if (rev === configRevisionRef.current) {
        setErrorBanner(err instanceof Error ? err.message : String(err));
      }
    }
  };

  const updateStyle = (patch: Partial<CaptionOverlayStyle>) => {
    void persistConfig({ style: { ...config.style, ...patch } });
  };

  const handleToggleRun = async () => {
    const running = snapshot?.isRunning ?? false;
    setBusyAction(running ? 'stop' : 'start');
    setErrorBanner(null);
    try {
      const res = running
        ? await hostBridge.send('captions:stop', {})
        : await hostBridge.send('captions:start', {});
      if (res.ok && res.data) {
        applySnapshot(res.data);
      } else if (!res.ok) {
        setErrorBanner(res.errorMessage ?? 'Unable to toggle Live Captions.');
      }
    } catch (err) {
      setErrorBanner(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyAction(null);
    }
  };

  const handleCopyOverlayUrl = async () => {
    const url = snapshot?.overlayUrl || `http://127.0.0.1:${config.overlayPort}/subtitle-overlay`;
    try {
      await navigator.clipboard.writeText(url);
      setCopiedUrl(true);
      setTimeout(() => setCopiedUrl(false), 1800);
    } catch {
      // Clipboard fallback in constrained WebView environments.
    }
  };

  const handleSendTest = async () => {
    setBusyAction('test');
    try {
      const res = await hostBridge.send('captions:sendTest', {});
      if (res.ok && res.data) {
        const entry = res.data;
        setLines((prev) => {
          if (prev.some((l) => l.id === entry.id)) {
            return prev;
          }
          return [...prev.slice(-79), entry];
        });
      }
    } finally {
      setBusyAction(null);
    }
  };

  const handleDownloadModel = async (modelId: string) => {
    setBusyAction(`dl-${modelId}`);
    setErrorBanner(null);
    try {
      const res = await hostBridge.send('captions:downloadModel', { modelId });
      if (res.ok && res.data) {
        applySnapshot(res.data);
      } else if (!res.ok) {
        setErrorBanner(res.errorMessage ?? 'Model download failed.');
      }
    } catch (err) {
      setErrorBanner(err instanceof Error ? err.message : String(err));
    } finally {
      setBusyAction(null);
    }
  };

  const handleDeleteModel = async (modelId: string) => {
    const res = await hostBridge.send('captions:deleteModel', { modelId }).catch(() => null);
    if (res?.ok && res.data) {
      applySnapshot(res.data);
    }
  };

  const handleSaveApiKey = async (provider: 'groq' | 'deepgram') => {
    const raw = provider === 'groq' ? groqKeyDraft : deepgramKeyDraft;
    setBusyAction(`key-${provider}`);
    try {
      const res = await hostBridge.send('captions:saveApiKey', { provider, apiKey: raw });
      if (res.ok && res.data) {
        applySnapshot(res.data);
        if (provider === 'groq') {
          setGroqKeyDraft('');
        } else {
          setDeepgramKeyDraft('');
        }
      }
    } finally {
      setBusyAction(null);
    }
  };

  const handleCopyAllTranscript = async () => {
    const text = lines
      .map((l) => (l.translatedText ? `[${l.detectedLanguageLabel}] ${l.originalText}\n-> ${l.translatedText}` : `[${l.detectedLanguageLabel}] ${l.originalText}`))
      .join('\n\n');
    if (!text) {
      return;
    }
    try {
      await navigator.clipboard.writeText(text);
      setCopiedFeed(true);
      setTimeout(() => setCopiedFeed(false), 1800);
    } catch {
      // Ignore clipboard failures in tests.
    }
  };

  const handleExportSrt = async () => {
    const srt = formatCaptionsToSrt(lines);
    if (!srt) {
      return;
    }
    const baseName = `mypartner-subtitles-${new Date().toISOString().slice(0, 10)}`;
    try {
      const res = await hostBridge.send('ai:exportDocument', {
        format: 'srt',
        title: baseName,
        content: srt,
      });
      if (res.ok) {
        if (!res.data?.cancelled) {
          setExportedSrt(true);
          setTimeout(() => setExportedSrt(false), 2000);
        }
        return;
      }
      if (typeof window !== 'undefined' && !window.chrome?.webview) {
        downloadTextFile(`${baseName}.srt`, srt);
        return;
      }
      setErrorBanner(res.errorMessage ?? 'Unable to export SRT subtitle file.');
    } catch (err) {
      if (typeof window !== 'undefined' && !window.chrome?.webview) {
        downloadTextFile(`${baseName}.srt`, srt);
        return;
      }
      setErrorBanner(err instanceof Error ? err.message : String(err));
    }
  };

  const handleSendFeedToDocument = () => {
    if (!onSendToDocument || lines.length === 0) {
      return;
    }
    const markdown = lines
      .map((l) => {
        const time = new Date(l.timestampMs).toLocaleTimeString();
        return l.translatedText
          ? `- **${time} [${l.detectedLanguageLabel}]** ${l.originalText}\n  - _${l.translatedText}_`
          : `- **${time} [${l.detectedLanguageLabel}]** ${l.originalText}`;
      })
      .join('\n');
    onSendToDocument(`Live Transcript (${new Date().toLocaleDateString()})`, `# Live Transcript\n\n${markdown}`);
  };

  const isRunning = snapshot?.isRunning ?? false;
  const overlayUrl = snapshot?.overlayUrl || `http://127.0.0.1:${config.overlayPort}/subtitle-overlay`;
  const previewLines = useMemo(
    () => lines.slice(-Math.max(1, Math.min(3, config.style.maxVisibleLines))),
    [lines, config.style.maxVisibleLines],
  );
  const [previewWordStep, setPreviewWordStep] = useState(0);
  const activePreviewLine = previewLines.length > 0 ? previewLines[previewLines.length - 1] : null;
  const activePreviewGroups = useMemo(
    () =>
      activePreviewLine && config.style.displayMode === 'words'
        ? splitCaptionWordGroups(activePreviewLine.originalText, config.style.wordsPerChunk)
        : [],
    [activePreviewLine, config.style.displayMode, config.style.wordsPerChunk],
  );

  useEffect(() => {
    setPreviewWordStep(0);
    if (config.style.displayMode !== 'words' || activePreviewGroups.length <= 1 || !activePreviewLine) {
      return;
    }

    const stepMs = Math.max(280, Math.min(800, Math.round((activePreviewLine.durationMs || 2200) / activePreviewGroups.length)));
    const timer = setInterval(() => {
      setPreviewWordStep((prev) => (prev + 1 < activePreviewGroups.length ? prev + 1 : 0));
    }, stepMs);
    return () => clearInterval(timer);
  }, [activePreviewLine?.id, activePreviewLine?.originalText, activePreviewLine?.durationMs, activePreviewGroups.length, config.style.displayMode, config.style.wordsPerChunk]);
  const meterPct = Math.round(Math.min(1, Math.max(0, audioLevel)) * 100);
  const stateLabel = (() => {
    switch (snapshot?.state) {
      case 'starting':
        return wt(language, 'ws.captions.starting');
      case 'downloadingModel':
        return wt(language, 'ws.captions.downloading');
      case 'transcribing':
        return wt(language, 'ws.captions.transcribing');
      case 'listening':
        return wt(language, 'ws.captions.listening');
      case 'error':
        return wt(language, 'ws.captions.error');
      default:
        return wt(language, 'ws.captions.idle');
    }
  })();

  const cardText = isLight ? 'text-zinc-900' : 'text-zinc-100';
  const mutedText = isLight ? 'text-zinc-600' : 'text-zinc-400';
  const inputBg = isLight
    ? 'border-black/10 bg-white/75 text-zinc-900 placeholder:text-zinc-500'
    : 'border-white/15 bg-black/25 text-zinc-100 placeholder:text-zinc-500';

  return (
    <div className="studio-scroll flex-1 min-h-0 overflow-y-auto pr-1 space-y-3">
      {/* Top Action & Live Meter Header */}
      <div className="studio-card rounded-2xl p-3.5 flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0 flex items-center gap-3">
          <div
            className={`h-10 w-10 rounded-xl flex items-center justify-center shrink-0 ${
              isRunning
                ? 'bg-rose-500/20 text-rose-400 ring-1 ring-rose-400/40'
                : isLight
                  ? 'bg-sky-500/15 text-sky-600'
                  : 'bg-sky-500/20 text-sky-400'
            }`}
          >
            <Subtitles className="h-5 w-5" />
          </div>
          <div className="min-w-0">
            <div className="flex items-center gap-2 flex-wrap">
              <h2 className={`text-[14px] font-semibold tracking-tight ${cardText}`}>
                {wt(language, 'ws.captions.title')}
              </h2>
              <span
                className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10px] font-semibold ${
                  isRunning
                    ? 'bg-emerald-500/20 text-emerald-400'
                    : isLight
                      ? 'bg-black/[0.06] text-zinc-700'
                      : 'bg-white/10 text-zinc-300'
                }`}
              >
                <span className={`h-1.5 w-1.5 rounded-full ${isRunning ? 'bg-emerald-400 animate-pulse' : 'bg-zinc-400'}`} />
                {stateLabel}
              </span>
              {snapshot?.activeBackend && (
                <span className="rounded-full bg-sky-500/15 px-2 py-0.5 text-[10px] font-medium text-sky-400">
                  {snapshot.activeBackend}
                </span>
              )}
              {snapshot?.detectedLanguage && snapshot.detectedLanguage !== 'auto' && (
                <span className="rounded-full bg-violet-500/20 px-2 py-0.5 text-[10px] font-semibold uppercase text-violet-300">
                  {snapshot.detectedLanguage}
                </span>
              )}
            </div>
            <p className={`text-[11px] mt-0.5 ${mutedText}`}>{wt(language, 'ws.captions.subtitle')}</p>
          </div>
        </div>

        <div className="flex items-center gap-2.5">
          {/* Audio Input Meter */}
          <div className="flex flex-col items-end gap-1 min-w-[96px]">
            <div className={`text-[10px] font-medium ${mutedText}`}>
              Audio {isRunning ? `${meterPct}%` : '—'}
            </div>
            <div className={`h-1.5 w-24 rounded-full overflow-hidden ${isLight ? 'bg-black/10' : 'bg-white/10'}`}>
              <div
                className="h-full rounded-full bg-gradient-to-r from-emerald-400 via-sky-400 to-rose-400 transition-all duration-100"
                style={{ width: `${isRunning ? Math.max(4, meterPct) : 0}%` }}
              />
            </div>
          </div>

          <button
            type="button"
            data-testid="captions-toggle-btn"
            disabled={busyAction === 'start' || busyAction === 'stop'}
            onClick={() => void handleToggleRun()}
            className={`cursor-pointer inline-flex items-center gap-1.5 rounded-full px-4 py-2 text-[12px] font-semibold transition-all active:scale-95 ${
              isRunning
                ? 'bg-rose-500 hover:bg-rose-600 text-white shadow-sm'
                : 'bg-sky-500 hover:bg-sky-600 text-white shadow-sm'
            } disabled:opacity-60`}
          >
            {isRunning ? <Square className="h-3.5 w-3.5 fill-current" /> : <Play className="h-3.5 w-3.5 fill-current" />}
            <span>{isRunning ? wt(language, 'ws.captions.stop') : wt(language, 'ws.captions.start')}</span>
          </button>
        </div>
      </div>

      {/* Model Download Progress or Error */}
      {snapshot?.modelDownloadingId && snapshot.modelDownloadProgress !== null && snapshot.modelDownloadProgress !== undefined && (
        <div className="studio-card rounded-xl px-3.5 py-2.5 space-y-1.5">
          <div className="flex items-center justify-between text-[11px]">
            <span className={`font-medium ${cardText}`}>
              {wt(language, 'ws.captions.downloading')}: {snapshot.modelDownloadingId}
            </span>
            <span className="font-semibold text-sky-400 tabular-nums">
              {Math.round(snapshot.modelDownloadProgress * 100)}%
            </span>
          </div>
          <div className={`h-1.5 w-full rounded-full overflow-hidden ${isLight ? 'bg-black/10' : 'bg-white/10'}`}>
            <div
              className="h-full bg-sky-400 transition-all duration-150"
              style={{ width: `${Math.round(snapshot.modelDownloadProgress * 100)}%` }}
            />
          </div>
        </div>
      )}

      {errorBanner && (
        <div className="rounded-xl border border-rose-500/35 bg-rose-500/15 px-3.5 py-2 text-[11.5px] text-rose-200 flex items-center justify-between gap-2">
          <span>{errorBanner}</span>
          <button type="button" onClick={() => setErrorBanner(null)} className="text-xs underline">
            OK
          </button>
        </div>
      )}

      {/* OBS / TikTok LIVE Studio Overlay URL & Interactive Preview Stage */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-3">
        <div className="studio-card rounded-2xl p-3.5 lg:col-span-5 flex flex-col justify-between gap-3">
          <div className="space-y-2">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5">
                <Radio className="h-4 w-4 text-sky-400 shrink-0" />
                <span className={`text-[12.5px] font-semibold ${cardText}`}>
                  {wt(language, 'ws.captions.obsTitle')}
                </span>
              </div>
              <span
                data-testid="captions-obs-clients"
                className={`rounded-full px-2 py-0.5 text-[10px] font-medium ${
                  (snapshot?.overlayConnectedClients ?? 0) > 0
                    ? 'bg-emerald-500/20 text-emerald-400'
                    : isLight
                      ? 'bg-black/[0.06] text-zinc-600'
                      : 'bg-white/10 text-zinc-400'
                }`}
              >
                {wt(language, 'ws.captions.connectedObs', { count: snapshot?.overlayConnectedClients ?? 0 })}
              </span>
            </div>

            <div className={`rounded-xl border px-2.5 py-2 font-mono text-[11px] break-all select-all ${inputBg}`}>
              {overlayUrl}
            </div>
            <p className={`text-[10.5px] leading-relaxed ${mutedText}`}>{wt(language, 'ws.captions.obsHint')}</p>
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <button
              type="button"
              data-testid="captions-copy-url-btn"
              onClick={() => void handleCopyOverlayUrl()}
              className="cursor-pointer inline-flex items-center gap-1.5 rounded-xl bg-sky-500 hover:bg-sky-600 px-3 py-1.5 text-[11px] font-semibold text-white transition-colors"
            >
              {copiedUrl ? <Check className="h-3.5 w-3.5" /> : <Copy className="h-3.5 w-3.5" />}
              <span>{copiedUrl ? wt(language, 'ws.captions.copiedUrl') : wt(language, 'ws.captions.copyUrl')}</span>
            </button>

            <button
              type="button"
              data-testid="captions-test-btn"
              disabled={busyAction === 'test'}
              onClick={() => void handleSendTest()}
              className={`cursor-pointer inline-flex items-center gap-1.5 rounded-xl border px-2.5 py-1.5 text-[11px] font-medium transition-colors ${
                isLight
                  ? 'border-black/10 bg-white/80 text-zinc-800 hover:bg-white'
                  : 'border-white/15 bg-white/[0.08] text-zinc-100 hover:bg-white/15'
              }`}
            >
              <Sparkles className="h-3.5 w-3.5 text-amber-400" />
              <span>{wt(language, 'ws.captions.sendTest')}</span>
            </button>

            <button
              type="button"
              onClick={() => void hostBridge.send('app:openExternalLink', { url: overlayUrl }).catch(() => {})}
              className={`cursor-pointer inline-flex items-center gap-1 rounded-xl border px-2.5 py-1.5 text-[11px] font-medium transition-colors ${
                isLight
                  ? 'border-black/10 bg-white/70 text-zinc-700 hover:bg-white'
                  : 'border-white/15 bg-white/[0.06] text-zinc-200 hover:bg-white/12'
              }`}
            >
              <ExternalLink className="h-3 w-3" />
              <span>{wt(language, 'ws.captions.openPreview')}</span>
            </button>
          </div>
        </div>

        {/* Live Spotify-Style Overlay Preview Stage */}
        <div
          data-testid="captions-preview-stage"
          className="lg:col-span-7 rounded-2xl border border-white/15 bg-gradient-to-br from-[#0b1020] via-[#10182b] to-[#0b1220] p-3.5 flex flex-col justify-between min-h-[168px] relative overflow-hidden"
        >
          <div className="flex items-center justify-between text-[10.5px] text-white/55">
            <span>{wt(language, 'ws.captions.previewTitle')}</span>
            <span className="uppercase tracking-wider text-sky-300/80">{config.style.theme}</span>
          </div>

          <div
            className={`flex-1 flex flex-col py-2 ${
              config.style.verticalPosition === 'top'
                ? 'justify-start'
                : config.style.verticalPosition === 'center'
                  ? 'justify-center'
                  : 'justify-end'
            }`}
          >
            {previewLines.length === 0 ? (
              <p className="text-center text-[11.5px] text-white/45 py-4">
                {wt(language, 'ws.captions.previewWaiting')}
              </p>
            ) : (
              <div className="space-y-2">
                {previewLines.map((item, idx) => {
                  const isActive = idx === previewLines.length - 1;
                  const alignClass =
                    config.style.textAlign === 'left'
                      ? 'items-start text-left'
                      : config.style.textAlign === 'right'
                        ? 'items-end text-right'
                        : 'items-center text-center';
                  const pillAlpha =
                    config.style.theme === 'minimal'
                      ? Math.max(0.58, config.style.backgroundOpacity / 100)
                      : config.style.backgroundOpacity / 100;
                  const scaledSize = Math.round(config.style.fontSizePx * 0.48);

                  return (
                    <div
                      key={item.id}
                      className={`flex flex-col ${alignClass} transition-all duration-300 ${
                        isActive ? 'opacity-100 scale-100' : 'opacity-45 scale-90'
                      }`}
                    >
                      <div
                        className={`inline-flex flex-col gap-0.5 rounded-xl px-3 py-1 ${
                          config.style.theme === 'minimal' ? 'border border-white/15' : ''
                        }`}
                        style={{ backgroundColor: `rgba(10, 14, 22, ${pillAlpha})` }}
                      >
                        <div className="inline-flex items-baseline gap-1.5 flex-wrap">
                          {config.style.showLanguageBadge && item.detectedLanguageLabel && (
                            <span
                              className="rounded-full px-1.5 py-0.5 text-[9px] font-extrabold uppercase text-slate-950"
                              style={{ backgroundColor: config.style.accentColor }}
                            >
                              {item.detectedLanguageLabel}
                            </span>
                          )}
                          <span
                            className="font-bold leading-snug"
                            style={{
                              fontSize: `${scaledSize}px`,
                              color: config.style.theme === 'karaoke' && isActive ? config.style.accentColor : config.style.highlightColor,
                              textShadow: `0 2px 8px rgba(0,0,0,${(config.style.textShadowIntensity / 100) * 0.9})`,
                            }}
                          >
                            {isActive && config.style.displayMode === 'words' && activePreviewGroups.length > 0
                              ? (activePreviewGroups[Math.min(activePreviewGroups.length - 1, previewWordStep)] ?? item.originalText)
                              : item.originalText}
                          </span>
                        </div>
                        {config.style.showTranslation && item.translatedText && (
                          <div
                            className="text-[12px] font-medium"
                            style={{ color: config.style.translationColor }}
                          >
                            {item.translatedText}
                          </div>
                        )}
                      </div>
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        </div>
      </div>

      {/* Config Tabs + Live Transcript Feed */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-3">
        {/* Left: Configuration Studio */}
        <div className="studio-card rounded-2xl p-3.5 lg:col-span-7 space-y-3">
          <div className={`flex items-center gap-1 border-b pb-2 ${isLight ? 'border-black/10' : 'border-white/10'}`}>
            {(
              [
                { id: 'engine', label: wt(language, 'ws.captions.tabEngine'), Icon: Sparkles },
                { id: 'audio', label: wt(language, 'ws.captions.tabAudio'), Icon: Mic },
                { id: 'style', label: wt(language, 'ws.captions.tabStyle'), Icon: SlidersHorizontal },
              ] as const
            ).map(({ id, label, Icon }) => {
              const active = activeSubTab === id;
              return (
                <button
                  key={id}
                  type="button"
                  onClick={() => setActiveSubTab(id)}
                  className={`cursor-pointer inline-flex items-center gap-1.5 rounded-full px-3 py-1 text-[11px] font-medium transition-colors ${
                    active
                      ? 'studio-active-pill'
                      : isLight
                        ? 'text-zinc-700 hover:bg-black/[0.06]'
                        : 'text-zinc-300 hover:bg-white/[0.08]'
                  }`}
                >
                  <Icon className="h-3.5 w-3.5" />
                  <span>{label}</span>
                </button>
              );
            })}
          </div>

          {activeSubTab === 'engine' && (
            <div className="space-y-3">
              <div>
                <div className={`text-[11px] font-semibold mb-1.5 ${cardText}`}>
                  {wt(language, 'ws.captions.engineLabel')}
                </div>
                <div className="grid grid-cols-3 gap-1.5">
                  {(
                    [
                      { id: 'whisperLocal', label: wt(language, 'ws.captions.engineLocal') },
                      { id: 'groqCloud', label: wt(language, 'ws.captions.engineGroq') },
                      { id: 'deepgramCloud', label: wt(language, 'ws.captions.engineDeepgram') },
                    ] as Array<{ id: CaptionEngineKind; label: string }>
                  ).map((item) => (
                    <button
                      key={item.id}
                      type="button"
                      onClick={() => void persistConfig({ engine: item.id })}
                      className={`cursor-pointer rounded-xl border px-2.5 py-2 text-[11px] font-medium text-left transition-colors ${
                        config.engine === item.id
                          ? 'border-sky-400 bg-sky-500/20 text-sky-300'
                          : isLight
                            ? 'border-black/10 bg-white/60 text-zinc-800 hover:bg-white'
                            : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/[0.08]'
                      }`}
                    >
                      {item.label}
                    </button>
                  ))}
                </div>
              </div>

              {config.engine === 'whisperLocal' && (
                <div className="space-y-1.5">
                  <div className={`text-[11px] font-semibold ${cardText}`}>
                    {wt(language, 'ws.captions.modelsTitle')}
                  </div>
                  <div className="space-y-1.5">
                    {(snapshot?.models ?? []).map((model) => {
                      const selected = config.whisperModel === model.id;
                      const downloading = snapshot?.modelDownloadingId === model.id;
                      return (
                        <div
                          key={model.id}
                          className={`rounded-xl border px-2.5 py-2 flex items-center justify-between gap-2 ${
                            selected
                              ? 'border-sky-400/60 bg-sky-500/10'
                              : isLight
                                ? 'border-black/10 bg-white/55'
                                : 'border-white/10 bg-white/[0.03]'
                          }`}
                        >
                          <div className="min-w-0">
                            <div className="flex items-center gap-1.5 flex-wrap">
                              <span className={`text-[11.5px] font-medium ${cardText}`}>{model.displayName}</span>
                              {model.recommended && (
                                <span className="rounded-full bg-amber-500/20 px-1.5 py-0.5 text-[9.5px] font-semibold text-amber-400">
                                  {wt(language, 'ws.captions.recommended')}
                                </span>
                              )}
                              {model.installed && (
                                <span className="rounded-full bg-emerald-500/20 px-1.5 py-0.5 text-[9.5px] font-semibold text-emerald-400">
                                  {wt(language, 'ws.captions.installed')}
                                </span>
                              )}
                            </div>
                          </div>
                          <div className="flex items-center gap-1 shrink-0">
                            <button
                              type="button"
                              onClick={() => void persistConfig({ whisperModel: model.id })}
                              className={`cursor-pointer rounded-lg px-2 py-1 text-[10.5px] font-medium ${
                                selected
                                  ? 'bg-sky-500 text-white'
                                  : isLight
                                    ? 'bg-black/[0.07] text-zinc-800'
                                    : 'bg-white/10 text-zinc-200'
                              }`}
                            >
                              {wt(language, 'ws.captions.selectModel')}
                            </button>
                            {!model.installed ? (
                              <button
                                type="button"
                                disabled={downloading || busyAction !== null}
                                onClick={() => void handleDownloadModel(model.id)}
                                className="cursor-pointer inline-flex items-center gap-1 rounded-lg bg-emerald-500/20 hover:bg-emerald-500/30 px-2 py-1 text-[10.5px] font-semibold text-emerald-400 disabled:opacity-50"
                              >
                                <Download className="h-3 w-3" />
                                <span>{downloading ? '...' : wt(language, 'ws.captions.downloadModel')}</span>
                              </button>
                            ) : (
                              <button
                                type="button"
                                aria-label={`${wt(language, 'ws.captions.deleteModel')} ${model.id}`}
                                onClick={() => void handleDeleteModel(model.id)}
                                className="cursor-pointer rounded-lg p-1 text-rose-400 hover:bg-rose-500/15"
                              >
                                <Trash2 className="h-3.5 w-3.5" />
                              </button>
                            )}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                </div>
              )}

              {(config.engine === 'groqCloud' || config.engine === 'deepgramCloud') && (
                <div className="space-y-2">
                  <div className="flex items-center justify-between">
                    <span className={`text-[11px] font-semibold inline-flex items-center gap-1 ${cardText}`}>
                      <KeyRound className="h-3.5 w-3.5 text-sky-400" />
                      {config.engine === 'groqCloud' ? 'Groq ' : 'Deepgram '}
                      {wt(language, 'ws.captions.apiKeyLabel')}
                    </span>
                    {(config.engine === 'groqCloud' ? snapshot?.hasGroqApiKey : snapshot?.hasDeepgramApiKey) && (
                      <span className="rounded-full bg-emerald-500/20 px-2 py-0.5 text-[10px] font-semibold text-emerald-400">
                        {wt(language, 'ws.captions.apiKeySaved')}
                      </span>
                    )}
                  </div>
                  <div className="flex items-center gap-2">
                    <input
                      type="password"
                      value={config.engine === 'groqCloud' ? groqKeyDraft : deepgramKeyDraft}
                      onChange={(e) =>
                        config.engine === 'groqCloud'
                          ? setGroqKeyDraft(e.target.value)
                          : setDeepgramKeyDraft(e.target.value)
                      }
                      placeholder={config.engine === 'groqCloud' ? 'gsk_...' : 'dg_...'}
                      className={`flex-1 rounded-xl border px-3 py-1.5 text-[11.5px] focus:outline-none ${inputBg}`}
                    />
                    <button
                      type="button"
                      onClick={() => void handleSaveApiKey(config.engine === 'groqCloud' ? 'groq' : 'deepgram')}
                      className="cursor-pointer rounded-xl bg-sky-500 hover:bg-sky-600 px-3 py-1.5 text-[11px] font-semibold text-white"
                    >
                      {wt(language, 'ws.captions.saveKey')}
                    </button>
                  </div>
                </div>
              )}

              <div>
                <div className={`text-[11px] font-semibold mb-1 ${cardText}`}>
                  {wt(language, 'ws.captions.vocabLabel')}
                </div>
                <textarea
                  rows={2}
                  value={vocabDraft}
                  onChange={(e) => setVocabDraft(e.target.value)}
                  onBlur={() => {
                    if (vocabDraft !== config.customVocabularyPrompt) {
                      void persistConfig({ customVocabularyPrompt: vocabDraft });
                    }
                  }}
                  placeholder={wt(language, 'ws.captions.vocabPlaceholder')}
                  className={`w-full rounded-xl border px-2.5 py-1.5 text-[11.5px] focus:outline-none ${inputBg}`}
                />
              </div>
            </div>
          )}

          {activeSubTab === 'audio' && (
            <div className="space-y-3">
              <div>
                <div className={`text-[11px] font-semibold mb-1.5 ${cardText}`}>
                  {wt(language, 'ws.captions.audioSourceLabel')}
                </div>
                <div className="grid grid-cols-3 gap-1.5">
                  {(
                    [
                      { id: 'mic', label: wt(language, 'ws.captions.sourceMic'), Icon: Mic },
                      { id: 'system', label: wt(language, 'ws.captions.sourceSystem'), Icon: Monitor },
                      { id: 'both', label: wt(language, 'ws.captions.sourceBoth'), Icon: Radio },
                    ] as Array<{ id: CaptionAudioSourceKind; label: string; Icon: typeof Mic }>
                  ).map(({ id, label, Icon }) => (
                    <button
                      key={id}
                      type="button"
                      onClick={() => void persistConfig({ audioSource: id })}
                      className={`cursor-pointer rounded-xl border px-2.5 py-2 text-[11px] font-medium flex items-center gap-1.5 transition-colors ${
                        config.audioSource === id
                          ? 'border-sky-400 bg-sky-500/20 text-sky-300'
                          : isLight
                            ? 'border-black/10 bg-white/60 text-zinc-800 hover:bg-white'
                            : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/[0.08]'
                      }`}
                    >
                      <Icon className="h-3.5 w-3.5 shrink-0" />
                      <span>{label}</span>
                    </button>
                  ))}
                </div>
              </div>

              {config.audioSource !== 'system' && (
                <div>
                  <label className={`block text-[11px] font-semibold mb-1 ${cardText}`}>
                    {wt(language, 'ws.captions.micDeviceLabel')}
                  </label>
                  <select
                    value={config.inputDeviceId ?? ''}
                    onChange={(e) => void persistConfig({ inputDeviceId: e.target.value || null })}
                    className={`w-full rounded-xl border px-2.5 py-1.5 text-[11.5px] focus:outline-none ${inputBg}`}
                  >
                    <option value="">{wt(language, 'ws.captions.defaultDevice')}</option>
                    {(snapshot?.inputDevices ?? []).map((dev) => (
                      <option key={dev.id} value={dev.id}>
                        {dev.name} {dev.isDefault ? '(Default)' : ''}
                      </option>
                    ))}
                  </select>
                </div>
              )}

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
                <div>
                  <label className={`block text-[11px] font-semibold mb-1 ${cardText}`}>
                    {wt(language, 'ws.captions.spokenLangLabel')}
                  </label>
                  <select
                    value={config.languageMode}
                    onChange={(e) => void persistConfig({ languageMode: e.target.value })}
                    className={`w-full rounded-xl border px-2.5 py-1.5 text-[11.5px] focus:outline-none ${inputBg}`}
                  >
                    {SPOKEN_LANG_OPTIONS.map((opt) => (
                      <option key={opt.code} value={opt.code}>
                        {'labelKey' in opt && opt.labelKey ? wt(language, opt.labelKey) : opt.label}
                      </option>
                    ))}
                  </select>
                </div>

                <div>
                  <label className={`block text-[11px] font-semibold mb-1 ${cardText}`}>
                    {wt(language, 'ws.captions.targetLangLabel')}
                  </label>
                  <select
                    value={config.targetLanguage}
                    disabled={!config.bilingualEnabled}
                    onChange={(e) => void persistConfig({ targetLanguage: e.target.value })}
                    className={`w-full rounded-xl border px-2.5 py-1.5 text-[11.5px] focus:outline-none disabled:opacity-50 ${inputBg}`}
                  >
                    {TARGET_LANG_OPTIONS.map((opt) => (
                      <option key={opt.code} value={opt.code}>
                        {opt.label}
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <label className={`flex items-center justify-between rounded-xl border px-3 py-2 cursor-pointer ${isLight ? 'border-black/10' : 'border-white/10'}`}>
                <span className={`text-[11.5px] font-medium inline-flex items-center gap-1.5 ${cardText}`}>
                  <Languages className="h-3.5 w-3.5 text-sky-400" />
                  {wt(language, 'ws.captions.bilingualLabel')}
                </span>
                <input
                  type="checkbox"
                  checked={config.bilingualEnabled}
                  onChange={(e) => void persistConfig({ bilingualEnabled: e.target.checked })}
                  className="accent-sky-500 h-4 w-4"
                />
              </label>

              {/* Reveal Cadence: Per Sentence vs Per N Words */}
              <div className={`space-y-2 rounded-xl border p-2.5 ${isLight ? 'border-black/10' : 'border-white/10'}`}>
                <div className={`text-[11px] font-semibold ${cardText}`}>
                  {wt(language, 'ws.captions.displayModeLabel')}
                </div>
                <div className="grid grid-cols-2 gap-1.5">
                  <button
                    type="button"
                    data-testid="captions-cadence-sentence"
                    onClick={() => updateStyle({ displayMode: 'sentence' })}
                    className={`cursor-pointer rounded-xl border px-2.5 py-2 text-left transition-colors ${
                      config.style.displayMode !== 'words'
                        ? isLight
                          ? 'border-sky-500 bg-sky-500/15 text-sky-900'
                          : 'border-sky-400 bg-sky-500/20 text-sky-200'
                        : isLight
                          ? 'border-black/10 bg-white/60 text-zinc-800'
                          : 'border-white/10 bg-white/[0.04] text-zinc-300'
                    }`}
                  >
                    <div className="text-[11px] font-semibold">{wt(language, 'ws.captions.modeSentence')}</div>
                    <div className="text-[9.5px] opacity-75">{wt(language, 'ws.captions.modeSentenceHint')}</div>
                  </button>
                  <button
                    type="button"
                    data-testid="captions-cadence-words"
                    onClick={() => updateStyle({ displayMode: 'words' })}
                    className={`cursor-pointer rounded-xl border px-2.5 py-2 text-left transition-colors ${
                      config.style.displayMode === 'words'
                        ? isLight
                          ? 'border-sky-500 bg-sky-500/15 text-sky-900'
                          : 'border-sky-400 bg-sky-500/20 text-sky-200'
                        : isLight
                          ? 'border-black/10 bg-white/60 text-zinc-800'
                          : 'border-white/10 bg-white/[0.04] text-zinc-300'
                    }`}
                  >
                    <div className="text-[11px] font-semibold">{wt(language, 'ws.captions.modeWords')}</div>
                    <div className="text-[9.5px] opacity-75">{wt(language, 'ws.captions.modeWordsHint')}</div>
                  </button>
                </div>

                {config.style.displayMode === 'words' && (
                  <div className="pt-1 space-y-1.5">
                    <div className="flex items-center justify-between text-[10.5px]">
                      <span className={mutedText}>{wt(language, 'ws.captions.wordsPerChunkLabel')}</span>
                      <span className={`font-semibold ${cardText}`}>
                        {wt(language, 'ws.captions.wordsUnit', { count: config.style.wordsPerChunk })}
                      </span>
                    </div>
                    <div className="flex items-center gap-2">
                      <input
                        type="range"
                        data-testid="captions-words-slider"
                        min={1}
                        max={12}
                        step={1}
                        value={config.style.wordsPerChunk}
                        onChange={(e) => updateStyle({ wordsPerChunk: Number(e.target.value) })}
                        className="flex-1 accent-sky-500"
                      />
                      <div className="flex items-center gap-1">
                        {[1, 2, 3, 5, 8].map((n) => (
                          <button
                            key={n}
                            type="button"
                            onClick={() => updateStyle({ wordsPerChunk: n })}
                            className={`cursor-pointer rounded-md px-1.5 py-0.5 text-[10px] font-semibold ${
                              config.style.wordsPerChunk === n
                                ? 'bg-sky-500 text-white'
                                : isLight
                                  ? 'bg-black/[0.08] text-zinc-700'
                                  : 'bg-white/10 text-zinc-300'
                            }`}
                          >
                            {n}
                          </button>
                        ))}
                      </div>
                    </div>
                  </div>
                )}
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                <div>
                  <div className="flex justify-between text-[10.5px] mb-1">
                    <span className={mutedText}>{wt(language, 'ws.captions.sensitivityLabel')}</span>
                    <span className={cardText}>{config.silenceThresholdDb} dB</span>
                  </div>
                  <input
                    type="range"
                    min={-60}
                    max={-20}
                    step={1}
                    value={config.silenceThresholdDb}
                    onChange={(e) => void persistConfig({ silenceThresholdDb: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                </div>
                <div className="space-y-1.5">
                  <div className="flex justify-between text-[10.5px]">
                    <span className={mutedText}>{wt(language, 'ws.captions.pauseMsLabel')}</span>
                    <span className={`font-semibold tabular-nums ${cardText}`}>{(config.chunkPauseMs / 1000).toFixed(1)}s</span>
                  </div>
                  <input
                    type="range"
                    data-testid="captions-pause-slider"
                    min={300}
                    max={5000}
                    step={100}
                    value={config.chunkPauseMs}
                    onChange={(e) => void persistConfig({ chunkPauseMs: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                  <div className="flex items-center gap-1 flex-wrap">
                    {[600, 1500, 3000, 4000, 5000].map((ms) => (
                      <button
                        key={ms}
                        type="button"
                        data-testid={`captions-pause-${ms}`}
                        onClick={() => void persistConfig({ chunkPauseMs: ms })}
                        className={`cursor-pointer rounded-md px-1.5 py-0.5 text-[10px] font-semibold tabular-nums ${
                          Math.abs(config.chunkPauseMs - ms) < 100
                            ? 'bg-sky-500 text-white'
                            : isLight
                              ? 'bg-black/[0.08] text-zinc-700'
                              : 'bg-white/10 text-zinc-300'
                        }`}
                      >
                        {(ms / 1000).toFixed(1)}s
                      </button>
                    ))}
                  </div>
                </div>
              </div>
            </div>
          )}

          {activeSubTab === 'style' && (
            <div className="space-y-3">
              <div>
                <div className={`text-[11px] font-semibold mb-1.5 ${cardText}`}>
                  {wt(language, 'ws.captions.themeLabel')}
                </div>
                <div className="grid grid-cols-3 gap-1.5">
                  {(
                    [
                      { id: 'spotify', label: wt(language, 'ws.captions.themeSpotify') },
                      { id: 'karaoke', label: wt(language, 'ws.captions.themeKaraoke') },
                      { id: 'minimal', label: wt(language, 'ws.captions.themeMinimal') },
                    ] as Array<{ id: CaptionOverlayTheme; label: string }>
                  ).map((t) => (
                    <button
                      key={t.id}
                      type="button"
                      data-testid={`captions-theme-${t.id}`}
                      onClick={() => updateStyle({ theme: t.id })}
                      className={`cursor-pointer rounded-xl border px-2.5 py-2 text-[11px] font-medium transition-colors ${
                        config.style.theme === t.id
                          ? 'border-sky-400 bg-sky-500/20 text-sky-300'
                          : isLight
                            ? 'border-black/10 bg-white/60 text-zinc-800 hover:bg-white'
                            : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/[0.08]'
                      }`}
                    >
                      {t.label}
                    </button>
                  ))}
                </div>
              </div>

              <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
                <div>
                  <div className="flex justify-between text-[10.5px] mb-1">
                    <span className={mutedText}>{wt(language, 'ws.captions.fontSizeLabel')}</span>
                    <span className={cardText}>{config.style.fontSizePx}px</span>
                  </div>
                  <input
                    type="range"
                    min={24}
                    max={64}
                    step={2}
                    value={config.style.fontSizePx}
                    onChange={(e) => updateStyle({ fontSizePx: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                </div>
                <div>
                  <div className="flex justify-between text-[10.5px] mb-1">
                    <span className={mutedText}>{wt(language, 'ws.captions.maxLinesLabel')}</span>
                    <span className={cardText}>{config.style.maxVisibleLines}</span>
                  </div>
                  <input
                    type="range"
                    min={1}
                    max={3}
                    step={1}
                    value={config.style.maxVisibleLines}
                    onChange={(e) => updateStyle({ maxVisibleLines: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                </div>
                <div>
                  <label className={`block text-[10.5px] mb-1 ${mutedText}`}>{wt(language, 'ws.captions.positionLabel')}</label>
                  <select
                    value={config.style.verticalPosition}
                    onChange={(e) => updateStyle({ verticalPosition: e.target.value as CaptionOverlayStyle['verticalPosition'] })}
                    className={`w-full rounded-lg border px-2 py-1 text-[11px] ${inputBg}`}
                  >
                    <option value="bottom">{wt(language, 'ws.captions.posBottom')}</option>
                    <option value="center">{wt(language, 'ws.captions.posCenter')}</option>
                    <option value="top">{wt(language, 'ws.captions.posTop')}</option>
                  </select>
                </div>
                <div>
                  <label className={`block text-[10.5px] mb-1 ${mutedText}`}>{wt(language, 'ws.captions.alignLabel')}</label>
                  <select
                    value={config.style.textAlign}
                    onChange={(e) => updateStyle({ textAlign: e.target.value as CaptionOverlayStyle['textAlign'] })}
                    className={`w-full rounded-lg border px-2 py-1 text-[11px] ${inputBg}`}
                  >
                    <option value="left">{wt(language, 'ws.captions.alignLeft')}</option>
                    <option value="center">{wt(language, 'ws.captions.alignCenter')}</option>
                    <option value="right">{wt(language, 'ws.captions.alignRight')}</option>
                  </select>
                </div>
              </div>

              <div className="grid grid-cols-3 gap-2">
                {(
                  [
                    { key: 'highlightColor', label: wt(language, 'ws.captions.highlightColor'), value: config.style.highlightColor },
                    { key: 'accentColor', label: wt(language, 'ws.captions.accentColor'), value: config.style.accentColor },
                    { key: 'translationColor', label: wt(language, 'ws.captions.translationColor'), value: config.style.translationColor },
                  ] as const
                ).map((c) => (
                  <div key={c.key} className={`rounded-xl border p-2 space-y-1.5 ${isLight ? 'border-black/10' : 'border-white/10'}`}>
                    <div className={`text-[10.5px] font-medium ${cardText}`}>{c.label}</div>
                    <div className="flex items-center gap-1 flex-wrap">
                      {COLOR_PRESETS.map((hex) => (
                        <button
                          key={hex}
                          type="button"
                          aria-label={`${c.label} ${hex}`}
                          onClick={() => updateStyle({ [c.key]: hex })}
                          className={`h-4 w-4 rounded-full border ${
                            c.value.toLowerCase() === hex ? 'ring-2 ring-sky-400 border-white' : 'border-white/25'
                          }`}
                          style={{ backgroundColor: hex }}
                        />
                      ))}
                      <input
                        type="color"
                        value={c.value}
                        onChange={(e) => updateStyle({ [c.key]: e.target.value })}
                        className="h-4 w-5 bg-transparent cursor-pointer"
                      />
                    </div>
                  </div>
                ))}
              </div>

              <div className="grid grid-cols-3 gap-2">
                <div>
                  <div className="flex justify-between text-[10.5px] mb-1">
                    <span className={mutedText}>{wt(language, 'ws.captions.bgOpacity')}</span>
                    <span className={cardText}>{config.style.backgroundOpacity}%</span>
                  </div>
                  <input
                    type="range"
                    min={0}
                    max={85}
                    step={5}
                    value={config.style.backgroundOpacity}
                    onChange={(e) => updateStyle({ backgroundOpacity: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                </div>
                <div>
                  <div className="flex justify-between text-[10.5px] mb-1">
                    <span className={mutedText}>{wt(language, 'ws.captions.shadowIntensity')}</span>
                    <span className={cardText}>{config.style.textShadowIntensity}%</span>
                  </div>
                  <input
                    type="range"
                    min={0}
                    max={100}
                    step={5}
                    value={config.style.textShadowIntensity}
                    onChange={(e) => updateStyle({ textShadowIntensity: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                </div>
                <div>
                  <div className="flex justify-between text-[10.5px] mb-1">
                    <span className={mutedText}>{wt(language, 'ws.captions.autoHideLabel')}</span>
                    <span className={cardText}>{config.style.autoHideAfterSec}s</span>
                  </div>
                  <input
                    type="range"
                    min={3}
                    max={30}
                    step={1}
                    value={config.style.autoHideAfterSec}
                    onChange={(e) => updateStyle({ autoHideAfterSec: Number(e.target.value) })}
                    className="w-full accent-sky-500"
                  />
                </div>
              </div>

              <div className="grid grid-cols-2 gap-2">
                <label className={`flex items-center justify-between rounded-xl border px-2.5 py-1.5 cursor-pointer ${isLight ? 'border-black/10' : 'border-white/10'}`}>
                  <span className={`text-[11px] ${cardText}`}>{wt(language, 'ws.captions.showLangBadge')}</span>
                  <input
                    type="checkbox"
                    checked={config.style.showLanguageBadge}
                    onChange={(e) => updateStyle({ showLanguageBadge: e.target.checked })}
                    className="accent-sky-500"
                  />
                </label>
                <label className={`flex items-center justify-between rounded-xl border px-2.5 py-1.5 cursor-pointer ${isLight ? 'border-black/10' : 'border-white/10'}`}>
                  <span className={`text-[11px] ${cardText}`}>{wt(language, 'ws.captions.showTranslationOverlay')}</span>
                  <input
                    type="checkbox"
                    checked={config.style.showTranslation}
                    onChange={(e) => updateStyle({ showTranslation: e.target.checked })}
                    className="accent-sky-500"
                  />
                </label>
              </div>
            </div>
          )}
        </div>

        {/* Right: Live Transcript Feed */}
        <div className="studio-card rounded-2xl p-3.5 lg:col-span-5 flex flex-col min-h-[260px] max-h-[380px]">
          <div className={`flex items-center justify-between gap-2 pb-2 border-b ${isLight ? 'border-black/10' : 'border-white/10'}`}>
            <span className={`text-[12px] font-semibold ${cardText}`}>
              {wt(language, 'ws.captions.feedTitle')} ({lines.length})
            </span>
            <div className="flex items-center gap-1 flex-wrap">
              <button
                type="button"
                disabled={lines.length === 0}
                onClick={() => void handleCopyAllTranscript()}
                className={`cursor-pointer rounded-lg px-2 py-1 text-[10px] font-medium disabled:opacity-40 ${
                  isLight
                    ? 'bg-black/[0.07] text-zinc-900 hover:bg-black/[0.13]'
                    : 'bg-white/10 text-zinc-100 hover:bg-white/15'
                }`}
              >
                {copiedFeed ? wt(language, 'ws.tr.copied') : wt(language, 'ws.captions.copyAll')}
              </button>
              <button
                type="button"
                data-testid="captions-export-srt-btn"
                disabled={lines.length === 0}
                onClick={() => void handleExportSrt()}
                className={`cursor-pointer inline-flex items-center gap-1 rounded-lg px-2 py-1 text-[10px] font-medium disabled:opacity-40 ${
                  isLight
                    ? 'bg-sky-500/15 text-sky-700 hover:bg-sky-500/25'
                    : 'bg-sky-500/20 text-sky-300 hover:bg-sky-500/30'
                }`}
              >
                {exportedSrt && <Check className="h-3 w-3" />}
                <span>{wt(language, 'ws.captions.exportSrt')}</span>
              </button>
              {onSendToDocument && (
                <button
                  type="button"
                  disabled={lines.length === 0}
                  onClick={handleSendFeedToDocument}
                  className={`cursor-pointer inline-flex items-center gap-1 rounded-lg px-2 py-1 text-[10px] font-medium disabled:opacity-40 ${
                    isLight
                      ? 'bg-black/[0.07] text-zinc-900 hover:bg-black/[0.13]'
                      : 'bg-white/10 text-zinc-100 hover:bg-white/15'
                  }`}
                >
                  <FileText className="h-3 w-3" />
                  <span>{wt(language, 'ws.captions.toDocument')}</span>
                </button>
              )}
              <button
                type="button"
                disabled={lines.length === 0}
                onClick={() =>
                  void hostBridge.send('captions:clearHistory', {}).then((res) => {
                    if (res.ok && res.data) {
                      applySnapshot(res.data);
                    }
                  })
                }
                className={`cursor-pointer rounded-lg p-1 hover:bg-rose-500/15 disabled:opacity-40 ${
                  isLight ? 'text-rose-600' : 'text-rose-400'
                }`}
                aria-label={wt(language, 'ws.captions.clear')}
              >
                <Trash2 className="h-3.5 w-3.5" />
              </button>
            </div>
          </div>

          <div className="studio-scroll flex-1 overflow-y-auto pt-2 space-y-2 pr-1">
            {lines.length === 0 ? (
              <p className={`text-[11.5px] text-center py-10 ${mutedText}`}>
                {wt(language, 'ws.captions.emptyFeed')}
              </p>
            ) : (
              lines
                .slice()
                .reverse()
                .map((item) => (
                  <div
                    key={item.id}
                    className={`rounded-xl border px-2.5 py-2 space-y-0.5 ${
                      isLight ? 'border-black/10 bg-white/60' : 'border-white/10 bg-white/[0.03]'
                    }`}
                  >
                    <div className="flex items-center justify-between text-[9.5px] opacity-70">
                      <span className="font-semibold uppercase tracking-wide text-sky-400">
                        {item.detectedLanguageLabel} · {getLanguageDisplayName(item.detectedLanguage)}
                      </span>
                      <span className="tabular-nums">{new Date(item.timestampMs).toLocaleTimeString()}</span>
                    </div>
                    <div className={`text-[12px] font-medium leading-snug ${cardText}`}>
                      {item.originalText}
                    </div>
                    {item.translatedText && (
                      <div className="text-[11px] text-sky-300/90 leading-snug">
                        {item.translatedText}
                      </div>
                    )}
                  </div>
                ))
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
