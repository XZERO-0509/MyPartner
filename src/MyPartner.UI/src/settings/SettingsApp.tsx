import { Component, useCallback, useEffect, useState, type ReactNode } from 'react';
import {
  Database,
  Monitor,
  Palette,
  Shield,
  Sliders,
  Sparkles,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import {
  DEFAULT_SETTINGS,
  type AiProviderStatusSnapshot,
  type AppUpdateStateSnapshot,
  type SettingsSnapshot,
} from '../bridge/types';
import { t, type TranslationKey } from '../i18n/translations';
import { islandStore } from '../state/islandStore';
import { useSmoothWheelScroll } from '../utils/smoothScroll';
import { AiSettingsSection } from './sections/AiSettingsSection';
import { AppearanceSection } from './sections/AppearanceSection';
import { BehaviorSection, type MonitorInfo } from './sections/BehaviorSection';
import { DataBackupSection } from './sections/DataBackupSection';
import { ModulesSection } from './sections/ModulesSection';
import { PrivacySecuritySection } from './sections/PrivacySecuritySection';

export type SettingsSectionId =
  | 'appearance'
  | 'behavior'
  | 'modules'
  | 'ai'
  | 'privacy'
  | 'data';

const NAV_ITEMS: ReadonlyArray<{
  id: SettingsSectionId;
  labelKey: TranslationKey;
  Icon: typeof Palette;
}> = [
  { id: 'appearance', labelKey: 'nav.appearance', Icon: Palette },
  { id: 'behavior', labelKey: 'nav.behavior', Icon: Monitor },
  { id: 'modules', labelKey: 'nav.modules', Icon: Sliders },
  { id: 'ai', labelKey: 'nav.ai', Icon: Sparkles },
  { id: 'privacy', labelKey: 'nav.privacy', Icon: Shield },
  { id: 'data', labelKey: 'nav.data', Icon: Database },
];

function mergeSettings(
  base: SettingsSnapshot,
  patch: Partial<SettingsSnapshot> | Record<string, unknown>,
): SettingsSnapshot {
  const next: Record<string, unknown> = { ...base };
  for (const key of Object.keys(base) as Array<keyof SettingsSnapshot>) {
    if (Object.prototype.hasOwnProperty.call(patch, key)) {
      const candidate = (patch as Record<string, unknown>)[key];
      if (candidate !== undefined) {
        next[key] = candidate;
      }
    }
  }
  return next as unknown as SettingsSnapshot;
}

class SettingsSectionBoundary extends Component<
  { sectionKey: string; children: ReactNode },
  { hasError: boolean; message: string }
> {
  state = { hasError: false, message: '' };

  static getDerivedStateFromError(error: unknown) {
    return {
      hasError: true,
      message: error instanceof Error ? error.message : 'Unexpected section render error.',
    };
  }

  componentDidUpdate(prevProps: { sectionKey: string }) {
    if (prevProps.sectionKey !== this.props.sectionKey && this.state.hasError) {
      this.setState({ hasError: false, message: '' });
    }
  }

  render() {
    if (this.state.hasError) {
      return (
        <div
          role="alert"
          className="rounded-xl border border-red-500/35 bg-red-500/10 p-4 text-xs text-red-200"
        >
          <p className="font-semibold">This settings section could not be rendered.</p>
          <p className="mt-1 text-red-200/80">{this.state.message}</p>
        </div>
      );
    }
    return this.props.children;
  }
}

export function SettingsApp() {
  useSmoothWheelScroll('.settings-scroll');
  const [activeSection, setActiveSection] = useState<SettingsSectionId>('appearance');
  const [settings, setSettings] = useState<SettingsSnapshot>(() => ({ ...DEFAULT_SETTINGS }));
  const [monitors, setMonitors] = useState<MonitorInfo[]>([]);
  const [aiStatus, setAiStatus] = useState<AiProviderStatusSnapshot | null>(null);
  const [appUpdate, setAppUpdate] = useState<AppUpdateStateSnapshot | null>(null);
  const [startupPending, setStartupPending] = useState(false);
  const [errorBanner, setErrorBanner] = useState<string | null>(null);

  const loadSettingsFromHost = useCallback(async () => {
    try {
      const res = await hostBridge.send('data:crud', {
        entity: 'settings',
        action: 'getAll',
      });
      if (
        res.ok &&
        res.data !== null &&
        typeof res.data === 'object' &&
        !Array.isArray(res.data)
      ) {
        const record = res.data as Record<string, unknown>;
        setSettings((prev) => {
          const merged = mergeSettings(prev, record);
          islandStore.getState().updateSettings(merged);
          return merged;
        });
      }
    } catch {
      // Standalone or offline test fallback retains current settings.
    }
  }, []);

  useEffect(() => {
    const unsubscribe = hostBridge.subscribe((message) => {
      if (message.type === 'app:bootstrap') {
        const { settings: incoming, monitors: incomingMonitors } = message.payload;
        if (incoming) {
          setSettings((prev) => {
            const merged = mergeSettings(prev, incoming);
            islandStore.getState().updateSettings(merged);
            return merged;
          });
        }
        if (Array.isArray(incomingMonitors)) {
          setMonitors(incomingMonitors);
        }
        if (message.payload.aiStatus !== undefined) {
          setAiStatus(message.payload.aiStatus ?? null);
        }
      } else if (message.type === 'ai:status') {
        setAiStatus(message.payload);
      } else if (message.type === 'app:updateState') {
        setAppUpdate(message.payload);
      } else if (message.type === 'settings:updated') {
        const { key, value } = message.payload;
        if (key) {
          setSettings((prev) => ({ ...prev, [key]: value }));
        }
      } else if (message.type === 'island:command') {
        if (
          message.payload.command === 'setPrivacyMode' &&
          typeof message.payload.enabled === 'boolean'
        ) {
          const enabled = message.payload.enabled;
          setSettings((prev) => ({ ...prev, privacyMode: enabled }));
        } else if (
          message.payload.command === 'setDnd' &&
          typeof message.payload.enabled === 'boolean'
        ) {
          const enabled = message.payload.enabled;
          setSettings((prev) => ({ ...prev, dndMode: enabled }));
        }
      }
    });

    void loadSettingsFromHost();
    void hostBridge.send('ai:getProviderStatus', {}).then((res) => {
      if (res.ok && res.data) {
        setAiStatus(res.data);
      }
    }).catch(() => {});
    void hostBridge.send('app:getUpdateState', {}).then((res) => {
      if (res.ok && res.data) {
        setAppUpdate(res.data);
      }
    }).catch(() => {});

    return () => {
      unsubscribe();
    };
  }, [loadSettingsFromHost]);

  const handleUpdateSetting = useCallback(
    <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => {
      setSettings((prev) => ({ ...prev, [key]: value }));
      islandStore.getState().updateSettings({ [key]: value });
      void hostBridge
        .send('data:crud', {
          entity: 'settings',
          action: 'set',
          key,
          value,
        })
        .catch(() => {});
    },
    [],
  );

  const handleToggleStartup = useCallback(async (enabled: boolean) => {
    setStartupPending(true);
    setErrorBanner(null);
    try {
      const res = await hostBridge.send('app:setStartup', { enabled });
      if (!res.ok) {
        setErrorBanner(
          res.errorMessage ??
            'Could not update Windows Startup setting. Please check Windows Startup Apps permissions.',
        );
        return;
      }
      const applied =
        res.data && typeof res.data.enabled === 'boolean'
          ? res.data.enabled
          : enabled;
      setSettings((prev) => ({ ...prev, startupEnabled: applied }));
      islandStore.getState().updateSettings({ startupEnabled: applied });
    } catch (err) {
      setErrorBanner(
        err instanceof Error
          ? err.message
          : 'Could not update Windows Startup setting.',
      );
    } finally {
      setStartupPending(false);
    }
  }, []);

  return (
    <div className="h-screen overflow-hidden bg-transparent text-zinc-100 flex">
      {/* Sidebar Navigation */}
      <aside className="relative z-10 w-60 shrink-0 h-full overflow-y-auto border-r border-white/[0.08] bg-zinc-950/75 p-4 flex flex-col justify-between">
        <div>
          <div className="px-2 pb-4 border-b border-white/[0.08]">
            <div className="flex items-center gap-2.5">
              <span className="inline-flex h-8 w-8 items-center justify-center rounded-xl bg-gradient-to-br from-sky-400 via-blue-500 to-indigo-600 ring-1 ring-white/20 text-xs font-bold tracking-tight text-white shadow-sm">
                MP
              </span>
              <div>
                <h1 className="text-sm font-semibold text-white leading-tight">
                  MyPartner
                </h1>
                <p className="text-[11px] text-zinc-400">{t(settings.language, 'settings.subtitle')}</p>
              </div>
            </div>
          </div>

          <nav aria-label="Settings sections" className="mt-4 space-y-1">
            {NAV_ITEMS.map(({ id, labelKey, Icon }) => {
              const active = activeSection === id;
              return (
                <button
                  key={id}
                  type="button"
                  aria-current={active ? 'page' : undefined}
                  onClick={() => setActiveSection(id)}
                  className={`relative w-full cursor-pointer select-none flex items-center gap-2.5 rounded-xl px-3 py-2.5 text-left text-xs font-medium transition-all duration-150 ${
                    active
                      ? 'bg-sky-500/12 text-white border border-sky-400/25 shadow-[inset_0_1px_0_rgba(255,255,255,0.06)]'
                      : 'text-zinc-400 hover:bg-white/[0.05] hover:text-zinc-100 border border-transparent'
                  }`}
                >
                  {active && (
                    <span aria-hidden="true" className="absolute left-1 top-2 bottom-2 w-0.5 rounded-full bg-sky-400" />
                  )}
                  <Icon className={`h-4 w-4 shrink-0 ${active ? 'text-sky-400' : 'text-zinc-400'}`} />
                  <span>{t(settings.language, labelKey)}</span>
                </button>
              );
            })}
          </nav>
        </div>

        <div className="rounded-xl border border-white/[0.08] bg-zinc-900/65 p-3 text-[11px] text-zinc-400 space-y-1.5">
          <div className="flex items-center justify-between">
            <span>{t(settings.language, 'summary.style')}</span>
            <span className="font-medium text-zinc-200 tabular-nums">
              {settings.style === 'notch' ? t(settings.language, 'summary.notch') : t(settings.language, 'summary.pill')} · {settings.scalePercent}%
            </span>
          </div>
          <div className="flex items-center justify-between">
            <span>{t(settings.language, 'summary.privacyMode')}</span>
            <span className={settings.privacyMode ? 'font-medium text-emerald-400' : 'text-zinc-400'}>
              {settings.privacyMode ? t(settings.language, 'summary.on') : t(settings.language, 'summary.off')}
            </span>
          </div>
        </div>
      </aside>

      {/* Main Content */}
      <main className="flex-1 min-w-0 h-full settings-scroll overflow-y-auto p-6">
        <div className="mx-auto max-w-2xl space-y-4">
          {errorBanner && (
            <div
              role="alert"
              className="flex items-center justify-between gap-3 rounded-xl border border-red-500/35 bg-red-500/10 px-3.5 py-2.5 text-xs text-red-200"
            >
              <span>{errorBanner}</span>
              <button
                type="button"
                onClick={() => setErrorBanner(null)}
                className="shrink-0 rounded-md px-2 py-0.5 text-[11px] font-medium text-red-200 hover:bg-red-500/20"
              >
                {t(settings.language, 'common.dismiss')}
              </button>
            </div>
          )}
          <SettingsSectionBoundary sectionKey={activeSection}>
            <div key={activeSection} className="settings-section-enter">
              {activeSection === 'appearance' && (
                <AppearanceSection settings={settings} onUpdate={handleUpdateSetting} />
              )}
              {activeSection === 'behavior' && (
                <BehaviorSection
                  settings={settings}
                  monitors={monitors}
                  startupPending={startupPending}
                  onUpdate={handleUpdateSetting}
                  onToggleStartup={(enabled) => void handleToggleStartup(enabled)}
                />
              )}
              {activeSection === 'modules' && (
                <ModulesSection settings={settings} onUpdate={handleUpdateSetting} />
              )}
              {activeSection === 'ai' && (
                <AiSettingsSection
                  settings={settings}
                  aiStatus={aiStatus}
                  onUpdate={handleUpdateSetting}
                  onRefreshAiStatus={() => {
                    void hostBridge.send('ai:getProviderStatus', {}).then((res) => {
                      if (res.ok && res.data) {
                        setAiStatus(res.data);
                      }
                    }).catch(() => {});
                  }}
                />
              )}
              {activeSection === 'privacy' && (
                <PrivacySecuritySection settings={settings} onUpdate={handleUpdateSetting} />
              )}
              {activeSection === 'data' && (
                <DataBackupSection
                  language={settings.language}
                  settings={settings}
                  appUpdate={appUpdate}
                  onUpdateSetting={handleUpdateSetting}
                  onAppUpdateState={setAppUpdate}
                  onSettingsReload={loadSettingsFromHost}
                />
              )}
            </div>
          </SettingsSectionBoundary>
        </div>
      </main>
    </div>
  );
}
