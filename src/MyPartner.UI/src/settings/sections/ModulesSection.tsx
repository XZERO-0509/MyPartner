import { useState } from 'react';
import { Plus, X } from 'lucide-react';
import type { SettingsSnapshot } from '../../bridge/types';
import { t } from '../../i18n/translations';
import { SectionHeader, SettingCard, SliderRow, ToggleRow } from '../components/SettingControls';

export interface ModulesSectionProps {
  settings: SettingsSnapshot;
  onUpdate: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
}

export function ModulesSection({ settings, onUpdate }: ModulesSectionProps) {
  const [appInput, setAppInput] = useState('');

  const handleAddMutedApp = () => {
    const trimmed = appInput.trim();
    if (!trimmed) {
      return;
    }
    const alreadyExists = settings.mutedNotificationApps.some(
      (app) => app.toLowerCase() === trimmed.toLowerCase(),
    );
    if (!alreadyExists) {
      onUpdate('mutedNotificationApps', [...settings.mutedNotificationApps, trimmed]);
    }
    setAppInput('');
  };

  const handleRemoveMutedApp = (target: string) => {
    onUpdate(
      'mutedNotificationApps',
      settings.mutedNotificationApps.filter((app) => app !== target),
    );
  };

  return (
    <div className="space-y-4">
      <SectionHeader
        title={t(settings.language, 'modules.title')}
        description={t(settings.language, 'modules.description')}
      />

      <SettingCard title={t(settings.language, 'modules.switchesCard')}>
        <ToggleRow
          id="module-media-enabled"
          label={t(settings.language, 'modules.mediaLabel')}
          description={t(settings.language, 'modules.mediaDesc')}
          checked={settings.moduleMediaEnabled}
          onChange={(val) => onUpdate('moduleMediaEnabled', val)}
        />
        <ToggleRow
          id="setting-lyrics-enabled"
          label={t(settings.language, 'modules.lyricsLabel')}
          description={t(settings.language, 'modules.lyricsDesc')}
          checked={settings.lyricsEnabled}
          onChange={(val) => onUpdate('lyricsEnabled', val)}
        />
        <ToggleRow
          id="module-pomodoro-enabled"
          label={t(settings.language, 'modules.pomodoroLabel')}
          description={t(settings.language, 'modules.pomodoroDesc')}
          checked={settings.modulePomodoroEnabled}
          onChange={(val) => onUpdate('modulePomodoroEnabled', val)}
        />
        <ToggleRow
          id="module-timers-alarms-enabled"
          label={t(settings.language, 'modules.timersLabel')}
          description={t(settings.language, 'modules.timersDesc')}
          checked={settings.moduleTimersAlarmsEnabled}
          onChange={(val) => onUpdate('moduleTimersAlarmsEnabled', val)}
        />
        <ToggleRow
          id="module-calendar-enabled"
          label={t(settings.language, 'modules.calendarLabel')}
          description={t(settings.language, 'modules.calendarDesc')}
          checked={settings.moduleCalendarEnabled}
          onChange={(val) => onUpdate('moduleCalendarEnabled', val)}
        />
        <ToggleRow
          id="module-notes-enabled"
          label={t(settings.language, 'modules.notesLabel')}
          description={t(settings.language, 'modules.notesDesc')}
          checked={settings.moduleNotesEnabled}
          onChange={(val) => onUpdate('moduleNotesEnabled', val)}
        />
        <ToggleRow
          id="module-shelf-clipboard-enabled"
          label={t(settings.language, 'modules.shelfLabel')}
          description={t(settings.language, 'modules.shelfDesc')}
          checked={settings.moduleShelfClipboardEnabled}
          onChange={(val) => onUpdate('moduleShelfClipboardEnabled', val)}
        />
        <ToggleRow
          id="module-calculator-enabled"
          label={t(settings.language, 'modules.calculatorLabel')}
          description={t(settings.language, 'modules.calculatorDesc')}
          checked={settings.moduleCalculatorEnabled}
          onChange={(val) => onUpdate('moduleCalculatorEnabled', val)}
        />
        <ToggleRow
          id="module-ai-enabled"
          label={t(settings.language, 'modules.aiLabel')}
          description={t(settings.language, 'modules.aiDesc')}
          checked={settings.moduleAiEnabled}
          onChange={(val) => onUpdate('moduleAiEnabled', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'modules.pomodoroCard')}>
        <SliderRow
          id="pomodoro-focus-minutes"
          label={t(settings.language, 'modules.focusDuration')}
          value={settings.pomodoroFocusMinutes}
          min={5}
          max={90}
          step={1}
          unit="m"
          onChange={(val) => onUpdate('pomodoroFocusMinutes', val)}
        />
        <SliderRow
          id="pomodoro-short-break-minutes"
          label={t(settings.language, 'modules.shortBreak')}
          value={settings.pomodoroShortBreakMinutes}
          min={1}
          max={30}
          step={1}
          unit="m"
          onChange={(val) => onUpdate('pomodoroShortBreakMinutes', val)}
        />
        <SliderRow
          id="pomodoro-long-break-minutes"
          label={t(settings.language, 'modules.longBreak')}
          value={settings.pomodoroLongBreakMinutes}
          min={5}
          max={60}
          step={1}
          unit="m"
          onChange={(val) => onUpdate('pomodoroLongBreakMinutes', val)}
        />
        <SliderRow
          id="pomodoro-cycles-before-long"
          label={t(settings.language, 'modules.cyclesBeforeLong')}
          value={settings.pomodoroCyclesBeforeLongBreak}
          min={1}
          max={8}
          step={1}
          onChange={(val) => onUpdate('pomodoroCyclesBeforeLongBreak', val)}
        />
        <ToggleRow
          id="pomodoro-autopause-media"
          label={t(settings.language, 'modules.autoPauseMedia')}
          description={t(settings.language, 'modules.autoPauseMediaDesc')}
          checked={settings.pomodoroAutoPauseMedia}
          onChange={(val) => onUpdate('pomodoroAutoPauseMedia', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'modules.wellnessCard')}>
        <ToggleRow
          id="wellness-water-enabled"
          label={t(settings.language, 'modules.waterNudge')}
          checked={settings.wellnessWaterEnabled}
          onChange={(val) => onUpdate('wellnessWaterEnabled', val)}
        />
        <SliderRow
          id="wellness-water-minutes"
          label={t(settings.language, 'modules.waterInterval')}
          value={settings.wellnessWaterMinutes}
          min={10}
          max={180}
          step={5}
          unit="m"
          disabled={!settings.wellnessWaterEnabled}
          onChange={(val) => onUpdate('wellnessWaterMinutes', val)}
        />

        <ToggleRow
          id="wellness-eye-enabled"
          label={t(settings.language, 'modules.eyeNudge')}
          checked={settings.wellnessEyeBreakEnabled}
          onChange={(val) => onUpdate('wellnessEyeBreakEnabled', val)}
        />
        <SliderRow
          id="wellness-eye-minutes"
          label={t(settings.language, 'modules.eyeInterval')}
          value={settings.wellnessEyeBreakMinutes}
          min={10}
          max={120}
          step={5}
          unit="m"
          disabled={!settings.wellnessEyeBreakEnabled}
          onChange={(val) => onUpdate('wellnessEyeBreakMinutes', val)}
        />

        <ToggleRow
          id="wellness-stretch-enabled"
          label={t(settings.language, 'modules.stretchNudge')}
          checked={settings.wellnessStretchEnabled}
          onChange={(val) => onUpdate('wellnessStretchEnabled', val)}
        />
        <SliderRow
          id="wellness-stretch-minutes"
          label={t(settings.language, 'modules.stretchInterval')}
          value={settings.wellnessStretchMinutes}
          min={15}
          max={180}
          step={5}
          unit="m"
          disabled={!settings.wellnessStretchEnabled}
          onChange={(val) => onUpdate('wellnessStretchMinutes', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'modules.clipboardCard')}>
        <ToggleRow
          id="clipboard-capture-paused"
          label={t(settings.language, 'modules.pauseClipboard')}
          description={t(settings.language, 'modules.pauseClipboardDesc')}
          checked={settings.clipboardCapturePaused}
          onChange={(val) => onUpdate('clipboardCapturePaused', val)}
        />
        <SliderRow
          id="clipboard-max-unpinned"
          label={t(settings.language, 'modules.clipboardCap')}
          description={t(settings.language, 'modules.clipboardCapDesc')}
          value={settings.clipboardMaxUnpinned}
          min={5}
          max={100}
          step={5}
          onChange={(val) => onUpdate('clipboardMaxUnpinned', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'modules.hudCard')}>
        <ToggleRow
          id="system-hud-enabled"
          label={t(settings.language, 'modules.systemHud')}
          description={t(settings.language, 'modules.systemHudDesc')}
          checked={settings.systemHudEnabled}
          onChange={(val) => onUpdate('systemHudEnabled', val)}
        />
        <ToggleRow
          id="privacy-indicator-dot"
          label={t(settings.language, 'modules.privacyDot')}
          description={t(settings.language, 'modules.privacyDotDesc')}
          checked={settings.privacyIndicatorEnabled}
          onChange={(val) => onUpdate('privacyIndicatorEnabled', val)}
        />
      </SettingCard>

      <SettingCard
        title={t(settings.language, 'modules.notificationsCard')}
        description={t(settings.language, 'modules.notifCardDesc')}
      >
        <ToggleRow
          id="notifications-bridge-enabled"
          label={t(settings.language, 'modules.notifBridgeLabel')}
          description={t(settings.language, 'modules.notifBridgeDesc')}
          checked={settings.notificationsBridgeEnabled}
          onChange={(val) => onUpdate('notificationsBridgeEnabled', val)}
        />

        <div className="space-y-2 pt-1">
          <label htmlFor="muted-app-input" className="block text-sm font-medium text-zinc-100">
            {t(settings.language, 'modules.mutedAppsLabel')}
          </label>
          <div className="flex items-center gap-2">
            <input
              id="muted-app-input"
              type="text"
              value={appInput}
              onChange={(e) => setAppInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  handleAddMutedApp();
                }
              }}
              placeholder={t(settings.language, 'modules.mutedAppsPlaceholder')}
              className="flex-1 rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
            />
            <button
              type="button"
              onClick={handleAddMutedApp}
              className="inline-flex items-center gap-1 rounded-xl bg-white/10 px-3 py-1.5 text-xs font-medium text-zinc-100 hover:bg-white/20"
            >
              <Plus className="h-3.5 w-3.5" />
              {t(settings.language, 'modules.muteAppBtn')}
            </button>
          </div>

          {settings.mutedNotificationApps.length > 0 ? (
            <div className="flex flex-wrap gap-1.5 pt-1">
              {settings.mutedNotificationApps.map((app) => (
                <span
                  key={app}
                  className="inline-flex items-center gap-1 rounded-full border border-white/10 bg-zinc-950 px-2.5 py-1 text-xs text-zinc-200"
                >
                  <span>{app}</span>
                  <button
                    type="button"
                    aria-label={`Remove ${app}`}
                    onClick={() => handleRemoveMutedApp(app)}
                    className="rounded-full p-0.5 text-zinc-400 hover:bg-white/10 hover:text-white"
                  >
                    <X className="h-3 w-3" />
                  </button>
                </span>
              ))}
            </div>
          ) : (
            <p className="text-xs text-zinc-500">{t(settings.language, 'modules.noMutedApps')}</p>
          )}
        </div>
      </SettingCard>
    </div>
  );
}
