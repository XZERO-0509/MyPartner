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
import type { AiCitation, AiStudioTheme } from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';

export interface DocumentStudioViewProps {
  surfaceTheme: AiStudioTheme;
  initialTitle: string;
  initialContent: string;
  initialCitations: AiCitation[];
}

const TEMPLATES: Record<'meeting' | 'studyGuide' | 'excelTable', { title: string; body: string }> = {
  meeting: {
    title: 'Ringkasan Rapat / Kuliah',
    body: `# Ringkasan Topik\n\n## Poin Utama\n- Poin 1\n- Poin 2\n- Poin 3\n\n## Tindak Lanjut\n| Tugas | Penanggung Jawab | Tenggat |\n| --- | --- | --- |\n| Review catatan | Saya | Besok |\n`,
  },
  studyGuide: {
    title: 'Panduan Belajar Ujian',
    body: `# Panduan Belajar\n\n## Konsep Inti\nJelaskan definisi dan rumus penting di sini.\n\n## Istilah & Kosakata\n| Istilah | Penjelasan | Contoh |\n| --- | --- | --- |\n| Konsep A | Deskripsi singkat | Contoh penerapan |\n`,
  },
  excelTable: {
    title: 'Tabel Data Ekspor Excel',
    body: `| Topik | Kategori | Status | Catatan |\n| --- | --- | --- | --- |\n| Item 1 | Materi | Selesai | Siap dibaca |\n| Item 2 | Tugas | Berjalan | Perlu revisi |\n`,
  },
};

export function DocumentStudioView({
  surfaceTheme,
  initialTitle,
  initialContent,
  initialCitations,
}: DocumentStudioViewProps) {
  const isLight = surfaceTheme === 'light';
  const [title, setTitle] = useState(initialTitle || 'Study & Work Report');
  const [content, setContent] = useState(initialContent);
  const [citations, setCitations] = useState<AiCitation[]>(initialCitations);
  const [exportStatus, setExportStatus] = useState<string | null>(null);
  const [exportError, setExportError] = useState<string | null>(null);
  const [exportingFormat, setExportingFormat] = useState<string | null>(null);

  useEffect(() => {
    if (initialContent) {
      setTitle(initialTitle || 'Study & Work Report');
      setContent(initialContent);
      setCitations(initialCitations);
    }
  }, [initialTitle, initialContent, initialCitations]);

  const handleApplyTemplate = (preset: 'meeting' | 'studyGuide' | 'excelTable') => {
    const tpl = TEMPLATES[preset];
    if (!title.trim() || title === 'Study & Work Summary') {
      setTitle(tpl.title);
    }
    setContent((prev) => (prev.trim() ? `${prev.trim()}\n\n${tpl.body}` : tpl.body));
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
        setExportStatus(`Exported ${format.toUpperCase()} to ${res.data.savedPath}`);
      } else if (!res.ok) {
        setExportError(res.errorMessage ?? `Failed to export ${format.toUpperCase()}.`);
      }
    } catch (err) {
      setExportError(err instanceof Error ? err.message : 'Export failed.');
    } finally {
      setExportingFormat(null);
    }
  };

  return (
    <div className="h-full flex flex-col gap-3 min-h-0">
      {/* Document Header & Native Export Bar */}
      <div className="studio-card rounded-[20px] p-2.5 flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2 flex-1 min-w-[220px]">
          <input
            type="text"
            value={title}
            onChange={(e) => setTitle(e.target.value)}
            aria-label="Document title"
            placeholder="Document title..."
            className={`w-full max-w-xs rounded-full border px-3 py-1.5 text-xs font-medium focus:border-sky-400/60 focus:outline-none ${
              isLight
                ? 'border-black/10 bg-white/75 text-zinc-900'
                : 'border-white/15 bg-white/[0.05] text-white'
            }`}
          />

          <div className="flex items-center gap-1">
            {(
              [
                { id: 'meeting', label: 'Summary' },
                { id: 'studyGuide', label: 'Study Guide' },
                { id: 'excelTable', label: 'Excel Table' },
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
            <span>{exportingFormat === 'pdf' ? 'Exporting...' : 'Export .pdf'}</span>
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
            <span>{exportingFormat === 'docx' ? 'Exporting...' : 'Export .docx'}</span>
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
            <span>{exportingFormat === 'xlsx' ? 'Exporting...' : 'Export .xlsx'}</span>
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
        <div className="studio-card rounded-[20px] p-3 flex flex-col min-h-0">
          <div className={`text-[11px] pb-2 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
            Structured Markdown Editor (Japanese Kanji, Tables &amp; Notes)
          </div>
          <textarea
            value={content}
            onChange={(e) => setContent(e.target.value)}
            placeholder="# Meeting or Lecture Summary&#10;&#10;| Term | Reading | Meaning |&#10;| --- | --- | --- |&#10;| 予定 | よてい | Schedule |"
            className={`flex-1 resize-none rounded-xl border p-3 font-mono text-xs leading-relaxed focus:border-sky-400/60 focus:outline-none studio-scroll ${
              isLight
                ? 'border-black/10 bg-white/55 text-zinc-900 placeholder:text-zinc-500'
                : 'border-white/10 bg-white/[0.03] text-zinc-100 placeholder:text-zinc-400/70'
            }`}
          />
        </div>

        <div className="studio-card rounded-[20px] p-3 flex flex-col min-h-0">
          <div className={`text-[11px] pb-2 ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
            Live Print Preview
          </div>
          <div
            className={`flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border p-3 ${
              isLight ? 'border-black/10 bg-white/45' : 'border-white/10 bg-white/[0.02]'
            }`}
          >
            {content.trim() ? (
              <SafeMarkdownView surfaceTheme={surfaceTheme} content={content} citations={citations} />
            ) : (
              <p className="text-xs text-zinc-500">
                Type or send notes here to format and export natively to PDF, Word, or Excel.
              </p>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
