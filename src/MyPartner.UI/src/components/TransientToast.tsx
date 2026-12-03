import {
  AlarmClock,
  Battery,
  BatteryCharging,
  Bell,
  Bluetooth,
  Droplets,
  Keyboard,
  ShieldAlert,
  Sun,
  Volume2,
  VolumeX,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { TransientHudItem } from '../bridge/types';
import { useI18n } from '../i18n/translations';
import { islandStore } from '../state/islandStore';

export interface TransientToastProps {
  item: TransientHudItem;
  privacyMode?: boolean;
}

function clampPercent(value?: number): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) {
    return 0;
  }
  const normalized = value <= 1 ? value * 100 : value;
  return Math.round(Math.max(0, Math.min(100, normalized)));
}

export function TransientToast({ item, privacyMode = false }: TransientToastProps) {
  const tr = useI18n();
  if (item.kind === 'volume' || item.kind === 'brightness') {
    const pct = clampPercent(item.value);
    const isVolume = item.kind === 'volume';
    const isMuted = isVolume && Boolean(item.muted);
    const labelText = item.label ?? (isMuted ? tr('toast.muted') : `${pct}%`);

    return (
      <div className="flex items-center justify-between gap-3 px-3.5 h-[44px] min-w-[260px] max-w-[320px]">
        <div className="flex items-center gap-2 shrink-0">
          {isVolume ? (
            isMuted ? (
              <VolumeX className="h-4 w-4 text-[#FF453A]" />
            ) : (
              <Volume2 className="h-4 w-4 text-white" />
            )
          ) : (
            <Sun className="h-4 w-4 text-[#FFD60A]" />
          )}
          <span className="text-[12px] font-medium text-white/90">
            {isVolume ? tr('toast.volume') : tr('toast.brightness')}
          </span>
        </div>

        <div className="flex items-center gap-2.5 flex-1 min-w-[90px]">
          <div className="h-1.5 flex-1 rounded-full bg-white/15 overflow-hidden">
            <div
              className="h-full rounded-full transition-all duration-150"
              style={{
                width: `${isMuted ? 0 : pct}%`,
                backgroundColor: isVolume ? '#ffffff' : '#FFD60A',
              }}
            />
          </div>
          <span className="text-[11.5px] font-semibold text-white/85 tabular-nums w-10 text-right">
            {labelText}
          </span>
        </div>
      </div>
    );
  }

  if (item.kind === 'battery') {
    const pct = clampPercent(item.value);
    const charging = Boolean(item.charging);

    return (
      <div className="flex items-center justify-between gap-3 px-3.5 h-[44px] min-w-[250px] max-w-[310px]">
        <div className="flex items-center gap-2">
          {charging ? (
            <BatteryCharging className="h-4 w-4 text-[#30D158]" />
          ) : (
            <Battery className="h-4 w-4 text-white/90" />
          )}
          <span className="text-[12px] font-medium text-white">
            {charging ? tr('system.charging') : tr('system.battery')}
          </span>
        </div>
        <span
          className="text-[12.5px] font-semibold tabular-nums"
          style={{ color: charging ? '#30D158' : pct <= 20 ? '#FF453A' : '#ffffff' }}
        >
          {item.label ?? `${pct}%`}
        </span>
      </div>
    );
  }

  if (item.kind === 'bluetooth') {
    return (
      <div className="flex items-center justify-between gap-3 px-3.5 h-[44px] min-w-[260px] max-w-[320px]">
        <div className="flex items-center gap-2 min-w-0">
          <span className="flex h-6 w-6 items-center justify-center rounded-full bg-[#0A84FF]/20 text-[#0A84FF] shrink-0">
            <Bluetooth className="h-3.5 w-3.5" />
          </span>
          <span className="text-[12px] font-medium text-white truncate">
            {item.deviceName ?? item.title ?? 'Bluetooth Device'}
          </span>
        </div>
        <span className="text-[11.5px] text-white/70 tabular-nums shrink-0">
          {item.label ?? tr('toast.connected')}
        </span>
      </div>
    );
  }

  if (item.kind === 'keyState') {
    return (
      <div className="flex items-center justify-between gap-3 px-3.5 h-[44px] min-w-[230px] max-w-[300px]">
        <div className="flex items-center gap-2">
          <Keyboard className="h-4 w-4 text-[#64D2FF]" />
          <span className="text-[12px] font-medium text-white">
            {item.label ?? item.title ?? 'Key State'}
          </span>
        </div>
      </div>
    );
  }

  if (item.kind === 'alarm') {
    const alarmId = typeof item.alarmId === 'number' && item.alarmId > 0 ? item.alarmId : null;
    return (
      <div className="flex items-center justify-between gap-2.5 px-3.5 py-2 min-h-[48px] min-w-[280px] max-w-[360px]">
        <div className="flex items-center gap-2 min-w-0">
          <span className="flex h-6 w-6 items-center justify-center rounded-full bg-[#FF453A]/20 text-[#FF453A] shrink-0">
            <AlarmClock className="h-3.5 w-3.5 animate-pulse" />
          </span>
          <div className="min-w-0">
            <div className="text-[12px] font-semibold text-white truncate">
              {item.title ?? tr('focus.alarmDefault')}
            </div>
            {(item.label || item.body) && (
              <div className="text-[10.5px] text-white/65 truncate">
                {item.label ?? item.body}
              </div>
            )}
          </div>
        </div>
        {alarmId !== null && (
          <div className="flex items-center gap-1.5 shrink-0">
            <button
              type="button"
              aria-label={`Snooze alarm ${item.title ?? alarmId}`}
              onClick={(e) => {
                e.stopPropagation();
                void hostBridge.send('alarm:snooze', { alarmId, snoozeMinutes: 5 }).catch(() => {});
                islandStore.getState().clearTransient();
              }}
              className="rounded-lg bg-white/15 hover:bg-white/25 px-2 py-1 text-[10.5px] font-medium text-white"
            >
              {tr('toast.snooze')}
            </button>
            <button
              type="button"
              aria-label={`Dismiss alarm ${item.title ?? alarmId}`}
              onClick={(e) => {
                e.stopPropagation();
                void hostBridge.send('alarm:dismiss', { alarmId }).catch(() => {});
                islandStore.getState().clearTransient();
              }}
              className="rounded-lg bg-[#FF453A] hover:bg-[#ff5a50] px-2 py-1 text-[10.5px] font-semibold text-white"
            >
              {tr('common.dismiss')}
            </button>
          </div>
        )}
      </div>
    );
  }

  if (item.kind === 'wellness') {
    return (
      <div className="flex items-center gap-2.5 px-3.5 py-2 min-h-[46px] min-w-[260px] max-w-[320px]">
        <span className="flex h-6 w-6 items-center justify-center rounded-full bg-teal-500/20 text-teal-300 shrink-0">
          <Droplets className="h-3.5 w-3.5" />
        </span>
        <div className="min-w-0 flex-1">
          <div className="text-[12px] font-semibold text-white truncate">
            {item.title ?? 'Wellness Nudge'}
          </div>
          {(item.label || item.body) && (
            <div className="text-[11px] text-white/70 truncate">
              {item.label ?? item.body}
            </div>
          )}
        </div>
      </div>
    );
  }

  // Notification toast — strictly honors Privacy Mode redaction
  const appLabel = item.appName ?? 'Notification';

  if (privacyMode) {
    return (
      <div className="flex items-center gap-2.5 px-3.5 py-2 min-h-[48px] min-w-[265px] max-w-[320px]">
        <span className="flex h-6 w-6 items-center justify-center rounded-full bg-amber-500/20 text-amber-300 shrink-0">
          <ShieldAlert className="h-3.5 w-3.5" />
        </span>
        <div className="min-w-0 flex-1">
          <div className="text-[12px] font-semibold text-white truncate">{appLabel}</div>
          <div className="text-[11px] text-white/65 truncate">
            {tr('toast.hiddenNotification')}
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="flex items-center gap-2.5 px-3.5 py-2 min-h-[50px] min-w-[265px] max-w-[320px]">
      <span className="flex h-6 w-6 items-center justify-center rounded-full bg-[#0A84FF]/20 text-[#64D2FF] shrink-0">
        <Bell className="h-3.5 w-3.5" />
      </span>
      <div className="min-w-0 flex-1">
        <div className="flex items-center gap-1.5 min-w-0">
          <span className="text-[11px] font-medium text-white/60 shrink-0">{appLabel}</span>
          {item.title && (
            <span className="text-[12px] font-semibold text-white truncate">{item.title}</span>
          )}
        </div>
        {item.body && (
          <div className="text-[11px] text-white/80 truncate">{item.body}</div>
        )}
      </div>
    </div>
  );
}
