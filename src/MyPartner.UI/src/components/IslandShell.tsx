import { useEffect, useId, useLayoutEffect, useRef, useState, type CSSProperties } from 'react';
import { Bluetooth } from 'lucide-react';
import { AnimatePresence, motion } from 'framer-motion';
import { hostBridge } from '../bridge/hostBridge';
import type { AnimationFeel } from '../bridge/types';
import { focusEngineStore } from '../state/focusEngine';
import { islandStore, useIslandStore } from '../state/islandStore';
import { subscribeMediaBeat } from '../state/mediaBeatBus';
import { getIslandShadow, hexToRgba, isSafeImageSrc, normalizeAccentColor } from '../utils/colorExtract';
import { formatClockHHmm } from '../utils/formatters';
import { findActiveLyricIndex } from '../utils/lyrics';
import { CompactView } from './CompactView';
import { ExpandedCard } from './ExpandedCard';
import {
  getBluetoothBatteryColor,
  PrivacyDots,
  useResolvedMediaAccent,
} from './shared/IslandPrimitives';
import { SplitBubble } from './SplitBubble';
import { TransientToast } from './TransientToast';
import { WeatherConditionIcon } from '../studio/WeatherWorkspaceView';
import { translateWeatherCondition } from '../i18n/workspaceTranslations';

export interface SpringTransitionConfig {
  type: 'spring';
  stiffness: number;
  damping: number;
  mass: number;
}

const SPRING_PRESETS: Record<AnimationFeel, SpringTransitionConfig> = {
  snappy: { type: 'spring', stiffness: 560, damping: 36, mass: 0.72 },
  balanced: { type: 'spring', stiffness: 420, damping: 32, mass: 0.82 },
  soft: { type: 'spring', stiffness: 280, damping: 26, mass: 0.98 },
};

/**
 * Returns the Framer Motion spring physics preset for the configured AnimationFeel.
 */
export function getSpringTransition(feel: AnimationFeel): SpringTransitionConfig {
  return SPRING_PRESETS[feel] ?? SPRING_PRESETS.balanced;
}

export const NOTCH_EAR_DIP = 12;

const GEMINI_STOPS: ReadonlyArray<readonly [number, number, number]> = [
  [0x42, 0x85, 0xf4], // Gemini Electric Blue
  [0x38, 0xbd, 0xf8], // Luminous Sky Cyan
  [0x63, 0x66, 0xf1], // Gemini Indigo
  [0x8b, 0x5c, 0xf6], // Gemini Violet
  [0xc0, 0x84, 0xfc], // Soft Orchid
  [0xec, 0x48, 0x99], // Soft Spark Pink
  [0x3b, 0x82, 0xf6], // Royal Blue
];

function sampleGeminiRgbCss(phase01: number): string {
  const wrapped = phase01 - Math.floor(phase01);
  const scaled = wrapped * GEMINI_STOPS.length;
  const idx0 = Math.floor(scaled) % GEMINI_STOPS.length;
  const idx1 = (idx0 + 1) % GEMINI_STOPS.length;
  const frac = scaled - Math.floor(scaled);
  const smooth = 0.5 - 0.5 * Math.cos(frac * Math.PI);
  const [r0, g0, b0] = GEMINI_STOPS[idx0]!;
  const [r1, g1, b1] = GEMINI_STOPS[idx1]!;
  const r = Math.round(r0 + (r1 - r0) * smooth);
  const g = Math.round(g0 + (g1 - g0) * smooth);
  const b = Math.round(b0 + (b1 - b0) * smooth);
  return `rgb(${r}, ${g}, ${b})`;
}

/**
 * Generates seamless single-piece SVG paths for the MacBook-style Notch silhouette
 * (concave curved shoulders flowing organically into vertical sides and rounded bottom corners).
 */
