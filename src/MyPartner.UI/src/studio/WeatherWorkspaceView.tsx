import { useState } from 'react';
import {
  Cloud,
  CloudDrizzle,
  CloudFog,
  CloudLightning,
  CloudRain,
  CloudSnow,
  CloudSun,
  Droplets,
  Eye,
  Gauge,
  LocateFixed,
  Moon,
  RefreshCw,
  Search,
  Sun,
  Sunrise,
  Sunset,
  Wind,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiStudioTheme,
  AppLanguage,
  WeatherConditionKind,
  WeatherLocation,
  WeatherSnapshot,
} from '../bridge/types';
import { getLocaleForLanguage } from '../i18n/translations';
import { formatWindDirection, translateWeatherCondition, wt } from '../i18n/workspaceTranslations';
import { WeatherAnimationCanvas } from './WeatherAnimationCanvas';

export interface WeatherWorkspaceViewProps {
  language?: AppLanguage;
  surfaceTheme: AiStudioTheme;
  weather: WeatherSnapshot | null;
  weatherUnit: 'C' | 'F';
  onWeatherChange: (next: WeatherSnapshot) => void;
  onChangeUnit: (unit: 'C' | 'F') => void;
}

function formatTemp(tempC: number, unit: 'C' | 'F'): string {
  const val = unit === 'F' ? tempC * 1.8 + 32 : tempC;
  return `${Math.round(val)}°`;
}

function formatHourLabel(timeIso: string): string {
  if (!timeIso) {
    return '--';
  }
  const idx = timeIso.indexOf('T');
  if (idx >= 0 && timeIso.length >= idx + 6) {
    return timeIso.slice(idx + 1, idx + 6);
  }
  return timeIso;
}

function formatDayLabel(dateIso: string, idx: number, language: AppLanguage): string {
  if (idx === 0) {
    return wt(language, 'ws.weather.today');
  }
  const parsed = new Date(`${dateIso}T00:00:00`);
  if (Number.isNaN(parsed.getTime())) {
    return dateIso;
  }
  return parsed.toLocaleDateString(getLocaleForLanguage(language), {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
  });
}

function describeAqi(aqi: number | null | undefined, language: AppLanguage): { label: string; colorClass: string } {
  if (aqi === null || aqi === undefined) {
    return { label: wt(language, 'ws.weather.unavailable'), colorClass: 'text-zinc-400' };
  }
  if (aqi <= 50) {
    return { label: wt(language, 'ws.weather.aqiGood'), colorClass: 'text-emerald-400' };
  }
  if (aqi <= 100) {
    return { label: wt(language, 'ws.weather.aqiModerate'), colorClass: 'text-amber-400' };
  }
  if (aqi <= 150) {
    return { label: wt(language, 'ws.weather.aqiSensitive'), colorClass: 'text-orange-400' };
  }
  return { label: wt(language, 'ws.weather.aqiUnhealthy'), colorClass: 'text-rose-400' };
}

export function WeatherConditionIcon({
  kind,
  isDay = true,
  className = 'h-5 w-5',
}: {
  kind: WeatherConditionKind | string;
  isDay?: boolean;
  className?: string;
}) {
  switch (kind) {
    case 'clear':
      return isDay ? (
        <Sun className={`${className} text-amber-400`} />
      ) : (
        <Moon className={`${className} text-indigo-300`} />
      );
    case 'partlyCloudy':
      return <CloudSun className={`${className} text-sky-400`} />;
    case 'cloudy':
      return <Cloud className={`${className} text-slate-400`} />;
    case 'fog':
      return <CloudFog className={`${className} text-slate-400`} />;
    case 'drizzle':
      return <CloudDrizzle className={`${className} text-sky-400`} />;
    case 'rain':
      return <CloudRain className={`${className} text-blue-400`} />;
    case 'thunderstorm':
      return <CloudLightning className={`${className} text-amber-400`} />;
    case 'snow':
      return <CloudSnow className={`${className} text-cyan-200`} />;
    default:
      return <CloudSun className={`${className} text-sky-400`} />;
  }
}

