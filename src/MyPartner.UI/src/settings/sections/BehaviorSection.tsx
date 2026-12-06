import { DEFAULT_SETTINGS, type SettingsSnapshot, type TriggerMode } from '../../bridge/types';
import { t } from '../../i18n/translations';
import {
  HotkeyField,
  SectionHeader,
  SegmentedGroup,
  SettingCard,
  SliderRow,
  ToggleRow,
} from '../components/SettingControls';

export interface MonitorInfo {
  id: string;
  name: string;
  isPrimary: boolean;
}

export interface BehaviorSectionProps {
  settings: SettingsSnapshot;
  monitors: ReadonlyArray<MonitorInfo>;
  startupPending: boolean;
  onUpdate: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
  onToggleStartup: (enabled: boolean) => void;
}

export function BehaviorSection({
  settings,
  monitors,
  startupPending,
  onUpdate,
  onToggleStartup,
}: BehaviorSectionProps) {
  const effectiveMonitors: MonitorInfo[] =
    monitors.length > 0
      ? [...monitors]
      : [{ id: 'primary', name: t(settings.language, 'behavior.primaryDisplay'), isPrimary: true }];

  if (!effectiveMonitors.some((m) => m.id === settings.targetMonitorId)) {
    effectiveMonitors.push({
      id: settings.targetMonitorId,
      name: settings.targetMonitorId === 'primary' ? t(settings.language, 'behavior.primaryDisplay') : settings.targetMonitorId,
      isPrimary: settings.targetMonitorId === 'primary',
    });
  }

  return (
    <div className="space-y-4">
      <SectionHeader
        title={t(settings.language, 'behavior.title')}
        description={t(settings.language, 'behavior.description')}
      />

      <SettingCard title={t(settings.language, 'behavior.displayCard')}>
        <div className="flex items-center justify-between gap-4">
          <div>
            <label htmlFor="setting-target-monitor" className="block text-sm font-medium text-zinc-100">
              {t(settings.language, 'behavior.targetMonitor')}
            </label>
            <p className="text-xs text-zinc-400">
              {t(settings.language, 'behavior.targetMonitorDesc')}
            </p>
          </div>
          <select
            id="setting-target-monitor"
            value={settings.targetMonitorId}
            onChange={(e) => onUpdate('targetMonitorId', e.target.value)}
            className="rounded-xl border border-white/10 bg-zinc-950 px-3 py-2 text-xs font-medium text-zinc-100 focus:border-sky-400 focus:outline-none"
          >
            {effectiveMonitors.map((m) => (
              <option key={m.id} value={m.id}>
                {m.name}
                {m.isPrimary ? ` ${t(settings.language, 'behavior.primarySuffix')}` : ''}
              </option>
            ))}
          </select>
        </div>
      </SettingCard>

      <SettingCard title={t(settings.language, 'behavior.interactionCard')}>
        <SegmentedGroup<TriggerMode>
          label={t(settings.language, 'behavior.triggerMode')}
          value={settings.triggerMode}
          options={[
            { value: 'hoverAndClick', label: t(settings.language, 'behavior.hoverAndClick'), hint: t(settings.language, 'behavior.hoverHint') },
            { value: 'clickOnly', label: t(settings.language, 'behavior.clickOnly'), hint: t(settings.language, 'behavior.clickOnlyHint') },
          ]}
          onChange={(val) => onUpdate('triggerMode', val)}
        />

        <SliderRow
          id="setting-hover-open-delay"
          label={t(settings.language, 'behavior.hoverDelay')}
          description={t(settings.language, 'behavior.hoverDelayDesc')}
          value={settings.hoverOpenDelayMs}
          min={100}
          max={500}
          step={10}
          unit="ms"
          disabled={settings.triggerMode === 'clickOnly'}
          onChange={(val) => onUpdate('hoverOpenDelayMs', val)}
        />

        <SliderRow
          id="setting-leave-collapse-delay"
          label={t(settings.language, 'behavior.leaveDelay')}
          description={t(settings.language, 'behavior.leaveDelayDesc')}
          value={settings.leaveCollapseDelayMs}
          min={150}
          max={800}
          step={10}
          unit="ms"
          onChange={(val) => onUpdate('leaveCollapseDelayMs', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'behavior.fullscreenCard')}>
        <ToggleRow
          id="setting-fullscreen-autohide"
          label={t(settings.language, 'behavior.fullscreenAutoHide')}
          description={t(settings.language, 'behavior.fullscreenAutoHideDesc')}
          checked={settings.fullscreenAutoHide}
          onChange={(val) => onUpdate('fullscreenAutoHide', val)}
        />

        <ToggleRow
          id="setting-wake-on-alarm"
          label={t(settings.language, 'behavior.wakeOnAlarm')}
          description={t(settings.language, 'behavior.wakeOnAlarmDesc')}
          checked={settings.wakeOnAlarm}
          onChange={(val) => onUpdate('wakeOnAlarm', val)}
        />
      </SettingCard>

      <SettingCard
        title={t(settings.language, 'behavior.hotkeysCard')}
        description={t(settings.language, 'behavior.hotkeysDesc')}
      >
        <HotkeyField
          id="hotkey-toggle-expand"
          label={t(settings.language, 'behavior.hotkeyExpand')}
          value={settings.hotkeyToggleExpand}
          defaultValue={DEFAULT_SETTINGS.hotkeyToggleExpand}
          otherHotkeys={[
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyToggleExpand', val)}
        />
        <HotkeyField
          id="hotkey-toggle-hide"
          label={t(settings.language, 'behavior.hotkeyHide')}
          value={settings.hotkeyToggleHide}
          defaultValue={DEFAULT_SETTINGS.hotkeyToggleHide}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyToggleHide', val)}
        />
        <HotkeyField
          id="hotkey-toggle-focus"
          label={t(settings.language, 'behavior.hotkeyFocus')}
          value={settings.hotkeyToggleFocus}
          defaultValue={DEFAULT_SETTINGS.hotkeyToggleFocus}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyToggleFocus', val)}
        />
        <HotkeyField
          id="hotkey-quick-note"
          label={t(settings.language, 'behavior.hotkeyQuickNote')}
          value={settings.hotkeyQuickNote}
          defaultValue={DEFAULT_SETTINGS.hotkeyQuickNote}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyQuickNote', val)}
        />
        <HotkeyField
          id="hotkey-calculator"
          label={t(settings.language, 'behavior.hotkeyCalculator')}
          value={settings.hotkeyCalculator}
          defaultValue={DEFAULT_SETTINGS.hotkeyCalculator}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyCalculator', val)}
        />
        <HotkeyField
          id="hotkey-ai-overlay"
          label={t(settings.language, 'behavior.hotkeyAiOverlay')}
          value={settings.hotkeyAiQuickOverlay}
          defaultValue={DEFAULT_SETTINGS.hotkeyAiQuickOverlay}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyAiQuickOverlay', val)}
        />
        <HotkeyField
          id="hotkey-select-translate"
          label={t(settings.language, 'behavior.hotkeySelectTranslate')}
          value={settings.hotkeySelectTranslate}
          defaultValue={DEFAULT_SETTINGS.hotkeySelectTranslate}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeySelectTranslate', val)}
        />
        <HotkeyField
          id="hotkey-screen-snip"
          label={t(settings.language, 'behavior.hotkeyScreenSnip')}
          value={settings.hotkeyScreenSnip}
          defaultValue={DEFAULT_SETTINGS.hotkeyScreenSnip}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
          ]}
          onChange={(val) => onUpdate('hotkeyScreenSnip', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'behavior.startupCard')}>
        <ToggleRow
          id="setting-startup-enabled"
          label={t(settings.language, 'behavior.launchStartup')}
          description={t(settings.language, 'behavior.startupDesc')}
          checked={settings.startupEnabled}
          disabled={startupPending}
          onChange={onToggleStartup}
        />
      </SettingCard>
    </div>
  );
}