export function buildUnifiedNotchPaths(
  width: number,
  height: number,
  ear: number,
  radius: number,
): { clipPath: string; strokePath: string } {
  const w = Math.max(40, width);
  const h = Math.max(20, height);
  const e = Math.max(0, Math.min(ear, w / 3, h / 2));
  const r = Math.max(4, Math.min(radius, (w - 2 * e) / 2, Math.max(4, h - e)));

  const clipPath = [
    `M 0 0`,
    `C ${(e * 0.58).toFixed(2)} 0 ${e.toFixed(2)} ${(e * 0.42).toFixed(2)} ${e.toFixed(2)} ${e.toFixed(2)}`,
    `L ${e.toFixed(2)} ${(h - r).toFixed(2)}`,
    `A ${r.toFixed(2)} ${r.toFixed(2)} 0 0 0 ${(e + r).toFixed(2)} ${h.toFixed(2)}`,
    `L ${(w - e - r).toFixed(2)} ${h.toFixed(2)}`,
    `A ${r.toFixed(2)} ${r.toFixed(2)} 0 0 0 ${(w - e).toFixed(2)} ${(h - r).toFixed(2)}`,
    `L ${(w - e).toFixed(2)} ${e.toFixed(2)}`,
    `C ${(w - e).toFixed(2)} ${(e * 0.42).toFixed(2)} ${(w - e * 0.58).toFixed(2)} 0 ${w.toFixed(2)} 0`,
    `Z`,
  ].join(' ');

  const sh = h - 0.5;
  const sr = Math.max(3.5, r - 0.5);
  const sL = e + 0.5;
  const sR = w - e - 0.5;
  const strokePath = [
    `M 0 0.5`,
    `C ${(e * 0.58).toFixed(2)} 0.5 ${sL.toFixed(2)} ${(e * 0.45).toFixed(2)} ${sL.toFixed(2)} ${e.toFixed(2)}`,
    `L ${sL.toFixed(2)} ${(sh - sr).toFixed(2)}`,
    `A ${sr.toFixed(2)} ${sr.toFixed(2)} 0 0 0 ${(sL + sr).toFixed(2)} ${sh.toFixed(2)}`,
    `L ${(sR - sr).toFixed(2)} ${sh.toFixed(2)}`,
    `A ${sr.toFixed(2)} ${sr.toFixed(2)} 0 0 0 ${sR.toFixed(2)} ${(sh - sr).toFixed(2)}`,
    `L ${sR.toFixed(2)} ${e.toFixed(2)}`,
    `C ${sR.toFixed(2)} ${(e * 0.45).toFixed(2)} ${(w - e * 0.58).toFixed(2)} 0.5 ${w.toFixed(2)} 0.5`,
  ].join(' ');

  return { clipPath, strokePath };
}

export function formatIdleTime(date: Date): string {
  return formatClockHHmm(date);
}

