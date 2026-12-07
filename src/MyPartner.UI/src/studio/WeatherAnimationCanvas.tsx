import type { WeatherConditionKind } from '../bridge/types';

export interface WeatherAnimationCanvasProps {
  conditionKind: WeatherConditionKind | string;
  isDay: boolean;
  isLight: boolean;
}

const RAIN_DROPS = Array.from({ length: 34 }, (_, idx) => ({
  id: idx,
  left: `${(idx * 3.1 + (idx % 5) * 1.7) % 100}%`,
  delay: `${-((idx * 0.23) % 1.8).toFixed(2)}s`,
  duration: `${(0.75 + (idx % 5) * 0.14).toFixed(2)}s`,
  height: idx % 3 === 0 ? 34 : 22,
  opacity: idx % 2 === 0 ? 0.55 : 0.35,
}));

const DRIZZLE_DROPS = RAIN_DROPS.slice(0, 18).map((d) => ({
  ...d,
  duration: `${(parseFloat(d.duration) + 0.55).toFixed(2)}s`,
  height: 14,
  opacity: 0.35,
}));

const SNOW_FLAKES = Array.from({ length: 24 }, (_, idx) => ({
  id: idx,
  left: `${(idx * 4.3 + (idx % 3) * 2.5) % 100}%`,
  delay: `${-((idx * 0.45) % 5).toFixed(2)}s`,
  duration: `${(4.2 + (idx % 5) * 0.9).toFixed(2)}s`,
  size: idx % 3 === 0 ? 7 : 4,
}));

const NIGHT_STARS = Array.from({ length: 20 }, (_, idx) => ({
  id: idx,
  left: `${(idx * 5.2 + 3) % 96}%`,
  top: `${(idx * 3.7 + 5) % 52}%`,
  delay: `${(idx * 0.35).toFixed(2)}s`,
  duration: `${(2.2 + (idx % 4) * 0.7).toFixed(2)}s`,
  size: idx % 3 === 0 ? 3 : 2,
}));

