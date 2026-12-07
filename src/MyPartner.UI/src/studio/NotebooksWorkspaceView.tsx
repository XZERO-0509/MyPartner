import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  ArrowLeft,
  ArrowUpRight,
  BookOpen,
  Edit2,
  ExternalLink,
  FileOutput,
  FilePlus2,
  FileText,
  FolderOpen,
  Grid,
  Image as ImageIcon,
  Link2,
  List,
  MoreVertical,
  Pin,
  PinOff,
  Plus,
  Search,
  StickyNote,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiStudioTheme,
  NotebookDetail,
  NotebookFilePreview,
  NotebookSourceRecord,
  NotebookSummary,
  ScratchpadNote,
} from '../bridge/types';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';

export interface NotebooksWorkspaceViewProps {
  surfaceTheme: AiStudioTheme;
  externalSearchQuery?: string;
  onSendToDocument: (title: string, content: string) => void;
}

const TOPIC_EMOJIS = ['📘', '💡', '💻', '🏫', '🌐', '🛡️', '🎨', '☕', '📊', '📝', '🔬', '🎯'] as const;

function formatIndoDate(iso: string): string {
  const dt = new Date(iso);
  if (Number.isNaN(dt.getTime())) {
    return iso;
  }
  return dt.toLocaleDateString('id-ID', {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
  });
}