export function IslandShell() {
  const mode = useIslandStore((s) => s.mode);
  const settings = useIslandStore((s) => s.settings);
  const primaryActivity = useIslandStore((s) => s.primaryActivity);
  const secondaryActivity = useIslandStore((s) => s.secondaryActivity);
  const transient = useIslandStore((s) => s.transient);
  const media = useIslandStore((s) => s.media);
  const mediaLyrics = useIslandStore((s) => s.mediaLyrics);
  const musicAppDetected = useIslandStore((s) => s.musicAppDetected);
  const privacy = useIslandStore((s) => s.privacy);
  const bluetoothDevices = useIslandStore((s) => s.bluetoothDevices);
  const systemPulse = useIslandStore((s) => s.systemPulse);
  const weather = useIslandStore((s) => s.weather);
  const privacyMode = useIslandStore((s) => s.privacyMode);

  const onMouseEnterPill = useIslandStore((s) => s.onMouseEnterPill);
  const onMouseLeavePill = useIslandStore((s) => s.onMouseLeavePill);
  const expand = useIslandStore((s) => s.expand);
  const collapse = useIslandStore((s) => s.collapse);
  const cycleSecondary = useIslandStore((s) => s.cycleSecondary);

  const isHovered = useIslandStore((s) => s.isPointerInside);
  const [clockLabel, setClockLabel] = useState(() => formatIdleTime(new Date()));
  const [notchSize, setNotchSize] = useState<{ width: number; height: number }>({ width: 0, height: 0 });
  const primaryShellRef = useRef<HTMLDivElement | null>(null);
  const notchGradRef = useRef<SVGLinearGradientElement | null>(null);
  const notchStop0Ref = useRef<SVGStopElement | null>(null);
  const notchStop1Ref = useRef<SVGStopElement | null>(null);
  const notchStop2Ref = useRef<SVGStopElement | null>(null);
  const notchStop3Ref = useRef<SVGStopElement | null>(null);
  const notchGradId = useId();

  useEffect(() => {
    focusEngineStore.getState().syncIdleSettingsDurations();
  }, [
    settings.pomodoroFocusMinutes,
    settings.pomodoroShortBreakMinutes,
    settings.pomodoroLongBreakMinutes,
  ]);

  useEffect(() => {
    if (mode !== 'idle' || settings.idleDisplay === 'minimal') {
      return;
    }
    setClockLabel(formatIdleTime(new Date()));
    const timer = setInterval(() => {
      setClockLabel(formatIdleTime(new Date()));
    }, 15_000);
    return () => clearInterval(timer);
  }, [mode, settings.idleDisplay]);

  useEffect(() => {
    if (mode !== 'expanded') {
      return;
    }
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        const state = islandStore.getState();
        if (state.isCommandPaletteOpen) {
          state.closeCommandPalette();
        } else if (state.isAiOverlayOpen) {
          state.closeAiOverlay();
        } else if (state.isCalculatorOpen) {
          state.closeCalculator();
        } else {
          collapse();
        }
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [mode, collapse]);

  const accent = useResolvedMediaAccent(media);
  const secondaryAccent = normalizeAccentColor(media?.secondaryAccentColor, accent);

  useEffect(() => {
    const unsub = subscribeMediaBeat((beat) => {
      const el = primaryShellRef.current;
      if (!el) {
        return;
      }
      el.style.setProperty('--island-beat', beat.pulse.toFixed(3));
      el.style.setProperty('--island-bass', beat.bass.toFixed(3));
      el.style.setProperty('--island-energy', beat.energy.toFixed(3));
    });
    return unsub;
  }, []);

  const isNotch = settings.style === 'notch';
  const rimAlpha = Math.max(0, Math.min(1, settings.rimIntensity / 100));
  const rimColor = `rgba(255, 255, 255, ${rimAlpha})`;
  const scale = Math.max(0.85, Math.min(1.3, settings.scalePercent / 100));
  const topOffset = isNotch ? 0 : Math.max(0, settings.topMarginPx);
  const spring = getSpringTransition(settings.animationFeel);

  const isHidden = mode === 'hidden';
  const isExpanded = mode === 'expanded';
  const isIdleFaded = mode === 'idle' && settings.idleFadeEnabled && !isHovered;
  const isMediaPlaying = media?.status === 'playing';
  const showBeatAura = isMediaPlaying && settings.musicBeatAuraEnabled;
  const hideRgbForFullIdle = isIdleFaded && !musicAppDetected && settings.rgbHaloMode !== 'always';
  const showRgbHalo =
    !isHidden &&
    !isExpanded &&
    !hideRgbForFullIdle &&
    !showBeatAura &&
    (settings.rgbHaloMode === 'always' ||
      (settings.rgbHaloMode === 'idleAndMusic' && (mode === 'idle' || musicAppDetected)) ||
      (settings.rgbHaloMode === 'musicOnly' && musicAppDetected));
  const hasMediaBackdrop =
    settings.ambientGlow &&
    Boolean(media && media.status !== 'stopped') &&
    (mode === 'compact' || mode === 'split' || mode === 'expanded');
  const rimShadow =
    !isNotch && rimAlpha > 0
      ? `, inset 0 1px 0 rgba(255, 255, 255, ${Math.min(0.65, rimAlpha * 1.45).toFixed(3)}), inset 0 0 0 1px rgba(255, 255, 255, ${(rimAlpha * 0.45).toFixed(3)})`
      : '';
  const boxShadow = isNotch
    ? 'none'
    : `${getIslandShadow(accent, settings.ambientGlow, isMediaPlaying)}${rimShadow}`;
  const activeOpacity = Math.max(0.2, Math.min(1, settings.activeOpacityPercent / 100));
  const idleOpacity = Math.max(0.05, Math.min(1, settings.idleOpacityPercent / 100));
  const targetOpacity = isIdleFaded ? idleOpacity : activeOpacity;

  const cornerRadius =
    mode === 'expanded' ? (isNotch ? 22 : 28) : isNotch ? 15 : 22;

  const borderRadiusCss = isNotch
    ? `0px 0px ${cornerRadius}px ${cornerRadius}px`
    : `${cornerRadius}px`;

  useLayoutEffect(() => {
    if (isHidden || !isNotch) {
      return;
    }
    const el = primaryShellRef.current;
    if (!el) {
      return;
    }
    const updateSize = () => {
      const w = el.offsetWidth;
      const h = el.offsetHeight;
      setNotchSize((prev) => (prev.width === w && prev.height === h ? prev : { width: w, height: h }));
    };
    updateSize();
    if (typeof ResizeObserver !== 'function') {
      return;
    }
    const ro = new ResizeObserver(updateSize);
    ro.observe(el);
    return () => ro.disconnect();
  }, [isHidden, isNotch, mode, primaryActivity?.id, settings.idleDisplay, settings.idleShowWeather, weather?.temperatureC]);

  useEffect(() => {
    if (isHidden || !isNotch || (!showRgbHalo && !showBeatAura)) {
      return;
    }
    const reduced =
      typeof window !== 'undefined' &&
      typeof window.matchMedia === 'function' &&
      window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (reduced || typeof requestAnimationFrame !== 'function') {
      return;
    }

    let rafId = 0;
    let last = performance.now();
    let angle = 0;
    let cycle = 0;

    const tick = (now: number) => {
      const minFrameMs = showBeatAura ? 33 : 45;
      const elapsedMs = now - last;
      if (elapsedMs < minFrameMs) {
        rafId = requestAnimationFrame(tick);
        return;
      }

      const dt = Math.max(0.008, Math.min(0.05, elapsedMs / 1000));
      last = now;
      const speed = showBeatAura ? 68 : musicAppDetected ? 64 : 44;
      angle = (angle + dt * speed) % 360;
      cycle = (cycle + dt * (musicAppDetected ? 0.19 : 0.13)) % 1;

      if (notchGradRef.current) {
        notchGradRef.current.setAttribute('gradientTransform', `rotate(${angle.toFixed(1)} 0.5 0.5)`);
      }
      if (!showBeatAura && notchStop0Ref.current && notchStop1Ref.current && notchStop2Ref.current && notchStop3Ref.current) {
        notchStop0Ref.current.setAttribute('stop-color', sampleGeminiRgbCss(cycle));
        notchStop1Ref.current.setAttribute('stop-color', sampleGeminiRgbCss(cycle + 0.25));
        notchStop2Ref.current.setAttribute('stop-color', sampleGeminiRgbCss(cycle + 0.5));
        notchStop3Ref.current.setAttribute('stop-color', sampleGeminiRgbCss(cycle + 0.75));
      }

      rafId = requestAnimationFrame(tick);
    };

    rafId = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(rafId);
  }, [isHidden, isNotch, showRgbHalo, showBeatAura, musicAppDetected]);

  useEffect(() => {
    if (!settings.idleShowWeather || weather) {
      return;
    }
    void hostBridge
      .send('weather:get', {})
      .then((res) => {
        if (res.ok && res.data) {
          islandStore.setState({ weather: res.data });
        }
      })
      .catch(() => {});
  }, [settings.idleShowWeather, weather]);

  if (isHidden) {
    return null;
  }

  const effectiveNotchW = notchSize.width > 0 ? notchSize.width : isExpanded ? 420 : 196;
  const effectiveNotchH = notchSize.height > 0 ? notchSize.height : isExpanded ? 320 : 34;
  const notchPaths = isNotch
    ? buildUnifiedNotchPaths(effectiveNotchW, effectiveNotchH, NOTCH_EAR_DIP, cornerRadius)
    : null;

  const renderPrimaryBody = () => {
    if (mode === 'expanded') {
      return <ExpandedCard />;
    }
    if (mode === 'transient' && transient) {
      return <TransientToast item={transient} privacyMode={privacyMode} />;
    }
    if ((mode === 'compact' || mode === 'split') && primaryActivity) {
      let activeLyricText: string | null = null;
      let activeLyricDurationSec: number | undefined;
      if (
        settings.lyricsEnabled &&
        media?.isMusic !== false &&
        mediaLyrics?.status === 'ready' &&
        mediaLyrics.isSynced &&
        media?.status === 'playing'
      ) {
        const idx = findActiveLyricIndex(mediaLyrics.lines, media.positionSec);
        if (idx >= 0) {
          activeLyricText = mediaLyrics.lines[idx]?.text ?? null;
          const currTime = mediaLyrics.lines[idx]?.timeSec ?? 0;
          const nextTime = mediaLyrics.lines[idx + 1]?.timeSec;
          activeLyricDurationSec =
            typeof nextTime === 'number' && nextTime > currTime ? nextTime - currTime : 3.5;
        }
      }

      return (
        <CompactView
          activity={primaryActivity}
          media={media}
          privacy={privacy}
          ambientGlow={settings.ambientGlow}
          activeLyricText={activeLyricText}
          activeLyricDurationSec={activeLyricDurationSec}
        />
      );
    }

    // Idle mode
    const idleMode = settings.idleDisplay;
    const showIdleWeather = settings.idleShowWeather;
    const btBatteryDevice = bluetoothDevices.find(
      (bt) => bt.isConnected && typeof bt.batteryPercent === 'number',
    );
    const idleTempLabel = weather
      ? `${Math.round(
          settings.weatherUnit === 'F'
            ? weather.temperatureC * 1.8 + 32
            : weather.temperatureC,
        )}°${settings.weatherUnit}`
      : '--°';

    return (
      <div
        className={`flex items-center justify-center gap-2 ${
          isNotch
            ? idleMode === 'minimal' && !showIdleWeather
              ? 'h-[34px] px-4 min-w-[164px]'
              : 'h-[34px] px-4 min-w-[176px]'
            : idleMode === 'minimal' && !showIdleWeather
              ? 'h-[30px] px-3 min-w-[126px]'
              : 'h-[30px] px-3 min-w-[138px]'
        }`}
      >
        {isNotch &&
          idleMode === 'minimal' &&
          !showIdleWeather &&
          !privacy.cameraActive &&
          !privacy.micActive &&
          !btBatteryDevice && (
            <span
              data-testid="notch-camera-dot"
              aria-hidden="true"
              className="h-2.5 w-2.5 rounded-full bg-[#090d16] ring-1 ring-white/[0.08] shadow-inner"
            />
          )}
        {idleMode !== 'minimal' && (
          <span className="text-[11.5px] font-medium text-white/75 tabular-nums">
            {clockLabel}
          </span>
        )}
        {idleMode === 'clockPulse' && (
          <span className="inline-flex items-center gap-1.5 text-[10.5px] text-white/55 tabular-nums">
            <span className="h-1.5 w-1.5 rounded-full bg-emerald-400 animate-pulse" />
            {systemPulse && <span>{Math.round(systemPulse.cpuPercent)}%</span>}
          </span>
        )}
        {idleMode !== 'minimal' && showIdleWeather && (
          <span aria-hidden="true" className="h-2.5 w-px bg-white/15" />
        )}
        {showIdleWeather && (
          <span
            data-testid="idle-weather-pill"
            title={
              weather
                ? `${weather.location.city} · ${translateWeatherCondition(settings.language, weather.conditionKind, weather.isDay, weather.conditionLabel)}`
                : undefined
            }
            className="inline-flex items-center gap-1 text-[11px] font-medium text-white/85 tabular-nums whitespace-nowrap"
          >
            <WeatherConditionIcon
              kind={weather?.conditionKind ?? 'partlyCloudy'}
              isDay={weather?.isDay ?? true}
              className="h-3.5 w-3.5 shrink-0"
            />
            <span>{idleTempLabel}</span>
          </span>
        )}
        {btBatteryDevice && typeof btBatteryDevice.batteryPercent === 'number' && (
          <span
            data-testid="idle-bt-battery-pill"
            title={`${btBatteryDevice.name}: ${btBatteryDevice.batteryPercent}%`}
            className="inline-flex items-center gap-1 rounded-full bg-sky-500/15 border border-sky-400/25 px-1.5 py-0.2 text-[10px] font-semibold tabular-nums shrink-0"
            style={{ color: getBluetoothBatteryColor(btBatteryDevice.batteryPercent) }}
          >
            <Bluetooth className="h-2.5 w-2.5 text-[#64D2FF] shrink-0" />
            <span>{Math.round(btBatteryDevice.batteryPercent)}%</span>
          </span>
        )}
        <PrivacyDots privacy={privacy} size="sm" />
      </div>
    );
  };

  return (
    <div
      className="island-font w-full flex justify-center pointer-events-none"
      style={
        {
          paddingTop: `${topOffset}px`,
          transform: `scale(${scale})`,
          transformOrigin: 'top center',
          '--island-rim-alpha': String(rimAlpha),
        } as CSSProperties
      }
    >
      <div
        className="flex items-start gap-2"
        onMouseEnter={() => {
          onMouseEnterPill();
        }}
        onMouseLeave={() => {
          onMouseLeavePill();
        }}
      >
        <div
          ref={primaryShellRef}
          data-island-hit="primary"
          data-island-style={settings.style}
          data-island-mode={mode}
          data-island-radius={cornerRadius}
          data-island-ear={isNotch ? NOTCH_EAR_DIP : 0}
          data-idle-faded={isIdleFaded ? 'true' : 'false'}
          onClick={() => {
            if (mode !== 'expanded') {
              if (primaryActivity?.kind === 'Alarm') {
                expand('live');
              } else {
                expand();
              }
            }
          }}
          className={`pointer-events-auto relative overflow-hidden transition-opacity duration-200 ease-out ${
            isNotch ? 'island-notch-surface' : 'island-surface'
          } ${mode !== 'expanded' ? 'cursor-pointer hover:border-white/25' : ''}`}
          style={
            {
              borderRadius: isNotch ? undefined : borderRadiusCss,
              borderColor: isNotch ? undefined : rimAlpha > 0 ? rimColor : 'transparent',
              clipPath: isNotch && notchSize.width > 0 && notchPaths ? `path('${notchPaths.clipPath}')` : undefined,
              boxShadow,
              backgroundColor: '#000000',
              opacity: targetOpacity,
              '--beat-c1': accent,
              '--beat-c2': secondaryAccent,
            } as CSSProperties
          }
        >
          {isNotch && notchPaths && (
            <svg
              data-testid="notch-unified-svg"
              viewBox={`0 0 ${effectiveNotchW} ${effectiveNotchH}`}
              preserveAspectRatio="none"
              aria-hidden="true"
              className="pointer-events-none absolute inset-0 h-full w-full z-20"
            >
              <defs>
                <linearGradient
                  ref={notchGradRef}
                  id={notchGradId}
                  x1="0%"
                  y1="0%"
                  x2="100%"
                  y2="100%"
                >
                  <stop ref={notchStop0Ref} offset="0%" stopColor={showBeatAura ? accent : '#4285f4'} />
                  <stop ref={notchStop1Ref} offset="35%" stopColor={showBeatAura ? secondaryAccent : '#38bdf8'} />
                  <stop ref={notchStop2Ref} offset="70%" stopColor={showBeatAura ? accent : '#8b5cf6'} />
                  <stop ref={notchStop3Ref} offset="100%" stopColor={showBeatAura ? secondaryAccent : '#ec4899'} />
                </linearGradient>
              </defs>
              <path
                d={notchPaths.strokePath}
                fill="none"
                stroke={rimAlpha > 0 ? rimColor : 'none'}
                strokeWidth={rimAlpha > 0.24 ? '1.35' : '1'}
              />
              {showBeatAura && (
                <g data-testid="island-beat-ring" style={{ opacity: 'calc(0.22 + (var(--island-beat, 0) * 0.42))' }}>
                  <path
                    d={notchPaths.strokePath}
                    fill="none"
                    stroke={`url(#${notchGradId})`}
                    strokeWidth="1"
                  />
                </g>
              )}
              {showRgbHalo && (
                <g
                  data-testid="island-rgb-ring"
                  data-rgb-intensity={musicAppDetected ? 'music' : 'idle'}
                >
                  <path
                    d={notchPaths.strokePath}
                    fill="none"
                    stroke={`url(#${notchGradId})`}
                    strokeWidth="1"
                    opacity={musicAppDetected ? 0.38 : 0.24}
                  />
                </g>
              )}
            </svg>
          )}
          {!isNotch && showBeatAura && (
            <div
              aria-hidden="true"
              data-testid="island-beat-ring"
              className="pointer-events-none absolute inset-0 overflow-hidden z-20"
              style={{ borderRadius: borderRadiusCss }}
            >
              <div className="island-beat-sheen" style={{ borderRadius: borderRadiusCss }} />
            </div>
          )}
          {!isNotch && showRgbHalo && (
            <div
              aria-hidden="true"
              data-testid="island-rgb-ring"
              data-rgb-intensity={musicAppDetected ? 'music' : 'idle'}
              className="pointer-events-none absolute inset-0 overflow-hidden z-20"
              style={{ borderRadius: borderRadiusCss }}
            >
              <div
                className="island-rgb-sheen"
                data-rgb-intensity={musicAppDetected ? 'music' : 'idle'}
                style={{
                  borderRadius: borderRadiusCss,
                  opacity: musicAppDetected ? 0.38 : 0.24,
                }}
              />
            </div>
          )}
          {hasMediaBackdrop && (
            <div
              aria-hidden="true"
              data-testid="media-dynamic-backdrop"
              className="pointer-events-none absolute inset-0 overflow-hidden"
              style={{ borderRadius: isNotch ? undefined : borderRadiusCss }}
            >
              {isSafeImageSrc(media?.albumArtDataUrl) && (
                <img
                  src={media.albumArtDataUrl}
                  alt=""
                  className="h-full w-full object-cover blur-2xl saturate-150 transition-opacity duration-500"
                  style={{
                    transform: showBeatAura
                      ? 'scale(calc(1.22 + (var(--island-beat, 0) * 0.14)))'
                      : 'scale(1.25)',
                    opacity: showBeatAura
                      ? 'calc(0.55 + (var(--island-bass, 0) * 0.3))'
                      : 0.65,
                  }}
                />
              )}
              <div
                className="absolute inset-0"
                style={{
                  background: `radial-gradient(circle at 22% 24%, ${hexToRgba(accent, 0.48)}, ${hexToRgba(secondaryAccent, 0.24)} 52%, rgba(6, 6, 12, 0.8) 84%)`,
                }}
              />
            </div>
          )}
          <motion.div
            key={mode}
            initial={{ opacity: 0.85, scale: 0.97, y: -3 }}
            animate={{ opacity: 1, scale: 1, y: 0 }}
            transition={spring}
            className="relative z-10"
            style={
              isNotch
                ? { paddingLeft: `${NOTCH_EAR_DIP}px`, paddingRight: `${NOTCH_EAR_DIP}px` }
                : undefined
            }
          >
            {renderPrimaryBody()}
          </motion.div>
        </div>

        <AnimatePresence>
          {mode === 'split' && secondaryActivity && (
            <div
              key={secondaryActivity.id}
              className="shrink-0 transition-opacity duration-200 ease-out"
              style={{ opacity: targetOpacity }}
            >
              <SplitBubble
                activity={secondaryActivity}
                media={media}
                onCycle={(delta) => cycleSecondary(delta)}
              />
            </div>
          )}
        </AnimatePresence>
      </div>
    </div>
  );
}
