import {
  ArrowDownUp,
  BatteryCharging,
  Camera,
  Cpu,
  HardDrive,
  Mic,
  Sun,
  Volume2,
  VolumeX,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import { useI18n } from '../../i18n/translations';
import { useIslandStore } from '../../state/islandStore';
import { formatThroughputKbps } from '../../utils/formatters';

export function SystemTab() {
  const tr = useI18n();
  const pulse = useIslandStore((s) => s.systemPulse);
  const privacy = useIslandStore((s) => s.privacy);
  const volumePct = useIslandStore((s) => s.volumePercent);
  const muted = useIslandStore((s) => s.isMuted);
  const brightnessPct = useIslandStore((s) => s.brightnessPercent);
  const brightnessSupported = useIslandStore((s) => s.brightnessSupported);
  const setVolumeState = useIslandStore((s) => s.setVolumeState);
  const setMutedState = useIslandStore((s) => s.setMutedState);
  const setBrightnessState = useIslandStore((s) => s.setBrightnessState);
  const setBrightnessSupported = useIslandStore((s) => s.setBrightnessSupported);

  const cpuPct = pulse ? Math.round(pulse.cpuPercent) : 0;
  const ramPct =
    pulse && pulse.ramTotalGb > 0
      ? Math.round((pulse.ramUsedGb / pulse.ramTotalGb) * 100)
      : 0;
  const batteryPct = pulse ? Math.round(pulse.batteryPercent) : 0;

  return (
    <div className="space-y-3">
      {/* Live System Metrics */}
      <div className="grid grid-cols-2 gap-2">
        <div className="rounded-xl border border-white/10 bg-white/[0.04] p-2.5 space-y-1.5">
          <div className="flex items-center justify-between text-[11px] text-white/60">
            <span className="inline-flex items-center gap-1">
              <Cpu className="h-3.5 w-3.5 text-[#64D2FF]" />
              <span>CPU</span>
            </span>
            <span className="font-semibold text-white tabular-nums">
              {pulse ? `${cpuPct}%` : '--'}
            </span>
          </div>
          <div className="h-1.5 rounded-full bg-white/10 overflow-hidden">
            <div
              className="h-full rounded-full bg-[#64D2FF] transition-all"
              style={{ width: `${Math.min(100, Math.max(0, cpuPct))}%` }}
            />
          </div>
        </div>

        <div className="rounded-xl border border-white/10 bg-white/[0.04] p-2.5 space-y-1.5">
          <div className="flex items-center justify-between text-[11px] text-white/60">
            <span className="inline-flex items-center gap-1">
              <HardDrive className="h-3.5 w-3.5 text-[#BF5AF2]" />
              <span>RAM</span>
            </span>
            <span className="font-semibold text-white tabular-nums">
              {pulse
                ? `${pulse.ramUsedGb.toFixed(1)}/${pulse.ramTotalGb.toFixed(0)} GB`
                : '--'}
            </span>
          </div>
          <div className="h-1.5 rounded-full bg-white/10 overflow-hidden">
            <div
              className="h-full rounded-full bg-[#BF5AF2] transition-all"
              style={{ width: `${Math.min(100, Math.max(0, ramPct))}%` }}
            />
          </div>
        </div>

        <div className="rounded-xl border border-white/10 bg-white/[0.04] p-2.5 flex items-center justify-between">
          <span className="inline-flex items-center gap-1.5 text-[11px] text-white/65">
            <BatteryCharging
              className={`h-3.5 w-3.5 ${
                pulse?.isCharging ? 'text-[#30D158]' : 'text-white/75'
              }`}
            />
            <span>{pulse?.isCharging ? tr('system.charging') : tr('system.battery')}</span>
          </span>
          <span className="text-[12px] font-semibold text-white tabular-nums">
            {pulse ? `${batteryPct}%` : '--'}
          </span>
        </div>

        <div className="rounded-xl border border-white/10 bg-white/[0.04] p-2.5 flex items-center justify-between">
          <span className="inline-flex items-center gap-1.5 text-[11px] text-white/65">
            <ArrowDownUp className="h-3.5 w-3.5 text-[#30D158]" />
            <span>{tr('system.net')}</span>
          </span>
          <span className="text-[10.5px] font-semibold text-white/90 tabular-nums">
            {pulse
              ? `↓${formatThroughputKbps(pulse.netDownKbps)} ↑${formatThroughputKbps(pulse.netUpKbps)}`
              : '--'}
          </span>
        </div>
      </div>

      {/* Quick Audio & Brightness Sliders */}
      <div className="rounded-2xl border border-white/10 bg-white/[0.04] p-3 space-y-2.5">
        <div className="flex items-center gap-2.5">
          <button
            type="button"
            aria-label={muted ? 'Unmute audio' : 'Mute audio'}
            onClick={() => {
              setMutedState(!muted);
              void hostBridge.send('audio:toggleMute', {}).catch(() => {});
            }}
            className="p-1.5 rounded-lg bg-white/10 hover:bg-white/20 text-white shrink-0"
          >
            {muted ? <VolumeX className="h-3.5 w-3.5 text-[#FF453A]" /> : <Volume2 className="h-3.5 w-3.5" />}
          </button>
          <input
            type="range"
            aria-label="System volume"
            min={0}
            max={100}
            value={volumePct}
            onChange={(e) => {
              const pct = Number(e.target.value);
              setVolumeState(pct, false);
              void hostBridge.send('audio:setVolume', { volume: pct / 100 }).catch(() => {});
            }}
            className="island-slider flex-1"
          />
          <span className="text-[11px] font-semibold text-white/80 tabular-nums w-9 text-right">
            {muted ? tr('system.mute') : `${volumePct}%`}
          </span>
        </div>

        {brightnessSupported ? (
          <div className="flex items-center gap-2.5">
            <span className="p-1.5 rounded-lg bg-white/10 text-[#FFD60A] shrink-0">
              <Sun className="h-3.5 w-3.5" />
            </span>
            <input
              type="range"
              aria-label="Display brightness"
              min={0}
              max={100}
              value={brightnessPct}
              onChange={(e) => {
                const pct = Number(e.target.value);
                setBrightnessState(pct);
                void hostBridge
                  .send('display:setBrightness', { brightness: pct / 100 })
                  .then((res) => {
                    if (res.ok && res.data && typeof res.data.supported === 'boolean') {
                      setBrightnessSupported(res.data.supported);
                    }
                  })
                  .catch(() => {});
              }}
              className="island-slider flex-1"
            />
            <span className="text-[11px] font-semibold text-white/80 tabular-nums w-9 text-right">
              {brightnessPct}%
            </span>
          </div>
        ) : (
          <div className="flex items-center gap-2 text-[11px] text-white/45 pt-0.5">
            <Sun className="h-3.5 w-3.5 text-white/35 shrink-0" />
            <span>{tr('system.brightnessUnavailable')}</span>
          </div>
        )}
      </div>

      {/* Active Camera & Microphone Privacy Detail */}
      <div className="rounded-2xl border border-white/10 bg-white/[0.03] p-2.5 space-y-1.5">
        <div className="text-[10.5px] font-semibold uppercase tracking-wider text-white/45">
          {tr('system.privacySensors')}
        </div>
        <div className="flex items-center justify-between text-[11.5px]">
          <span className="inline-flex items-center gap-1.5 text-white/80">
            <span
              className={`h-2 w-2 rounded-full ${
                privacy.cameraActive ? 'bg-[#30D158]' : 'bg-white/20'
              }`}
            />
            <Camera className="h-3.5 w-3.5 text-white/70" />
            <span>{tr('system.camera')}</span>
          </span>
          <span className="text-white/75 truncate max-w-[200px]">
            {privacy.cameraActive
              ? privacy.cameraApps.join(', ') || tr('system.active')
              : tr('system.idle')}
          </span>
        </div>

        <div className="flex items-center justify-between text-[11.5px]">
          <span className="inline-flex items-center gap-1.5 text-white/80">
            <span
              className={`h-2 w-2 rounded-full ${
                privacy.micActive ? 'bg-[#FF9F0A]' : 'bg-white/20'
              }`}
            />
            <Mic className="h-3.5 w-3.5 text-white/70" />
            <span>{tr('system.microphone')}</span>
          </span>
          <span className="text-white/75 truncate max-w-[200px]">
            {privacy.micActive ? privacy.micApps.join(', ') || tr('system.active') : tr('system.idle')}
          </span>
        </div>
      </div>
    </div>
  );
}
