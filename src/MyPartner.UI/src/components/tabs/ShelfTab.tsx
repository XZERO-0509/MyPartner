import { useEffect, useRef, useState, type MouseEvent as ReactMouseEvent } from 'react';
import {
  Clipboard,
  Copy,
  EyeOff,
  FileText,
  FolderOpen,
  GripVertical,
  Image as ImageIcon,
  PauseCircle,
  Pin,
  PlayCircle,
  Plus,
  QrCode,
  Trash2,
  X,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type { LanShareStatus } from '../../bridge/types';
import { useI18n } from '../../i18n/translations';
import { islandStore, useIslandStore } from '../../state/islandStore';
import {
  countClipboardCategories,
  filterClipboardEntries,
  type ClipboardFilterKind,
} from '../../utils/clipboardFilter';
import { isSafeImageSrc } from '../../utils/colorExtract';
import { formatFileSize } from '../../utils/formatters';

function OfflineQrSvg({ size, modules }: { size: number; modules: string }) {
  if (size <= 0 || modules.length !== size * size) {
    return null;
  }

  const quiet = 2;
  const viewSize = size + quiet * 2;
  const rects: string[] = [];
  for (let y = 0; y < size; y += 1) {
    const rowStart = y * size;
    for (let x = 0; x < size; x += 1) {
      if (modules[rowStart + x] === '1') {
        rects.push(`M${x + quiet},${y + quiet}h1v1h-1z`);
      }
    }
  }

  return (
    <svg
      role="img"
      aria-label="QR code for local Wi-Fi file download"
      viewBox={`0 0 ${viewSize} ${viewSize}`}
      shapeRendering="crispEdges"
      className="h-28 w-28 rounded-xl bg-white p-1.5 shrink-0 shadow-md"
    >
      <rect width={viewSize} height={viewSize} fill="#ffffff" />
      <path d={rects.join('')} fill="#0f172a" />
    </svg>
  );
}

function formatExpiryCountdown(expiresAtUtc?: string | null, nowMs?: number): string {
  if (!expiresAtUtc) {
    return '--:--';
  }
  const targetMs = Date.parse(expiresAtUtc);
  if (!Number.isFinite(targetMs)) {
    return '--:--';
  }
  const remainingSec = Math.max(0, Math.floor((targetMs - (nowMs ?? Date.now())) / 1000));
  const mins = Math.floor(remainingSec / 60);
  const secs = remainingSec % 60;
  return `${mins}:${secs.toString().padStart(2, '0')}`;
}

const DRAG_THRESHOLD_PX = 6;

export function ShelfTab() {
  const tr = useI18n();
  const shelfItems = useIslandStore((s) => s.shelfItems);
  const clipboardEntries = useIslandStore((s) => s.clipboardEntries);
  const isDraggingOverDesktopTop = useIslandStore((s) => s.isDraggingOverDesktopTop);
  const clipboardCapturePaused = useIslandStore(
    (s) => s.settings.clipboardCapturePaused,
  );
  const privacyMode = useIslandStore((s) => s.privacyMode);
  const setDragging = useIslandStore((s) => s.setDragging);
  const updateSettings = useIslandStore((s) => s.updateSettings);

  const [copiedFileId, setCopiedFileId] = useState<number | null>(null);
  const [missingItemIds, setMissingItemIds] = useState<Record<number, boolean>>({});
  const [statusNotice, setStatusNotice] = useState<string | null>(null);
  const [clipboardFilter, setClipboardFilter] = useState<ClipboardFilterKind>('all');
  const [lanShare, setLanShare] = useState<LanShareStatus | null>(null);
  const [lanBusyId, setLanBusyId] = useState<number | null>(null);
  const [lanCopied, setLanCopied] = useState(false);
  const [nowMs, setNowMs] = useState(() => Date.now());
  const cleanupDragRef = useRef<(() => void) | null>(null);

  useEffect(() => {
    void hostBridge
      .send('shelf:getLanShareStatus', {})
      .then((res) => {
        if (res.ok && res.data) {
          setLanShare(res.data.active ? res.data : null);
        }
      })
      .catch(() => {});

    const unsub = hostBridge.subscribe((msg) => {
      if (msg.type === 'shelf:lanShareStatus') {
        setLanShare(msg.payload.active ? msg.payload : null);
      }
    });

    return () => {
      unsub();
      cleanupDragRef.current?.();
      cleanupDragRef.current = null;
    };
  }, []);

  useEffect(() => {
    if (!lanShare?.active) {
      return;
    }
    setNowMs(Date.now());
    const timer = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [lanShare?.active, lanShare?.shareId]);

  const handleStartLanShare = async (itemId: number) => {
    setLanBusyId(itemId);
    setStatusNotice(null);
    try {
      const res = await hostBridge.send('shelf:startLanShare', { itemId });
      if (res.ok && res.data?.active) {
        setLanShare(res.data);
      } else {
        setStatusNotice(res.errorMessage || tr('shelf.lanError'));
      }
    } catch {
      setStatusNotice(tr('shelf.lanError'));
    } finally {
      setLanBusyId(null);
    }
  };

  const handleStopLanShare = async () => {
    setLanShare(null);
    await hostBridge.send('shelf:stopLanShare', {}).catch(() => {});
  };

  const handleCopyLanUrl = async () => {
    if (!lanShare?.url) {
      return;
    }
    try {
      await navigator.clipboard?.writeText(lanShare.url);
    } catch {
      // Clipboard API may be restricted.
    }
    setLanCopied(true);
    setTimeout(() => setLanCopied(false), 1400);
  };

  const clipCounts = countClipboardCategories(clipboardEntries);
  const filteredClipboard = filterClipboardEntries(clipboardEntries, clipboardFilter);

  const handleRowMouseDown = (
    e: ReactMouseEvent<HTMLDivElement>,
    itemId: number,
  ) => {
    if ((e.target as HTMLElement).closest('button')) {
      return;
    }

    cleanupDragRef.current?.();
    const startX = e.clientX;
    const startY = e.clientY;
    let triggered = false;

    const cleanupListeners = () => {
      window.removeEventListener('mousemove', onMouseMove);
      window.removeEventListener('mouseup', onMouseUp);
      cleanupDragRef.current = null;
    };

    const onMouseMove = (moveEvent: MouseEvent) => {
      if (triggered) {
        return;
      }
      const dx = moveEvent.clientX - startX;
      const dy = moveEvent.clientY - startY;
      if (Math.hypot(dx, dy) >= DRAG_THRESHOLD_PX) {
        triggered = true;
        setDragging(true);
        cleanupListeners();
        void hostBridge
          .send('shelf:startDragOut', { itemId })
          .catch(() => {})
          .finally(() => {
            setDragging(false);
          });
      }
    };

    const onMouseUp = () => {
      cleanupListeners();
    };

    window.addEventListener('mousemove', onMouseMove);
    window.addEventListener('mouseup', onMouseUp);
    cleanupDragRef.current = cleanupListeners;
  };

  const handlePickFiles = async (autoShareFirst = false) => {
    setStatusNotice(null);
    const res = await hostBridge.send('shelf:pickFiles', {});
    if (res.ok && res.data?.items?.length) {
      const existingIds = new Set(shelfItems.map((i) => i.id));
      const added = res.data.items.filter((i) => !existingIds.has(i.id));
      if (added.length > 0) {
        islandStore.setState({ shelfItems: [...added, ...shelfItems] });
      }
      if (autoShareFirst) {
        await handleStartLanShare(res.data.items[0]!.id);
      }
    }
  };

  const handleCopyFilePath = async (itemId: number, filePath: string) => {
    try {
      await navigator.clipboard?.writeText(filePath);
    } catch {
      // Clipboard API may be unavailable in restricted contexts.
    }
    setCopiedFileId(itemId);
    setTimeout(() => {
      setCopiedFileId((curr) => (curr === itemId ? null : curr));
    }, 1400);
  };

  const handleRemoveShelfItem = async (itemId: number) => {
    islandStore.setState({
      shelfItems: shelfItems.filter((i) => i.id !== itemId),
    });
    await hostBridge.send('shelf:removeItem', { itemId }).catch(() => {});
  };

  const handleOpenShelfItem = async (itemId: number, displayName: string) => {
    try {
      const res = await hostBridge.send('shelf:openFile', { itemId });
      const action = res.ok ? res.data?.action : undefined;
      if (action === 'Missing' || (!res.ok && res.errorCode === 'not_found')) {
        setMissingItemIds((prev) => ({ ...prev, [itemId]: true }));
        setStatusNotice(`Missing on disk: ${displayName}`);
        return;
      }

      setMissingItemIds((prev) => {
        if (!prev[itemId]) {
          return prev;
        }
        const next = { ...prev };
        delete next[itemId];
        return next;
      });

      if (action === 'RevealInExplorer') {
        setStatusNotice(`Revealed executable in Explorer: ${displayName}`);
      } else {
        setStatusNotice(null);
      }
    } catch {
      // Ignore bridge disposal errors.
    }
  };

  const handleTogglePauseCapture = async () => {
    const nextPaused = !clipboardCapturePaused;
    updateSettings({ clipboardCapturePaused: nextPaused });
    await hostBridge
      .send('data:crud', {
        entity: 'settings',
        action: 'set',
        key: 'clipboardCapturePaused',
        value: nextPaused,
      })
      .catch(() => {});
  };

  const handleClearUnpinned = async () => {
    islandStore.setState({
      clipboardEntries: clipboardEntries.filter((c) => c.pinned),
    });
    await hostBridge.send('clipboard:clearUnpinned', {}).catch(() => {});
  };

  const handleTogglePinClip = async (itemId: number) => {
    islandStore.setState({
      clipboardEntries: clipboardEntries.map((c) =>
        c.id === itemId ? { ...c, pinned: !c.pinned } : c,
      ),
    });
    await hostBridge.send('clipboard:togglePin', { itemId }).catch(() => {});
  };

  const handleDeleteClip = async (itemId: number) => {
    islandStore.setState({
      clipboardEntries: clipboardEntries.filter((c) => c.id !== itemId),
    });
    await hostBridge.send('clipboard:deleteItem', { itemId }).catch(() => {});
  };

  return (
    <div className="space-y-3">
      {/* File Shelf */}
      <div
        className={`rounded-2xl border p-2.5 space-y-2 transition-colors ${
          isDraggingOverDesktopTop
            ? 'border-[#0A84FF] bg-[#0A84FF]/15 shadow-[0_0_18px_rgba(10,132,255,0.3)]'
            : 'border-white/10 bg-white/[0.04]'
        }`}
      >
        <div className="flex items-center justify-between gap-2">
          <div>
            <div className="text-[11.5px] font-semibold text-white">{tr('shelf.title')}</div>
            <div className="text-[10px] text-white/50">
              {isDraggingOverDesktopTop
                ? tr('shelf.dropRelease')
                : tr('shelf.dragHint')}
            </div>
          </div>
          <div className="flex items-center gap-1.5 shrink-0">
            <button
              type="button"
              onClick={() => void handlePickFiles(true)}
              className="inline-flex items-center gap-1 rounded-lg bg-[#0A84FF]/25 hover:bg-[#0A84FF]/40 border border-[#0A84FF]/40 px-2 py-1 text-[10.5px] font-semibold text-[#9FD2FF] transition-colors"
              title={tr('shelf.sendToPhone')}
            >
              <QrCode className="h-3 w-3" />
              <span>QR</span>
            </button>
            <button
              type="button"
              onClick={() => void handlePickFiles(false)}
              className="inline-flex items-center gap-1 rounded-lg bg-white/15 hover:bg-white/25 px-2 py-1 text-[10.5px] font-medium text-white"
            >
              <Plus className="h-3 w-3" />
              <span>{tr('shelf.addFiles')}</span>
            </button>
          </div>
        </div>

        {statusNotice && (
          <div
            role="alert"
            className="rounded-lg border border-amber-400/35 bg-amber-500/15 px-2.5 py-1.5 text-[10.5px] text-amber-200"
          >
            {statusNotice}
          </div>
        )}

        {lanShare?.active && lanShare.qrSize > 0 && lanShare.qrModules && (
          <div
            data-testid="lan-share-qr-card"
            className="rounded-xl border border-[#0A84FF]/45 bg-[#0A84FF]/15 p-2.5 flex items-center gap-3"
          >
            <OfflineQrSvg size={lanShare.qrSize} modules={lanShare.qrModules} />
            <div className="min-w-0 flex-1 space-y-1">
              <div className="flex items-start justify-between gap-1">
                <div className="min-w-0">
                  <div className="text-[11.5px] font-semibold text-white truncate">
                    {tr('shelf.lanTitle')}
                  </div>
                  <div className="text-[10.5px] text-sky-200 truncate">{lanShare.fileName}</div>
                </div>
                <button
                  type="button"
                  aria-label={tr('shelf.lanStop')}
                  onClick={() => void handleStopLanShare()}
                  className="rounded p-0.5 text-white/60 hover:text-white hover:bg-white/15 shrink-0"
                >
                  <X className="h-3.5 w-3.5" />
                </button>
              </div>
              <div className="text-[9.5px] text-white/65 leading-tight">{tr('shelf.lanHint')}</div>
              {lanShare.url && (
                <div className="rounded bg-black/30 px-1.5 py-0.5 font-mono text-[9px] text-sky-200/90 truncate">
                  {lanShare.url}
                </div>
              )}
              <div className="flex items-center gap-2 text-[9.5px] text-sky-100 tabular-nums">
                <span>
                  {tr('shelf.lanExpires')}: {formatExpiryCountdown(lanShare.expiresAtUtc, nowMs)}
                </span>
                <span>·</span>
                <span>
                  {tr('shelf.lanDownloads')}: {lanShare.downloadsUsed}/{lanShare.maxDownloads}
                </span>
              </div>
              <div className="flex items-center gap-1.5 pt-0.5">
                <button
                  type="button"
                  onClick={() => void handleCopyLanUrl()}
                  className="rounded-md bg-white/15 hover:bg-white/25 px-2 py-0.5 text-[9.5px] font-medium text-white"
                >
                  {lanCopied ? tr('shelf.lanCopied') : tr('shelf.lanCopyUrl')}
                </button>
                <button
                  type="button"
                  onClick={() => void handleStopLanShare()}
                  className="rounded-md bg-[#FF453A]/25 hover:bg-[#FF453A]/40 px-2 py-0.5 text-[9.5px] font-medium text-[#FFB0AA]"
                >
                  {tr('shelf.lanStop')}
                </button>
              </div>
            </div>
          </div>
        )}

        <div className="space-y-1 max-h-[115px] overflow-y-auto island-scroll">
          {shelfItems.length === 0 ? (
            <div className="rounded-xl border border-dashed border-white/15 py-3 text-center text-[11px] text-white/45">
              {tr('shelf.empty')}
            </div>
          ) : (
            shelfItems.map((item) => (
              <div
                key={item.id}
                data-testid={`shelf-item-${item.id}`}
                onMouseDown={(e) => handleRowMouseDown(e, item.id)}
                className="flex items-center justify-between gap-2 rounded-xl bg-white/[0.04] hover:bg-white/[0.08] px-2 py-1.5 cursor-grab active:cursor-grabbing"
              >
                <div className="flex items-center gap-2 min-w-0">
                  <GripVertical className="h-3.5 w-3.5 text-white/35 shrink-0" />
                  <FileText className="h-3.5 w-3.5 text-[#64D2FF] shrink-0" />
                  <div className="min-w-0">
                    <div className="flex items-center gap-1.5 min-w-0">
                      <span className="text-[11.5px] font-medium text-white truncate">
                        {item.displayName}
                      </span>
                      {missingItemIds[item.id] && (
                        <span className="rounded bg-[#FF453A]/20 px-1 py-0.5 text-[9px] font-semibold text-[#FF453A] shrink-0">
                          {tr('shelf.missing')}
                        </span>
                      )}
                    </div>
                    <div className="text-[10px] text-white/45 tabular-nums">
                      {formatFileSize(item.fileSize)}
                    </div>
                  </div>
                </div>

                <div className="flex items-center gap-1 shrink-0">
                  <button
                    type="button"
                    aria-label={`${tr('shelf.sendToPhone')} ${item.displayName}`}
                    disabled={lanBusyId === item.id}
                    onClick={() => void handleStartLanShare(item.id)}
                    className="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-[10px] font-semibold bg-[#0A84FF]/25 hover:bg-[#0A84FF]/40 text-[#9FD2FF] transition-colors disabled:opacity-50"
                    title={tr('shelf.sendToPhone')}
                  >
                    <QrCode className="h-3 w-3" />
                    <span>QR</span>
                  </button>
                  <button
                    type="button"
                    onClick={() => void handleOpenShelfItem(item.id, item.displayName)}
                    className="rounded px-1.5 py-0.5 text-[10px] bg-white/10 hover:bg-white/20 text-white"
                  >
                    {tr('shelf.open')}
                  </button>
                  <button
                    type="button"
                    aria-label={tr('shelf.reveal')}
                    onClick={() => void hostBridge.send('shelf:revealFile', { itemId: item.id }).catch(() => {})}
                    className="p-1 rounded bg-white/10 hover:bg-white/20 text-white/85"
                    title="Reveal in Explorer"
                  >
                    <FolderOpen className="h-3 w-3" />
                  </button>
                  <button
                    type="button"
                    aria-label={`Copy path ${item.displayName}`}
                    onClick={() => void handleCopyFilePath(item.id, item.filePath)}
                    className="rounded px-1.5 py-0.5 text-[10px] bg-white/10 hover:bg-white/20 text-white/80"
                  >
                    {copiedFileId === item.id ? tr('shelf.copied') : tr('shelf.path')}
                  </button>
                  <button
                    type="button"
                    aria-label={`Remove ${item.displayName}`}
                    onClick={() => void handleRemoveShelfItem(item.id)}
                    className="p-1 rounded text-white/40 hover:text-[#FF453A] hover:bg-white/10"
                  >
                    <Trash2 className="h-3 w-3" />
                  </button>
                </div>
              </div>
            ))
          )}
        </div>
      </div>

      {/* Clipboard History */}
      <div className="rounded-2xl border border-white/10 bg-white/[0.04] p-2.5 space-y-2">
        <div className="flex items-center justify-between gap-2">
          <div className="flex items-center gap-1.5">
            <Clipboard className="h-3.5 w-3.5 text-white/75" />
            <span className="text-[11.5px] font-semibold text-white">{tr('shelf.clipboard')}</span>
          </div>
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={() => void handleTogglePauseCapture()}
              className="inline-flex items-center gap-1 rounded-md bg-white/10 hover:bg-white/15 px-2 py-0.5 text-[10px] text-white/85"
            >
              {clipboardCapturePaused ? (
                <>
                  <PlayCircle className="h-3 w-3 text-[#30D158]" />
                  <span>{tr('shelf.resume')}</span>
                </>
              ) : (
                <>
                  <PauseCircle className="h-3 w-3 text-[#FF9F0A]" />
                  <span>{tr('shelf.pause')}</span>
                </>
              )}
            </button>
            <button
              type="button"
              onClick={() => void handleClearUnpinned()}
              className="rounded-md bg-white/10 hover:bg-[#FF453A]/25 px-2 py-0.5 text-[10px] text-white/85"
            >
              {tr('shelf.clearUnpinned')}
            </button>
          </div>
        </div>

        <div
          role="tablist"
          aria-label="Clipboard filters"
          className="flex items-center gap-1"
        >
          {(
            [
              { id: 'all', label: tr('shelf.filterAll'), count: clipCounts.all },
              { id: 'text', label: tr('shelf.filterText'), count: clipCounts.text },
              { id: 'links', label: tr('shelf.filterLinks'), count: clipCounts.links },
              { id: 'images', label: tr('shelf.filterImages'), count: clipCounts.images },
            ] as const
          ).map((tab) => {
            const active = clipboardFilter === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={active}
                onClick={() => setClipboardFilter(tab.id)}
                className={`rounded-lg px-2 py-0.5 text-[10px] font-medium transition-colors tabular-nums ${
                  active
                    ? 'bg-white/20 text-white'
                    : 'bg-white/[0.04] text-white/55 hover:text-white/85 hover:bg-white/[0.08]'
                }`}
              >
                {tab.label} {tab.count > 0 ? `(${tab.count})` : ''}
              </button>
            );
          })}
        </div>

        <div className="space-y-1 max-h-[120px] overflow-y-auto island-scroll">
          {filteredClipboard.length === 0 ? (
            <div className="text-[11px] text-white/45 py-1.5 text-center">
              {tr('shelf.clipboardEmpty')}
            </div>
          ) : (
            filteredClipboard.map((entry) => (
              <div
                key={entry.id}
                className="flex items-center justify-between gap-2 rounded-xl bg-white/[0.03] hover:bg-white/[0.07] px-2.5 py-1.5"
              >
                <div className="flex items-center gap-2 min-w-0 flex-1">
                  {entry.contentType === 'image' ? (
                    isSafeImageSrc(entry.imagePath) && !privacyMode ? (
                      <img
                        src={entry.imagePath}
                        alt="Clipboard thumbnail"
                        className="h-6 w-6 rounded object-cover border border-white/10 shrink-0"
                      />
                    ) : (
                      <span className="inline-flex items-center gap-1 text-[11px] text-white/70">
                        <ImageIcon className="h-3.5 w-3.5 text-[#64D2FF]" />
                        <span>{privacyMode ? tr('shelf.imageHidden') : tr('shelf.imageClip')}</span>
                      </span>
                    )
                  ) : privacyMode ? (
                    <span className="inline-flex items-center gap-1 text-[11px] text-amber-200/80">
                      <EyeOff className="h-3 w-3" />
                      <span>{tr('shelf.hiddenPrivacy')}</span>
                    </span>
                  ) : (
                    <span className="text-[11.5px] text-white/90 truncate">
                      {entry.textContent ?? ''}
                    </span>
                  )}
                </div>

                <div className="flex items-center gap-1 shrink-0">
                  <button
                    type="button"
                    aria-label={`Copy clip ${entry.id}`}
                    onClick={() => void hostBridge.send('clipboard:copyItem', { itemId: entry.id }).catch(() => {})}
                    className="p-1 rounded text-white/70 hover:text-white hover:bg-white/10"
                    title={tr('shelf.copy')}
                  >
                    <Copy className="h-3 w-3" />
                  </button>
                  <button
                    type="button"
                    aria-label={`Pin clip ${entry.id}`}
                    onClick={() => void handleTogglePinClip(entry.id)}
                    className={`p-1 rounded hover:bg-white/10 ${
                      entry.pinned ? 'text-[#FF9F0A]' : 'text-white/45 hover:text-white'
                    }`}
                    title={entry.pinned ? tr('shelf.unpin') : tr('shelf.pin')}
                  >
                    <Pin className="h-3 w-3" />
                  </button>
                  <button
                    type="button"
                    aria-label={`Delete clip ${entry.id}`}
                    onClick={() => void handleDeleteClip(entry.id)}
                    className="p-1 rounded text-white/40 hover:text-[#FF453A] hover:bg-white/10"
                    title={tr('shelf.delete')}
                  >
                    <Trash2 className="h-3 w-3" />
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
