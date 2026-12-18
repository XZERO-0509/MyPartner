import {
  ArrowDownUp,
  BatteryCharging,
  Bluetooth,
  Camera,
  Check,
  Cpu,
  HardDrive,
  Headphones,
  Mic,
  MonitorSpeaker,
  RefreshCw,
  Speaker,
  Sun,
  Volume2,
  VolumeX,
} from 'lucide-react';
import { useEffect, useState } from 'react';
import { hostBridge } from '../../bridge/hostBridge';
import { useI18n } from '../../i18n/translations';
import { useIslandStore } from '../../state/islandStore';
import { formatThroughputKbps } from '../../utils/formatters';
import { BluetoothBatteryGauge } from '../shared/IslandPrimitives';

export function SystemTab() {
  const tr = useI18n();
  const pulse = useIslandStore((s) => s.systemPulse);
  const privacy = useIslandStore((s) => s.privacy);
  const volumePct = useIslandStore((s) => s.volumePercent);
  const muted = useIslandStore((s) => s.isMuted);
  const brightnessPct = useIslandStore((s) => s.brightnessPercent);
  const brightnessSupported = useIslandStore((s) => s.brightnessSupported);
  const audioOutputs = useIslandStore((s) => s.audioOutputs);
  const bluetoothDevices = useIslandStore((s) => s.bluetoothDevices);
  const setVolumeState = useIslandStore((s) => s.setVolumeState);
  const setMutedState = useIslandStore((s) => s.setMutedState);
  const setBrightnessState = useIslandStore((s) => s.setBrightnessState);
  const setBrightnessSupported = useIslandStore((s) => s.setBrightnessSupported);
  const setAudioOutputs = useIslandStore((s) => s.setAudioOutputs);
  const [switchingDeviceId, setSwitchingDeviceId] = useState<string | null>(null);

  const refreshOutputs = () => {
    void hostBridge
      .send('audio:listOutputs', {})
      .then((res) => {
        if (res.ok && res.data && Array.isArray(res.data.devices)) {
          setAudioOutputs(res.data.devices);
        }
      })
      .catch(() => {});
  };

  useEffect(() => {
    refreshOutputs();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const renderDeviceIcon = (kind: string) => {
    switch (kind) {
      case 'bluetooth':
        return <Bluetooth className="h-3 w-3 text-[#64D2FF] shrink-0" />;
      case 'headphones':
        return <Headphones className="h-3 w-3 text-[#BF5AF2] shrink-0" />;
      case 'hdmi':
        return <MonitorSpeaker className="h-3 w-3 text-[#FFD60A] shrink-0" />;
      default:
        return <Speaker className="h-3 w-3 text-[#30D158] shrink-0" />;
    }
  };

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

      {/* Quick Audio Output Switcher & Bluetooth Battery */}
      <div
        data-testid="system-audio-outputs-card"
        className="rounded-2xl border border-white/10 bg-white/[0.04] p-2.5 space-y-2"
      >
        <div className="flex items-center justify-between">
          <span className="text-[10.5px] font-semibold uppercase tracking-wider text-white/50">
            {tr('system.audioOutput')}
          </span>
          <button
            type="button"
            aria-label="Refresh audio outputs"
            onClick={refreshOutputs}
            className="rounded-md p-1 text-white/45 hover:text-white hover:bg-white/10 transition-colors"
          >
            <RefreshCw className="h-3 w-3" />
          </button>
        </div>

        {audioOutputs.length > 0 ? (
          <div className="grid grid-cols-1 gap-1">
            {audioOutputs.map((dev) => (
              <button
                key={dev.id}
                type="button"
                disabled={switchingDeviceId === dev.id}
                onClick={() => {
                  setSwitchingDeviceId(dev.id);
                  setAudioOutputs(
                    audioOutputs.map((item) => ({ ...item, isDefault: item.id === dev.id })),
                  );
                  void hostBridge
                    .send('audio:setDefaultOutput', { deviceId: dev.id })
                    .then((res) => {
                      if (res.ok && res.data && Array.isArray(res.data.devices)) {
                        setAudioOutputs(res.data.devices);
                      }
                    })
                    .catch(() => {})
                    .finally(() => setSwitchingDeviceId(null));
                }}
                className={`flex items-center justify-between gap-2 rounded-xl border px-2.5 py-1.5 text-left text-[11px] transition-colors ${
                  dev.isDefault
                    ? 'border-[#0A84FF]/55 bg-[#0A84FF]/15 text-white'
                    : 'border-white/10 bg-black/25 text-white/75 hover:bg-white/[0.08] hover:text-white'
                }`}
              >
                <span className="inline-flex items-center gap-2 min-w-0">
                  {renderDeviceIcon(dev.kind)}
                  <span className="truncate">{dev.name}</span>
                </span>
                {dev.isDefault && <Check className="h-3.5 w-3.5 text-[#64D2FF] shrink-0" />}
              </button>
            ))}
          </div>
        ) : (
          <div className="text-[11px] text-white/40">{tr('system.noAudioOutputs')}</div>
        )}

        {bluetoothDevices.length > 0 && (
          <div className="pt-2 border-t border-white/10 space-y-1.5">
            <div className="flex items-center justify-between">
              <span className="text-[10px] font-semibold uppercase tracking-wider text-white/45">
                {tr('system.bluetoothBattery')}
              </span>
              <span className="text-[10px] text-white/45 tabular-nums">{bluetoothDevices.length}</span>
            </div>
            <div className="grid grid-cols-1 gap-1.5">
              {bluetoothDevices.map((bt) => (
                <div
                  key={bt.id}
                  data-testid="bluetooth-device-chip"
                  className="flex items-center justify-between gap-2 rounded-xl border border-sky-400/25 bg-sky-500/[0.08] px-2.5 py-1.5 text-[11px] text-sky-100"
                >
                  <span className="inline-flex items-center gap-2 min-w-0">
                    <Bluetooth className="h-3.5 w-3.5 text-[#64D2FF] shrink-0" />
                    <span className="truncate font-medium">{bt.name}</span>
                  </span>
                  {typeof bt.batteryPercent === 'number' ? (
                    <BluetoothBatteryGauge percent={bt.batteryPercent} />
                  ) : (
                    <span className="inline-flex items-center gap-1 rounded-full bg-[#30D158]/15 px-2 py-0.5 text-[9.5px] font-medium text-[#30D158] shrink-0">
                      <span className="h-1.5 w-1.5 rounded-full bg-[#30D158]" />
                      <span>{tr('system.bluetoothConnected')}</span>
                    </span>
                  )}
                </div>
              ))}
            </div>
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
