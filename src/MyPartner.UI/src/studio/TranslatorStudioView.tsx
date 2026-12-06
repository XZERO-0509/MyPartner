import { useEffect, useState } from 'react';
import {
  ArrowLeftRight,
  BookOpen,
  Camera,
  Check,
  Copy,
  FileOutput,
  Languages,
  Square,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { AiSnipCaptureResult, AiTranslateTone } from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';
import { WorldLanguagePicker } from '../components/ai/WorldLanguagePicker';
import { TRANSLATE_TONES } from '../i18n/aiLanguages';

export interface TranslatorStudioViewProps {
  defaultTargetLanguage: string;
  defaultTone: AiTranslateTone;
  initialText?: string;
  onSendToDocument: (title: string, content: string) => void;
}

export function TranslatorStudioView({
  defaultTargetLanguage,
  defaultTone,
  initialText,
  onSendToDocument,
}: TranslatorStudioViewProps) {
  const [sourceLang, setSourceLang] = useState('Auto-Detect');
  const [targetLang, setTargetLang] = useState(defaultTargetLanguage || 'Indonesian');
  const [tone, setTone] = useState<AiTranslateTone>(defaultTone || 'natural');
  const [includeNuance, setIncludeNuance] = useState(true);
  const [sourceText, setSourceText] = useState(initialText ?? '');
  const [snip, setSnip] = useState<AiSnipCaptureResult | null>(null);

  const [translatedText, setTranslatedText] = useState('');
  const [streamingReqId, setStreamingReqId] = useState<string | null>(null);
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
      if (d.requestId !== streamingReqId) {
        return;
      }
      if (d.deltaText) {
        setTranslatedText((prev) => prev + d.deltaText);
      }
      if (d.done) {
        setStreamingReqId(null);
      }
    });
    return () => unsub();
  }, [streamingReqId]);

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
    setStreamingReqId(reqId);
    setTranslatedText('');

    try {
      await hostBridge.send('ai:translate', {
        requestId: reqId,
        text: text || 'Transcribe all text from this screenshot and translate cleanly.',
        snipId: snip?.snipId ?? null,
        sourceLanguage: sourceLang,
        targetLanguage: targetLang,
        tone,
        includeNuance,
        callerWindow: 'aiStudio',
      });
    } catch {
      setStreamingReqId(null);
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
      <div className="studio-pane rounded-2xl p-2.5 flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-2">
          <WorldLanguagePicker
            value={sourceLang}
            onChange={setSourceLang}
            allowAutoDetect
            ariaLabel="Source language"
          />
          <button
            type="button"
            aria-label="Swap languages"
            onClick={handleSwap}
            className="rounded-lg border border-white/10 bg-white/[0.06] p-1.5 text-zinc-300 hover:bg-white/10 hover:text-white"
          >
            <ArrowLeftRight className="h-3.5 w-3.5" />
          </button>
          <WorldLanguagePicker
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
            className="rounded-lg border border-white/15 bg-zinc-900 px-2.5 py-1.5 text-xs text-zinc-100 focus:outline-none"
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
            className={`inline-flex items-center gap-1 rounded-lg border px-2.5 py-1.5 text-xs font-medium ${
              includeNuance
                ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                : 'border-white/10 bg-white/[0.06] text-zinc-300'
            }`}
          >
            <BookOpen className="h-3.5 w-3.5" />
            <span>Nuance &amp; Vocab</span>
          </button>

          <button
            type="button"
            onClick={() => void handleSnip()}
            className="inline-flex items-center gap-1 rounded-lg border border-white/10 bg-white/[0.06] px-2.5 py-1.5 text-xs text-zinc-200 hover:bg-white/10"
          >
            <Camera className="h-3.5 w-3.5 text-sky-300" />
            <span>Snip Text</span>
          </button>

          {streamingReqId ? (
            <button
              type="button"
              onClick={() => {
                void hostBridge.send('ai:cancelRequest', { requestId: streamingReqId }).catch(() => {});
                setStreamingReqId(null);
              }}
              className="inline-flex items-center gap-1 rounded-lg bg-rose-500/25 px-3 py-1.5 text-xs font-medium text-rose-200"
            >
              <Square className="h-3.5 w-3.5" />
              <span>Stop</span>
            </button>
          ) : (
            <button
              type="button"
              onClick={() => void handleTranslate()}
              className="inline-flex items-center gap-1 rounded-lg bg-[#0A84FF] px-3.5 py-1.5 text-xs font-medium text-white hover:bg-[#1b8eff]"
            >
              <Languages className="h-3.5 w-3.5" />
              <span>Translate</span>
            </button>
          )}
        </div>
      </div>

      {/* Side-by-Side Panes */}
      <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-2 gap-3">
        <div className="studio-pane rounded-2xl p-3 flex flex-col min-h-0">
          <div className="flex items-center justify-between text-[11px] text-zinc-400 pb-2">
            <span>Source ({sourceLang})</span>
            <span>{sourceText.length} chars</span>
          </div>
          {snip?.previewDataUrl && (
            <div className="mb-2 flex items-center justify-between rounded-lg border border-white/10 bg-white/[0.04] p-1.5">
              <img
                src={snip.previewDataUrl}
                alt="Snip to translate"
                className="h-12 w-20 rounded object-cover"
              />
              <button
                type="button"
                onClick={() => setSnip(null)}
                className="text-[11px] text-zinc-400 hover:text-white px-2"
              >
                Clear image
              </button>
            </div>
          )}
          <textarea
            value={sourceText}
            onChange={(e) => setSourceText(e.target.value)}
            placeholder="Paste Japanese, English, Indonesian, or any world language..."
            className="flex-1 resize-none rounded-xl border border-white/10 bg-white/[0.03] p-3 text-xs leading-relaxed text-zinc-100 placeholder:text-zinc-400/70 focus:border-sky-400/60 focus:outline-none studio-scroll"
          />
        </div>

        <div className="studio-pane rounded-2xl p-3 flex flex-col min-h-0">
          <div className="flex items-center justify-between text-[11px] text-zinc-400 pb-2">
            <span>Target ({targetLang})</span>
            <div className="flex items-center gap-2">
              {translatedText.trim() && (
                <>
                  <button
                    type="button"
                    onClick={handleCopy}
                    className="inline-flex items-center gap-1 hover:text-white"
                  >
                    {copied ? <Check className="h-3 w-3 text-emerald-400" /> : <Copy className="h-3 w-3" />}
                    <span>{copied ? 'Copied' : 'Copy'}</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => onSendToDocument(`Translation (${targetLang})`, translatedText)}
                    className="inline-flex items-center gap-1 text-sky-300 hover:text-sky-200"
                  >
                    <FileOutput className="h-3 w-3" />
                    <span>To Document Studio</span>
                  </button>
                </>
              )}
            </div>
          </div>

          <div className="flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border border-white/10 bg-white/[0.02] p-3">
            {translatedText ? (
              <SafeMarkdownView content={translatedText} />
            ) : (
              <p className="text-xs text-zinc-500">
                Translated output and optional vocabulary/kanji breakdown appear here.
              </p>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
