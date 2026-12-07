import { useEffect, useRef, useState } from 'react';
import {
  AlertTriangle,
  ArrowLeftRight,
  BookOpen,
  Camera,
  Check,
  Copy,
  FileOutput,
  Languages,
  Settings,
  Square,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { AiSnipCaptureResult, AiStudioTheme, AiTranslateTone } from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';
import { WorldLanguagePicker } from '../components/ai/WorldLanguagePicker';
import { TRANSLATE_TONES } from '../i18n/aiLanguages';

export interface TranslatorStudioViewProps {
  surfaceTheme: AiStudioTheme;
  defaultTargetLanguage: string;
  defaultTone: AiTranslateTone;
  initialText?: string;
  onSendToDocument: (title: string, content: string) => void;
}

export function TranslatorStudioView({
  surfaceTheme,
  defaultTargetLanguage,
  defaultTone,
  initialText,
  onSendToDocument,
}: TranslatorStudioViewProps) {
  const isLight = surfaceTheme === 'light';
  const [sourceLang, setSourceLang] = useState('Auto-Detect');
  const [targetLang, setTargetLang] = useState(defaultTargetLanguage || 'Indonesian');
  const [tone, setTone] = useState<AiTranslateTone>(defaultTone || 'natural');
  const [includeNuance, setIncludeNuance] = useState(true);
  const [sourceText, setSourceText] = useState(initialText ?? '');
  const [snip, setSnip] = useState<AiSnipCaptureResult | null>(null);

  const [translatedText, setTranslatedText] = useState('');
  const [streamingReqId, setStreamingReqId] = useState<string | null>(null);
  const activeReqIdRef = useRef<string | null>(null);
  const [translateError, setTranslateError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    if (initialText) {
      setSourceText(initialText);
    }
  }, [initialText]);

  useEffect(() => {
    const unsub = hostBridge.subscribe((msg) => {
      if (msg.type !== 'ai:streamDelta') {
        return;
      }
      const d = msg.payload;
      if (!activeReqIdRef.current || d.requestId !== activeReqIdRef.current) {
        return;
      }
      if (d.deltaText) {
        setTranslatedText((prev) => prev + d.deltaText);
      }
      if (d.done) {
        activeReqIdRef.current = null;
        setStreamingReqId(null);
        if ((d.errorCode || d.errorMessage) && d.errorCode !== 'cancelled') {
          setTranslateError(d.errorMessage || 'Gagal menerjemahkan.');
        }
      }
    });
    return () => unsub();
  }, []);

  const handleSwap = () => {
    if (sourceLang === 'Auto-Detect') {
      setSourceLang(targetLang);
      setTargetLang('English');
    } else {
      const prevSrc = sourceLang;
      setSourceLang(targetLang);
      setTargetLang(prevSrc);
    }
    if (translatedText.trim()) {
      setSourceText(translatedText.trim());
      setTranslatedText('');
    }
  };

  const handleTranslate = async () => {
    const text = sourceText.trim();
    if (!text && !snip?.snipId) {
      return;
    }

    const reqId = `tr-${Date.now()}`;
    activeReqIdRef.current = reqId;
    setStreamingReqId(reqId);
    setTranslatedText('');
    setTranslateError(null);

    try {
      const res = await hostBridge.send('ai:translate', {
        requestId: reqId,
        text: text || 'Transcribe all text from this screenshot and translate cleanly.',
        snipId: snip?.snipId ?? null,
        sourceLanguage: sourceLang,
        targetLanguage: targetLang,
        tone,
        includeNuance,
        callerWindow: 'aiStudio',
      });
      if (!res.ok) {
        activeReqIdRef.current = null;
        setStreamingReqId(null);
        setTranslateError(res.errorMessage || 'Gagal menerjemahkan.');
      }
    } catch (err) {
      activeReqIdRef.current = null;
      setStreamingReqId(null);
      setTranslateError(err instanceof Error ? err.message : 'Koneksi ke Host AI gagal.');
    }
  };

  const handleSnip = async () => {
    const res = await hostBridge.send('ai:captureSnip', { callerWindow: 'aiStudio' });
    if (res.ok && res.data && !res.data.cancelled) {
      setSnip(res.data);
    }
  };

  const handleCopy = () => {
    if (!translatedText.trim() || !navigator.clipboard?.writeText) {
      return;
    }
    void navigator.clipboard.writeText(translatedText).catch(() => {});
    setCopied(true);
    setTimeout(() => setCopied(false), 1500);
  };

  return (
    <div className="h-full flex flex-col gap-3 min-h-0">
      {/* Toolbar */}
      <div className="studio-card rounded-[20px] p-2.5 flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <WorldLanguagePicker
            surfaceTheme={surfaceTheme}
            value={sourceLang}
            onChange={setSourceLang}
            allowAutoDetect
            ariaLabel="Source language"
          />
          <button
            type="button"
            aria-label="Swap languages"
            onClick={handleSwap}
            className={`rounded-full border p-1.5 transition-colors ${
              isLight
                ? 'border-black/10 bg-white/70 text-zinc-700 hover:bg-white'
                : 'border-white/10 bg-white/[0.06] text-zinc-300 hover:bg-white/10 hover:text-white'
            }`}
          >
            <ArrowLeftRight className="h-3.5 w-3.5" />
          </button>
          <WorldLanguagePicker
            surfaceTheme={surfaceTheme}
            value={targetLang}
            onChange={setTargetLang}
            ariaLabel="Target language"
          />
        </div>

        <div className="flex flex-wrap items-center gap-1.5">
          <select
            aria-label="Register or tone"
            value={tone}
            onChange={(e) => setTone(e.target.value as AiTranslateTone)}
            className={`rounded-full border px-2.5 py-1.5 text-xs focus:outline-none ${
              isLight
                ? 'border-black/10 bg-white/80 text-zinc-900'
                : 'border-white/15 bg-zinc-900 text-zinc-100'
            }`}
          >
            {TRANSLATE_TONES.map((t) => (
              <option key={t.id} value={t.id}>
                {t.label}
              </option>
            ))}
          </select>

          <button
            type="button"
            aria-pressed={includeNuance}
            onClick={() => setIncludeNuance((v) => !v)}
            className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1.5 text-xs font-medium ${
              includeNuance
                ? isLight
                  ? 'border-sky-500/45 bg-sky-500/20 text-sky-900'
                  : 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                : isLight
                  ? 'border-black/10 bg-white/70 text-zinc-700'
                  : 'border-white/10 bg-white/[0.06] text-zinc-300'
            }`}
          >
            <BookOpen className="h-3.5 w-3.5" />
            <span>Nuance &amp; Vocab</span>
          </button>

          <button
            type="button"
            onClick={() => void handleSnip()}
            className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1.5 text-xs ${
              isLight
                ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white'
                : 'border-white/10 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
            }`}
          >
            <Camera className="h-3.5 w-3.5 text-sky-500" />
            <span>Snip Text</span>
          </button>

          {streamingReqId ? (
            <button
              type="button"
              onClick={() => {
                void hostBridge.send('ai:cancelRequest', { requestId: streamingReqId }).catch(() => {});
                activeReqIdRef.current = null;
                setStreamingReqId(null);
              }}
              className="inline-flex items-center gap-1 rounded-full bg-rose-500/25 px-3 py-1.5 text-xs font-medium text-rose-500"
            >
              <Square className="h-3.5 w-3.5" />
              <span>Stop</span>
            </button>
          ) : (
            <button
              type="button"
              onClick={() => void handleTranslate()}
              className="inline-flex items-center gap-1 rounded-full bg-[#0A84FF] px-3.5 py-1.5 text-xs font-medium text-white hover:bg-[#1b8eff]"
            >
              <Languages className="h-3.5 w-3.5" />
              <span>Translate</span>
            </button>
          )}
        </div>
      </div>

      {/* Side-by-Side Frosted Cards */}
      <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-2 gap-3">
        <div className="studio-card rounded-[20px] p-3 flex flex-col min-h-0">
          <div className={`flex items-center justify-between text-[11px] pb-2 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
            <span>Source ({sourceLang})</span>
            <span>{sourceText.length} chars</span>
          </div>
          {snip?.previewDataUrl && (
            <div className={`mb-2 flex items-center justify-between rounded-lg border p-1.5 ${isLight ? 'border-black/10 bg-white/50' : 'border-white/10 bg-white/[0.04]'}`}>
              <img
                src={snip.previewDataUrl}
                alt="Snip to translate"
                className="h-12 w-20 rounded object-cover"
              />
              <button
                type="button"
                onClick={() => setSnip(null)}
                className="text-[11px] opacity-70 hover:opacity-100 px-2"
              >
                Clear image
              </button>
            </div>
          )}
          <textarea
            value={sourceText}
            onChange={(e) => setSourceText(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) {
                e.preventDefault();
                void handleTranslate();
              }
            }}
            placeholder="Paste Japanese, English, Indonesian, or any world language..."
            className={`flex-1 resize-none rounded-xl border p-3 text-xs leading-relaxed focus:border-sky-400/60 focus:outline-none studio-scroll ${
              isLight
                ? 'border-black/10 bg-white/55 text-zinc-900 placeholder:text-zinc-500'
                : 'border-white/10 bg-white/[0.03] text-zinc-100 placeholder:text-zinc-400/70'
            }`}
          />
        </div>

        <div className="studio-card rounded-[20px] p-3 flex flex-col min-h-0">
          <div className={`flex items-center justify-between text-[11px] pb-2 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
            <span>Target ({targetLang})</span>
            <div className="flex items-center gap-2">
              {translatedText.trim() && (
                <>
                  <button
                    type="button"
                    onClick={handleCopy}
                    className="inline-flex items-center gap-1 hover:opacity-100"
                  >
                    {copied ? <Check className="h-3 w-3 text-emerald-500" /> : <Copy className="h-3 w-3" />}
                    <span>{copied ? 'Copied' : 'Copy'}</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => onSendToDocument(`Translation (${targetLang})`, translatedText)}
                    className={`inline-flex items-center gap-1 ${isLight ? 'text-sky-700 hover:text-sky-900' : 'text-sky-300 hover:text-sky-200'}`}
                  >
                    <FileOutput className="h-3 w-3" />
                    <span>To Document Studio</span>
                  </button>
                </>
              )}
            </div>
          </div>

          <div
            className={`flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border p-3 space-y-2 ${
              isLight ? 'border-black/10 bg-white/45' : 'border-white/10 bg-white/[0.02]'
            }`}
          >
            {translateError && (
              <div
                role="alert"
                className={`rounded-xl border px-3 py-2 text-xs space-y-2 ${
                  isLight
                    ? 'border-rose-500/40 bg-rose-500/15 text-rose-950'
                    : 'border-rose-400/40 bg-rose-500/15 text-rose-100'
                }`}
              >
                <div className="flex items-start justify-between gap-2">
                  <div className="flex items-start gap-2">
                    <AlertTriangle className="h-4 w-4 shrink-0 text-amber-500 mt-0.5" />
                    <span className="whitespace-pre-wrap">{translateError}</span>
                  </div>
                  <button
                    type="button"
                    aria-label="Tutup error terjemahan"
                    onClick={() => setTranslateError(null)}
                    className="rounded-full p-0.5 opacity-70 hover:opacity-100"
                  >
                    <X className="h-3.5 w-3.5" />
                  </button>
                </div>
                <div className="flex items-center gap-2 pl-6">
                  <button
                    type="button"
                    onClick={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
                    className="inline-flex items-center gap-1 rounded-full bg-sky-500/25 px-2.5 py-1 text-[11px] font-medium hover:bg-sky-500/35"
                  >
                    <Settings className="h-3 w-3" />
                    <span>Buka Settings</span>
                  </button>
                </div>
              </div>
            )}
            {translatedText ? (
              <SafeMarkdownView surfaceTheme={surfaceTheme} content={translatedText} />
            ) : streamingReqId ? (
              <p className={`text-xs animate-pulse ${isLight ? 'text-sky-700' : 'text-sky-300'}`}>
                Menerjemahkan...
              </p>
            ) : (
              <p className={`text-xs ${isLight ? 'text-zinc-500' : 'text-zinc-500'}`}>
                Translated output and optional vocabulary/kanji breakdown appear here.
              </p>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