export function WeatherWorkspaceView({
  language = 'en',
  surfaceTheme,
  weather,
  weatherUnit,
  onWeatherChange,
  onChangeUnit,
}: WeatherWorkspaceViewProps) {
  const isLight = surfaceTheme === 'light';
  const [cityQuery, setCityQuery] = useState('');
  const [cityResults, setCityResults] = useState<WeatherLocation[]>([]);
  const [searching, setSearching] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [previewCondition, setPreviewCondition] = useState<WeatherConditionKind | null>(null);

  const activeCondition = previewCondition ?? weather?.conditionKind ?? 'partlyCloudy';
  const isDay = weather?.isDay ?? true;

  const handleRefresh = async () => {
    setRefreshing(true);
    try {
      const res = await hostBridge.send('weather:get', { forceRefresh: true });
      if (res.ok && res.data) {
        onWeatherChange(res.data);
      }
    } finally {
      setRefreshing(false);
    }
  };

  const handleSearchCities = async (q: string) => {
    setCityQuery(q);
    if (q.trim().length < 2) {
      setCityResults([]);
      return;
    }

    setSearching(true);
    try {
      const res = await hostBridge.send('weather:searchCities', { query: q.trim() });
      if (res.ok && Array.isArray(res.data)) {
        setCityResults(res.data);
      }
    } finally {
      setSearching(false);
    }
  };

  const handleSelectLocation = async (loc: WeatherLocation | null) => {
    setCityResults([]);
    setCityQuery('');
    setRefreshing(true);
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
        onWeatherChange(res.data);
      }
    } finally {
      setRefreshing(false);
    }
  };

  const aqiMeta = describeAqi(weather?.usAqi, language);
  const dailyMinAll =
    weather && weather.daily.length > 0
      ? Math.min(...weather.daily.map((d) => d.tempMinC))
      : 20;
  const dailyMaxAll =
    weather && weather.daily.length > 0
      ? Math.max(...weather.daily.map((d) => d.tempMaxC))
      : 34;
  const dailySpan = Math.max(1, dailyMaxAll - dailyMinAll);

  return (
    <div className="relative h-full min-h-0 flex flex-col gap-3 overflow-hidden rounded-[22px]">
      <WeatherAnimationCanvas
        conditionKind={activeCondition}
        isDay={isDay}
        isLight={isLight}
      />

      <div className="relative z-10 flex-1 min-h-0 overflow-y-auto studio-scroll p-1.5 space-y-3">
        {/* Top Weather Controls Bar */}
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="relative flex-1 min-w-[210px] max-w-sm">
            <Search className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 h-3.5 w-3.5 opacity-60" />
            <input
              type="text"
              aria-label={wt(language, 'ws.weather.searchAria')}
              value={cityQuery}
              onChange={(e) => void handleSearchCities(e.target.value)}
              placeholder={wt(language, 'ws.weather.searchPlaceholder')}
              className={`w-full rounded-full border pl-8 pr-3 py-1.5 text-xs focus:border-sky-400/60 focus:outline-none ${
                isLight
                  ? 'border-black/10 bg-white/70 text-zinc-900 placeholder:text-zinc-500'
                  : 'border-white/15 bg-black/35 text-zinc-100 placeholder:text-zinc-400'
              }`}
            />

            {cityResults.length > 0 && (
              <div
                role="listbox"
                aria-label={wt(language, 'ws.weather.resultsAria')}
                className="studio-popover absolute left-0 right-0 top-9 z-30 max-h-56 overflow-y-auto studio-scroll p-1.5 space-y-0.5"
              >
                {cityResults.map((city, idx) => (
                  <button
                    key={`${city.city}-${city.latitude}-${city.longitude}-${idx}`}
                    type="button"
                    onClick={() => void handleSelectLocation(city)}
                    className="w-full rounded-xl px-2.5 py-1.5 text-left text-xs hover:bg-white/10 transition-colors flex items-center justify-between gap-2"
                  >
                    <span className="font-medium truncate">
                      {city.city}
                      {city.region ? `, ${city.region}` : ''}
                    </span>
                    <span className="text-[10.5px] text-zinc-400 shrink-0">{city.country}</span>
                  </button>
                ))}
              </div>
            )}
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <button
              type="button"
              onClick={() => void handleSelectLocation(null)}
              title={wt(language, 'ws.weather.autoLocationTitle')}
              className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-1 text-[11px] font-medium transition-colors ${
                weather?.location.isAutoDetected
                  ? 'border-sky-400/50 bg-sky-500/20 text-sky-400'
                  : isLight
                    ? 'border-black/10 bg-white/65 text-zinc-700 hover:bg-white'
                    : 'border-white/12 bg-white/[0.06] text-zinc-300 hover:bg-white/10'
              }`}
            >
              <LocateFixed className="h-3 w-3" />
              <span>{wt(language, 'ws.weather.autoLocation')}</span>
            </button>

            <div
              role="group"
              aria-label={wt(language, 'ws.settings.tempUnit')}
              className={`inline-flex rounded-full border p-0.5 ${
                isLight ? 'border-black/10 bg-white/60' : 'border-white/12 bg-white/[0.06]'
              }`}
            >
              {(['C', 'F'] as const).map((unit) => (
                <button
                  key={unit}
                  type="button"
                  onClick={() => onChangeUnit(unit)}
                  className={`rounded-full px-2 py-0.5 text-[11px] font-semibold ${
                    weatherUnit === unit ? 'studio-active-pill' : 'opacity-70 hover:opacity-100'
                  }`}
                >
                  °{unit}
                </button>
              ))}
            </div>

            <button
              type="button"
              aria-label={wt(language, 'ws.weather.refreshAria')}
              onClick={() => void handleRefresh()}
              disabled={refreshing || searching}
              className={`rounded-full border p-1.5 transition-colors disabled:opacity-50 ${
                isLight
                  ? 'border-black/10 bg-white/65 text-zinc-800 hover:bg-white'
                  : 'border-white/12 bg-white/[0.06] text-zinc-200 hover:bg-white/10'
              }`}
            >
              <RefreshCw className={`h-3.5 w-3.5 ${refreshing ? 'animate-spin' : ''}`} />
            </button>
          </div>
        </div>

        {/* Optional Live Animation Preview Strip */}
        <div className="flex flex-wrap items-center gap-1 text-[10.5px]">
          <span className="opacity-65 mr-1">{wt(language, 'ws.weather.bgEffect')}</span>
          {(
            [
              { id: null, label: wt(language, 'ws.weather.effectLive') },
              { id: 'clear', label: wt(language, 'ws.weather.effectClear') },
              { id: 'cloudy', label: wt(language, 'ws.weather.effectCloudy') },
              { id: 'rain', label: wt(language, 'ws.weather.effectRain') },
              { id: 'thunderstorm', label: wt(language, 'ws.weather.effectStorm') },
            ] as const
          ).map((item) => {
            const active = previewCondition === item.id;
            return (
              <button
                key={item.label}
                type="button"
                onClick={() => setPreviewCondition(item.id)}
                className={`rounded-full border px-2 py-0.5 transition-colors ${
                  active
                    ? 'studio-active-pill border-transparent'
                    : isLight
                      ? 'border-black/10 bg-white/50 text-zinc-700 hover:bg-white/80'
                      : 'border-white/10 bg-white/[0.05] text-zinc-300 hover:bg-white/10'
                }`}
              >
                {item.label}
              </button>
            );
          })}
        </div>

        {weather?.errorMessage && (
          <div className="rounded-xl border border-amber-400/35 bg-amber-500/15 px-3 py-1.5 text-[11px] text-amber-200">
            {weather.errorMessage}
          </div>
        )}

        {/* Hero Weather Banner */}
        <section className="studio-card rounded-[24px] p-5 flex flex-wrap items-center justify-between gap-4">
          <div className="space-y-1.5">
            <div className="flex items-center gap-3">
              <div
                className={`h-11 w-11 rounded-2xl border flex items-center justify-center shrink-0 ${
                  isLight ? 'border-black/10 bg-white/75' : 'border-white/15 bg-white/[0.08]'
                }`}
              >
                <WeatherConditionIcon kind={activeCondition} isDay={isDay} className="h-6 w-6" />
              </div>
              <div>
                <h2 className="text-lg font-semibold tracking-tight leading-tight">
                  {weather?.location.city || wt(language, 'ws.weather.loadingCity')}
                </h2>
                <p className={`text-xs ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
                  {[weather?.location.region, weather?.location.country].filter(Boolean).join(', ') ||
                    'Open-Meteo Live'}
                </p>
              </div>
            </div>
            <div className="pt-1 flex flex-wrap items-center gap-2 text-xs">
              <span
                className={`rounded-full border px-2.5 py-0.5 font-medium ${
                  isLight ? 'border-black/10 bg-white/70 text-zinc-900' : 'border-white/15 bg-white/[0.08] text-zinc-100'
                }`}
              >
                {weather
                  ? translateWeatherCondition(language, weather.conditionKind, weather.isDay, weather.conditionLabel)
                  : wt(language, 'ws.weather.loadingCondition')}
              </span>
              {weather && (
                <span className={isLight ? 'text-zinc-600' : 'text-zinc-300'}>
                  {wt(language, 'ws.weather.feelsLike')} {formatTemp(weather.apparentTemperatureC, weatherUnit)} · {wt(language, 'ws.weather.min')}{' '}
                  {formatTemp(weather.tempMinC, weatherUnit)} / {wt(language, 'ws.weather.max')}{' '}
                  {formatTemp(weather.tempMaxC, weatherUnit)}
                </span>
              )}
            </div>
          </div>

          <div className="text-right">
            <div className="text-5xl font-semibold tracking-tighter tabular-nums leading-none">
              {weather ? `${formatTemp(weather.temperatureC, weatherUnit)}${weatherUnit}` : '--°'}
            </div>
            {weather && (
              <div className={`mt-1.5 text-[11px] ${isLight ? 'text-zinc-600' : 'text-zinc-400'}`}>
                {wt(language, 'ws.weather.clouds')} {weather.cloudCoverPercent}% · {wt(language, 'ws.weather.rain')} {weather.rainMm} mm
              </div>
            )}
          </div>
        </section>

        {/* Hourly 24h Strip */}
        {weather && weather.hourly.length > 0 && (
          <section className="studio-card rounded-[22px] p-3.5 space-y-2.5">
            <div className="text-[11px] font-semibold uppercase tracking-wider opacity-75">{wt(language, 'ws.weather.hourlyTitle')}</div>
            <div className="flex items-center gap-2 overflow-x-auto studio-scroll pb-1">
              {weather.hourly.map((pt, idx) => (
                <div
                  key={`${pt.timeIso}-${idx}`}
                  className={`studio-subcard shrink-0 w-16 rounded-2xl px-2 py-2.5 flex flex-col items-center gap-1.5 text-center ${
                    idx === 0 ? 'ring-1 ring-sky-400/60' : ''
                  }`}
                >
                  <span className={`text-[10.5px] ${idx === 0 ? 'font-semibold text-sky-400' : 'opacity-75'}`}>
                    {idx === 0 ? wt(language, 'ws.weather.now') : formatHourLabel(pt.timeIso)}
                  </span>
                  <WeatherConditionIcon kind={pt.conditionKind} isDay={pt.isDay} className="h-4 w-4" />
                  <span className="text-xs font-semibold tabular-nums">
                    {formatTemp(pt.temperatureC, weatherUnit)}
                  </span>
                  <span className="text-[9.5px] text-sky-400 tabular-nums">{pt.precipitationProbability}%</span>
                </div>
              ))}
            </div>
          </section>
        )}

        {/* 7-Day Forecast + Atmosphere Grid */}
        <div className="grid grid-cols-1 lg:grid-cols-12 gap-3">
          {/* 7-Day Forecast */}
          <section className="studio-card rounded-[22px] p-3.5 lg:col-span-5 space-y-2.5">
            <div className="text-[11px] font-semibold uppercase tracking-wider opacity-75">{wt(language, 'ws.weather.dailyTitle')}</div>
            {weather && weather.daily.length > 0 ? (
              <div className="space-y-1.5">
                {weather.daily.map((day, idx) => {
                  const leftPct = ((day.tempMinC - dailyMinAll) / dailySpan) * 100;
                  const widthPct = Math.max(8, ((day.tempMaxC - day.tempMinC) / dailySpan) * 100);
                  return (
                    <div
                      key={day.dateIso}
                      className={`flex items-center gap-2 text-xs py-1.5 border-b last:border-b-0 ${
                        isLight ? 'border-black/[0.07]' : 'border-white/[0.07]'
                      }`}
                    >
                      <span className={`w-24 truncate ${idx === 0 ? 'font-semibold' : 'font-medium'}`}>{formatDayLabel(day.dateIso, idx, language)}</span>
                      <WeatherConditionIcon kind={day.conditionKind} className="h-4 w-4 shrink-0" />
                      <span className="w-8 text-[10.5px] text-sky-400 text-right tabular-nums">
                        {day.precipitationProbabilityMax}%
                      </span>
                      <span className="w-8 text-[11px] opacity-70 text-right tabular-nums">
                        {formatTemp(day.tempMinC, weatherUnit)}
                      </span>
                      <div className={`flex-1 h-1.5 rounded-full overflow-hidden relative ${isLight ? 'bg-black/10' : 'bg-white/12'}`}>
                        <div
                          className="absolute top-0 bottom-0 rounded-full bg-gradient-to-r from-sky-400 to-amber-400"
                          style={{ left: `${leftPct}%`, width: `${widthPct}%` }}
                        />
                      </div>
                      <span className="w-8 text-[11px] font-semibold text-right tabular-nums">
                        {formatTemp(day.tempMaxC, weatherUnit)}
                      </span>
                    </div>
                  );
                })}
              </div>
            ) : (
              <p className="text-xs opacity-65">{wt(language, 'ws.weather.loadingWeekly')}</p>
            )}
          </section>

          {/* 6 Atmosphere Detail Cards */}
          <section className="lg:col-span-7 grid grid-cols-2 sm:grid-cols-3 gap-2.5">
            <div className="studio-card rounded-[20px] p-3.5 flex flex-col justify-between gap-2">
              <div className="flex items-center gap-1.5 text-[10.5px] font-medium opacity-75">
                <Wind className="h-3.5 w-3.5 text-sky-400" />
                <span>{wt(language, 'ws.weather.airQuality')}</span>
              </div>
              <div>
                <div className="text-lg font-bold tabular-nums">
                  {weather?.usAqi !== null && weather?.usAqi !== undefined ? `AQI ${weather.usAqi}` : '—'}
                </div>
                <div className={`text-[11px] font-medium ${aqiMeta.colorClass}`}>{aqiMeta.label}</div>
              </div>
              <div className="space-y-1">
                <div className={`h-1.5 w-full rounded-full overflow-hidden ${isLight ? 'bg-black/10' : 'bg-white/12'}`}>
                  <div
                    className={`h-full rounded-full ${
                      (weather?.usAqi ?? 0) <= 50
                        ? 'bg-emerald-400'
                        : (weather?.usAqi ?? 0) <= 100
                          ? 'bg-amber-400'
                          : 'bg-rose-400'
                    }`}
                    style={{ width: `${Math.min(100, Math.max(8, ((weather?.usAqi ?? 0) / 200) * 100))}%` }}
                  />
                </div>
                <div className="text-[10px] opacity-65 tabular-nums">
                  PM2.5: {weather?.pm25 ?? '—'} · PM10: {weather?.pm10 ?? '—'}
                </div>
              </div>
            </div>

            <div className="studio-card rounded-[20px] p-3.5 flex flex-col justify-between gap-1.5">
              <div className="flex items-center gap-1.5 text-[10.5px] font-medium opacity-75">
                <Wind className="h-3.5 w-3.5 text-cyan-400" />
                <span>{wt(language, 'ws.weather.wind')}</span>
              </div>
              <div className="text-lg font-bold tabular-nums">
                {weather ? `${weather.windSpeedKmh} ${wt(language, 'ws.weather.windUnit')}` : '—'}
              </div>
              <div className="space-y-0.5">
                <div className="text-[11px] opacity-80">
                  {wt(language, 'ws.weather.direction')} {weather ? formatWindDirection(language, weather.windDirectionDeg) : '—'} (
                  {weather?.windDirectionDeg ?? 0}°)
                </div>
                <div className="text-[10px] opacity-65 tabular-nums">
                  {wt(language, 'ws.weather.gusts')} {weather ? `${weather.windGustsKmh} ${wt(language, 'ws.weather.windUnit')}` : '—'}
                </div>
              </div>
            </div>

            <div className="studio-card rounded-[20px] p-3.5 flex flex-col justify-between gap-2">
              <div className="flex items-center gap-1.5 text-[10.5px] font-medium opacity-75">
                <Droplets className="h-3.5 w-3.5 text-blue-400" />
                <span>{wt(language, 'ws.weather.humidity')}</span>
              </div>
              <div>
                <div className="text-lg font-bold tabular-nums">
                  {weather ? `${weather.humidityPercent}%` : '—'}
                </div>
                <div className="text-[11px] opacity-80 tabular-nums">
                  {wt(language, 'ws.weather.precipitation')} {weather ? `${weather.precipitationMm} mm` : '—'}
                </div>
              </div>
              <div className="space-y-1">
                <div className={`h-1.5 w-full rounded-full overflow-hidden ${isLight ? 'bg-black/10' : 'bg-white/12'}`}>
                  <div
                    className="h-full rounded-full bg-gradient-to-r from-sky-400 to-blue-500"
                    style={{ width: `${Math.min(100, Math.max(4, weather?.humidityPercent ?? 0))}%` }}
                  />
                </div>
                <div className="text-[10px] opacity-65 tabular-nums">
                  {wt(language, 'ws.weather.cloudCover')} {weather ? `${weather.cloudCoverPercent}%` : '—'}
                </div>
              </div>
            </div>

            <div className="studio-card rounded-[20px] p-3.5 flex flex-col justify-between gap-2">
              <div className="flex items-center gap-1.5 text-[10.5px] font-medium opacity-75">
                <Sun className="h-3.5 w-3.5 text-amber-400" />
                <span>{wt(language, 'ws.weather.uvIndex')}</span>
              </div>
              <div>
                <div className="text-lg font-bold tabular-nums">{weather ? weather.uvIndex : '—'}</div>
                <div className="text-[11px] opacity-80">
                  {(weather?.uvIndex ?? 0) >= 8
                    ? wt(language, 'ws.weather.uvVeryHigh')
                    : (weather?.uvIndex ?? 0) >= 6
                      ? wt(language, 'ws.weather.uvHigh')
                      : (weather?.uvIndex ?? 0) >= 3
                        ? wt(language, 'ws.weather.uvModerate')
                        : wt(language, 'ws.weather.uvLow')}
                </div>
              </div>
              <div className="space-y-1">
                <div className="relative h-1.5 w-full rounded-full bg-gradient-to-r from-emerald-400 via-amber-400 to-rose-500">
                  <span
                    className="absolute top-1/2 -translate-y-1/2 -translate-x-1/2 h-2.5 w-2.5 rounded-full bg-white ring-2 ring-black/40"
                    style={{ left: `${Math.min(96, Math.max(4, ((weather?.uvIndex ?? 0) / 11) * 100))}%` }}
                  />
                </div>
                <div className="text-[10px] opacity-65">{wt(language, 'ws.weather.uvHint')}</div>
              </div>
            </div>

            <div className="studio-card rounded-[20px] p-3.5 flex flex-col justify-between gap-1.5">
              <div className="flex items-center gap-1.5 text-[10.5px] font-medium opacity-75">
                <Gauge className="h-3.5 w-3.5 text-indigo-400" />
                <span>{wt(language, 'ws.weather.pressureVis')}</span>
              </div>
              <div className="text-lg font-bold tabular-nums">
                {weather ? `${weather.pressureHpa} hPa` : '—'}
              </div>
              <div className="text-[11px] opacity-80 flex items-center gap-1">
                <Eye className="h-3 w-3 opacity-70" />
                <span>{wt(language, 'ws.weather.visibility')} {weather ? `${weather.visibilityKm} km` : '—'}</span>
              </div>
            </div>

            <div className="studio-card rounded-[20px] p-3.5 flex flex-col justify-between gap-1.5">
              <div className="flex items-center gap-1.5 text-[10.5px] font-medium opacity-75">
                <Sunrise className="h-3.5 w-3.5 text-orange-400" />
                <span>{wt(language, 'ws.weather.sun')}</span>
              </div>
              <div className="space-y-1 pt-0.5">
                <div className="text-xs font-semibold flex items-center justify-between">
                  <span className="inline-flex items-center gap-1">
                    <Sunrise className="h-3.5 w-3.5 text-amber-400" />
                    <span>{wt(language, 'ws.weather.sunrise')}</span>
                  </span>
                  <span className="tabular-nums">{formatHourLabel(weather?.sunriseIso ?? '')}</span>
                </div>
                <div className="text-xs font-semibold flex items-center justify-between">
                  <span className="inline-flex items-center gap-1">
                    <Sunset className="h-3.5 w-3.5 text-rose-400" />
                    <span>{wt(language, 'ws.weather.sunset')}</span>
                  </span>
                  <span className="tabular-nums">{formatHourLabel(weather?.sunsetIso ?? '')}</span>
                </div>
              </div>
            </div>
          </section>
        </div>
      </div>
    </div>
  );
}
