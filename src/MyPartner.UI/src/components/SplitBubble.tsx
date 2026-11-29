import type { MouseEvent, WheelEvent } from 'react';
import { motion } from 'framer-motion';
import {
  Activity,
  AlarmClock,
  BellRing,
  CalendarClock,
  Timer,
} from 'lucide-react';
import type { LiveActivity, MediaStatePayload } from '../bridge/types';
import { AlbumArtThumb } from './shared/IslandPrimitives';

export interface SplitBubbleProps {
  activity: LiveActivity;
  media: MediaStatePayload | null;
  onCycle: (delta: number) => void;
}

export function SplitBubble({ activity, media, onCycle }: SplitBubbleProps) {
  const handleClick = (e: MouseEvent<HTMLButtonElement>) => {
    e.stopPropagation();
    onCycle(1);
  };

  const handleWheel = (e: WheelEvent<HTMLButtonElement>) => {
    e.stopPropagation();
    onCycle(e.deltaY >= 0 ? 1 : -1);
  };

  const renderBadge = () => {
    switch (activity.kind) {
      case 'Media':
        return <AlbumArtThumb media={media} sizePx={22} />;
      case 'Pomodoro':
      case 'Timer':
      case 'Stopwatch': {
        const mins =
          activity.remainingSeconds !== null && activity.remainingSeconds !== undefined
            ? Math.max(1, Math.ceil(activity.remainingSeconds / 60))
            : null;
        return mins !== null && mins <= 99 ? (
          <span className="text-[11px] font-semibold tabular-nums text-[#FF9F0A]">
            {mins}m
          </span>
        ) : (
          <Timer className="h-4 w-4 text-[#FF9F0A]" />
        );
      }
      case 'Alarm':
        return <AlarmClock className="h-4 w-4 text-[#FF453A]" />;
      case 'Reminder':
        return <BellRing className="h-4 w-4 text-[#FF9F0A]" />;
      case 'Agenda':
        return <CalendarClock className="h-4 w-4 text-[#0A84FF]" />;
      default:
        return <Activity className="h-4 w-4 text-emerald-400" />;
    }
  };

  return (
    <motion.button
      type="button"
      data-island-hit="secondary"
      data-island-radius="18"
      onClick={handleClick}
      onWheel={handleWheel}
      aria-label={`Secondary activity: ${activity.title}. Click or scroll to cycle`}
      title={`${activity.title} (click or scroll to switch)`}
      initial={{ scale: 0.65, opacity: 0, x: -12 }}
      animate={{ scale: 1, opacity: 1, x: 0 }}
      exit={{ scale: 0.65, opacity: 0, x: -12 }}
      whileHover={{ scale: 1.07 }}
      whileTap={{ scale: 0.94 }}
      className="pointer-events-auto island-surface flex h-[36px] w-[36px] items-center justify-center rounded-full shadow-[0_8px_22px_rgba(0,0,0,0.55)] cursor-pointer shrink-0 focus:outline-none"
    >
      {renderBadge()}
    </motion.button>
  );
}
