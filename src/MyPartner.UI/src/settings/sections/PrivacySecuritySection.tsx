import { Lock, ShieldCheck } from 'lucide-react';
import { DEFAULT_SETTINGS, type SettingsSnapshot } from '../../bridge/types';
import { t } from '../../i18n/translations';
import { HotkeyField, SectionHeader, SettingCard, ToggleRow } from '../components/SettingControls';

export interface PrivacySecuritySectionProps {
  settings: SettingsSnapshot;
  onUpdate: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
}

export function PrivacySecuritySection({ settings, onUpdate }: PrivacySecuritySectionProps) {
  return (
    <div className="space-y-4">
      <SectionHeader
        title={t(settings.language, 'privacy.title')}
        description={t(settings.language, 'privacy.description')}
      />

      <SettingCard title={t(settings.language, 'privacy.protectionCard')}>
        <ToggleRow
          id="setting-privacy-mode"
          label={t(settings.language, 'privacy.modeLabel')}
          description={t(settings.language, 'privacy.modeDesc')}
          checked={settings.privacyMode}
          onChange={(val) => onUpdate('privacyMode', val)}
        />

        <HotkeyField
          id="hotkey-privacy-mode"
          label={t(settings.language, 'privacy.modeHotkey')}
          value={settings.hotkeyPrivacyMode}
          defaultValue={DEFAULT_SETTINGS.hotkeyPrivacyMode}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
            settings.hotkeyCalculator,
            settings.hotkeyAiQuickOverlay,
            settings.hotkeySelectTranslate,
            settings.hotkeyScreenSnip,
          ]}
          onChange={(val) => onUpdate('hotkeyPrivacyMode', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'privacy.hygieneCard')}>
        <ToggleRow
          id="setting-clipboard-clear-lock"
          label={t(settings.language, 'privacy.clearOnLockLabel')}
          description={t(settings.language, 'privacy.clearOnLockDesc')}
          checked={settings.clipboardClearOnLock}
          onChange={(val) => onUpdate('clipboardClearOnLock', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'privacy.encryptionCard')}>
        <div className="rounded-xl border border-emerald-500/25 bg-emerald-500/10 p-3.5 space-y-2">
          <div className="flex items-center gap-2 text-sm font-semibold text-emerald-300">
            <ShieldCheck className="h-4 w-4 shrink-0" />
            <span>{t(settings.language, 'privacy.dpapiTitle')}</span>
          </div>
          <p className="text-xs leading-relaxed text-emerald-100/80">
            {t(settings.language, 'privacy.dpapiBody')}
          </p>
        </div>

        <div className="flex items-start gap-2.5 rounded-xl border border-white/10 bg-zinc-950/60 p-3 text-xs text-zinc-400">
          <Lock className="mt-0.5 h-3.5 w-3.5 shrink-0 text-sky-400" />
          <span>{t(settings.language, 'privacy.ramNote')}</span>
        </div>
      </SettingCard>
    </div>
  );
}
