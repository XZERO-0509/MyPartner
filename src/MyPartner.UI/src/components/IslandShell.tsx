import { useEffect, useState, type CSSProperties } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import type { AnimationFeel } from '../bridge/types';
import { focusEngineStore } from '../state/focusEngine';
import { useIslandStore } from '../state/islandStore';
import { getIslandShadow } from '../utils/colorExtract';
import { CompactView } from './CompactView';
import { ExpandedCard } from './ExpandedCard';
import {
  PrivacyDots,
  syncCachedVolume,
  useResolvedMediaAccent,
} from './shared/IslandPrimitives';
import { SplitBubble } from './SplitBubble';
import { TransientToast } from './TransientToast';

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

function formatIdleTime(date: Date): string {
  return date.toLocaleTimeString([], {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  });
}

export function IslandShell() {
  const mode = useIslandStore((s) => s.mode);
  const settings = useIslandStore((s) => s.settings);
  const primaryActivity = useIslandStore((s) => s.primaryActivity);
  const secondaryActivity = useIslandStore((s) => s.secondaryActivity);
  const transient = useIslandStore((s) => s.transient);
  const media = useIslandStore((s) => s.media);
  const privacy = useIslandStore((s) => s.privacy);
  const systemPulse = useIslandStore((s) => s.systemPulse);
  const privacyMode = useIslandStore((s) => s.privacyMode);

  const onMouseEnterPill = useIslandStore((s) => s.onMouseEnterPill);
  const onMouseLeavePill = useIslandStore((s) => s.onMouseLeavePill);
  const expand = useIslandStore((s) => s.expand);
  const collapse = useIslandStore((s) => s.collapse);
  const cycleSecondary = useIslandStore((s) => s.cycleSecondary);

  const [clockLabel, setClockLabel] = useState(() => formatIdleTime(new Date()));

  useEffect(() => {
    focusEngineStore.getState().syncIdleSettingsDurations();
  }, [
    settings.pomodoroFocusMinutes,
    settings.pomodoroShortBreakMinutes,
    settings.pomodoroLongBreakMinutes,
  ]);

  useEffect(() => {
    if (transient?.kind === 'volume') {
      syncCachedVolume(transient.value);
    }
  }, [transient]);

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
        collapse();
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
  const boxShadow = getIslandShadow(accent, settings.ambientGlow, isMediaPlaying);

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
      return (
        <CompactView
          activity={primaryActivity}
          media={media}
          privacy={privacy}
          ambientGlow={settings.ambientGlow}
        />
      );
    }

    // Idle mode
    const idleMode = settings.idleDisplay;
    return (
      <div
        className={`flex items-center justify-center gap-2 px-3 h-[32px] ${
          idleMode === 'minimal' ? 'min-w-[126px]' : 'min-w-[138px]'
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
        onMouseEnter={() => onMouseEnterPill()}
        onMouseLeave={() => onMouseLeavePill()}
      >
        <motion.div
          layout
          transition={spring}
          data-island-hit="primary"
          data-island-style={settings.style}
          data-island-radius={cornerRadius}
          onClick={() => {
            if (mode !== 'expanded') {
              expand();
            }
          }}
          className={`pointer-events-auto relative ${
            isNotch ? 'island-notch-surface' : 'island-surface'
          } ${mode !== 'expanded' ? 'cursor-pointer' : ''}`}
          style={{
            borderRadius: borderRadiusCss,
            borderColor: rimColor,
            boxShadow,
            backgroundColor: '#000000',
          }}
        >
          {isNotch && <NotchShoulderEars rimAlpha={rimAlpha} />}
          {renderPrimaryBody()}
        </motion.div>

        <AnimatePresence>
          {mode === 'split' && secondaryActivity && (
            <SplitBubble
              key={secondaryActivity.id}
              activity={secondaryActivity}
              media={media}
              onCycle={(delta) => cycleSecondary(delta)}
            />
          )}
        </AnimatePresence>
      </div>
    </div>
  );
}
