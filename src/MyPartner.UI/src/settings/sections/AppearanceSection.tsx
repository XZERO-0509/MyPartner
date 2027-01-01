import { useState } from 'react';
import type {
  AnimationFeel,
  AppLanguage,
  DesktopWidgetTheme,
  IdleDisplayMode,
  IslandStyle,
  LyricsStageAnimation,
  LyricsStageLayout,
  RgbHaloMode,
  SettingsSnapshot,
} from '../../bridge/types';
import { APP_LANGUAGES, t } from '../../i18n/translations';
import { buildUnifiedNotchPaths } from '../../components/IslandShell';
import { WeatherConditionIcon } from '../../studio/WeatherWorkspaceView';
import { DESKTOP_LOOK_PRESETS } from '../looksPresets';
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
  const [previewHovered, setPreviewHovered] = useState(false);
  const lang = settings.language;
  const isNotch = settings.style === 'notch';
  const rimAlpha = Math.max(0, Math.min(1, settings.rimIntensity / 100));
  const scaleFactor = (settings.scalePercent / 100).toFixed(2);
  const previewActiveOpacity = Math.max(0.2, Math.min(1, settings.activeOpacityPercent / 100));
  const previewIdleOpacity = settings.idleFadeEnabled
    ? Math.max(0.05, Math.min(1, settings.idleOpacityPercent / 100))
    : previewActiveOpacity;
  const previewW = Math.round(
    (isNotch ? (settings.idleShowWeather ? 196 : 176) : settings.idleShowWeather ? 154 : 130) *
      (settings.scalePercent / 100),
  );
  const previewH = Math.round((isNotch ? 34 : 28) * (settings.scalePercent / 100));
  const previewNotchPaths = isNotch ? buildUnifiedNotchPaths(previewW, previewH, 12, 14) : null;

  return (
    <div className="space-y-4">
      <SectionHeader
        title={t(lang, 'appearance.title')}
        description={t(lang, 'appearance.description')}
      />

      {/* 1-Click Looks Presets */}
      <SettingCard title={t(lang, 'looks.cardTitle')}>
        <p className="text-xs text-zinc-400">{t(lang, 'looks.cardDesc')}</p>
        <div className="grid grid-cols-2 sm:grid-cols-5 gap-2">
          {DESKTOP_LOOK_PRESETS.map((preset) => {
            const isSelected = settings.desktopWidgetTheme === preset.id;
            return (
              <button
                key={preset.id}
                type="button"
                data-testid={`look-preset-${preset.id}`}
                aria-pressed={isSelected}
                onClick={() => {
                  (Object.entries(preset.patch) as Array<[keyof SettingsSnapshot, SettingsSnapshot[keyof SettingsSnapshot]]>).forEach(
                    ([k, v]) => onUpdate(k, v),
                  );
                }}
                className={`group rounded-xl border p-2 text-left transition-all ${
                  isSelected
                    ? 'border-sky-400 bg-sky-500/15 ring-1 ring-sky-400/40'
                    : 'border-white/10 bg-white/[0.03] hover:bg-white/[0.08]'
                }`}
              >
                <div
                  className="h-9 w-full rounded-lg border border-white/10 mb-1.5"
                  style={{ background: preset.swatchGradient }}
                />
                <div className="text-[11px] font-semibold text-zinc-100 truncate">
                  {t(lang, preset.nameKey)}
                </div>
                <div className="text-[9.5px] text-zinc-400 leading-tight line-clamp-2 mt-0.5">
                  {t(lang, preset.descKey)}
                </div>
              </button>
            );
          })}
        </div>
      </SettingCard>

      {/* Live miniature form-factor preview */}
      <div
        onMouseEnter={() => setPreviewHovered(true)}
        onMouseLeave={() => setPreviewHovered(false)}
        className="relative flex h-28 items-start justify-center overflow-hidden rounded-2xl border border-white/10 bg-gradient-to-b from-slate-900 via-zinc-950 to-black shadow-inner"
      >
        <div
          aria-hidden="true"
          className="pointer-events-none absolute inset-x-0 top-0 h-20 bg-[radial-gradient(ellipse_60%_50%_at_50%_0%,rgba(56,189,248,0.18),transparent)]"
        />
        {settings.rgbHaloMode !== 'off' && (
          <div
            aria-hidden="true"
            className="pointer-events-none absolute top-0 h-16 w-64 rounded-full opacity-75 blur-xl"
            style={{
              marginTop: isNotch ? '-10px' : `${Math.min(18, settings.topMarginPx - 4)}px`,
              background:
                'linear-gradient(90deg, rgba(66,133,244,0.58), rgba(56,189,248,0.55), rgba(139,92,246,0.58), rgba(236,72,153,0.48))',
            }}
          />
        )}
        <div
          className="relative z-10 flex items-center justify-center gap-2 bg-black text-[11px] font-medium text-zinc-200 transition-all duration-200 overflow-hidden"
          style={{
            marginTop: isNotch ? 0 : `${Math.min(20, settings.topMarginPx)}px`,
            width: `${previewW}px`,
            height: `${previewH}px`,
            paddingLeft: isNotch ? '16px' : '12px',
            paddingRight: isNotch ? '16px' : '12px',
            borderRadius: isNotch ? undefined : '9999px',
            clipPath: isNotch && previewNotchPaths ? `path('${previewNotchPaths.clipPath}')` : undefined,
            borderWidth: isNotch ? 0 : '1px',
            borderStyle: isNotch ? 'none' : 'solid',
            borderColor: !isNotch
              ? rimAlpha > 0
                ? `rgba(255, 255, 255, ${rimAlpha})`
                : 'transparent'
              : undefined,
            opacity: previewHovered ? previewActiveOpacity : previewIdleOpacity,
            boxShadow: !isNotch
              ? `${
                  settings.ambientGlow
                    ? '0 8px 24px rgba(56, 189, 248, 0.24)'
                    : '0 6px 18px rgba(0, 0, 0, 0.65)'
                }${
                  rimAlpha > 0
                    ? `, inset 0 1px 0 rgba(255, 255, 255, ${Math.min(0.65, rimAlpha * 1.45).toFixed(3)})`
                    : ''
                }`
              : 'none',
          }}
        >
          {!isNotch && settings.rgbHaloMode !== 'off' && (
            <span
              aria-hidden="true"
              className="pointer-events-none absolute inset-0 rounded-full"
              style={{
                padding: '1px',
                background:
                  'linear-gradient(90deg, rgba(66,133,244,0.65), rgba(56,189,248,0.65), rgba(139,92,246,0.65), rgba(236,72,153,0.55))',
                WebkitMask: 'linear-gradient(#ffffff 0 0) content-box, linear-gradient(#ffffff 0 0)',
                WebkitMaskComposite: 'xor',
                maskComposite: 'exclude',
                opacity: 0.55,
              }}
            />
          )}
          {isNotch && previewNotchPaths && (
            <svg
              viewBox={`0 0 ${previewW} ${previewH}`}
              preserveAspectRatio="none"
              aria-hidden="true"
              className="pointer-events-none absolute inset-0 h-full w-full"
            >
              <defs>
                <linearGradient id="settings-preview-rgb" x1="0%" y1="0%" x2="100%" y2="0%">
                  <stop offset="0%" stopColor="#4285f4" />
                  <stop offset="38%" stopColor="#38bdf8" />
                  <stop offset="72%" stopColor="#8b5cf6" />
                  <stop offset="100%" stopColor="#ec4899" />
                </linearGradient>
              </defs>
              <path
                d={previewNotchPaths.strokePath}
                fill="none"
                stroke={rimAlpha > 0 ? `rgba(255, 255, 255, ${rimAlpha})` : 'none'}
                strokeWidth={rimAlpha > 0.24 ? '1.35' : '1'}
              />
              {settings.rgbHaloMode !== 'off' && (
                <path
                  d={previewNotchPaths.strokePath}
                  fill="none"
                  stroke="url(#settings-preview-rgb)"
                  strokeWidth="1.2"
                  opacity={0.7}
                />
              )}
            </svg>
          )}
          {settings.idleDisplay === 'minimal' && !settings.idleShowWeather && (
            isNotch ? (
              <span className="h-2.5 w-2.5 rounded-full bg-[#090d16] ring-1 ring-white/10" />
            ) : (
              <span className="text-[10px] text-zinc-500">Idle</span>
            )
          )}
          {settings.idleDisplay === 'clock' && (
            <span className="tabular-nums text-[11px]">09:41</span>
          )}
          {settings.idleDisplay === 'clockPulse' && (
            <span className="inline-flex items-center gap-1.5 tabular-nums text-[11px]">
              <span>09:41</span>
              <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
              <span className="text-[10px] text-zinc-400">18%</span>
            </span>
          )}
          {settings.idleShowWeather && (
            <span className="inline-flex items-center gap-1 tabular-nums text-[11px] text-sky-200">
              <WeatherConditionIcon kind="partlyCloudy" isDay className="h-3.5 w-3.5" />
              <span>{settings.weatherUnit === 'F' ? '81°F' : '27°C'}</span>
            </span>
          )}
        </div>
      </div>

      <SettingCard title={t(lang, 'appearance.languageCard')}>
        <div className="flex items-center justify-between gap-4">
          <div>
            <label htmlFor="setting-language" className="block text-sm font-medium text-zinc-100">
              {t(lang, 'appearance.languageLabel')}
            </label>
            <p className="text-xs text-zinc-400">
              {t(lang, 'appearance.languageDesc')}
            </p>
          </div>
          <select
            id="setting-language"
            aria-label="Language"
            value={settings.language}
            onChange={(e) => onUpdate('language', e.target.value as AppLanguage)}
            className="rounded-xl border border-white/10 bg-zinc-950 px-3 py-2 text-xs font-medium text-zinc-100 focus:border-sky-400 focus:outline-none"
          >
            {APP_LANGUAGES.map((opt) => (
              <option key={opt.code} value={opt.code}>
                {opt.nativeName}
              </option>
            ))}
          </select>
        </div>
      </SettingCard>

      <SettingCard title={t(lang, 'appearance.geometryCard')}>
        <SegmentedGroup<IslandStyle>
          label={t(lang, 'appearance.islandStyle')}
          value={settings.style}
          options={[
            { value: 'pill', label: t(lang, 'appearance.stylePill'), hint: t(lang, 'appearance.stylePillHint') },
            { value: 'notch', label: t(lang, 'appearance.styleNotch'), hint: t(lang, 'appearance.styleNotchHint') },
          ]}
          onChange={(val) => onUpdate('style', val)}
        />

        <SliderRow
          id="setting-scale-percent"
          label={t(lang, 'appearance.scale')}
          description={t(lang, 'appearance.scaleDesc')}
          value={settings.scalePercent}
          min={85}
          max={130}
          step={1}
          valueDisplay={`${settings.scalePercent}% (${scaleFactor}×)`}
          onChange={(val) => onUpdate('scalePercent', val)}
        />

        <SliderRow
          id="setting-top-margin"
          label={t(lang, 'appearance.topMargin')}
          description={
            isNotch
              ? t(lang, 'appearance.topMarginDescNotch')
              : t(lang, 'appearance.topMarginDescPill')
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

      <SettingCard title={t(lang, 'appearance.surfaceCard')}>
        <SliderRow
          id="setting-rim-intensity"
          label={t(lang, 'appearance.rimIntensity')}
          description={t(lang, 'appearance.rimIntensityDesc')}
          value={settings.rimIntensity}
          min={0}
          max={40}
          step={1}
          unit="%"
          onChange={(val) => onUpdate('rimIntensity', val)}
        />

        <ToggleRow
          id="setting-ambient-glow"
          label={t(lang, 'appearance.ambientGlow')}
          description={t(lang, 'appearance.ambientGlowDesc')}
          checked={settings.ambientGlow}
          onChange={(val) => onUpdate('ambientGlow', val)}
        />

        <ToggleRow
          id="setting-music-beat-aura"
          label={t(lang, 'appearance.musicBeatAura')}
          description={t(lang, 'appearance.musicBeatAuraDesc')}
          checked={settings.musicBeatAuraEnabled}
          onChange={(val) => onUpdate('musicBeatAuraEnabled', val)}
        />

        <SegmentedGroup<RgbHaloMode>
          label={t(lang, 'appearance.rgbHaloMode')}
          value={settings.rgbHaloMode}
          options={[
            { value: 'off', label: t(lang, 'appearance.rgbOff'), hint: t(lang, 'appearance.rgbOffHint') },
            { value: 'idleAndMusic', label: t(lang, 'appearance.rgbIdleMusic'), hint: t(lang, 'appearance.rgbIdleMusicHint') },
            { value: 'musicOnly', label: t(lang, 'appearance.rgbMusicOnly'), hint: t(lang, 'appearance.rgbMusicOnlyHint') },
            { value: 'always', label: t(lang, 'appearance.rgbAlways'), hint: t(lang, 'appearance.rgbAlwaysHint') },
          ]}
          onChange={(val) => onUpdate('rgbHaloMode', val)}
        />

        <SliderRow
          id="setting-active-opacity"
          label={t(lang, 'appearance.activeOpacity')}
          description={t(lang, 'appearance.activeOpacityDesc')}
          value={settings.activeOpacityPercent}
          min={20}
          max={100}
          step={1}
          unit="%"
          onChange={(val) => onUpdate('activeOpacityPercent', val)}
        />

        <ToggleRow
          id="setting-idle-fade-enabled"
          label={t(lang, 'appearance.idleFade')}
          description={t(lang, 'appearance.idleFadeDesc')}
          checked={settings.idleFadeEnabled}
          onChange={(val) => onUpdate('idleFadeEnabled', val)}
        />

        <SliderRow
          id="setting-idle-opacity"
          label={t(lang, 'appearance.idleOpacity')}
          description={t(lang, 'appearance.idleOpacityDesc')}
          value={settings.idleOpacityPercent}
          min={5}
          max={100}
          step={1}
          unit="%"
          disabled={!settings.idleFadeEnabled}
          onChange={(val) => onUpdate('idleOpacityPercent', val)}
        />

        <SegmentedGroup<IdleDisplayMode>
          label={t(lang, 'appearance.idleDisplay')}
          value={settings.idleDisplay}
          options={[
            { value: 'minimal', label: t(lang, 'appearance.idleMinimal'), hint: t(lang, 'appearance.idleMinimalHint') },
            { value: 'clock', label: t(lang, 'appearance.idleClock'), hint: t(lang, 'appearance.idleClockHint') },
            { value: 'clockPulse', label: t(lang, 'appearance.idleClockPulse'), hint: t(lang, 'appearance.idleClockPulseHint') },
          ]}
          onChange={(val) => onUpdate('idleDisplay', val)}
        />

        <ToggleRow
          id="setting-idle-show-weather"
          label={t(lang, 'appearance.idleShowWeather')}
          description={t(lang, 'appearance.idleShowWeatherDesc')}
          checked={settings.idleShowWeather}
          onChange={(val) => onUpdate('idleShowWeather', val)}
        />
      </SettingCard>

      <SettingCard title={t(lang, 'appearance.motionCard')}>
        <SegmentedGroup<AnimationFeel>
          label={t(lang, 'appearance.animationFeel')}
          value={settings.animationFeel}
          options={[
            { value: 'snappy', label: t(lang, 'appearance.feelSnappy'), hint: t(lang, 'appearance.feelSnappyHint') },
            { value: 'balanced', label: t(lang, 'appearance.feelBalanced'), hint: t(lang, 'appearance.feelBalancedHint') },
            { value: 'soft', label: t(lang, 'appearance.feelSoft'), hint: t(lang, 'appearance.feelSoftHint') },
          ]}
          onChange={(val) => onUpdate('animationFeel', val)}
        />
      </SettingCard>

      {/* Native WPF Desktop Widgets */}
      <SettingCard title={t(lang, 'widgets.cardTitle')}>
        <p className="text-xs text-zinc-400">{t(lang, 'widgets.cardDesc')}</p>

        <ToggleRow
          id="setting-desktop-widgets-enabled"
          label={t(lang, 'widgets.enable')}
          description={t(lang, 'widgets.enableDesc')}
          checked={settings.desktopWidgetsEnabled}
          onChange={(val) => onUpdate('desktopWidgetsEnabled', val)}
        />

        <ToggleRow
          id="setting-desktop-widgets-locked"
          label={t(lang, 'widgets.lock')}
          description={t(lang, 'widgets.lockDesc')}
          checked={settings.desktopWidgetsLocked}
          disabled={!settings.desktopWidgetsEnabled}
          onChange={(val) => onUpdate('desktopWidgetsLocked', val)}
        />

        <ToggleRow
          id="setting-desktop-widget-clock"
          label={t(lang, 'widgets.clockToggle')}
          description={t(lang, 'widgets.clockToggleDesc')}
          checked={settings.desktopWidgetClockEnabled}
          disabled={!settings.desktopWidgetsEnabled}
          onChange={(val) => onUpdate('desktopWidgetClockEnabled', val)}
        />

        <ToggleRow
          id="setting-desktop-widget-music"
          label={t(lang, 'widgets.musicToggle')}
          description={t(lang, 'widgets.musicToggleDesc')}
          checked={settings.desktopWidgetMusicEnabled}
          disabled={!settings.desktopWidgetsEnabled}
          onChange={(val) => onUpdate('desktopWidgetMusicEnabled', val)}
        />

        <ToggleRow
          id="setting-desktop-widget-stats"
          label={t(lang, 'widgets.statsToggle')}
          description={t(lang, 'widgets.statsToggleDesc')}
          checked={settings.desktopWidgetStatsEnabled}
          disabled={!settings.desktopWidgetsEnabled}
          onChange={(val) => onUpdate('desktopWidgetStatsEnabled', val)}
        />

        <div className="flex items-center justify-between gap-4">
          <label htmlFor="setting-desktop-widget-theme" className="text-sm font-medium text-zinc-100">
            {t(lang, 'widgets.theme')}
          </label>
          <select
            id="setting-desktop-widget-theme"
            value={settings.desktopWidgetTheme}
            disabled={!settings.desktopWidgetsEnabled}
            onChange={(e) => onUpdate('desktopWidgetTheme', e.target.value as DesktopWidgetTheme)}
            className="rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs font-medium text-zinc-100 disabled:opacity-50"
          >
            {DESKTOP_LOOK_PRESETS.map((p) => (
              <option key={p.id} value={p.id}>
                {t(lang, p.nameKey)}
              </option>
            ))}
          </select>
        </div>

        <SliderRow
          id="setting-desktop-widgets-opacity"
          label={t(lang, 'widgets.opacity')}
          description={t(lang, 'widgets.opacityDesc')}
          value={settings.desktopWidgetsOpacityPercent}
          min={30}
          max={100}
          step={1}
          unit="%"
          disabled={!settings.desktopWidgetsEnabled}
          onChange={(val) => onUpdate('desktopWidgetsOpacityPercent', val)}
        />

        <div className="flex justify-end">
          <button
            type="button"
            disabled={!settings.desktopWidgetsEnabled}
            onClick={() => onUpdate('desktopWidgetsLayoutJson', '')}
            className="rounded-xl border border-white/10 bg-white/5 hover:bg-white/10 px-3 py-1.5 text-xs font-medium text-zinc-200 disabled:opacity-40 transition-colors"
          >
            {t(lang, 'widgets.resetLayout')}
          </button>
        </div>
      </SettingCard>

      {/* Full-Screen Lyrics Stage */}
      <SettingCard title={t(lang, 'lyricsStage.cardTitle')}>
        <p className="text-xs text-zinc-400">{t(lang, 'lyricsStage.cardDesc')}</p>

        <SegmentedGroup<LyricsStageLayout>
          label={t(lang, 'lyricsStage.layoutLabel')}
          value={settings.lyricsStageLayout}
          options={[
            {
              value: 'kineticPoster',
              label: t(lang, 'lyricsStage.layoutKineticPoster'),
              hint: t(lang, 'lyricsStage.layoutKineticPosterHint'),
            },
            {
              value: 'appleSing',
              label: t(lang, 'lyricsStage.layoutAppleSing'),
              hint: t(lang, 'lyricsStage.layoutAppleSingHint'),
            },
            {
              value: 'minimalStudio',
              label: t(lang, 'lyricsStage.layoutMinimalStudio'),
              hint: t(lang, 'lyricsStage.layoutMinimalStudioHint'),
            },
            {
              value: 'vinylAmbient',
              label: t(lang, 'lyricsStage.layoutVinylAmbient'),
              hint: t(lang, 'lyricsStage.layoutVinylAmbientHint'),
            },
          ]}
          onChange={(val) => onUpdate('lyricsStageLayout', val)}
        />

        <SegmentedGroup<LyricsStageAnimation>
          label={t(lang, 'lyricsStage.animationLabel')}
          value={settings.lyricsStageAnimation}
          options={[
            {
              value: 'kineticPop',
              label: t(lang, 'lyricsStage.animKineticPop'),
              hint: t(lang, 'lyricsStage.animKineticPopHint'),
            },
            {
              value: 'wordGlow',
              label: t(lang, 'lyricsStage.animWordGlow'),
              hint: t(lang, 'lyricsStage.animWordGlowHint'),
            },
            {
              value: 'typewriter',
              label: t(lang, 'lyricsStage.animTypewriter'),
              hint: t(lang, 'lyricsStage.animTypewriterHint'),
            },
            {
              value: 'cinematicFade',
              label: t(lang, 'lyricsStage.animCinematicFade'),
              hint: t(lang, 'lyricsStage.animCinematicFadeHint'),
            },
          ]}
          onChange={(val) => onUpdate('lyricsStageAnimation', val)}
        />

        <ToggleRow
          id="setting-lyrics-stage-visualizer"
          label={t(lang, 'lyricsStage.visualizer')}
          description={t(lang, 'lyricsStage.visualizerDesc')}
          checked={settings.lyricsStageVisualizerEnabled}
          onChange={(val) => onUpdate('lyricsStageVisualizerEnabled', val)}
        />

        <ToggleRow
          id="setting-lyrics-stage-uppercase"
          label={t(lang, 'lyricsStage.uppercase')}
          description={t(lang, 'lyricsStage.uppercaseDesc')}
          checked={settings.lyricsStageUppercase}
          onChange={(val) => onUpdate('lyricsStageUppercase', val)}
        />

        <SliderRow
          id="setting-lyrics-stage-font-scale"
          label={t(lang, 'lyricsStage.fontScale')}
          description={t(lang, 'lyricsStage.fontScaleDesc')}
          value={settings.lyricsStageFontScalePercent}
          min={80}
          max={130}
          step={5}
          unit="%"
          onChange={(val) => onUpdate('lyricsStageFontScalePercent', val)}
        />
      </SettingCard>
    </div>
  );
}
