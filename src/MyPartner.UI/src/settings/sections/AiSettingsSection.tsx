import { useState } from 'react';
import {
  ArrowUpRight,
  CloudSun,
  LocateFixed,
  Moon,
  Search,
  Sparkles,
  Sun,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type {
  AiProviderStatusSnapshot,
  AiStudioBackdrop,
  AiStudioTheme,
  AiTranslateTone,
  SettingsSnapshot,
  WeatherLocation,
} from '../../bridge/types';
import { WorldLanguagePicker } from '../../components/ai/WorldLanguagePicker';
import { TRANSLATE_TONES } from '../../i18n/aiLanguages';
import { t } from '../../i18n/translations';
import { wt } from '../../i18n/workspaceTranslations';
import { SectionHeader, SettingCard, SliderRow, ToggleRow } from '../components/SettingControls';

export interface AiSettingsSectionProps {
  settings: SettingsSnapshot;
  aiStatus: AiProviderStatusSnapshot | null;
  onUpdate: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
  onRefreshAiStatus: () => void;
}

export function AiSettingsSection({
  settings,
  onUpdate,
}: AiSettingsSectionProps) {
  const [cityQuery, setCityQuery] = useState('');
  const [cityResults, setCityResults] = useState<WeatherLocation[]>([]);
  const [statusBanner, setStatusBanner] = useState<string | null>(null);

  const handleSearchCity = async (q: string) => {
    setCityQuery(q);
    if (q.trim().length < 2) {
      setCityResults([]);
      return;
    }
    try {
      const res = await hostBridge.send('weather:searchCities', { query: q.trim() });
      if (res.ok && Array.isArray(res.data)) {
        setCityResults(res.data);
      }
    } catch {
      // Ignore transient lookup error cleanly.
    }
  };

  const handleSelectCity = async (loc: WeatherLocation | null) => {
    setCityResults([]);
    setCityQuery('');
    try {
      const res = await hostBridge.send(
        'weather:setLocation',
        loc
          ? {
              mode: 'custom',
              city: loc.city,
              region: loc.region,
              country: loc.country,
              latitude: loc.latitude,
              longitude: loc.longitude,
              timezone: loc.timezone,
            }
          : { mode: 'auto' },
      );
      if (res.ok && res.data) {
        setStatusBanner(
          loc
            ? wt(settings.language, 'ws.settings.locCustomSet', { city: res.data.location.city })
            : wt(settings.language, 'ws.settings.locAutoSet', { city: res.data.location.city }),
        );
      }
    } catch {
      // Ignore standalone error cleanly.
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <SectionHeader
          title={t(settings.language, 'aiSettings.title')}
          description={t(settings.language, 'aiSettings.description')}
        />
        <button
          type="button"
          onClick={() => void hostBridge.send('app:openAiStudio', { initialView: 'weather' }).catch(() => {})}
          className="inline-flex items-center gap-1.5 rounded-xl bg-[#0A84FF] px-3 py-2 text-xs font-medium text-white hover:bg-[#1b8eff] transition-colors"
        >
          <Sparkles className="h-3.5 w-3.5" />
          <span>{t(settings.language, 'aiSettings.openStudioBtn')}</span>
          <ArrowUpRight className="h-3.5 w-3.5" />
        </button>
      </div>

      {statusBanner && (
        <div
          role="status"
          className="rounded-xl border border-emerald-400/35 bg-emerald-500/10 px-3.5 py-2 text-xs text-emerald-200"
        >
          {statusBanner}
        </div>
      )}

      {/* Weather & Location Settings */}
      <SettingCard
        title={wt(settings.language, 'ws.settings.weatherCardTitle')}
        description={wt(settings.language, 'ws.settings.weatherCardDesc')}
      >
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <div className="text-sm font-medium text-zinc-100 flex items-center gap-1.5">
              <CloudSun className="h-4 w-4 text-sky-400" />
              <span>{wt(settings.language, 'ws.settings.tempUnit')}</span>
            </div>
            <div className="text-xs text-zinc-400">
              {wt(settings.language, 'ws.settings.currentLocLabel')}{' '}
              {settings.weatherLocationMode === 'custom' && settings.weatherCustomCity
                ? `${settings.weatherCustomCity} (${wt(settings.language, 'ws.settings.manualTag')})`
                : wt(settings.language, 'ws.settings.autoDetected')}
            </div>
          </div>
          <div className="flex items-center gap-1.5">
            {(['C', 'F'] as const).map((u) => (
              <button
                key={u}
                type="button"
                onClick={() => onUpdate('weatherUnit', u)}
                className={`rounded-xl border px-3 py-1.5 text-xs font-medium ${
                  settings.weatherUnit === u
                    ? 'border-sky-400/50 bg-sky-500/15 text-white'
                    : 'border-white/10 bg-zinc-950 text-zinc-300'
                }`}
              >
                °{u}
              </button>
            ))}
            <button
              type="button"
              onClick={() => void handleSelectCity(null)}
              className="inline-flex items-center gap-1 rounded-xl border border-white/10 bg-white/[0.06] px-3 py-1.5 text-xs text-zinc-200 hover:bg-white/10"
            >
              <LocateFixed className="h-3.5 w-3.5 text-sky-400" />
              <span>{wt(settings.language, 'ws.settings.autoLocationBtn')}</span>
            </button>
          </div>
        </div>

        <ToggleRow
          id="setting-weather-idle-pill"
          label={t(settings.language, 'appearance.idleShowWeather')}
          description={t(settings.language, 'appearance.idleShowWeatherDesc')}
          checked={settings.idleShowWeather}
          onChange={(val) => onUpdate('idleShowWeather', val)}
        />

        <div className="relative pt-2 border-t border-white/10">
          <div className="relative">
            <Search className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 h-3.5 w-3.5 text-zinc-500" />
            <input
              type="text"
              aria-label={wt(settings.language, 'ws.settings.searchCityAria')}
              value={cityQuery}
              onChange={(e) => void handleSearchCity(e.target.value)}
              placeholder={wt(settings.language, 'ws.settings.searchCityPlaceholder')}
              className="w-full rounded-xl border border-white/10 bg-zinc-950 pl-8 pr-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
            />
          </div>
          {cityResults.length > 0 && (
            <div className="mt-1.5 max-h-40 overflow-y-auto rounded-xl border border-white/10 bg-zinc-950 p-1 space-y-0.5">
              {cityResults.map((city, idx) => (
                <button
                  key={`${city.city}-${idx}`}
                  type="button"
                  onClick={() => void handleSelectCity(city)}
                  className="w-full rounded-lg px-2.5 py-1.5 text-left text-xs text-zinc-200 hover:bg-white/10 flex items-center justify-between"
                >
                  <span>
                    {city.city}
                    {city.region ? `, ${city.region}` : ''}
                  </span>
                  <span className="text-[10.5px] text-zinc-400">{city.country}</span>
                </button>
              ))}
            </div>
          )}
        </div>
      </SettingCard>

      {/* Instant Keyless Translator & Glass Appearance */}
      <SettingCard title={wt(settings.language, 'ws.settings.translatorGlassTitle')}>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <div className="text-sm font-medium text-zinc-100">
              {wt(settings.language, 'ws.settings.defaultLangTone')}
            </div>
            <div className="text-xs text-zinc-400">
              {wt(settings.language, 'ws.settings.defaultLangToneDesc', { hotkey: settings.hotkeySelectTranslate })}
            </div>
          </div>
          <div className="flex items-center gap-2">
            <WorldLanguagePicker
              value={settings.aiDefaultTargetLanguage}
              onChange={(lang) => onUpdate('aiDefaultTargetLanguage', lang)}
              ariaLabel="Default target language"
            />
            <select
              aria-label="Default translation tone"
              value={settings.aiDefaultTone}
              onChange={(e) => onUpdate('aiDefaultTone', e.target.value as AiTranslateTone)}
              className="rounded-xl border border-white/15 bg-zinc-950 px-2.5 py-1.5 text-xs text-zinc-100 focus:outline-none"
            >
              {TRANSLATE_TONES.map((tOpt) => (
                <option key={tOpt.id} value={tOpt.id}>
                  {tOpt.label}
                </option>
              ))}
            </select>
          </div>
        </div>

        <div className="flex items-center justify-between pt-2 border-t border-white/10">
          <div>
            <div className="text-sm font-medium text-zinc-100">
              {wt(settings.language, 'ws.settings.surfaceTheme')}
            </div>
            <div className="text-xs text-zinc-400">
              {wt(settings.language, 'ws.settings.surfaceThemeDesc')}
            </div>
          </div>
          <div className="flex gap-1.5">
            {(
              [
                { id: 'light', label: wt(settings.language, 'ws.theme.light'), Icon: Sun },
                { id: 'dark', label: wt(settings.language, 'ws.theme.dark'), Icon: Moon },
              ] as const
            ).map(({ id, label, Icon }) => (
              <button
                key={id}
                type="button"
                onClick={() => onUpdate('aiStudioTheme', id as AiStudioTheme)}
                className={`inline-flex items-center gap-1.5 rounded-xl border px-3 py-1.5 text-xs font-medium ${
                  settings.aiStudioTheme === id
                    ? 'border-sky-400/50 bg-sky-500/15 text-white'
                    : 'border-white/10 bg-zinc-950 text-zinc-300'
                }`}
              >
                <Icon className="h-3.5 w-3.5" />
                <span>{label}</span>
              </button>
            ))}
          </div>
        </div>

        <div className="flex items-center justify-between pt-2 border-t border-white/10">
          <div>
            <div className="text-sm font-medium text-zinc-100">
              {wt(settings.language, 'ws.settings.glassTexture')}
            </div>
            <div className="text-xs text-zinc-400">
              {wt(settings.language, 'ws.settings.glassTextureDesc')}
            </div>
          </div>
          <div className="flex gap-1.5">
            {(['clear', 'bubble', 'acrylic', 'mica'] as const).map((mat) => (
              <button
                key={mat}
                type="button"
                onClick={() => onUpdate('aiStudioBackdrop', mat as AiStudioBackdrop)}
                className={`rounded-xl border px-3 py-1.5 text-xs font-medium capitalize ${
                  settings.aiStudioBackdrop === mat
                    ? 'border-sky-400/50 bg-sky-500/15 text-white'
                    : 'border-white/10 bg-zinc-950 text-zinc-300'
                }`}
              >
                {wt(settings.language, `ws.glass.${mat}`)}
              </button>
            ))}
          </div>
        </div>

        <SliderRow
          id="ai-studio-opacity"
          label={wt(settings.language, 'ws.settings.windowOpacity')}
          value={settings.aiStudioOpacityPercent}
          min={0}
          max={100}
          step={2}
          unit="%"
          onChange={(val) => onUpdate('aiStudioOpacityPercent', val)}
        />

        <SliderRow
          id="ai-studio-text-opacity"
          label={wt(settings.language, 'ws.settings.textOpacity')}
          value={settings.aiStudioTextOpacityPercent}
          min={15}
          max={100}
          step={5}
          unit="%"
          onChange={(val) => onUpdate('aiStudioTextOpacityPercent', val)}
        />

        <ToggleRow
          id="ai-studio-stealth"
          label={wt(settings.language, 'ws.settings.startStealth')}
          description={wt(settings.language, 'ws.settings.startStealthDesc')}
          checked={settings.aiStudioStealthMode}
          onChange={(val) => onUpdate('aiStudioStealthMode', val)}
        />
      </SettingCard>
    </div>
  );
}
