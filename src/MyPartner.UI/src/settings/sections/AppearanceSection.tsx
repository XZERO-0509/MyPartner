import type {
  AnimationFeel,
  IdleDisplayMode,
  IslandStyle,
  SettingsSnapshot,
} from '../../bridge/types';
import {
  SectionHeader,
  SegmentedGroup,
  SettingCard,
  SliderRow,
  ToggleRow,
} from '../components/SettingControls';

export interface SettingsSectionProps {
  settings: SettingsSnapshot;
  onUpdate: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
}

export function AppearanceSection({ settings, onUpdate }: SettingsSectionProps) {
  const isNotch = settings.style === 'notch';
  const rimAlpha = Math.max(0, Math.min(1, settings.rimIntensity / 100));
  const scaleFactor = (settings.scalePercent / 100).toFixed(2);

  return (
    <div className="space-y-4">
      <SectionHeader
        title="Appearance"
        description="Customize the Dynamic Island form factor, scale, rim contrast, idle display, and spring physics."
      />

      {/* Live miniature form-factor preview */}
      <div className="relative flex h-24 items-start justify-center overflow-hidden rounded-2xl border border-white/10 bg-gradient-to-b from-zinc-900 to-zinc-950">
        <div
          className="flex items-center justify-center bg-black text-[11px] font-medium text-zinc-200 transition-all duration-200"
          style={{
            marginTop: isNotch ? 0 : `${Math.min(20, settings.topMarginPx)}px`,
            width: `${Math.round(132 * (settings.scalePercent / 100))}px`,
            height: `${Math.round(30 * (settings.scalePercent / 100))}px`,
            borderRadius: isNotch ? '0 0 14px 14px' : '9999px',
            borderWidth: '1px',
            borderStyle: 'solid',
            borderColor: `rgba(255, 255, 255, ${rimAlpha})`,
            borderTopWidth: isNotch ? 0 : '1px',
            boxShadow: settings.ambientGlow
              ? '0 8px 24px rgba(56, 189, 248, 0.22)'
              : '0 6px 18px rgba(0, 0, 0, 0.65)',
          }}
        >
          {settings.idleDisplay === 'minimal' && (
            <span className="text-[10px] text-zinc-500">Idle</span>
          )}
          {settings.idleDisplay === 'clock' && (
            <span className="tabular-nums text-[11px]">09:41</span>
          )}
          {settings.idleDisplay === 'clockPulse' && (
            <span className="inline-flex items-center gap-1.5 tabular-nums text-[11px]">
              <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
              09:41
            </span>
          )}
        </div>
      </div>

      <SettingCard title="Form Factor & Geometry">
        <SegmentedGroup<IslandStyle>
          label="Island Style"
          value={settings.style}
          options={[
            { value: 'pill', label: 'Floating Pill', hint: 'Rounded capsule with top margin' },
            { value: 'notch', label: 'Notch-style', hint: 'Flush top edge with concave ears' },
          ]}
          onChange={(val) => onUpdate('style', val)}
        />

        <SliderRow
          id="setting-scale-percent"
          label="Island Scale"
          description="Scale pill and expanded card dimensions (85%–130%)."
          value={settings.scalePercent}
          min={85}
          max={130}
          step={1}
          valueDisplay={`${settings.scalePercent}% (${scaleFactor}×)`}
          onChange={(val) => onUpdate('scalePercent', val)}
        />

        <SliderRow
          id="setting-top-margin"
          label="Vertical Top Margin"
          description={
            isNotch
              ? 'Notch-style sits flush against the top edge (0px).'
              : 'Distance below the top edge of the monitor for Floating Pill.'
          }
          value={settings.topMarginPx}
          min={0}
          max={40}
          step={1}
          unit="px"
          disabled={isNotch}
          onChange={(val) => onUpdate('topMarginPx', val)}
        />
      </SettingCard>

      <SettingCard title="Surface & Idle Display">
        <SliderRow
          id="setting-rim-intensity"
          label="Rim Border Intensity"
          description="Crisp 1px edge luminance against light or dark wallpapers."
          value={settings.rimIntensity}
          min={0}
          max={40}
          step={1}
          unit="%"
          onChange={(val) => onUpdate('rimIntensity', val)}
        />

        <ToggleRow
          id="setting-ambient-glow"
          label="Album-Art Ambient Glow"
          description="Tint the Island drop shadow using dominant album-art colors during playback."
          checked={settings.ambientGlow}
          onChange={(val) => onUpdate('ambientGlow', val)}
        />

        <SegmentedGroup<IdleDisplayMode>
          label="Idle State Content"
          value={settings.idleDisplay}
          options={[
            { value: 'minimal', label: 'Minimal Black', hint: 'Pure black pill' },
            { value: 'clock', label: 'Clock', hint: 'Subtle live time' },
            { value: 'clockPulse', label: 'Clock + Pulse', hint: 'Time & status dot' },
          ]}
          onChange={(val) => onUpdate('idleDisplay', val)}
        />
      </SettingCard>

      <SettingCard title="Motion Physics">
        <SegmentedGroup<AnimationFeel>
          label="Animation Feel"
          value={settings.animationFeel}
          options={[
            { value: 'snappy', label: 'Snappy', hint: 'Fast & crisp spring' },
            { value: 'balanced', label: 'Balanced', hint: 'Apple-like liquid curve' },
            { value: 'soft', label: 'Soft', hint: 'Gentle, heavier settle' },
          ]}
          onChange={(val) => onUpdate('animationFeel', val)}
        />
      </SettingCard>
    </div>
  );
}
