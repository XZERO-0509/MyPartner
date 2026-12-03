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
          label="Privacy Mode"
          description="Mask third-party notification bodies, scratchpad note previews, and clipboard snippets across the Island."
          checked={settings.privacyMode}
          onChange={(val) => onUpdate('privacyMode', val)}
        />

        <HotkeyField
          id="hotkey-privacy-mode"
          label="Privacy Mode Global Hotkey"
          value={settings.hotkeyPrivacyMode}
          defaultValue={DEFAULT_SETTINGS.hotkeyPrivacyMode}
          otherHotkeys={[
            settings.hotkeyToggleExpand,
            settings.hotkeyToggleHide,
            settings.hotkeyToggleFocus,
            settings.hotkeyQuickNote,
          ]}
          onChange={(val) => onUpdate('hotkeyPrivacyMode', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'privacy.hygieneCard')}>
        <ToggleRow
          id="setting-clipboard-clear-lock"
          label="Clear Unpinned Clipboard on Windows Lock"
          description="Automatically purge unpinned clipboard entries and cached image blobs whenever Windows locks."
          checked={settings.clipboardClearOnLock}
          onChange={(val) => onUpdate('clipboardClearOnLock', val)}
        />
      </SettingCard>

      <SettingCard title={t(settings.language, 'privacy.encryptionCard')}>
        <div className="rounded-xl border border-emerald-500/25 bg-emerald-500/10 p-3.5 space-y-2">
          <div className="flex items-center gap-2 text-sm font-semibold text-emerald-300">
            <ShieldCheck className="h-4 w-4 shrink-0" />
            <span>Windows DPAPI (CurrentUser) Encryption Active</span>
          </div>
          <p className="text-xs leading-relaxed text-emerald-100/80">
            Sensitive Scratchpad note contents (<code className="text-emerald-200">scratchpad_notes.content</code>),
            Clipboard text entries (<code className="text-emerald-200">clipboard_history.text_content</code>),
            and saved clipboard image blobs are encrypted transparently at rest with Windows DPAPI scoped to your user account.
          </p>
        </div>

        <div className="flex items-start gap-2.5 rounded-xl border border-white/10 bg-zinc-950/60 p-3 text-xs text-zinc-400">
          <Lock className="mt-0.5 h-3.5 w-3.5 shrink-0 text-sky-400" />
          <span>
            Bridged Windows toast notifications remain strictly in RAM and are never persisted to SQLite or disk logs.
            Strict WebView2 CSP (<code className="text-zinc-300">connect-src &apos;none&apos;</code>) blocks all outbound UI network requests.
            Optional Synced Lyrics lookups query <code className="text-zinc-300">lrclib.net</code> / <code className="text-zinc-300">api.lyrics.ovh</code> via the host, are cached locally, and pause automatically while Privacy Mode is active.
          </span>
        </div>
      </SettingCard>
    </div>
  );
}
