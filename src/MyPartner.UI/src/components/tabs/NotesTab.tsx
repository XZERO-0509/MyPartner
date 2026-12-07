import { Fragment, useCallback, useEffect, useRef, useState } from 'react';
import {
  CheckSquare,
  Edit3,
  Eye,
  EyeOff,
  Pin,
  Plus,
  Square,
  Target,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { ChecklistItem, ScratchpadNote } from '../../bridge/types';
import { focusEngineStore } from '../../state/focusEngine';
import { useI18n } from '../../i18n/translations';
import { islandStore, useIslandStore } from '../../state/islandStore';
import {
  isSafeExternalUrl,
  parseSafeMarkdown,
  type MarkdownBlock,
  type MarkdownInline,
} from '../../utils/safeMarkdown';

function renderInlineTokens(tokens: MarkdownInline[], prefix: string) {
  return tokens.map((token, idx) => {
    const key = `${prefix}-${idx}`;
    switch (token.type) {
      case 'text':
        return <Fragment key={key}>{token.text}</Fragment>;
      case 'bold':
        return (
          <strong key={key} className="font-semibold text-white">
            {renderInlineTokens(token.children, key)}
          </strong>
        );
      case 'italic':
        return (
          <em key={key} className="italic text-white/90">
            {renderInlineTokens(token.children, key)}
          </em>
        );
      case 'code':
        return (
          <code
            key={key}
            className="rounded bg-white/10 px-1 py-0.5 text-[10.5px] font-mono text-[#64D2FF]"
          >
            {token.text}
          </code>
        );
      case 'link': {
        const safeHref = isSafeExternalUrl(token.href);
        if (!safeHref) {
          return <Fragment key={key}>{token.label}</Fragment>;
        }
        return (
          <button
            key={key}
            type="button"
            title={safeHref}
            onClick={() => void hostBridge.send('app:openExternalLink', { url: safeHref }).catch(() => {})}
            className="text-[#64D2FF] underline hover:text-sky-300 cursor-pointer inline font-normal"
          >
            {token.label}
          </button>
        );
      }
    }
  });
}

function SafeMarkdownView({ content }: { content: string }) {
  const tr = useI18n();
  const blocks: MarkdownBlock[] = parseSafeMarkdown(content);

  if (blocks.length === 0) {
    return (
      <div className="text-[11.5px] text-white/40 italic">
        {tr('notes.emptyNote')}
      </div>
    );
  }

  return (
    <div className="space-y-1.5 text-[11.5px] leading-relaxed text-white/85 break-words">
      {blocks.map((block, idx) => {
        const key = `blk-${idx}`;
        switch (block.type) {
          case 'heading': {
            const sizeClass =
              block.level === 1
                ? 'text-[13.5px] font-bold text-white'
                : block.level === 2
                  ? 'text-[12.5px] font-semibold text-white'
                  : 'text-[12px] font-semibold text-white/95';
            return (
              <div key={key} className={sizeClass}>
                {renderInlineTokens(block.children, key)}
              </div>
            );
          }
          case 'paragraph':
            return <p key={key}>{renderInlineTokens(block.children, key)}</p>;
          case 'blockquote':
            return (
              <blockquote
                key={key}
                className="border-l-2 border-white/25 pl-2 text-white/70 italic"
              >
                {renderInlineTokens(block.children, key)}
              </blockquote>
            );
          case 'code':
            return (
              <pre
                key={key}
                className="rounded-lg bg-black/70 border border-white/10 p-2 text-[10.5px] font-mono text-white/85 overflow-x-auto"
              >
                <code>{block.content}</code>
              </pre>
            );
          case 'list': {
            const ListTag = block.ordered ? 'ol' : 'ul';
            return (
              <ListTag
                key={key}
                className={`pl-4 space-y-0.5 ${block.ordered ? 'list-decimal' : 'list-disc'}`}
              >
                {block.items.map((itemTokens, itemIdx) => (
                  <li key={`${key}-li-${itemIdx}`}>
                    {renderInlineTokens(itemTokens, `${key}-li-${itemIdx}`)}
                  </li>
                ))}
              </ListTag>
            );
          }
        }
      })}
    </div>
  );
}

export function NotesTab() {
  const tr = useI18n();
  const privacyMode = useIslandStore((s) => s.privacyMode);
  const setTyping = useIslandStore((s) => s.setTyping);

  const [notes, setNotes] = useState<ScratchpadNote[]>([]);
  const [activeNoteId, setActiveNoteId] = useState<number | null>(null);
  const [draftContent, setDraftContent] = useState('');
  const [editorMode, setEditorMode] = useState<'preview' | 'edit'>('preview');

  const [checklist, setChecklist] = useState<ChecklistItem[]>([]);
  const [newTaskText, setNewTaskText] = useState('');
  const saveTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const isMountedRef = useRef(true);
  const latestDraftRef = useRef<{ noteId: number | null; content: string; dirty: boolean }>({
    noteId: null,
    content: '',
    dirty: false,
  });

  const persistNoteContent = useCallback(async (noteId: number | null, content: string) => {
    if (noteId === null) {
      if (!content.trim()) {
        return;
      }
      const res = await hostBridge.send('data:crud', {
        entity: 'scratchpad',
        action: 'create',
        title: tr('notes.quickNoteTitle'),
        content,
        pinned: true,
      });
      if (isMountedRef.current && res.ok && res.data && typeof res.data === 'object') {
        const created = res.data as ScratchpadNote;
        setNotes((prev) => [created, ...prev]);
        setActiveNoteId(created.id);
        latestDraftRef.current = {
          noteId: created.id,
          content: created.content,
          dirty: false,
        };
      }
      return;
    }

    const res = await hostBridge.send('data:crud', {
      entity: 'scratchpad',
      action: 'update',
      id: noteId,
      content,
    });
    if (isMountedRef.current && res.ok && res.data && typeof res.data === 'object') {
      const updated = res.data as ScratchpadNote;
      setNotes((prev) => prev.map((n) => (n.id === updated.id ? updated : n)));
    }
  }, []);

  const flushPendingSave = useCallback(async () => {
    if (saveTimerRef.current !== null) {
      clearTimeout(saveTimerRef.current);
      saveTimerRef.current = null;
    }
    const pending = latestDraftRef.current;
    if (!pending.dirty) {
      return;
    }
    latestDraftRef.current = { ...pending, dirty: false };
    await persistNoteContent(pending.noteId, pending.content);
  }, [persistNoteContent]);

  useEffect(() => {
    isMountedRef.current = true;
    let cancelled = false;

    const loadAll = async () => {
      const [notesRes, checklistRes] = await Promise.all([
        hostBridge.send('data:crud', { entity: 'scratchpad', action: 'list' }),
        hostBridge.send('data:crud', { entity: 'checklist', action: 'list' }),
      ]);

      if (cancelled) {
        return;
      }

      if (notesRes.ok && Array.isArray(notesRes.data)) {
        const list = notesRes.data as ScratchpadNote[];
        setNotes(list);
        const first = list.find((n) => n.pinned) ?? list[0];
        if (first) {
          setActiveNoteId(first.id);
          setDraftContent(first.content);
          latestDraftRef.current = { noteId: first.id, content: first.content, dirty: false };
        }
      }

      if (checklistRes.ok && Array.isArray(checklistRes.data)) {
        setChecklist(checklistRes.data as ChecklistItem[]);
      }
    };

    void loadAll();
    return () => {
      cancelled = true;
      isMountedRef.current = false;
      void flushPendingSave();
      if (islandStore.getState().isTyping) {
        setTyping(false);
      }
    };
  }, [flushPendingSave, setTyping]);

  const activeNote = notes.find((n) => n.id === activeNoteId) ?? null;

  const handleNoteChange = (nextText: string) => {
    setDraftContent(nextText);
    latestDraftRef.current = {
      noteId: activeNoteId,
      content: nextText,
      dirty: true,
    };
    if (saveTimerRef.current !== null) {
      clearTimeout(saveTimerRef.current);
    }
    saveTimerRef.current = setTimeout(() => {
      saveTimerRef.current = null;
      void flushPendingSave();
    }, 350);
  };

  const handleSelectNote = async (note: ScratchpadNote) => {
    if (note.id === activeNoteId) {
      return;
    }
    await flushPendingSave();
    setActiveNoteId(note.id);
    setDraftContent(note.content);
    latestDraftRef.current = { noteId: note.id, content: note.content, dirty: false };
  };

  const handleCreateNote = async () => {
    await flushPendingSave();
    const res = await hostBridge.send('data:crud', {
      entity: 'scratchpad',
      action: 'create',
      title: `Note ${notes.length + 1}`,
      content: '',
      pinned: false,
    });
    if (isMountedRef.current && res.ok && res.data && typeof res.data === 'object') {
      const created = res.data as ScratchpadNote;
      setNotes((prev) => [created, ...prev]);
      setActiveNoteId(created.id);
      setDraftContent('');
      latestDraftRef.current = { noteId: created.id, content: '', dirty: false };
      setEditorMode('edit');
    }
  };

  const handleTogglePinNote = async (note: ScratchpadNote) => {
    const res = await hostBridge.send('data:crud', {
      entity: 'scratchpad',
      action: 'update',
      id: note.id,
      pinned: !note.pinned,
    });
    if (res.ok && res.data && typeof res.data === 'object') {
      const updated = res.data as ScratchpadNote;
      setNotes((prev) => prev.map((n) => (n.id === updated.id ? updated : n)));
    }
  };

  const handleAddTask = async () => {
    const trimmed = newTaskText.trim();
    if (!trimmed) {
      return;
    }
    const res = await hostBridge.send('data:crud', {
      entity: 'checklist',
      action: 'create',
      text: trimmed,
      sortOrder: checklist.length,
    });
    setNewTaskText('');
    if (res.ok && res.data && typeof res.data === 'object') {
      setChecklist((prev) => [...prev, res.data as ChecklistItem]);
    }
  };

  const handleToggleTask = async (item: ChecklistItem) => {
    const nextCompleted = !item.completed;
    setChecklist((prev) =>
      prev.map((t) => (t.id === item.id ? { ...t, completed: nextCompleted } : t)),
    );
    await hostBridge.send('data:crud', {
      entity: 'checklist',
      action: 'update',
      id: item.id,
      text: item.text,
      completed: nextCompleted,
      sortOrder: item.sortOrder,
    });
  };

  const handleSetFocusTask = async (item: ChecklistItem) => {
    setChecklist((prev) =>
      prev.map((t) => ({ ...t, isFocusTask: t.id === item.id })),
    );
    focusEngineStore.getState().setFocusTask(item.id, item.text);
    await hostBridge.send('data:crud', {
      entity: 'checklist',
      action: 'setFocus',
      id: item.id,
    });
  };

  const handleDeleteTask = async (id: number) => {
    setChecklist((prev) => prev.filter((t) => t.id !== id));
    await hostBridge.send('data:crud', {
      entity: 'checklist',
      action: 'delete',
      id,
    });
  };

  return (
    <div className="space-y-3">
      {/* Quick Scratchpad */}
      <div className="rounded-2xl border border-white/10 bg-white/[0.04] p-2.5 space-y-2">
        <div className="flex items-center justify-between gap-2">
          <div className="flex items-center gap-1.5 overflow-x-auto">
            <span className="text-[11px] font-semibold text-white/80 shrink-0">
              {tr('notes.scratchpad')}
            </span>
            {notes.slice(0, 4).map((note) => (
              <button
                key={note.id}
                type="button"
                onClick={() => void handleSelectNote(note)}
                className={`rounded-md px-2 py-0.5 text-[10px] truncate max-w-[76px] ${
                  note.id === activeNoteId
                    ? 'bg-white/20 text-white font-medium'
                    : 'bg-white/5 text-white/55 hover:text-white'
                }`}
              >
                {note.title || `Note #${note.id}`}
              </button>
            ))}
          </div>

          <div className="flex items-center gap-1 shrink-0">
            {activeNote && (
              <button
                type="button"
                aria-label={activeNote.pinned ? 'Unpin note' : 'Pin note'}
                onClick={() => void handleTogglePinNote(activeNote)}
                className={`p-1 rounded-md hover:bg-white/10 ${
                  activeNote.pinned ? 'text-[#FF9F0A]' : 'text-white/45'
                }`}
              >
                <Pin className="h-3 w-3" />
              </button>
            )}
            <button
              type="button"
              aria-label="New scratchpad note"
              onClick={() => void handleCreateNote()}
              className="p-1 rounded-md text-white/60 hover:text-white hover:bg-white/10"
            >
              <Plus className="h-3.5 w-3.5" />
            </button>
            <button
              type="button"
              onClick={() => {
                if (editorMode === 'edit') {
                  void flushPendingSave();
                }
                setEditorMode((m) => (m === 'preview' ? 'edit' : 'preview'));
              }}
              className="inline-flex items-center gap-1 rounded-md bg-white/10 hover:bg-white/15 px-2 py-0.5 text-[10.5px] text-white"
            >
              {editorMode === 'preview' ? (
                <>
                  <Edit3 className="h-3 w-3" />
                  <span>{tr('notes.edit')}</span>
                </>
              ) : (
                <>
                  <Eye className="h-3 w-3" />
                  <span>{tr('notes.preview')}</span>
                </>
              )}
            </button>
          </div>
        </div>

        {privacyMode ? (
          <div className="flex items-center gap-2 rounded-xl border border-amber-400/20 bg-amber-500/10 px-3 py-3 text-[11.5px] text-amber-200">
            <EyeOff className="h-4 w-4 shrink-0" />
            <span>{tr('notes.hiddenPrivacy')}</span>
          </div>
        ) : editorMode === 'edit' ? (
          <textarea
            aria-label="Scratchpad markdown editor"
            autoFocus
            rows={4}
            value={draftContent}
            placeholder={tr('notes.editorPlaceholder')}
            onFocus={() => setTyping(true)}
            onBlur={() => {
              setTyping(false);
              void flushPendingSave();
            }}
            onChange={(e) => handleNoteChange(e.target.value)}
            className="w-full rounded-xl bg-black/70 border border-white/15 p-2 text-[11.5px] text-white placeholder:text-white/35 focus:outline-none focus:border-[#0A84FF] resize-none"
          />
        ) : (
          <div className="rounded-xl bg-black/50 border border-white/10 p-2.5 max-h-[120px] overflow-y-auto island-scroll">
            <SafeMarkdownView content={draftContent} />
          </div>
        )}
      </div>

      {/* Mini Checklist */}
      <div className="rounded-2xl border border-white/10 bg-white/[0.04] p-2.5 space-y-2">
        <div className="text-[11px] font-semibold text-white/80">{tr('notes.miniChecklist')}</div>

        <div className="flex items-center gap-1.5">
          <input
            type="text"
            placeholder={tr('notes.addTaskPlaceholder')}
            value={newTaskText}
            onFocus={() => setTyping(true)}
            onBlur={() => setTyping(false)}
            onChange={(e) => setNewTaskText(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                void handleAddTask();
              }
            }}
            className="flex-1 rounded-lg bg-black/60 border border-white/15 px-2.5 py-1 text-[11.5px] text-white placeholder:text-white/35 focus:outline-none focus:border-[#0A84FF]"
          />
          <button
            type="button"
            onClick={() => void handleAddTask()}
            className="rounded-lg bg-white/15 hover:bg-white/25 px-2.5 py-1 text-[11px] font-medium text-white"
          >
            {tr('notes.add')}
          </button>
        </div>

        <div className="space-y-1 max-h-[130px] overflow-y-auto island-scroll">
          {checklist.length === 0 ? (
            <div className="text-[11px] text-white/45 py-1">{tr('notes.noTasks')}</div>
          ) : (
            checklist.map((item) => (
              <div
                key={item.id}
                className="flex items-center justify-between gap-2 rounded-lg bg-white/[0.03] hover:bg-white/[0.06] px-2 py-1.5"
              >
                <button
                  type="button"
                  onClick={() => void handleToggleTask(item)}
                  className="flex items-center gap-2 min-w-0 text-left flex-1"
                >
                  {item.completed ? (
                    <CheckSquare className="h-3.5 w-3.5 text-[#30D158] shrink-0" />
                  ) : (
                    <Square className="h-3.5 w-3.5 text-white/45 shrink-0" />
                  )}
                  <span
                    className={`text-[11.5px] truncate ${
                      item.completed ? 'line-through text-white/40' : 'text-white/90'
                    }`}
                  >
                    {item.text}
                  </span>
                </button>

                <div className="flex items-center gap-1 shrink-0">
                  <button
                    type="button"
                    aria-label={`Set as focus task: ${item.text}`}
                    title={tr('notes.setFocusTask')}
                    onClick={() => void handleSetFocusTask(item)}
                    className={`p-1 rounded hover:bg-white/10 ${
                      item.isFocusTask ? 'text-[#FF9F0A]' : 'text-white/45 hover:text-white'
                    }`}
                  >
                    <Target className="h-3.5 w-3.5" />
                  </button>
                  <button
                    type="button"
                    aria-label={`Delete task ${item.text}`}
                    onClick={() => void handleDeleteTask(item.id)}
                    className="p-1 rounded text-white/40 hover:text-[#FF453A] hover:bg-white/10"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
              </div>
            ))
          )}
        </div>
      </div>
    </div>
  );
}