function formatFileSize(bytes: number): string {
  if (!bytes || bytes <= 0) {
    return '';
  }
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function NotebooksWorkspaceView({
  surfaceTheme,
  externalSearchQuery,
  onSendToDocument,
}: NotebooksWorkspaceViewProps) {
  const isLight = surfaceTheme === 'light';
  const [subTab, setSubTab] = useState<'notebooks' | 'quickNotes'>('notebooks');

  const [notebooks, setNotebooks] = useState<NotebookSummary[]>([]);
  const [activeDetail, setActiveDetail] = useState<NotebookDetail | null>(null);
  const [searchQuery, setSearchQuery] = useState(externalSearchQuery ?? '');
  const [viewMode, setViewMode] = useState<'grid' | 'list'>('grid');
  const [sortBy, setSortBy] = useState<'recent' | 'alpha'>('recent');

  const [createOpen, setCreateOpen] = useState(false);
  const [newTitle, setNewTitle] = useState('');
  const [newEmoji, setNewEmoji] = useState<string>('📘');
  const [menuNotebookId, setMenuNotebookId] = useState<string | null>(null);
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [renameDraft, setRenameDraft] = useState('');

  // Inside Notebook Detail
  const [sourceFilter, setSourceFilter] = useState<'all' | 'file' | 'note' | 'link'>('all');
  const [selectedSourceId, setSelectedSourceId] = useState<string | null>(null);
  const [filePreview, setFilePreview] = useState<NotebookFilePreview | null>(null);
  const [noteTitleDraft, setNoteTitleDraft] = useState('');
  const [noteContentDraft, setNoteContentDraft] = useState('');
  const [notePreviewMode, setNotePreviewMode] = useState(false);
  const [addLinkOpen, setAddLinkOpen] = useState(false);
  const [linkTitleDraft, setLinkTitleDraft] = useState('');
  const [linkUrlDraft, setLinkUrlDraft] = useState('');
  const [statusBanner, setStatusBanner] = useState<string | null>(null);

  // Quick Scratchpad Notes tab state
  const [quickNotes, setQuickNotes] = useState<ScratchpadNote[]>([]);
  const [newQuickTitle, setNewQuickTitle] = useState('');
  const [newQuickContent, setNewQuickContent] = useState('');

  useEffect(() => {
    if (externalSearchQuery !== undefined) {
      setSearchQuery(externalSearchQuery);
    }
  }, [externalSearchQuery]);

  const loadNotebooks = useCallback(async () => {
    try {
      const res = await hostBridge.send('notebook:list', {});
      if (res.ok && Array.isArray(res.data)) {
        setNotebooks(res.data);
      }
    } catch {
      // Ignore standalone fallback.
    }
  }, []);

  const loadQuickNotes = useCallback(async () => {
    try {
      const res = await hostBridge.send('data:crud', { entity: 'scratchpad', action: 'list' });
      if (res.ok && Array.isArray(res.data)) {
        setQuickNotes(res.data as ScratchpadNote[]);
      }
    } catch {
      // Ignore standalone fallback.
    }
  }, []);

  const loadNotebookDetail = useCallback(async (notebookId: string) => {
    const res = await hostBridge.send('notebook:get', { notebookId });
    if (res.ok && res.data) {
      setActiveDetail(res.data);
      const firstSource = res.data.sources[0];
      if (firstSource) {
        setSelectedSourceId(firstSource.id);
        if (firstSource.kind === 'note') {
          setNoteTitleDraft(firstSource.title);
          setNoteContentDraft(firstSource.noteContent ?? '');
          setFilePreview(null);
        } else if (firstSource.kind === 'file') {
          const prevRes = await hostBridge.send('notebook:readPreview', { sourceId: firstSource.id });
          if (prevRes.ok && prevRes.data) {
            setFilePreview(prevRes.data);
          }
        }
      } else {
        setSelectedSourceId(null);
        setFilePreview(null);
      }
    }
  }, []);

  useEffect(() => {
    void loadNotebooks();
    void loadQuickNotes();
  }, [loadNotebooks, loadQuickNotes]);

  const handleCreateNotebook = async () => {
    const title = newTitle.trim() || 'Notebook baru';
    const res = await hostBridge.send('notebook:create', { title, emoji: newEmoji });
    setCreateOpen(false);
    setNewTitle('');
    await loadNotebooks();
    if (res.ok && res.data) {
      await loadNotebookDetail(res.data.id);
    }
  };

  const handleRenameCommit = async (notebookId: string) => {
    const trimmed = renameDraft.trim();
    if (trimmed) {
      await hostBridge.send('notebook:update', { notebookId, title: trimmed });
      await loadNotebooks();
      if (activeDetail?.notebook.id === notebookId) {
        await loadNotebookDetail(notebookId);
      }
    }
    setRenamingId(null);
  };

  const handleDeleteNotebook = async (notebookId: string) => {
    await hostBridge.send('notebook:delete', { notebookId });
    setMenuNotebookId(null);
    if (activeDetail?.notebook.id === notebookId) {
      setActiveDetail(null);
    }
    await loadNotebooks();
  };

  const handleSelectSource = async (src: NotebookSourceRecord) => {
    setSelectedSourceId(src.id);
    setNotePreviewMode(false);
    if (src.kind === 'note') {
      setNoteTitleDraft(src.title);
      setNoteContentDraft(src.noteContent ?? '');
      setFilePreview(null);
    } else if (src.kind === 'file') {
      setFilePreview(null);
      const prev = await hostBridge.send('notebook:readPreview', { sourceId: src.id });
      if (prev.ok && prev.data) {
        setFilePreview(prev.data);
      }
    } else {
      setFilePreview(null);
    }
  };

  const handlePickFiles = async () => {
    if (!activeDetail) {
      return;
    }
    const res = await hostBridge.send('notebook:pickFiles', { notebookId: activeDetail.notebook.id });
    if (res.ok && Array.isArray(res.data) && res.data.length > 0) {
      setStatusBanner(`${res.data.length} file berhasil ditambahkan ke topik.`);
      await loadNotebookDetail(activeDetail.notebook.id);
      await loadNotebooks();
    }
  };

  const handleAddNote = async () => {
    if (!activeDetail) {
      return;
    }
    const res = await hostBridge.send('notebook:addNote', {
      notebookId: activeDetail.notebook.id,
      title: 'Catatan Topik Baru',
      content: `# Catatan Topik\n\nRingkas ide, rumus, atau poin penting topik **${activeDetail.notebook.title}** di sini.`,
    });
    if (res.ok && res.data) {
      await loadNotebookDetail(activeDetail.notebook.id);
      await loadNotebooks();
      await handleSelectSource(res.data);
    }
  };

  const handleSaveSelectedNote = async () => {
    if (!selectedSourceId || !activeDetail) {
      return;
    }
    const res = await hostBridge.send('notebook:updateNote', {
      sourceId: selectedSourceId,
      title: noteTitleDraft.trim() || 'Catatan Topik',
      content: noteContentDraft,
    });
    if (res.ok) {
      setStatusBanner('Catatan tersimpan & terenkripsi DPAPI.');
      await loadNotebookDetail(activeDetail.notebook.id);
      await loadNotebooks();
    }
  };

  const handleAddLink = async () => {
    if (!activeDetail || !linkUrlDraft.trim()) {
      return;
    }
    const res = await hostBridge.send('notebook:addLink', {
      notebookId: activeDetail.notebook.id,
      title: linkTitleDraft.trim() || linkUrlDraft.trim(),
      url: linkUrlDraft.trim(),
    });
    if (res.ok) {
      setAddLinkOpen(false);
      setLinkTitleDraft('');
      setLinkUrlDraft('');
      await loadNotebookDetail(activeDetail.notebook.id);
      await loadNotebooks();
    } else {
      setStatusBanner(res.errorMessage ?? 'URL harus menggunakan http:// atau https://.');
    }
  };

  const handleDeleteSource = async (sourceId: string) => {
    if (!activeDetail) {
      return;
    }
    await hostBridge.send('notebook:deleteSource', { sourceId });
    if (selectedSourceId === sourceId) {
      setSelectedSourceId(null);
      setFilePreview(null);
    }
    await loadNotebookDetail(activeDetail.notebook.id);
    await loadNotebooks();
  };

  const handleExportNotebookToDocs = () => {
    if (!activeDetail) {
      return;
    }
    const noteSections = activeDetail.sources
      .filter((s) => s.kind === 'note')
      .map((s) => `## ${s.title}\n\n${s.noteContent ?? ''}`)
      .join('\n\n---\n\n');
    const sourceList = activeDetail.sources
      .filter((s) => s.kind !== 'note')
      .map((s) => `- **${s.fileExt ?? s.kind.toUpperCase()}**: ${s.title} (${s.url ?? s.filePath ?? ''})`)
      .join('\n');

    const combined = [
      `# ${activeDetail.notebook.emoji} ${activeDetail.notebook.title}`,
      noteSections,
      sourceList ? `## Daftar Sumber File & Tautan\n\n${sourceList}` : '',
    ]
      .filter(Boolean)
      .join('\n\n');

    onSendToDocument(activeDetail.notebook.title, combined);
  };

  const handlePromoteQuickNote = async (note: ScratchpadNote, targetNotebookId: string) => {
    await hostBridge.send('notebook:addNote', {
      notebookId: targetNotebookId,
      title: note.title || 'Catatan Island',
      content: note.content,
    });
    setStatusBanner(`Catatan "${note.title || 'Untitled'}" ditambahkan ke notebook.`);
    await loadNotebooks();
  };

  const handleCreateQuickNote = async () => {
    if (!newQuickContent.trim() && !newQuickTitle.trim()) {
      return;
    }
    await hostBridge.send('data:crud', {
      entity: 'scratchpad',
      action: 'create',
      title: newQuickTitle.trim() || 'Catatan Cepat',
      content: newQuickContent.trim(),
      pinned: false,
    });
    setNewQuickTitle('');
    setNewQuickContent('');
    await loadQuickNotes();
  };

  const filteredNotebooks = useMemo(() => {
    const q = searchQuery.trim().toLowerCase();
    const list = q
      ? notebooks.filter((n) => n.title.toLowerCase().includes(q))
      : [...notebooks];
    if (sortBy === 'alpha') {
      list.sort((a, b) => a.title.localeCompare(b.title));
    }
    return list;
  }, [notebooks, searchQuery, sortBy]);

  const selectedSource =
    activeDetail?.sources.find((s) => s.id === selectedSourceId) ?? null;
  const filteredSources =
    activeDetail?.sources.filter((s) => sourceFilter === 'all' || s.kind === sourceFilter) ?? [];

  if (activeDetail) {
    return (
      <div className="h-full min-h-0 flex flex-col gap-2.5">
        {/* Detail Header */}
        <div className="studio-card rounded-[20px] px-3 py-2.5 flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-2 min-w-0">
            <button
              type="button"
              onClick={() => {
                setActiveDetail(null);
                setSelectedSourceId(null);
              }}
              className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1 text-xs font-medium ${
                isLight
                  ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white'
                  : 'border-white/15 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
              }`}
            >
              <ArrowLeft className="h-3.5 w-3.5" />
              <span>Semua Notebook</span>
            </button>

            <span className="text-lg">{activeDetail.notebook.emoji}</span>
            <h2 className="text-sm font-semibold truncate max-w-[240px]">
              {activeDetail.notebook.title}
            </h2>
            <span className={`text-[11px] ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
              · {activeDetail.sources.length} sumber
            </span>
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <button
              type="button"
              onClick={() => void handlePickFiles()}
              className="inline-flex items-center gap-1 rounded-full bg-[#0A84FF] px-3 py-1.5 text-xs font-medium text-white hover:bg-[#1b8eff]"
            >
              <FilePlus2 className="h-3.5 w-3.5" />
              <span>+ Tambah File</span>
            </button>
            <button
              type="button"
              onClick={() => void handleAddNote()}
              className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1.5 text-xs font-medium ${
                isLight
                  ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white'
                  : 'border-white/15 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
              }`}
            >
              <StickyNote className="h-3.5 w-3.5 text-amber-400" />
              <span>+ Catatan</span>
            </button>
            <button
              type="button"
              onClick={() => setAddLinkOpen((v) => !v)}
              className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1.5 text-xs font-medium ${
                isLight
                  ? 'border-black/10 bg-white/70 text-zinc-800 hover:bg-white'
                  : 'border-white/15 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
              }`}
            >
              <Link2 className="h-3.5 w-3.5 text-sky-400" />
              <span>+ Tautan</span>
            </button>
            <button
              type="button"
              onClick={handleExportNotebookToDocs}
              className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1.5 text-xs font-medium ${
                isLight
                  ? 'border-emerald-500/35 bg-emerald-500/15 text-emerald-900'
                  : 'border-emerald-400/35 bg-emerald-500/15 text-emerald-200'
              }`}
            >
              <FileOutput className="h-3.5 w-3.5" />
              <span>Ke Documents</span>
            </button>
          </div>
        </div>

        {addLinkOpen && (
          <div className="studio-card rounded-2xl p-2.5 flex flex-wrap items-center gap-2">
            <input
              type="text"
              value={linkTitleDraft}
              onChange={(e) => setLinkTitleDraft(e.target.value)}
              placeholder="Judul referensi (opsional)"
              className={`w-48 rounded-xl border px-2.5 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/30 text-white'
              }`}
            />
            <input
              type="url"
              value={linkUrlDraft}
              onChange={(e) => setLinkUrlDraft(e.target.value)}
              placeholder="https://..."
              className={`flex-1 min-w-[200px] rounded-xl border px-2.5 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/30 text-white'
              }`}
            />
            <button
              type="button"
              onClick={() => void handleAddLink()}
              className="rounded-xl bg-[#0A84FF] px-3 py-1.5 text-xs font-medium text-white"
            >
              Simpan Tautan
            </button>
          </div>
        )}

        {statusBanner && (
          <div className="rounded-xl border border-emerald-400/35 bg-emerald-500/15 px-3 py-1.5 text-xs text-emerald-300 flex items-center justify-between">
            <span>{statusBanner}</span>
            <button type="button" onClick={() => setStatusBanner(null)} className="opacity-70 hover:opacity-100">
              ×
            </button>
          </div>
        )}

        {/* Two-Pane NotebookLM Source Collector & Viewer */}
        <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-12 gap-3">
          {/* Sources Column */}
          <aside className="studio-card md:col-span-5 rounded-[20px] p-3 flex flex-col min-h-0 gap-2">
            <div className="flex items-center justify-between gap-1">
              <span className="text-xs font-semibold">Sumber Topik</span>
              <div className="flex items-center gap-1">
                {(
                  [
                    { id: 'all', label: 'Semua' },
                    { id: 'file', label: 'File' },
                    { id: 'note', label: 'Catatan' },
                    { id: 'link', label: 'Tautan' },
                  ] as const
                ).map((f) => (
                  <button
                    key={f.id}
                    type="button"
                    onClick={() => setSourceFilter(f.id)}
                    className={`rounded-full px-2 py-0.5 text-[10.5px] font-medium ${
                      sourceFilter === f.id ? 'studio-active-pill' : 'opacity-70 hover:opacity-100'
                    }`}
                  >
                    {f.label}
                  </button>
                ))}
              </div>
            </div>

            <div className="flex-1 min-h-0 overflow-y-auto studio-scroll space-y-1.5 pr-0.5">
              {filteredSources.length === 0 ? (
                <div className="rounded-xl border border-dashed border-white/15 p-4 text-center text-xs opacity-70 space-y-1.5">
                  <p>Belum ada sumber untuk topik ini.</p>
                  <p className="text-[11px]">
                    Klik <strong>+ Tambah File</strong> untuk mengumpulkan PDF, Word, Excel, gambar, atau catatan ke topik{' '}
                    <strong>{activeDetail.notebook.title}</strong>.
                  </p>
                </div>
              ) : (
                filteredSources.map((src) => {
                  const selected = src.id === selectedSourceId;
                  return (
                    <div
                      key={src.id}
                      className={`group rounded-xl border p-2.5 transition-colors cursor-pointer ${
                        selected
                          ? isLight
                            ? 'border-sky-500/45 bg-sky-500/15'
                            : 'border-sky-400/45 bg-sky-500/15'
                          : isLight
                            ? 'border-black/10 bg-white/55 hover:bg-white/80'
                            : 'border-white/10 bg-white/[0.04] hover:bg-white/[0.08]'
                      }`}
                      onClick={() => void handleSelectSource(src)}
                    >
                      <div className="flex items-start justify-between gap-2">
                        <div className="min-w-0 flex-1">
                          <div className="flex items-center gap-1.5">
                            <span className="rounded bg-sky-500/20 px-1.5 py-0.5 text-[9.5px] font-bold text-sky-400 uppercase">
                              {src.fileExt || src.kind}
                            </span>
                            <span className="text-xs font-medium truncate">{src.title}</span>
                          </div>
                          <div className="mt-1 text-[10.5px] opacity-65 truncate">
                            {src.kind === 'file'
                              ? `${formatFileSize(src.fileSize)} · ${src.filePath ?? ''}`
                              : src.kind === 'link'
                                ? src.url
                                : (src.noteContent ?? '').slice(0, 60) || 'Catatan kosong'}
                          </div>
                        </div>

                        <button
                          type="button"
                          aria-label={`Hapus sumber ${src.title}`}
                          onClick={(e) => {
                            e.stopPropagation();
                            void handleDeleteSource(src.id);
                          }}
                          className="opacity-0 group-hover:opacity-100 rounded-full p-1 hover:bg-rose-500/20 hover:text-rose-400"
                        >
                          <Trash2 className="h-3.5 w-3.5" />
                        </button>
                      </div>
                    </div>
                  );
                })
              )}
            </div>
          </aside>

          {/* Right Preview / Note Editor */}
          <section className="studio-card md:col-span-7 rounded-[20px] p-3 flex flex-col min-h-0 gap-2">
            {!selectedSource ? (
              <div className="flex-1 flex flex-col items-center justify-center text-center opacity-70 text-xs gap-2 p-6">
                <BookOpen className="h-8 w-8 text-sky-400 opacity-80" />
                <p>Pilih file, catatan, atau tautan di panel Sumber untuk melihat atau mengedit isinya.</p>
              </div>
            ) : selectedSource.kind === 'note' ? (
              <>
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <input
                    type="text"
                    aria-label="Judul catatan topik"
                    value={noteTitleDraft}
                    onChange={(e) => setNoteTitleDraft(e.target.value)}
                    className={`flex-1 min-w-[180px] rounded-xl border px-2.5 py-1.5 text-xs font-semibold ${
                      isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/25 text-white'
                    }`}
                  />
                  <div className="flex items-center gap-1.5">
                    <button
                      type="button"
                      onClick={() => setNotePreviewMode((v) => !v)}
                      className={`rounded-full border px-2.5 py-1 text-[11px] font-medium ${
                        isLight ? 'border-black/10 bg-white/70 text-zinc-800' : 'border-white/15 bg-white/[0.06] text-zinc-200'
                      }`}
                    >
                      {notePreviewMode ? 'Edit' : 'Preview'}
                    </button>
                    <button
                      type="button"
                      onClick={() => void handleSaveSelectedNote()}
                      className="rounded-full bg-[#0A84FF] px-3 py-1 text-[11px] font-medium text-white hover:bg-[#1b8eff]"
                    >
                      Simpan Catatan
                    </button>
                  </div>
                </div>
                {notePreviewMode ? (
                  <div className="flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border border-white/10 p-3">
                    <SafeMarkdownView surfaceTheme={surfaceTheme} content={noteContentDraft} />
                  </div>
                ) : (
                  <textarea
                    value={noteContentDraft}
                    onChange={(e) => setNoteContentDraft(e.target.value)}
                    placeholder="Tulis catatan Markdown topik ini..."
                    className={`flex-1 resize-none rounded-xl border p-3 font-mono text-xs leading-relaxed focus:outline-none studio-scroll ${
                      isLight
                        ? 'border-black/10 bg-white/60 text-zinc-900'
                        : 'border-white/10 bg-black/20 text-zinc-100'
                    }`}
                  />
                )}
              </>
            ) : (
              <>
                <div className="flex flex-wrap items-center justify-between gap-2 pb-1 border-b border-white/10">
                  <div className="min-w-0">
                    <div className="text-xs font-semibold truncate">{selectedSource.title}</div>
                    <div className="text-[10.5px] opacity-65 truncate">
                      {selectedSource.filePath ?? selectedSource.url}
                    </div>
                  </div>
                  <div className="flex items-center gap-1.5">
                    <button
                      type="button"
                      onClick={() => void hostBridge.send('notebook:openSource', { sourceId: selectedSource.id })}
                      className="inline-flex items-center gap-1 rounded-full bg-[#0A84FF] px-3 py-1 text-[11px] font-medium text-white hover:bg-[#1b8eff]"
                    >
                      <ExternalLink className="h-3 w-3" />
                      <span>{selectedSource.kind === 'link' ? 'Buka Tautan' : 'Buka File'}</span>
                    </button>
                    {selectedSource.kind === 'file' && (
                      <button
                        type="button"
                        onClick={() => void hostBridge.send('notebook:revealSource', { sourceId: selectedSource.id })}
                        className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1 text-[11px] font-medium ${
                          isLight ? 'border-black/10 bg-white/70 text-zinc-800' : 'border-white/15 bg-white/[0.06] text-zinc-200'
                        }`}
                      >
                        <FolderOpen className="h-3 w-3" />
                        <span>Folder</span>
                      </button>
                    )}
                  </div>
                </div>

                <div className="flex-1 min-h-0 overflow-y-auto studio-scroll rounded-xl border border-white/10 p-3">
                  {filePreview?.supported && filePreview.content !== null && filePreview.content !== undefined ? (
                    <pre className="whitespace-pre-wrap font-mono text-[11.5px] leading-relaxed">
                      {filePreview.content}
                    </pre>
                  ) : (
                    <div className="text-xs opacity-75 space-y-2">
                      <FileText className="h-6 w-6 text-sky-400" />
                      <p>
                        {filePreview?.message ||
                          (selectedSource.kind === 'link'
                            ? 'Klik "Buka Tautan" untuk membuka referensi web ini di browser default Windows.'
                            : 'Klik "Buka File" untuk membuka file langsung di aplikasi default Windows.')}
                      </p>
                    </div>
                  )}
                </div>
              </>
            )}
          </section>
        </div>
      </div>
    );
  }

  return (
    <div className="h-full min-h-0 flex flex-col gap-3">
      {/* Top NotebookLM-style Header + Sub-tabs */}
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <div className="inline-flex rounded-full border border-white/15 p-0.5 bg-white/[0.04]">
            <button
              type="button"
              onClick={() => setSubTab('notebooks')}
              className={`rounded-full px-3 py-1 text-xs font-medium ${
                subTab === 'notebooks' ? 'studio-active-pill' : 'opacity-75 hover:opacity-100'
              }`}
            >
              Notebook saya ({notebooks.length})
            </button>
            <button
              type="button"
              onClick={() => setSubTab('quickNotes')}
              className={`rounded-full px-3 py-1 text-xs font-medium ${
                subTab === 'quickNotes' ? 'studio-active-pill' : 'opacity-75 hover:opacity-100'
              }`}
            >
              Catatan Cepat ({quickNotes.length})
            </button>
          </div>
        </div>

        {subTab === 'notebooks' && (
          <div className="flex flex-wrap items-center gap-2">
            <div className="relative">
              <Search className="pointer-events-none absolute left-2.5 top-1/2 -translate-y-1/2 h-3.5 w-3.5 opacity-60" />
              <input
                type="text"
                aria-label="Telusuri notebook"
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
                placeholder="Telusuri notebook..."
                className={`w-48 rounded-full border pl-8 pr-3 py-1.5 text-xs focus:border-sky-400/60 focus:outline-none ${
                  isLight
                    ? 'border-black/10 bg-white/70 text-zinc-900 placeholder:text-zinc-500'
                    : 'border-white/15 bg-white/[0.06] text-zinc-100 placeholder:text-zinc-400'
                }`}
              />
            </div>

            <div className="inline-flex rounded-full border border-white/15 p-0.5">
              <button
                type="button"
                aria-label="Tampilan Grid"
                onClick={() => setViewMode('grid')}
                className={`rounded-full p-1 ${viewMode === 'grid' ? 'studio-active-pill' : 'opacity-70'}`}
              >
                <Grid className="h-3.5 w-3.5" />
              </button>
              <button
                type="button"
                aria-label="Tampilan Daftar"
                onClick={() => setViewMode('list')}
                className={`rounded-full p-1 ${viewMode === 'list' ? 'studio-active-pill' : 'opacity-70'}`}
              >
                <List className="h-3.5 w-3.5" />
              </button>
            </div>

            <select
              aria-label="Urutkan notebook"
              value={sortBy}
              onChange={(e) => setSortBy(e.target.value as 'recent' | 'alpha')}
              className={`rounded-full border px-2.5 py-1 text-xs ${
                isLight ? 'border-black/10 bg-white/80 text-zinc-900' : 'border-white/15 bg-zinc-900 text-zinc-100'
              }`}
            >
              <option value="recent">Terbaru</option>
              <option value="alpha">A - Z</option>
            </select>

            <button
              type="button"
              onClick={() => setCreateOpen((v) => !v)}
              className="inline-flex items-center gap-1 rounded-full bg-[#0A84FF] px-3.5 py-1.5 text-xs font-medium text-white hover:bg-[#1b8eff]"
            >
              <Plus className="h-3.5 w-3.5" />
              <span>+ Notebook baru</span>
            </button>
          </div>
        )}
      </div>

      {createOpen && (
        <div className="studio-card rounded-2xl p-3 space-y-2.5">
          <div className="text-xs font-semibold">Buat Notebook Topik Baru</div>
          <div className="flex flex-wrap items-center gap-2">
            <input
              type="text"
              aria-label="Nama notebook baru"
              value={newTitle}
              onChange={(e) => setNewTitle(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  void handleCreateNotebook();
                }
              }}
              placeholder="Contoh: DATABASE(SEM2), JAVA : semester 2, Skripsi..."
              className={`flex-1 min-w-[220px] rounded-xl border px-3 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/80 text-zinc-900' : 'border-white/15 bg-black/30 text-white'
              }`}
            />
            <button
              type="button"
              onClick={() => void handleCreateNotebook()}
              className="rounded-xl bg-[#0A84FF] px-3.5 py-1.5 text-xs font-medium text-white"
            >
              Buat Notebook
            </button>
          </div>
          <div className="flex flex-wrap items-center gap-1">
            {TOPIC_EMOJIS.map((em) => (
              <button
                key={em}
                type="button"
                onClick={() => setNewEmoji(em)}
                className={`rounded-lg px-2 py-1 text-sm ${
                  newEmoji === em ? 'bg-sky-500/30 ring-1 ring-sky-400' : 'hover:bg-white/10'
                }`}
              >
                {em}
              </button>
            ))}
          </div>
        </div>
      )}

      {statusBanner && (
        <div className="rounded-xl border border-emerald-400/35 bg-emerald-500/15 px-3 py-1.5 text-xs text-emerald-300 flex items-center justify-between">
          <span>{statusBanner}</span>
          <button type="button" onClick={() => setStatusBanner(null)}>×</button>
        </div>
      )}

      {subTab === 'notebooks' ? (
        <div className="flex-1 min-h-0 overflow-y-auto studio-scroll pr-1">
          {filteredNotebooks.length === 0 ? (
            <div className="studio-card rounded-[24px] p-8 text-center space-y-2.5">
              <BookOpen className="h-9 w-9 text-sky-400 mx-auto" />
              <h3 className="text-sm font-semibold">Belum ada Notebook Topik</h3>
              <p className="text-xs opacity-75 max-w-md mx-auto">
                Kelompokkan PDF kuliah, tugas, kode, tautan web, dan catatan penting berdasarkan topiknya — mirip Google NotebookLM.
              </p>
              <button
                type="button"
                onClick={() => setCreateOpen(true)}
                className="inline-flex items-center gap-1 rounded-full bg-[#0A84FF] px-4 py-1.5 text-xs font-medium text-white"
              >
                <Plus className="h-3.5 w-3.5" />
                <span>Buat Notebook Pertama</span>
              </button>
            </div>
          ) : viewMode === 'grid' ? (
            <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
              {filteredNotebooks.map((nb) => (
                <div
                  key={nb.id}
                  onClick={() => void loadNotebookDetail(nb.id)}
                  className="studio-card relative rounded-[20px] min-h-[144px] p-4 flex flex-col justify-between overflow-hidden cursor-pointer hover:brightness-110 transition-all"
                  style={
                    nb.coverImageDataUrl
                      ? {
                          backgroundImage: `linear-gradient(180deg, rgba(10,13,20,0.18), rgba(10,13,20,0.84)), url(${nb.coverImageDataUrl})`,
                          backgroundSize: 'cover',
                          backgroundPosition: 'center',
                          color: '#ffffff',
                        }
                      : undefined
                  }
                >
                  <div className="flex items-start justify-between gap-2">
                    <span className="text-2xl leading-none">{nb.coverImageDataUrl ? '' : nb.emoji}</span>
                    <div className="flex items-center gap-1">
                      {nb.pinned && <Pin className="h-3.5 w-3.5 text-amber-400" />}
                      <button
                        type="button"
                        aria-label={`Menu notebook ${nb.title}`}
                        onClick={(e) => {
                          e.stopPropagation();
                          setMenuNotebookId((cur) => (cur === nb.id ? null : nb.id));
                        }}
                        className="rounded-full p-1 hover:bg-white/15"
                      >
                        <MoreVertical className="h-3.5 w-3.5" />
                      </button>
                    </div>
                  </div>

                  {menuNotebookId === nb.id && (
                    <div
                      onClick={(e) => e.stopPropagation()}
                      className="studio-popover absolute right-2 top-10 z-20 w-44 p-1.5 text-xs space-y-0.5"
                    >
                      <button
                        type="button"
                        onClick={() => {
                          setRenamingId(nb.id);
                          setRenameDraft(nb.title);
                          setMenuNotebookId(null);
                        }}
                        className="w-full rounded-lg px-2.5 py-1.5 text-left hover:bg-white/10 flex items-center gap-2"
                      >
                        <Edit2 className="h-3.5 w-3.5" />
                        <span>Ganti Nama</span>
                      </button>
                      <button
                        type="button"
                        onClick={async () => {
                          setMenuNotebookId(null);
                          await hostBridge.send('notebook:pickCover', { notebookId: nb.id });
                          await loadNotebooks();
                        }}
                        className="w-full rounded-lg px-2.5 py-1.5 text-left hover:bg-white/10 flex items-center gap-2"
                      >
                        <ImageIcon className="h-3.5 w-3.5" />
                        <span>Pasang Cover</span>
                      </button>
                      {nb.coverImageDataUrl && (
                        <button
                          type="button"
                          onClick={async () => {
                            setMenuNotebookId(null);
                            await hostBridge.send('notebook:update', { notebookId: nb.id, clearCover: true });
                            await loadNotebooks();
                          }}
                          className="w-full rounded-lg px-2.5 py-1.5 text-left hover:bg-white/10 flex items-center gap-2"
                        >
                          <ImageIcon className="h-3.5 w-3.5 opacity-60" />
                          <span>Hapus Cover</span>
                        </button>
                      )}
                      <button
                        type="button"
                        onClick={async () => {
                          setMenuNotebookId(null);
                          await hostBridge.send('notebook:update', { notebookId: nb.id, pinned: !nb.pinned });
                          await loadNotebooks();
                        }}
                        className="w-full rounded-lg px-2.5 py-1.5 text-left hover:bg-white/10 flex items-center gap-2"
                      >
                        {nb.pinned ? <PinOff className="h-3.5 w-3.5" /> : <Pin className="h-3.5 w-3.5" />}
                        <span>{nb.pinned ? 'Lepas Pin' : 'Pin di Atas'}</span>
                      </button>
                      <button
                        type="button"
                        onClick={() => void handleDeleteNotebook(nb.id)}
                        className="w-full rounded-lg px-2.5 py-1.5 text-left text-rose-300 hover:bg-rose-500/20 flex items-center gap-2"
                      >
                        <Trash2 className="h-3.5 w-3.5" />
                        <span>Hapus</span>
                      </button>
                    </div>
                  )}

                  <div className="pt-4 space-y-1">
                    {renamingId === nb.id ? (
                      <input
                        type="text"
                        value={renameDraft}
                        onClick={(e) => e.stopPropagation()}
                        onChange={(e) => setRenameDraft(e.target.value)}
                        onBlur={() => void handleRenameCommit(nb.id)}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            void handleRenameCommit(nb.id);
                          }
                        }}
                        autoFocus
                        className="w-full rounded-lg border border-sky-400 bg-black/50 px-2 py-0.5 text-xs text-white"
                      />
                    ) : (
                      <div className="text-[13px] font-semibold line-clamp-2 leading-snug">{nb.title}</div>
                    )}
                    <div className="text-[10.5px] opacity-75">
                      {formatIndoDate(nb.updatedAt)} · {nb.sourceCount} sumber
                    </div>
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="space-y-1.5">
              {filteredNotebooks.map((nb) => (
                <button
                  key={nb.id}
                  type="button"
                  onClick={() => void loadNotebookDetail(nb.id)}
                  className="studio-card w-full rounded-2xl px-3.5 py-2.5 flex items-center justify-between gap-3 text-left hover:brightness-105"
                >
                  <div className="flex items-center gap-2.5 min-w-0">
                    <span className="text-lg">{nb.emoji}</span>
                    <span className="text-xs font-semibold truncate">{nb.title}</span>
                    {nb.pinned && <Pin className="h-3 w-3 text-amber-400 shrink-0" />}
                  </div>
                  <div className="text-[11px] opacity-70 shrink-0">
                    {formatIndoDate(nb.updatedAt)} · {nb.sourceCount} sumber
                  </div>
                </button>
              ))}
            </div>
          )}
        </div>
      ) : (
        /* Quick Scratchpad Notes synced with Dynamic Island */
        <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-12 gap-3">
          <div className="studio-card md:col-span-4 rounded-[20px] p-3 space-y-2">
            <div className="text-xs font-semibold">Tambah Catatan Cepat (Island)</div>
            <input
              type="text"
              value={newQuickTitle}
              onChange={(e) => setNewQuickTitle(e.target.value)}
              placeholder="Judul catatan..."
              className={`w-full rounded-xl border px-2.5 py-1.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/25 text-white'
              }`}
            />
            <textarea
              rows={5}
              value={newQuickContent}
              onChange={(e) => setNewQuickContent(e.target.value)}
              placeholder="Tulis catatan cepat..."
              className={`w-full resize-none rounded-xl border p-2.5 text-xs ${
                isLight ? 'border-black/10 bg-white/75 text-zinc-900' : 'border-white/15 bg-black/25 text-white'
              }`}
            />
            <button
              type="button"
              onClick={() => void handleCreateQuickNote()}
              className="w-full rounded-xl bg-[#0A84FF] py-1.5 text-xs font-medium text-white"
            >
              Simpan Catatan Cepat
            </button>
          </div>

          <div className="studio-card md:col-span-8 rounded-[20px] p-3 overflow-y-auto studio-scroll space-y-2">
            {quickNotes.length === 0 ? (
              <p className="text-xs opacity-65">Belum ada catatan cepat di Dynamic Island.</p>
            ) : (
              quickNotes.map((qn) => (
                <div key={qn.id} className="rounded-xl border border-white/10 bg-white/[0.04] p-2.5 space-y-1.5">
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-xs font-semibold">{qn.title || 'Catatan Cepat'}</span>
                    <div className="flex items-center gap-1.5">
                      {notebooks.length > 0 && (
                        <select
                          aria-label={`Masukkan ${qn.title} ke notebook`}
                          defaultValue=""
                          onChange={(e) => {
                            const nbId = e.target.value;
                            if (nbId) {
                              void handlePromoteQuickNote(qn, nbId);
                              e.target.value = '';
                            }
                          }}
                          className={`rounded-lg border px-2 py-0.5 text-[10.5px] ${
                            isLight ? 'border-black/10 bg-white text-zinc-900' : 'border-white/15 bg-zinc-900 text-zinc-100'
                          }`}
                        >
                          <option value="" disabled>
                            + Ke Notebook...
                          </option>
                          {notebooks.map((nb) => (
                            <option key={nb.id} value={nb.id}>
                              {nb.emoji} {nb.title}
                            </option>
                          ))}
                        </select>
                      )}
                      <button
                        type="button"
                        onClick={() => onSendToDocument(qn.title || 'Catatan Cepat', qn.content)}
                        className="inline-flex items-center gap-1 rounded-lg bg-sky-500/20 px-2 py-0.5 text-[10.5px] text-sky-400"
                      >
                        <ArrowUpRight className="h-3 w-3" />
                        <span>Documents</span>
                      </button>
                    </div>
                  </div>
                  <p className="text-xs whitespace-pre-wrap opacity-85">{qn.content}</p>
                </div>
              ))
            )}
          </div>
        </div>
      )}
    </div>
  );
}
