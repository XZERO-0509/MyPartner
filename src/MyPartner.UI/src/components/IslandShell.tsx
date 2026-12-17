import { useEffect, useState, type CSSProperties } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import type { AnimationFeel } from '../bridge/types';
import { focusEngineStore } from '../state/focusEngine';
import { islandStore, useIslandStore } from '../state/islandStore';
import { getIslandShadow, hexToRgba, isSafeImageSrc } from '../utils/colorExtract';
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

function NotchShoulderEars({ rimAlpha }: { rimAlpha: number }) {
  const strokeColor = `rgba(255, 255, 255, ${rimAlpha})`;
  return (
    <>
      <svg
        data-testid="notch-ear-left"
        width="12"
        height="12"
        viewBox="0 0 12 12"
        aria-hidden="true"
        className="pointer-events-none absolute top-0 -left-[12px]"
      >
        <path d="M 0 0 L 12 0 L 12 12 A 12 12 0 0 0 0 0 Z" fill="#000000" />
        <path
          d="M 0 0.5 A 11.5 11.5 0 0 1 11.5 12"
          fill="none"
          stroke={strokeColor}
          strokeWidth="1"
        />
      </svg>
      <svg
        data-testid="notch-ear-right"
        width="12"
        height="12"
        viewBox="0 0 12 12"
        aria-hidden="true"
        className="pointer-events-none absolute top-0 -right-[12px]"
      >
        <path d="M 0 0 L 12 0 A 12 12 0 0 0 0 12 Z" fill="#000000" />
        <path
          d="M 12 0.5 A 11.5 11.5 0 0 0 0.5 12"
          fill="none"
          stroke={strokeColor}
          strokeWidth="1"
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
  const hasMediaBackdrop =
    Boolean(media && media.status !== 'stopped') &&
    (mode === 'compact' || mode === 'split' || mode === 'expanded') &&
    (Boolean(isSafeImageSrc(media?.albumArtDataUrl)) || settings.ambientGlow);
  const boxShadow = getIslandShadow(accent, settings.ambientGlow, isMediaPlaying);
  const isIdleFaded = mode === 'idle' && settings.idleFadeEnabled && !isHovered;
  const activeOpacity = Math.max(0.2, Math.min(1, settings.activeOpacityPercent / 100));
  const idleOpacity = Math.max(0.05, Math.min(1, settings.idleOpacityPercent / 100));
  const targetOpacity = isIdleFaded ? idleOpacity : activeOpacity;

  const cornerRadius =
    mode === 'expanded' ? (isNotch ? 24 : 28) : isNotch ? 18 : 22;

  const borderRadiusCss = isNotch
    ? `0px 0px ${cornerRadius}px ${cornerRadius}px`
    : `${cornerRadius}px`;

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
        className={`flex items-center justify-center gap-2 px-3 h-[32px] ${
          idleMode === 'minimal' && !showIdleWeather ? 'min-w-[126px]' : 'min-w-[138px]'
        }`}
      >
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
          layout
          transition={{ layout: spring }}
          data-island-hit="primary"
          data-island-style={settings.style}
          data-island-radius={cornerRadius}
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
          style={{
            borderRadius: borderRadiusCss,
            borderColor: rimColor,
            boxShadow,
            backgroundColor: '#000000',
            opacity: targetOpacity,
          }}
        >
          {isNotch && <NotchShoulderEars rimAlpha={rimAlpha} />}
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
                  className="h-full w-full object-cover scale-125 blur-2xl saturate-150 opacity-65 transition-opacity duration-500"
                />
              )}
              <div
                className="absolute inset-0"
                style={{
                  background: `radial-gradient(circle at 22% 24%, ${hexToRgba(accent, 0.48)}, rgba(6, 6, 12, 0.78) 78%)`,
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
