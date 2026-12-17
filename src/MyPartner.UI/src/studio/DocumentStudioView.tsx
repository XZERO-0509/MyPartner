import { useEffect, useState } from 'react';
import {
  AlertTriangle,
  CheckCircle2,
  FileSpreadsheet,
  FileText,
  LayoutTemplate,
  Table2,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { AiCitation, AiStudioTheme, AppLanguage } from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';
import { wt } from '../i18n/workspaceTranslations';

export interface DocumentStudioViewProps {
  language?: AppLanguage;
  surfaceTheme: AiStudioTheme;
  initialTitle: string;
  initialContent: string;
  initialCitations: AiCitation[];
}

export function DocumentStudioView({
  language = 'en',
  surfaceTheme,
  initialTitle,
  initialContent,
  initialCitations,
}: DocumentStudioViewProps) {
  const isLight = surfaceTheme === 'light';
  const [title, setTitle] = useState(initialTitle || wt(language, 'ws.doc.defaultTitle'));
  const [content, setContent] = useState(initialContent);
  const [citations, setCitations] = useState<AiCitation[]>(initialCitations);
  const [exportStatus, setExportStatus] = useState<string | null>(null);
  const [exportError, setExportError] = useState<string | null>(null);
  const [exportingFormat, setExportingFormat] = useState<string | null>(null);

  useEffect(() => {
    if (initialContent) {
      setTitle(initialTitle || wt(language, 'ws.doc.defaultTitle'));
      setContent(initialContent);
      setCitations(initialCitations);
    }
  }, [initialTitle, initialContent, initialCitations, language]);

  const handleApplyTemplate = (preset: 'meeting' | 'studyGuide' | 'excelTable') => {
    const templateTitle =
      preset === 'meeting'
        ? wt(language, 'ws.doc.tplSummaryTitle')
        : preset === 'studyGuide'
          ? wt(language, 'ws.doc.tplStudyTitle')
          : wt(language, 'ws.doc.tplExcelTitle');
    const templateBody =
      preset === 'meeting'
        ? wt(language, 'ws.doc.tplSummaryBody')
        : preset === 'studyGuide'
          ? wt(language, 'ws.doc.tplStudyBody')
          : wt(language, 'ws.doc.tplExcelBody');
    if (!title.trim() || title === wt(language, 'ws.doc.defaultTitle')) {
      setTitle(templateTitle);
    }
    setContent((prev) => (prev.trim() ? `${prev.trim()}\n\n${templateBody}` : templateBody));
  };

  const handleExport = async (format: 'pdf' | 'docx' | 'xlsx') => {
    setExportingFormat(format);
    setExportStatus(null);
    setExportError(null);
    try {
      const res = await hostBridge.send('ai:exportDocument', {
        format,
        title: title.trim() || 'MyPartner Document',
        content,
        citations,
      });
      if (res.ok && res.data && !res.data.cancelled && res.data.savedPath) {
        setExportStatus(
          wt(language, 'ws.doc.exportedStatus', {
            format: format.toUpperCase(),
            path: res.data.savedPath,
          }),
        );
      } else if (!res.ok) {
        setExportError(res.errorMessage ?? wt(language, 'ws.doc.exportFailed', { format: format.toUpperCase() }));
      }
    } catch (err) {
      setExportError(err instanceof Error ? err.message : wt(language, 'ws.doc.exportFailed', { format: format.toUpperCase() }));
    } finally {
      setExportingFormat(null);
    }
  };

  return (
    <div className="h-full flex flex-col gap-3 min-h-0">
      {/* Document Header & Native Export Bar */}
      <div className="studio-card rounded-[22px] p-3 flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2 flex-1 min-w-[220px]">
          <input
            type="text"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            aria-label={wt(language, 'ws.doc.titleAria')}
            placeholder={wt(language, 'ws.doc.titlePlaceholder')}
            className={`w-full max-w-xs rounded-full border px-3 py-1.5 text-xs font-medium focus:border-sky-400/60 focus:outline-none ${
              isLight
                ? 'border-black/10 bg-white/75 text-zinc-900'
                : 'border-white/15 bg-white/[0.05] text-white'
            }`}
          />

          <div className="flex items-center gap-1">
            {(
              [
                { id: 'meeting', label: wt(language, 'ws.doc.tplSummaryLabel') },
                { id: 'studyGuide', label: wt(language, 'ws.doc.tplStudyLabel') },
                { id: 'excelTable', label: wt(language, 'ws.doc.tplExcelLabel') },
              ] as const
            ).map((preset) => (
              <button
                key={preset.id}
                type="button"
                onClick={() => handleApplyTemplate(preset.id)}
                className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1 text-[11px] ${
                  isLight
                    ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white'
                    : 'border-white/10 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
                }`}
              >
                <LayoutTemplate className="h-3 w-3 text-sky-500" />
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
            className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1.5 text-xs font-medium disabled:opacity-50 ${
              isLight
                ? 'border-rose-500/35 bg-rose-500/15 text-rose-900 hover:bg-rose-500/25'
                : 'border-rose-400/35 bg-rose-500/15 text-rose-100 hover:bg-rose-500/25'
            }`}
          >
            <FileText className="h-3.5 w-3.5" />
            <span>{exportingFormat === 'pdf' ? wt(language, 'ws.doc.exporting') : wt(language, 'ws.doc.exportPdf')}</span>
          </button>
          <button
            type="button"
            disabled={exportingFormat !== null}
            onClick={() => void handleExport('docx')}
            className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1.5 text-xs font-medium disabled:opacity-50 ${
              isLight
                ? 'border-sky-500/35 bg-sky-500/15 text-sky-900 hover:bg-sky-500/25'
                : 'border-sky-400/35 bg-sky-500/15 text-sky-100 hover:bg-sky-500/25'
            }`}
          >
            <Table2 className="h-3.5 w-3.5" />
            <span>{exportingFormat === 'docx' ? wt(language, 'ws.doc.exporting') : wt(language, 'ws.doc.exportDocx')}</span>
          </button>
          <button
            type="button"
            disabled={exportingFormat !== null}
            onClick={() => void handleExport('xlsx')}
            className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1.5 text-xs font-medium disabled:opacity-50 ${
              isLight
                ? 'border-emerald-500/35 bg-emerald-500/15 text-emerald-900 hover:bg-emerald-500/25'
                : 'border-emerald-400/35 bg-emerald-500/15 text-emerald-100 hover:bg-emerald-500/25'
            }`}
          >
            <FileSpreadsheet className="h-3.5 w-3.5" />
            <span>{exportingFormat === 'xlsx' ? wt(language, 'ws.doc.exporting') : wt(language, 'ws.doc.exportXlsx')}</span>
          </button>
        </div>
      </div>

      {exportError && (
        <div
          role="alert"
          className={`flex items-start justify-between gap-2 rounded-xl border px-3 py-2 text-xs ${
            isLight
              ? 'border-rose-500/40 bg-rose-500/15 text-rose-950'
              : 'border-rose-400/40 bg-rose-500/15 text-rose-100'
          }`}
        >
          <div className="flex items-start gap-2">
            <AlertTriangle className="h-4 w-4 shrink-0 text-amber-500 mt-0.5" />
            <span className="whitespace-pre-wrap">{exportError}</span>
          </div>
          <button
            type="button"
            aria-label="Tutup error dokumen"
            onClick={() => setExportError(null)}
            className="rounded-full p-0.5 opacity-70 hover:opacity-100"
          >
            <X className="h-3.5 w-3.5" />
          </button>
        </div>
      )}

      {exportStatus && (
        <div
          role="status"
          className={`flex items-center gap-2 rounded-xl border px-3 py-2 text-xs ${
            isLight
              ? 'border-emerald-600/35 bg-emerald-500/20 text-emerald-950'
              : 'border-emerald-400/35 bg-emerald-500/15 text-emerald-100'
          }`}
        >
          <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-500" />
          <span className="truncate">{exportStatus}</span>
        </div>
      )}

      {/* Markdown Source + Live Print Preview */}
      <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-2 gap-3">
        <div className="studio-card rounded-[22px] p-3.5 flex flex-col min-h-0">
          <div className={`text-[11px] font-medium pb-2 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
            {wt(language, 'ws.doc.editorHeading')}
          </div>
          <textarea
            value={content}
            onChange={(e) => setContent(e.target.value)}
            placeholder="# Meeting or Lecture Summary&#10;&#10;| Term | Reading | Meaning |&#10;| --- | --- | --- |&#10;| 予定 | よてい | Schedule |"
            className={`flex-1 resize-none rounded-xl border p-3.5 font-mono text-[13px] leading-relaxed focus:border-sky-400/60 focus:outline-none studio-scroll ${
              isLight
                ? 'border-black/10 bg-white/60 text-zinc-900 placeholder:text-zinc-500'
                : 'border-white/10 bg-white/[0.03] text-zinc-100 placeholder:text-zinc-400/70'
            }`}
          />
        </div>

        <div className="studio-card rounded-[22px] p-3.5 flex flex-col min-h-0">
          <div className={`text-[11px] font-medium pb-2 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
            {wt(language, 'ws.doc.previewHeading')}
          </div>
          <div
            className={`flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border p-3.5 ${
              isLight ? 'border-black/10 bg-white/50' : 'border-white/10 bg-white/[0.025]'
            }`}
          >
            {content.trim() ? (
              <SafeMarkdownView surfaceTheme={surfaceTheme} content={content} citations={citations} />
            ) : (
              <p className="text-xs text-zinc-500">
                {wt(language, 'ws.doc.previewEmpty')}
              </p>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
