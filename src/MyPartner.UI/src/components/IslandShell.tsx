import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { AnimatePresence, motion, type MotionStyle } from 'framer-motion';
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
  snappy: { type: 'spring', stiffness: 520, damping: 34, mass: 0.75 },
  balanced: { type: 'spring', stiffness: 380, damping: 28, mass: 0.9 },
  soft: { type: 'spring', stiffness: 260, damping: 24, mass: 1.05 },
};

/**
 * Returns the Framer Motion spring physics preset for the configured AnimationFeel.
 */
export function getSpringTransition(feel: AnimationFeel): SpringTransitionConfig {
  return SPRING_PRESETS[feel] ?? SPRING_PRESETS.balanced;
}

const NOTCH_EAR_DIP = 18;

function NotchShoulderEars({
  rimAlpha,
  haloColor,
}: {
  rimAlpha: number;
  haloColor?: string;
}) {
  const strokeColor = haloColor ?? `rgba(255, 255, 255, ${Math.min(1, rimAlpha + 0.04)})`;
  return (
    <>
      <svg
        data-testid="notch-ear-left"
        width="18"
        height="18"
        viewBox="0 0 18 18"
        aria-hidden="true"
        className="pointer-events-none absolute top-0 -left-[18px]"
      >
        <path d="M 0 0 L 18 0 L 18 18 A 18 18 0 0 0 0 0 Z" fill="#000000" />
        <path
          d="M 0 0.75 A 17.25 17.25 0 0 1 17.25 18"
          fill="none"
          stroke={strokeColor}
          strokeWidth="1.25"
        />
      </svg>
      <svg
        data-testid="notch-ear-right"
        width="18"
        height="18"
        viewBox="0 0 18 18"
        aria-hidden="true"
        className="pointer-events-none absolute top-0 -right-[18px]"
      >
        <path d="M 0 0 L 18 0 A 18 18 0 0 0 0 18 Z" fill="#000000" />
        <path
          d="M 18 0.75 A 17.25 17.25 0 0 0 0.75 18"
          fill="none"
          stroke={strokeColor}
          strokeWidth="1.25"
        />
      </svg>
    </>
  );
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
  const systemPulse = useIslandStore((s) => s.systemPulse);
  const weather = useIslandStore((s) => s.weather);
  const privacyMode = useIslandStore((s) => s.privacyMode);

  const onMouseEnterPill = useIslandStore((s) => s.onMouseEnterPill);
  const onMouseLeavePill = useIslandStore((s) => s.onMouseLeavePill);
  const expand = useIslandStore((s) => s.expand);
  const collapse = useIslandStore((s) => s.collapse);
  const cycleSecondary = useIslandStore((s) => s.cycleSecondary);

  const [clockLabel, setClockLabel] = useState(() => formatIdleTime(new Date()));
  const [isHovered, setIsHovered] = useState(false);
  const primaryShellRef = useRef<HTMLDivElement | null>(null);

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
        if (state.isAiOverlayOpen) {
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

  if (mode === 'hidden') {
    return null;
  }

  const isNotch = settings.style === 'notch';
  const rimAlpha = Math.max(0, Math.min(1, settings.rimIntensity / 100));
  const rimColor = `rgba(255, 255, 255, ${rimAlpha})`;
  const scale = Math.max(0.85, Math.min(1.3, settings.scalePercent / 100));
  const topOffset = isNotch ? 0 : Math.max(0, settings.topMarginPx);
  const spring = getSpringTransition(settings.animationFeel);

  const isMediaPlaying = media?.status === 'playing';
  const showBeatAura = isMediaPlaying && settings.musicBeatAuraEnabled;
  const showRgbHalo =
    !showBeatAura &&
    (settings.rgbHaloMode === 'always' ||
      (settings.rgbHaloMode === 'idleAndMusic' && (mode === 'idle' || musicAppDetected)) ||
      (settings.rgbHaloMode === 'musicOnly' && musicAppDetected));
  const hasMediaBackdrop =
    Boolean(media && media.status !== 'stopped') &&
    (mode === 'compact' || mode === 'split' || mode === 'expanded') &&
    (Boolean(isSafeImageSrc(media?.albumArtDataUrl)) || settings.ambientGlow);
  const boxShadow = getIslandShadow(accent, settings.ambientGlow, isMediaPlaying);
  const isIdleFaded = mode === 'idle' && settings.idleFadeEnabled && !isHovered;
  const activeOpacity = Math.max(0.2, Math.min(1, settings.activeOpacityPercent / 100));
  const idleOpacity = Math.max(0.05, Math.min(1, settings.idleOpacityPercent / 100));
  const targetOpacity = isIdleFaded
    ? showRgbHalo && musicAppDetected
      ? Math.max(idleOpacity, 0.42)
      : idleOpacity
    : activeOpacity;

  const cornerRadius =
    mode === 'expanded' ? (isNotch ? 22 : 28) : isNotch ? 16 : 22;

  const borderRadiusCss = isNotch
    ? `0px 0px ${cornerRadius}px ${cornerRadius}px`
    : `${cornerRadius}px`;

  const earHaloColor = showBeatAura
    ? hexToRgba(accent, 0.65)
    : showRgbHalo
      ? musicAppDetected
        ? 'rgba(167, 139, 250, 0.68)'
        : 'rgba(125, 211, 252, 0.44)'
      : undefined;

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
        {isNotch && idleMode === 'minimal' && !showIdleWeather && !privacy.cameraActive && !privacy.micActive && (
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
          setIsHovered(true);
          onMouseEnterPill();
        }}
        onMouseLeave={() => {
          setIsHovered(false);
          onMouseLeavePill();
        }}
      >
        <motion.div
          ref={primaryShellRef}
          layout
          transition={{ layout: spring }}
          data-island-hit="primary"
          data-island-style={settings.style}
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
          className={`pointer-events-auto relative transition-opacity duration-200 ease-out ${
            isNotch ? 'island-notch-surface' : 'island-surface'
          } ${mode !== 'expanded' ? 'cursor-pointer hover:border-white/25' : ''}`}
          style={
            {
              borderRadius: borderRadiusCss,
              borderColor: rimColor,
              boxShadow,
              backgroundColor: '#000000',
              opacity: targetOpacity,
              '--beat-c1': accent,
              '--beat-c2': secondaryAccent,
            } as MotionStyle
          }
        >
          {isNotch && <NotchShoulderEars rimAlpha={rimAlpha} haloColor={earHaloColor} />}
          {showBeatAura && (
            <div
              aria-hidden="true"
              data-testid="island-beat-ring"
              data-notch={isNotch ? 'true' : 'false'}
              className="island-beat-ring z-20"
              style={{ borderRadius: borderRadiusCss }}
            />
          )}
          {showRgbHalo && (
            <div
              aria-hidden="true"
              data-testid="island-rgb-ring"
              data-notch={isNotch ? 'true' : 'false'}
              data-rgb-intensity={musicAppDetected ? 'music' : 'idle'}
              className="island-rgb-ring z-20"
              style={{
                borderRadius: borderRadiusCss,
                opacity: musicAppDetected ? 0.92 : 0.56,
              }}
            />
          )}
          {hasMediaBackdrop && (
            <div
              aria-hidden="true"
              data-testid="media-dynamic-backdrop"
              className="pointer-events-none absolute inset-0 overflow-hidden"
              style={{ borderRadius: borderRadiusCss }}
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
          <div className="relative z-10">{renderPrimaryBody()}</div>
        </motion.div>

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
