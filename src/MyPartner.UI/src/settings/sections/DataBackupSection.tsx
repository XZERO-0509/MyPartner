import { useState } from 'react';
import { CalendarPlus, Download, FolderOpen, RefreshCw, Trash2, Upload } from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type {
  AppLanguage,
  AppUpdateStateSnapshot,
  FileShelfItem,
  SettingsSnapshot,
  UpdateMode,
} from '../../bridge/types';
import { t } from '../../i18n/translations';
import { SectionHeader, SettingCard } from '../components/SettingControls';

export interface DataBackupSectionProps {
  language?: AppLanguage;
  settings?: SettingsSnapshot;
  appUpdate?: AppUpdateStateSnapshot | null;
  onUpdateSetting?: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
  onAppUpdateState?: (next: AppUpdateStateSnapshot) => void;
  onSettingsReload: () => Promise<void>;
}

export function DataBackupSection({
  language = 'en',
  settings,
  appUpdate,
  onUpdateSetting,
  onAppUpdateState,
  onSettingsReload,
}: DataBackupSectionProps) {
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [statusTone, setStatusTone] = useState<'info' | 'error'>('info');
  const [busyAction, setBusyAction] = useState<string | null>(null);
  const [pendingConfirm, setPendingConfirm] = useState<'clipboard' | 'shelf' | null>(null);

  const reportInfo = (msg: string) => {
    setStatusTone('info');
    setStatusMessage(msg);
  };

  const reportError = (msg: string) => {
    setStatusTone('error');
    setStatusMessage(msg);
  };

  const handleImportIcs = async () => {
    setBusyAction('ics');
    try {
      const res = await hostBridge.send('calendar:importIcs', {});
      if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to import .ics calendar file.');
        return;
      }
      if (res.data?.cancelled) {
        reportInfo('Calendar .ics import cancelled.');
        return;
      }
      const count = res.data?.importedCount ?? 0;
      const truncatedNote = res.data?.truncated ? ' (truncated to safety limit)' : '';
      reportInfo(`Imported ${count} calendar event(s)${truncatedNote}.`);
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Calendar import failed.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleExportBackup = async () => {
    setBusyAction('export');
    try {
      const res = await hostBridge.send('app:exportBackup', {});
      if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to export JSON backup.');
        return;
      }
      if (res.data?.savedPath) {
        reportInfo(`Backup saved to ${res.data.savedPath}.`);
      } else {
        reportInfo('Backup export cancelled.');
      }
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Backup export failed.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleImportBackup = async () => {
    setBusyAction('import');
    try {
      const res = await hostBridge.send('app:importBackup', {});
      if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to import JSON backup.');
        return;
      }
      if (res.data && 'cancelled' in res.data && res.data.cancelled) {
        reportInfo('Backup import cancelled.');
        return;
      }
      if (res.data && 'success' in res.data) {
        if (!res.data.success) {
          reportError(res.data.errorMessage ?? 'Backup validation failed.');
          return;
        }
        await onSettingsReload();
        reportInfo(
          `Restored ${res.data.importedSettings} settings, ${res.data.importedCalendarEvents} events, ${res.data.importedChecklistItems} tasks, ${res.data.importedScratchpadNotes} notes.`,
        );
      } else {
        reportInfo('Backup import completed.');
      }
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Backup import failed.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleClearClipboard = async () => {
    setBusyAction('clipboard');
    try {
      const res = await hostBridge.send('clipboard:clearUnpinned', {});
      if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to clear unpinned clipboard history.');
        return;
      }
      const deleted = res.data?.deleted ?? 0;
      reportInfo(`Cleared ${deleted} unpinned clipboard item(s).`);
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Failed to clear clipboard.');
    } finally {
      setPendingConfirm(null);
      setBusyAction(null);
    }
  };

  const handleClearShelf = async () => {
    setBusyAction('shelf');
    try {
      const listRes = await hostBridge.send('data:crud', {
        entity: 'shelf',
        action: 'list',
      });
      if (!listRes.ok) {
        reportError(listRes.errorMessage ?? 'Failed to list File Shelf items.');
        return;
      }
      const items = Array.isArray(listRes.data) ? (listRes.data as FileShelfItem[]) : [];
      if (items.length === 0) {
        reportInfo('File shelf is already empty.');
        return;
      }
      let removedCount = 0;
      let failedCount = 0;
      for (const item of items) {
        try {
          const rm = await hostBridge.send('shelf:removeItem', { itemId: item.id });
          if (rm.ok) {
            removedCount += 1;
          } else {
            failedCount += 1;
          }
        } catch {
          failedCount += 1;
        }
      }
      if (failedCount > 0) {
        reportError(
          `Removed ${removedCount} of ${items.length} file shelf item(s); ${failedCount} failed to remove.`,
        );
      } else {
        reportInfo(`Cleared ${removedCount} file shelf item(s).`);
      }
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Failed to clear File Shelf.');
    } finally {
      setPendingConfirm(null);
      setBusyAction(null);
    }
  };

  const handleOpenLocation = async (target: 'install' | 'data') => {
    setBusyAction(`open-${target}`);
    try {
      const res = await hostBridge.send('app:openAppLocation', { target });
      if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to open folder in Explorer.');
        return;
      }
      const openedPath = res.data?.path ?? '';
      reportInfo(`${t(language, 'data.openedFolderStatus')} ${openedPath}`);
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Failed to open folder.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleRunUpdate = async () => {
    setBusyAction('update');
    try {
      const res = await hostBridge.send('app:runUpdate', {});
      if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to start MyPartner updater.');
        return;
      }
      if (res.data?.started) {
        reportInfo(t(language, 'data.updateStartedStatus'));
      } else {
        reportInfo(t(language, 'data.updateZipHintStatus'));
      }
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Failed to start updater.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleCheckForUpdate = async () => {
    setBusyAction('checkUpdate');
    try {
      const res = await hostBridge.send('app:checkUpdate', { manual: true });
      if (!res.ok || !res.data) {
        reportError(res.errorMessage ?? 'Failed to check for updates.');
        return;
      }
      onAppUpdateState?.(res.data);
      if (res.data.status === 'available' && res.data.latestVersion) {
        reportInfo(`${t(language, 'update.availableTitle')} · v${res.data.latestVersion}`);
      } else if (res.data.status === 'upToDate') {
        reportInfo(t(language, 'update.upToDate'));
      } else if (res.data.status === 'error') {
        reportError(res.data.errorMessage ?? 'Unable to check for updates.');
      }
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Failed to check for updates.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleInstallUpdate = async () => {
    setBusyAction('installUpdate');
    try {
      const res = await hostBridge.send('app:installUpdate', {});
      if (res.ok && res.data) {
        onAppUpdateState?.(res.data);
        if (res.data.status === 'error') {
          reportError(res.data.errorMessage ?? 'Failed to install update.');
        }
      } else if (!res.ok) {
        reportError(res.errorMessage ?? 'Failed to start update install.');
      }
    } catch (err) {
      reportError(err instanceof Error ? err.message : 'Failed to install update.');
    } finally {
      setBusyAction(null);
    }
  };

  const handleDeferUpdate = async () => {
    setBusyAction('deferUpdate');
    try {
      const res = await hostBridge.send('app:deferUpdate', {
        version: appUpdate?.latestVersion ?? null,
        deferHours: 24,
      });
      if (res.ok && res.data) {
        onAppUpdateState?.(res.data);
      }
    } catch {
      // Ignore bridge error.
    } finally {
      setBusyAction(null);
    }
  };

  const activeUpdateMode: UpdateMode = settings?.updateMode ?? appUpdate?.updateMode ?? 'ask';

  return (
    <div className="space-y-4">
      <SectionHeader
        title={t(language, 'data.title')}
        description={t(language, 'data.description')}
      />

      {statusMessage && (
        <div
          role="status"
          className={`rounded-xl border px-3.5 py-2.5 text-xs ${
            statusTone === 'error'
              ? 'border-red-500/30 bg-red-500/10 text-red-200'
              : 'border-sky-500/30 bg-sky-500/10 text-sky-200'
          }`}
        >
          {statusMessage}
        </div>
      )}

      <SettingCard
        title={t(language, 'data.calendarBackupCard')}
        description={t(language, 'data.calendarBackupDesc')}
      >
        <div className="flex flex-wrap gap-2.5">
          <button
            type="button"
            disabled={busyAction !== null}
            onClick={() => void handleImportIcs()}
            className="inline-flex items-center gap-2 rounded-xl border border-white/10 bg-white/10 px-3.5 py-2 text-xs font-medium text-white hover:bg-white/15 disabled:opacity-50"
          >
            <CalendarPlus className="h-3.5 w-3.5 text-sky-400" />
            {t(language, 'data.importIcs')}
          </button>

          <button
            type="button"
            disabled={busyAction !== null}
            onClick={() => void handleExportBackup()}
            className="inline-flex items-center gap-2 rounded-xl border border-white/10 bg-white/10 px-3.5 py-2 text-xs font-medium text-white hover:bg-white/15 disabled:opacity-50"
          >
            <Download className="h-3.5 w-3.5 text-emerald-400" />
            {t(language, 'data.exportJson')}
          </button>

          <button
            type="button"
            disabled={busyAction !== null}
            onClick={() => void handleImportBackup()}
            className="inline-flex items-center gap-2 rounded-xl border border-white/10 bg-white/10 px-3.5 py-2 text-xs font-medium text-white hover:bg-white/15 disabled:opacity-50"
          >
            <Upload className="h-3.5 w-3.5 text-amber-400" />
            {t(language, 'data.importJson')}
          </button>
        </div>
      </SettingCard>

      <SettingCard
        title={t(language, 'data.cleanupCard')}
        description={t(language, 'data.cleanupDesc')}
      >
        <div className="flex flex-wrap items-center gap-2.5">
          {pendingConfirm === 'clipboard' ? (
            <div className="inline-flex items-center gap-1.5 rounded-xl border border-red-500/40 bg-red-500/15 p-1">
              <button
                type="button"
                disabled={busyAction !== null}
                onClick={() => void handleClearClipboard()}
                className="inline-flex items-center gap-1.5 rounded-lg bg-red-600 px-3 py-1.5 text-xs font-semibold text-white hover:bg-red-500 disabled:opacity-50"
              >
                <Trash2 className="h-3.5 w-3.5" />
                {t(language, 'data.confirmClearClipboard')}
              </button>
              <button
                type="button"
                disabled={busyAction !== null}
                onClick={() => setPendingConfirm(null)}
                className="rounded-lg px-2.5 py-1.5 text-xs text-zinc-300 hover:bg-white/10"
              >
                {t(language, 'common.cancel')}
              </button>
            </div>
          ) : (
            <button
              type="button"
              disabled={busyAction !== null}
              onClick={() => setPendingConfirm('clipboard')}
              className="inline-flex items-center gap-2 rounded-xl border border-red-500/25 bg-red-500/10 px-3.5 py-2 text-xs font-medium text-red-200 hover:bg-red-500/20 disabled:opacity-50"
            >
              <Trash2 className="h-3.5 w-3.5" />
              {t(language, 'data.clearClipboard')}
            </button>
          )}

          {pendingConfirm === 'shelf' ? (
            <div className="inline-flex items-center gap-1.5 rounded-xl border border-red-500/40 bg-red-500/15 p-1">
              <button
                type="button"
                disabled={busyAction !== null}
                onClick={() => void handleClearShelf()}
                className="inline-flex items-center gap-1.5 rounded-lg bg-red-600 px-3 py-1.5 text-xs font-semibold text-white hover:bg-red-500 disabled:opacity-50"
              >
                <Trash2 className="h-3.5 w-3.5" />
                {t(language, 'data.confirmClearShelf')}
              </button>
              <button
                type="button"
                disabled={busyAction !== null}
                onClick={() => setPendingConfirm(null)}
                className="rounded-lg px-2.5 py-1.5 text-xs text-zinc-300 hover:bg-white/10"
              >
                {t(language, 'common.cancel')}
              </button>
            </div>
          ) : (
            <button
              type="button"
              disabled={busyAction !== null}
              onClick={() => setPendingConfirm('shelf')}
              className="inline-flex items-center gap-2 rounded-xl border border-red-500/25 bg-red-500/10 px-3.5 py-2 text-xs font-medium text-red-200 hover:bg-red-500/20 disabled:opacity-50"
            >
              <Trash2 className="h-3.5 w-3.5" />
              {t(language, 'data.clearShelf')}
            </button>
          )}
        </div>
      </SettingCard>

      <SettingCard
        title={t(language, 'update.cardTitle')}
        description={t(language, 'update.cardDesc')}
      >
        <div data-testid="settings-update-card" className="space-y-3">
          <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
            <span className="text-zinc-300">
              {t(language, 'update.currentVersion')}:{' '}
              <span className="font-semibold text-white tabular-nums">
                v{appUpdate?.currentVersion ?? '2.6.0'}
              </span>
            </span>
            {appUpdate?.status === 'checking' && (
              <span className="text-sky-300">{t(language, 'update.checking')}</span>
            )}
            {appUpdate?.status === 'upToDate' && (
              <span className="text-emerald-300">{t(language, 'update.upToDate')}</span>
            )}
            {appUpdate?.status === 'available' && appUpdate.latestVersion && (
              <span className="rounded-full bg-sky-500/20 px-2.5 py-0.5 text-[11px] font-semibold text-sky-200">
                {t(language, 'update.availableTitle')} · v{appUpdate.latestVersion}
              </span>
            )}
            {appUpdate?.status === 'downloading' && (
              <span className="text-sky-300 tabular-nums">
                {t(language, 'update.downloading')} {Math.round((appUpdate.downloadProgress ?? 0) * 100)}%
              </span>
            )}
            {appUpdate?.status === 'installing' && (
              <span className="text-emerald-300">{t(language, 'update.installing')}</span>
            )}
          </div>

          {appUpdate?.status === 'downloading' && (
            <div className="h-1.5 rounded-full bg-white/10 overflow-hidden">
              <div
                className="h-full rounded-full bg-sky-400 transition-all"
                style={{ width: `${Math.round((appUpdate.downloadProgress ?? 0) * 100)}%` }}
              />
            </div>
          )}

          <div className="flex flex-wrap items-center justify-between gap-2.5">
            <span className="text-xs text-zinc-400">{t(language, 'update.modeLabel')}</span>
            <div className="inline-flex rounded-xl border border-white/10 bg-zinc-950/60 p-0.5">
              {(['ask', 'auto'] as const).map((mode) => {
                const selected = activeUpdateMode === mode;
                return (
                  <button
                    key={mode}
                    type="button"
                    aria-pressed={selected}
                    onClick={() => onUpdateSetting?.('updateMode', mode)}
                    className={`rounded-lg px-3 py-1 text-[11px] font-medium transition-colors ${
                      selected
                        ? 'bg-sky-500/25 text-sky-100'
                        : 'text-zinc-400 hover:text-zinc-200'
                    }`}
                  >
                    {t(language, mode === 'auto' ? 'update.modeAuto' : 'update.modeAsk')}
                  </button>
                );
              })}
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              disabled={busyAction !== null || appUpdate?.status === 'downloading' || appUpdate?.status === 'installing'}
              onClick={() => void handleCheckForUpdate()}
              className="inline-flex items-center gap-2 rounded-xl border border-white/10 bg-white/10 px-3.5 py-2 text-xs font-medium text-white hover:bg-white/15 disabled:opacity-50"
            >
              <RefreshCw className={`h-3.5 w-3.5 text-sky-400 ${appUpdate?.status === 'checking' ? 'animate-spin' : ''}`} />
              {t(language, 'update.checkBtn')}
            </button>

            {appUpdate?.status === 'available' && (
              <>
                <button
                  type="button"
                  disabled={busyAction !== null}
                  onClick={() => void handleInstallUpdate()}
                  className="inline-flex items-center gap-2 rounded-xl bg-sky-500 px-3.5 py-2 text-xs font-semibold text-white hover:bg-sky-400 disabled:opacity-50"
                >
                  <Download className="h-3.5 w-3.5" />
                  {t(language, 'update.updateNow')}
                </button>
                <button
                  type="button"
                  disabled={busyAction !== null}
                  onClick={() => void handleDeferUpdate()}
                  className="rounded-xl border border-white/10 bg-white/5 px-3 py-2 text-xs text-zinc-300 hover:bg-white/10 disabled:opacity-50"
                >
                  {t(language, 'update.askLater')}
                </button>
              </>
            )}
          </div>
        </div>
      </SettingCard>

      <SettingCard
        title={t(language, 'data.appLocationCard')}
        description={t(language, 'data.appLocationDesc')}
      >
        <div className="flex flex-wrap gap-2.5">
          <button
            type="button"
            disabled={busyAction !== null}
            onClick={() => void handleOpenLocation('install')}
            className="inline-flex items-center gap-2 rounded-xl border border-white/10 bg-white/10 px-3.5 py-2 text-xs font-medium text-white hover:bg-white/15 disabled:opacity-50"
          >
            <FolderOpen className="h-3.5 w-3.5 text-sky-400" />
            {t(language, 'data.openInstallFolder')}
          </button>

          <button
            type="button"
            disabled={busyAction !== null}
            onClick={() => void handleRunUpdate()}
            className="inline-flex items-center gap-2 rounded-xl border border-emerald-500/30 bg-emerald-500/15 px-3.5 py-2 text-xs font-semibold text-emerald-200 hover:bg-emerald-500/25 disabled:opacity-50"
          >
            <RefreshCw className="h-3.5 w-3.5 text-emerald-400" />
            {t(language, 'data.updateApp')}
          </button>
        </div>
      </SettingCard>

      <SettingCard title={t(language, 'data.localFolderCard')}>
        <div className="flex items-start justify-between gap-3 rounded-xl border border-white/10 bg-zinc-950/70 p-3.5">
          <div className="flex items-start gap-3">
            <FolderOpen className="mt-0.5 h-4 w-4 shrink-0 text-zinc-400" />
            <div className="space-y-1 text-xs">
              <div className="font-medium text-zinc-200">
                {t(language, 'data.localFolderTitle')}
              </div>
              <p className="text-zinc-400">
                {t(language, 'data.localFolderDesc')}
              </p>
            </div>
          </div>
          <button
            type="button"
            disabled={busyAction !== null}
            onClick={() => void handleOpenLocation('data')}
            className="inline-flex shrink-0 items-center gap-1.5 rounded-xl border border-white/10 bg-white/10 px-3 py-1.5 text-xs font-medium text-white hover:bg-white/15 disabled:opacity-50"
          >
            <FolderOpen className="h-3.5 w-3.5 text-sky-400" />
            {t(language, 'data.openDataFolder')}
          </button>
        </div>
      </SettingCard>
    </div>
  );
}