export function WeatherAnimationCanvas({
  conditionKind,
  isDay,
  isLight,
}: WeatherAnimationCanvasProps) {
  const kind = conditionKind || 'partlyCloudy';
  const showSun = (kind === 'clear' || kind === 'partlyCloudy') && isDay;
  const showMoonStars = (kind === 'clear' || kind === 'partlyCloudy') && !isDay;
  const showClouds =
    kind === 'partlyCloudy' || kind === 'cloudy' || kind === 'rain' || kind === 'drizzle' || kind === 'thunderstorm';
  const showHeavyClouds = kind === 'cloudy' || kind === 'rain' || kind === 'thunderstorm';
  const showRain = kind === 'rain' || kind === 'thunderstorm';
  const showDrizzle = kind === 'drizzle';
  const showSnow = kind === 'snow';
  const showFog = kind === 'fog';
  const showLightning = kind === 'thunderstorm';

  const ambientTint =
    kind === 'clear' && isDay
      ? isLight
        ? 'radial-gradient(circle at 82% 16%, rgba(251, 191, 36, 0.28), rgba(56, 189, 248, 0.14) 52%, transparent 82%)'
        : 'radial-gradient(circle at 82% 16%, rgba(245, 158, 11, 0.22), rgba(14, 165, 233, 0.12) 54%, transparent 82%)'
      : kind === 'clear' && !isDay
        ? 'radial-gradient(circle at 80% 18%, rgba(99, 102, 241, 0.26), rgba(15, 23, 42, 0.24) 60%, transparent 88%)'
        : kind === 'thunderstorm'
          ? 'linear-gradient(180deg, rgba(30, 41, 59, 0.34), rgba(15, 23, 42, 0.22) 60%, transparent)'
          : kind === 'rain' || kind === 'drizzle'
            ? 'linear-gradient(180deg, rgba(51, 65, 85, 0.28), rgba(14, 116, 144, 0.14) 60%, transparent)'
            : kind === 'cloudy' || kind === 'fog'
              ? 'linear-gradient(180deg, rgba(148, 163, 184, 0.26), rgba(100, 116, 139, 0.12) 65%, transparent)'
              : 'radial-gradient(circle at 80% 18%, rgba(56, 189, 248, 0.22), rgba(148, 163, 184, 0.12) 55%, transparent)';

  return (
    <div
      data-testid="weather-animation-canvas"
      data-weather-condition={kind}
      data-weather-day={isDay ? 'day' : 'night'}
      aria-hidden="true"
      className="pointer-events-none absolute inset-0 overflow-hidden rounded-[22px]"
      style={{ backgroundImage: ambientTint }}
    >
      {showSun && (
        <div className="absolute -top-10 -right-8 h-52 w-52">
          <div
            className="mp-sun-orb h-full w-full rounded-full"
            style={{
              background:
                'radial-gradient(circle, rgba(253, 224, 71, 0.72) 0%, rgba(251, 191, 36, 0.28) 46%, rgba(251, 146, 60, 0) 72%)',
            }}
          />
        </div>
      )}

      {showMoonStars && (
        <>
          <div
            className="absolute top-6 right-10 h-16 w-16 rounded-full"
            style={{
              background:
                'radial-gradient(circle at 35% 35%, rgba(226, 232, 240, 0.8), rgba(148, 163, 184, 0.18) 65%, transparent 78%)',
              boxShadow: '0 0 32px rgba(199, 210, 254, 0.32)',
            }}
          />
          {NIGHT_STARS.map((star) => (
            <span
              key={star.id}
              className="mp-star-dot absolute rounded-full bg-white"
              style={{
                left: star.left,
                top: star.top,
                width: `${star.size}px`,
                height: `${star.size}px`,
                animationDelay: star.delay,
                animationDuration: star.duration,
              }}
            />
          ))}
        </>
      )}

      {showClouds && (
        <div className="absolute inset-x-0 top-0 h-44 overflow-hidden">
          <div
            className="mp-cloud-layer absolute top-3 left-[6%] h-20 w-72 rounded-full"
            style={{
              animationDuration: showHeavyClouds ? '16s' : '24s',
              background: isLight
                ? 'radial-gradient(ellipse at center, rgba(255, 255, 255, 0.62), rgba(203, 213, 225, 0.18) 68%, transparent 74%)'
                : 'radial-gradient(ellipse at center, rgba(203, 213, 225, 0.26), rgba(71, 85, 105, 0.12) 68%, transparent 74%)',
            }}
          />
          <div
            className="mp-cloud-layer absolute top-10 left-[46%] h-24 w-80 rounded-full"
            style={{
              animationDelay: '-7s',
              animationDuration: showHeavyClouds ? '20s' : '29s',
              background: isLight
                ? 'radial-gradient(ellipse at center, rgba(241, 245, 249, 0.56), rgba(148, 163, 184, 0.2) 68%, transparent 74%)'
                : 'radial-gradient(ellipse at center, rgba(148, 163, 184, 0.24), rgba(51, 65, 85, 0.1) 68%, transparent 74%)',
            }}
          />
          {showHeavyClouds && (
            <div
              className="mp-cloud-layer absolute -top-2 left-[24%] h-28 w-96 rounded-full"
              style={{
                animationDelay: '-3s',
                animationDuration: '14s',
                background:
                  'radial-gradient(ellipse at center, rgba(100, 116, 139, 0.34), rgba(51, 65, 85, 0.12) 70%, transparent 76%)',
              }}
            />
          )}
        </div>
      )}

      {showFog && (
        <div className="absolute inset-0">
          <div
            className="mp-cloud-layer absolute top-[22%] -left-[10%] h-20 w-[120%] rounded-full"
            style={{
              animationDuration: '18s',
              background:
                'linear-gradient(90deg, transparent, rgba(226, 232, 240, 0.28), rgba(203, 213, 225, 0.2), transparent)',
            }}
          />
          <div
            className="mp-cloud-layer absolute top-[55%] -left-[10%] h-24 w-[120%] rounded-full"
            style={{
              animationDelay: '-8s',
              animationDuration: '23s',
              background:
                'linear-gradient(90deg, transparent, rgba(203, 213, 225, 0.24), rgba(226, 232, 240, 0.16), transparent)',
            }}
          />
        </div>
      )}

      {(showRain || showDrizzle) && (
        <div className="absolute inset-0 overflow-hidden">
          {(showRain ? RAIN_DROPS : DRIZZLE_DROPS).map((drop) => (
            <span
              key={drop.id}
              className="mp-rain-drop absolute top-0 w-[1.5px] rounded-full"
              style={{
                left: drop.left,
                height: `${drop.height}px`,
                animationDelay: drop.delay,
                animationDuration: drop.duration,
                opacity: drop.opacity,
                background: isLight
                  ? 'linear-gradient(180deg, rgba(14, 165, 233, 0), rgba(2, 132, 199, 0.85))'
                  : 'linear-gradient(180deg, rgba(125, 211, 252, 0), rgba(186, 230, 253, 0.85))',
              }}
            />
          ))}
        </div>
      )}

      {showSnow && (
        <div className="absolute inset-0 overflow-hidden">
          {SNOW_FLAKES.map((flake) => (
            <span
              key={flake.id}
              className="mp-snow-flake absolute top-0 rounded-full bg-white/85"
              style={{
                left: flake.left,
                width: `${flake.size}px`,
                height: `${flake.size}px`,
                animationDelay: flake.delay,
                animationDuration: flake.duration,
              }}
            />
          ))}
        </div>
      )}

      {showLightning && (
        <div
          className="mp-lightning-overlay absolute inset-0"
          style={{
            background:
              'radial-gradient(circle at 60% 20%, rgba(224, 242, 254, 0.72), rgba(125, 211, 252, 0.12) 60%, transparent 80%)',
          }}
        />
      )}
    </div>
  );
}
