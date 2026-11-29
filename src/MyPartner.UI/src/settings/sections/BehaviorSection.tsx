import { DEFAULT_SETTINGS, type SettingsSnapshot, type TriggerMode } from '../../bridge/types';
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
      : [{ id: 'primary', name: 'Primary Display', isPrimary: true }];

  if (!effectiveMonitors.some((m) => m.id === settings.targetMonitorId)) {
    effectiveMonitors.push({
      id: settings.targetMonitorId,
      name: settings.targetMonitorId === 'primary' ? 'Primary Display' : settings.targetMonitorId,
      isPrimary: settings.targetMonitorId === 'primary',
    });
  }

  return (
    <div className="space-y-4">
      <SectionHeader
        title="Behavior & Monitors"
        description="Configure target display placement, anti-accidental trigger timings, fullscreen auto-hide, global hotkeys, and Windows startup."
      />

      <SettingCard title="Display Placement">
        <div className="flex items-center justify-between gap-4">
          <div>
            <label htmlFor="setting-target-monitor" className="block text-sm font-medium text-zinc-100">
              Target Monitor
            </label>
            <p className="text-xs text-zinc-400">
              Select which display hosts the Dynamic Island with automatic per-monitor DPI scaling.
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
                {m.isPrimary ? ' (Primary)' : ''}
              </option>
            ))}
          </select>
        </div>
      </SettingCard>

      <SettingCard title="Interaction & Anti-Accidental Triggers">
        <SegmentedGroup<TriggerMode>
          label="Trigger Mode"
          value={settings.triggerMode}
          options={[
            { value: 'hoverAndClick', label: 'Hover + Click', hint: 'Debounced hover & click' },
            { value: 'clickOnly', label: 'Click Only', hint: 'Ignore pointer hover' },
          ]}
          onChange={(val) => onUpdate('triggerMode', val)}
        />

        <SliderRow
          id="setting-hover-open-delay"
          label="Hover Open Delay"
          description="Debounce before expanding on hover so passing to browser tabs stays smooth."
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
          label="Mouse-Leave Collapse Delay"
          description="Grace window before collapsing when the pointer leaves the expanded card."
          value={settings.leaveCollapseDelayMs}
          min={150}
          max={800}
          step={10}
          unit="ms"
          onChange={(val) => onUpdate('leaveCollapseDelayMs', val)}
        />
      </SettingCard>

      <SettingCard title="Fullscreen & Hidden Precedence">
        <ToggleRow
          id="setting-fullscreen-autohide"
          label="Fullscreen Auto-Hide"
          description="Automatically hide when a fullscreen app, game, or video runs on the target monitor."
          checked={settings.fullscreenAutoHide}
          onChange={(val) => onUpdate('fullscreenAutoHide', val)}
        />

        <ToggleRow
          id="setting-wake-on-alarm"
          label="Wake on Alarm When Manually Hidden"
          description="Briefly wake the Island for ringing alarms or imminent reminders while manually hidden (fullscreen still never interrupts)."
          checked={settings.wakeOnAlarm}
          onChange={(val) => onUpdate('wakeOnAlarm', val)}
        />
      </SettingCard>

      <SettingCard
        title="Global Hotkeys"
        description="Press a shortcut combination directly or type Modifier+Key (e.g. Ctrl+Alt+Space) and press Apply."
      >
        <HotkeyField
          id="hotkey-toggle-expand"
          label="Toggle Expand Hotkey"
          value={settings.hotkeyToggleExpand}
          defaultValue={DEFAULT_SETTINGS.hotkeyToggleExpand}
          otherHotkeys={[
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
          ]}
          onChange={(val) => onUpdate('hotkeyToggleExpand', val)}
        />
        <HotkeyField
          id="hotkey-toggle-hide"
          label="Toggle Hide/Show Hotkey"
          value={settings.hotkeyToggleHide}
          defaultValue={DEFAULT_SETTINGS.hotkeyToggleHide}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
          ]}
          onChange={(val) => onUpdate('hotkeyToggleHide', val)}
        />
        <HotkeyField
          id="hotkey-toggle-focus"
          label="Toggle Focus/Pomodoro Hotkey"
          value={settings.hotkeyToggleFocus}
          defaultValue={DEFAULT_SETTINGS.hotkeyToggleFocus}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyQuickNote,
            settings.hotkeyPrivacyMode,
          ]}
          onChange={(val) => onUpdate('hotkeyToggleFocus', val)}
        />
        <HotkeyField
          id="hotkey-quick-note"
          label="Quick Note Hotkey"
          value={settings.hotkeyQuickNote}
          defaultValue={DEFAULT_SETTINGS.hotkeyQuickNote}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyPrivacyMode,
          ]}
          onChange={(val) => onUpdate('hotkeyQuickNote', val)}
        />
      </SettingCard>

      <SettingCard title="System Startup">
        <ToggleRow
          id="setting-startup-enabled"
          label="Launch at Windows Startup"
          description="Uses Windows StartupTask so MyPartner starts automatically when you sign in."
          checked={settings.startupEnabled}
          disabled={startupPending}
          onChange={onToggleStartup}
        />
      </SettingCard>
    </div>
  );
}
