import { useEffect, useState } from 'react';
import {
  CalendarClock,
  Check,
  CheckCircle2,
  Square,
  Umbrella,
  X,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { CalendarOccurrence, ChecklistItem } from '../bridge/types';
import { useI18n } from '../i18n/translations';
import { translateWeatherCondition } from '../i18n/workspaceTranslations';
import { useIslandStore } from '../state/islandStore';
import { WeatherConditionIcon } from '../studio/WeatherWorkspaceView';
import { formatLocalDateKey, formatTimeShort } from '../utils/formatters';

const DISMISS_STORAGE_KEY = 'mypartner:briefingDismissedDate';

function readDismissedToday(todayKey: string): boolean {
  try {
    return window.localStorage?.getItem(DISMISS_STORAGE_KEY) === todayKey;
  } catch {
    return false;
  }
}

export function isBriefingDismissedToday(date = new Date()): boolean {
  return readDismissedToday(formatLocalDateKey(date));
}

export interface MorningBriefingCardProps {
  onVisibilityChange?: (visible: boolean) => void;
}

export function MorningBriefingCard({ onVisibilityChange }: MorningBriefingCardProps = {}) {
  const tr = useI18n();
  const weather = useIslandStore((s) => s.weather);
  const weatherUnit = useIslandStore((s) => s.settings.weatherUnit);
  const language = useIslandStore((s) => s.settings.language);
  const moduleCalendarEnabled = useIslandStore((s) => s.settings.moduleCalendarEnabled);
  const moduleNotesEnabled = useIslandStore((s) => s.settings.moduleNotesEnabled);
  const setActiveTab = useIslandStore((s) => s.setActiveTab);

  const todayKey = formatLocalDateKey(new Date());
  const [dismissed, setDismissed] = useState(() => readDismissedToday(todayKey));
  const [todayEvents, setTodayEvents] = useState<CalendarOccurrence[]>([]);
  const [tasks, setTasks] = useState<ChecklistItem[]>([]);

  useEffect(() => {
    onVisibilityChange?.(!dismissed);
  }, [dismissed, onVisibilityChange]);

  useEffect(() => {
    if (dismissed) {
      return;
    }

    let cancelled = false;
    const now = new Date();
    const startOfDay = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 0, 0, 0);
    const endOfDay = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 23, 59, 59);

    const loadBriefing = async () => {
      try {
        const [calRes, checkRes] = await Promise.all([
          moduleCalendarEnabled
            ? hostBridge
                .send('data:crud', {
                  entity: 'calendar',
                  action: 'occurrences',
                  from: startOfDay.toISOString(),
                  to: endOfDay.toISOString(),
                })
                .catch(() => null)
            : Promise.resolve(null),
          moduleNotesEnabled
            ? hostBridge
                .send('data:crud', {
                  entity: 'checklist',
                  action: 'list',
                })
                .catch(() => null)
            : Promise.resolve(null),
        ]);

        if (cancelled) {
          return;
        }
        if (calRes?.ok && Array.isArray(calRes.data)) {
          setTodayEvents(calRes.data as CalendarOccurrence[]);
        }
        if (checkRes?.ok && Array.isArray(checkRes.data)) {
          setTasks(checkRes.data as ChecklistItem[]);
        }
      } catch {
        // Ignore bridge errors cleanly.
      }
    };

    void loadBriefing();
    return () => {
      cancelled = true;
    };
  }, [dismissed, moduleCalendarEnabled, moduleNotesEnabled]);

  const handleDismiss = () => {
    try {
      window.localStorage?.setItem(DISMISS_STORAGE_KEY, todayKey);
    } catch {
      // Ignore storage errors.
    }
    setDismissed(true);
  };

  const handleReopen = () => {
    try {
      window.localStorage?.removeItem(DISMISS_STORAGE_KEY);
    } catch {
      // Ignore storage errors.
    }
    setDismissed(false);
  };

  const handleCompleteTask = async (task: ChecklistItem) => {
    setTasks((prev) =>
      prev.map((t) => (t.id === task.id ? { ...t, completed: true } : t)),
    );
    await hostBridge
      .send('data:crud', {
        entity: 'checklist',
        action: 'update',
        id: task.id,
        text: task.text,
        completed: true,
        sortOrder: task.sortOrder,
      })
      .catch(() => {});
  };

  if (dismissed) {
    return (
      <div className="flex justify-end">
        <button
          type="button"
          data-testid="briefing-reopen-btn"
          onClick={handleReopen}
          className="inline-flex items-center gap-1.5 rounded-full border border-white/10 bg-white/[0.04] hover:bg-white/[0.09] px-2.5 py-0.5 text-[10.5px] font-medium text-white/70 hover:text-white transition-colors"
        >
          <WeatherConditionIcon
            kind={weather?.conditionKind ?? 'partlyCloudy'}
            isDay={weather?.isDay ?? true}
            className="h-3 w-3"
          />
          <span>{tr('briefing.show')}</span>
        </button>
      </div>
    );
  }

  const hour = new Date().getHours();
  const greetingKey =
    hour >= 5 && hour < 12
      ? 'briefing.morning'
      : hour >= 12 && hour < 17
        ? 'briefing.afternoon'
        : hour >= 17 && hour < 21
          ? 'briefing.evening'
          : 'briefing.night';

  const todayPrecipProb = weather?.daily[0]?.precipitationProbabilityMax ?? 0;
  const rainLikely =
    Boolean(weather) &&
    (weather!.rainMm > 0 ||
      todayPrecipProb >= 40 ||
      weather!.conditionKind === 'rain' ||
      weather!.conditionKind === 'drizzle' ||
      weather!.conditionKind === 'thunderstorm');

  const tempLabel = weather
    ? `${Math.round(weatherUnit === 'F' ? weather.temperatureC * 1.8 + 32 : weather.temperatureC)}°${weatherUnit}`
    : null;

  const upcomingToday = todayEvents
    .slice()
    .sort((a, b) => new Date(a.startAt).getTime() - new Date(b.startAt).getTime())
    .slice(0, 2);

  const pendingTasks = tasks.filter((t) => !t.completed);
  const topPendingTasks = pendingTasks.slice(0, 2);

  return (
    <div
      data-testid="morning-briefing-card"
      className="rounded-2xl border border-sky-400/20 bg-gradient-to-br from-sky-500/[0.10] via-white/[0.04] to-indigo-500/[0.08] p-2.5 space-y-2"
    >
      <div className="flex items-center justify-between gap-2">
        <button
          type="button"
          data-testid="briefing-weather-btn"
          onClick={() =>
            void hostBridge.send('app:openAiStudio', { initialView: 'weather' }).catch(() => {})
          }
          className="cursor-pointer flex items-center gap-2 min-w-0 text-left hover:opacity-90 transition-opacity"
        >
          <WeatherConditionIcon
            kind={weather?.conditionKind ?? 'partlyCloudy'}
            isDay={weather?.isDay ?? true}
            className="h-4 w-4 shrink-0"
          />
          <div className="min-w-0">
            <div className="text-[11.5px] font-semibold text-white truncate">
              {tr(greetingKey)}
              {tempLabel ? ` · ${tempLabel}` : ''}
            </div>
            <div className="text-[10px] text-white/60 truncate">
              {weather
                ? `${weather.location.city} · ${translateWeatherCondition(language, weather.conditionKind, weather.isDay, weather.conditionLabel)}`
                : tr('briefing.title')}
            </div>
          </div>
        </button>

        <div className="flex items-center gap-1.5 shrink-0">
          {rainLikely && (
            <span
              data-testid="briefing-rain-alert"
              className="inline-flex items-center gap-1 rounded-full border border-sky-400/35 bg-sky-500/20 px-2 py-0.5 text-[9.5px] font-medium text-sky-200"
            >
              <Umbrella className="h-2.5 w-2.5" />
              <span>{tr('briefing.rainAlert')}</span>
            </span>
          )}
          <button
            type="button"
            aria-label={tr('briefing.dismiss')}
            title={tr('briefing.dismiss')}
            onClick={handleDismiss}
            className="rounded-full p-1 text-white/45 hover:text-white hover:bg-white/10"
          >
            <X className="h-3 w-3" />
          </button>
        </div>
      </div>

      {/* Compact Today's Agenda + Pending Tasks summary */}
      <div className="grid grid-cols-2 gap-1.5 text-[10.5px]">
        <button
          type="button"
          onClick={() => setActiveTab('agenda')}
          className="rounded-xl border border-white/10 bg-black/25 hover:bg-black/40 px-2.5 py-1.5 text-left transition-colors min-w-0"
        >
          <div className="flex items-center gap-1 text-[9.5px] font-semibold uppercase tracking-wide text-sky-300/85">
            <CalendarClock className="h-3 w-3" />
            <span>{tr('tab.agenda')}</span>
          </div>
          {upcomingToday.length > 0 ? (
            <div className="mt-0.5 space-y-0.5">
              {upcomingToday.map((occ) => (
                <div key={`${occ.event.id}-${occ.startAt}`} className="truncate text-white/85 tabular-nums">
                  <span className="text-white/55">{formatTimeShort(occ.startAt)}</span> {occ.event.title}
                </div>
              ))}
            </div>
          ) : (
            <div className="mt-0.5 truncate text-white/45">{tr('briefing.noAgenda')}</div>
          )}
        </button>

        <div className="rounded-xl border border-white/10 bg-black/25 px-2.5 py-1.5 min-w-0">
          <div className="flex items-center justify-between text-[9.5px] font-semibold uppercase tracking-wide text-emerald-300/85">
            <button
              type="button"
              onClick={() => setActiveTab('notes')}
              className="inline-flex items-center gap-1 hover:underline"
            >
              <CheckCircle2 className="h-3 w-3" />
              <span>
                {pendingTasks.length > 0
                  ? `${pendingTasks.length} ${tr('briefing.tasksLeft')}`
                  : tr('briefing.tasksTitle')}
              </span>
            </button>
          </div>
          {topPendingTasks.length > 0 ? (
            <div className="mt-0.5 space-y-0.5">
              {topPendingTasks.map((task) => (
                <button
                  key={task.id}
                  type="button"
                  aria-label={`Complete briefing task ${task.text}`}
                  onClick={() => void handleCompleteTask(task)}
                  className="w-full flex items-center gap-1.5 text-left text-white/85 hover:text-white group"
                >
                  <Square className="h-2.5 w-2.5 shrink-0 text-white/45 group-hover:text-emerald-400" />
                  <span className="truncate">{task.text}</span>
                </button>
              ))}
            </div>
          ) : (
            <div className="mt-0.5 inline-flex items-center gap-1 text-emerald-300/75">
              <Check className="h-3 w-3" />
              <span className="truncate">{tr('briefing.allDone')}</span>
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
