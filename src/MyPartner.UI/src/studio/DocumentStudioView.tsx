import { useEffect, useState } from 'react';
import {
  CheckCircle2,
  FileSpreadsheet,
  FileText,
  Sparkles,
  Table2,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { AiCitation } from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';

export interface DocumentStudioViewProps {
  initialTitle: string;
  initialContent: string;
  initialCitations: AiCitation[];
}

export function DocumentStudioView({
  initialTitle,
  initialContent,
  initialCitations,
}: DocumentStudioViewProps) {
  const [title, setTitle] = useState(initialTitle || 'Study & Work Report');
  const [content, setContent] = useState(initialContent);
  const [citations, setCitations] = useState<AiCitation[]>(initialCitations);
  const [exportStatus, setExportStatus] = useState<string | null>(null);
  const [exportingFormat, setExportingFormat] = useState<string | null>(null);
  const [aiFormattingReqId, setAiFormattingReqId] = useState<string | null>(null);

  useEffect(() => {
    if (initialContent) {
      setTitle(initialTitle || 'Study & Work Report');
      setContent(initialContent);
      setCitations(initialCitations);
    }
  }, [initialTitle, initialContent, initialCitations]);

  useEffect(() => {
    const unsub = hostBridge.subscribe((msg) => {
      if (msg.type !== 'ai:streamDelta') {
        return;
      }
      const d = msg.payload;
      if (d.requestId !== aiFormattingReqId) {
        return;
      }
      if (d.deltaText) {
        setContent((prev) => prev + d.deltaText);
      }
      if (d.done) {
        setAiFormattingReqId(null);
      }
    });
    return () => unsub();
  }, [aiFormattingReqId]);

  const handleAiFormat = async (preset: 'executive' | 'studyGuide' | 'excelTable') => {
    if (!content.trim()) {
      return;
    }

    const reqId = `doc-${Date.now()}`;
    const sourceSnapshot = content;
    setAiFormattingReqId(reqId);
    setContent('');

    try {
      await hostBridge.send('ai:sendPrompt', {
        requestId: reqId,
        mode: 'document',
        formatPreset: preset,
        prompt: `Transform this source material into a polished document titled "${title}":\n\n${sourceSnapshot}`,
        callerWindow: 'aiStudio',
      });
    } catch {
      setAiFormattingReqId(null);
      setContent(sourceSnapshot);
    }
  };

  const handleExport = async (format: 'pdf' | 'docx' | 'xlsx') => {
    setExportingFormat(format);
    setExportStatus(null);
    try {
      const res = await hostBridge.send('ai:exportDocument', {
        format,
        title: title.trim() || 'MyPartner Document',
        content,
        citations,
      });
      if (res.ok && res.data && !res.data.cancelled && res.data.savedPath) {
        setExportStatus(`Exported ${format.toUpperCase()} to ${res.data.savedPath}`);
      } else if (!res.ok) {
        setExportStatus(res.errorMessage ?? `Failed to export ${format.toUpperCase()}.`);
      }
    } catch (err) {
      setExportStatus(err instanceof Error ? err.message : `Export failed.`);
    } finally {
      setExportingFormat(null);
    }
  };

  return (
    <div className="h-full flex flex-col gap-3 min-h-0">
      {/* Document Header & Native Export Bar */}
      <div className="studio-pane rounded-2xl p-2.5 flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2 flex-1 min-w-[220px]">
          <input
            type="text"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            aria-label="Document title"
            placeholder="Document title..."
            className="w-full max-w-xs rounded-xl border border-white/15 bg-white/[0.05] px-3 py-1.5 text-xs font-medium text-white focus:border-sky-400/60 focus:outline-none"
          />

          <div className="flex items-center gap-1">
            {(
              [
                { id: 'executive', label: 'Summary' },
                { id: 'studyGuide', label: 'Study Guide' },
                { id: 'excelTable', label: 'Excel Table' },
              ] as const
            ).map((preset) => (
              <button
                key={preset.id}
                type="button"
                disabled={Boolean(aiFormattingReqId)}
                onClick={() => void handleAiFormat(preset.id)}
                className="inline-flex items-center gap-1 rounded-lg border border-white/10 bg-white/[0.06] px-2 py-1 text-[11px] text-zinc-200 hover:bg-white/10 disabled:opacity-50"
              >
                <Sparkles className="h-3 w-3 text-sky-300" />
                <span>{preset.label}</span>
              </button>
            ))}
          </div>
        </div>

        <div className="flex items-center gap-1.5">
          <button
            type="button"
            disabled={exportingFormat !== null}
            onClick={() => void handleExport('pdf')}
            className="inline-flex items-center gap-1.5 rounded-xl border border-rose-400/35 bg-rose-500/15 px-3 py-1.5 text-xs font-medium text-rose-100 hover:bg-rose-500/25 disabled:opacity-50"
          >
            <FileText className="h-3.5 w-3.5" />
            <span>{exportingFormat === 'pdf' ? 'Exporting...' : 'Export .pdf'}</span>
          </button>
          <button
            type="button"
            disabled={exportingFormat !== null}
            onClick={() => void handleExport('docx')}
            className="inline-flex items-center gap-1.5 rounded-xl border border-sky-400/35 bg-sky-500/15 px-3 py-1.5 text-xs font-medium text-sky-100 hover:bg-sky-500/25 disabled:opacity-50"
          >
            <Table2 className="h-3.5 w-3.5" />
            <span>{exportingFormat === 'docx' ? 'Exporting...' : 'Export .docx'}</span>
          </button>
          <button
            type="button"
            disabled={exportingFormat !== null}
            onClick={() => void handleExport('xlsx')}
            className="inline-flex items-center gap-1.5 rounded-xl border border-emerald-400/35 bg-emerald-500/15 px-3 py-1.5 text-xs font-medium text-emerald-100 hover:bg-emerald-500/25 disabled:opacity-50"
          >
            <FileSpreadsheet className="h-3.5 w-3.5" />
            <span>{exportingFormat === 'xlsx' ? 'Exporting...' : 'Export .xlsx'}</span>
          </button>
        </div>
      </div>

      {exportStatus && (
        <div
          role="status"
          className="flex items-center gap-2 rounded-xl border border-emerald-400/35 bg-emerald-500/15 px-3 py-2 text-xs text-emerald-100"
        >
          <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-300" />
          <span className="truncate">{exportStatus}</span>
        </div>
      )}

      {/* Markdown Source + Live Print Preview */}
      <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-2 gap-3">
        <div className="studio-pane rounded-2xl p-3 flex flex-col min-h-0">
          <div className="text-[11px] text-zinc-400 pb-2">
            Structured Markdown Editor (Japanese Kanji, Tables &amp; Notes)
          </div>
          <textarea
            value={content}
            onChange={(e) => setContent(e.target.value)}
            placeholder="# Meeting or Lecture Summary&#10;&#10;| Term | Reading | Meaning |&#10;| --- | --- | --- |&#10;| 予定 | よてい | Schedule |"
            className="flex-1 resize-none rounded-xl border border-white/10 bg-white/[0.03] p-3 font-mono text-xs leading-relaxed text-zinc-100 placeholder:text-zinc-400/70 focus:border-sky-400/60 focus:outline-none studio-scroll"
          />
        </div>

        <div className="studio-pane rounded-2xl p-3 flex flex-col min-h-0">
          <div className="text-[11px] text-zinc-400 pb-2">Live Print Preview</div>
          <div className="flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border border-white/10 bg-white/[0.02] p-3">
            {content.trim() ? (
              <SafeMarkdownView content={content} citations={citations} />
            ) : (
              <p className="text-xs text-zinc-500">
                Type or send AI answers here to format and export natively to PDF, Word, or Excel.
              </p>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
