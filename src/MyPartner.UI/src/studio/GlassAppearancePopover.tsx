import { SlidersHorizontal, X } from 'lucide-react';
import type { AiStudioBackdrop } from '../bridge/types';

export interface GlassAppearancePopoverProps {
  windowOpacityPercent: number;
  textOpacityPercent: number;
  backdrop: AiStudioBackdrop;
  stealthMode: boolean;
  onWindowOpacityChange: (percent: number) => void;
  onTextOpacityChange: (percent: number) => void;
  onBackdropChange: (backdrop: AiStudioBackdrop) => void;
  onApplyPreset: (windowOpacity: number, textOpacity: number, backdrop: AiStudioBackdrop, stealth: boolean) => void;
  onClose: () => void;
}

export function GlassAppearancePopover({
  windowOpacityPercent,
  textOpacityPercent,
  backdrop,
  stealthMode,
  onWindowOpacityChange,
  onTextOpacityChange,
  onBackdropChange,
  onApplyPreset,
  onClose,
}: GlassAppearancePopoverProps) {
  return (
    <div
      role="dialog"
      aria-label="Glass and Opacity Settings"
      className="studio-popover absolute right-3 top-12 z-50 w-72 rounded-2xl p-3.5 shadow-2xl space-y-3 text-xs text-zinc-100"
    >
      <div className="flex items-center justify-between">
        <div className="inline-flex items-center gap-1.5 font-semibold text-white">
          <SlidersHorizontal className="h-3.5 w-3.5 text-sky-400" />
          <span>Glass &amp; Opacity</span>
        </div>
        <button
          type="button"
          aria-label="Close glass settings"
          onClick={onClose}
          className="rounded-lg p-1 text-zinc-400 hover:bg-white/10 hover:text-white"
        >
          <X className="h-3.5 w-3.5" />
        </button>
      </div>

      {/* Window Background Opacity (0..100%) */}
      <div className="space-y-1">
        <div className="flex items-center justify-between text-[11px] text-zinc-300">
          <span>Window Background</span>
          <span className="tabular-nums text-sky-300">{windowOpacityPercent}%</span>
        </div>
        <input
          type="range"
          aria-label="Glass window opacity"
          min={0}
          max={100}
          step={1}
          value={windowOpacityPercent}
          onChange={(e) => onWindowOpacityChange(Number(e.target.value))}
          className="w-full accent-[#0A84FF]"
        />
      </div>

      {/* Text & Content Opacity (15..100%) */}
      <div className="space-y-1">
        <div className="flex items-center justify-between text-[11px] text-zinc-300">
          <span>Text &amp; UI Opacity</span>
          <span className="tabular-nums text-sky-300">{textOpacityPercent}%</span>
        </div>
        <input
          type="range"
          aria-label="Text content opacity"
          min={15}
          max={100}
          step={1}
          value={textOpacityPercent}
          onChange={(e) => onTextOpacityChange(Number(e.target.value))}
          className="w-full accent-[#0A84FF]"
        />
      </div>

      {/* Windows DWM Material */}
      <div className="space-y-1.5 pt-1 border-t border-white/10">
        <div className="text-[11px] text-zinc-400">Glass Material</div>
        <div className="grid grid-cols-3 gap-1">
          {(
            [
              { id: 'acrylic', label: 'Acrylic' },
              { id: 'mica', label: 'Mica' },
              { id: 'clear', label: 'Clear' },
            ] as const
          ).map((mat) => (
            <button
              key={mat.id}
              type="button"
              onClick={() => onBackdropChange(mat.id)}
              className={`rounded-lg border py-1.5 text-[11px] font-medium transition-colors ${
                backdrop === mat.id
                  ? 'border-sky-400/60 bg-sky-500/20 text-white'
                  : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
              }`}
            >
              {mat.label}
            </button>
          ))}
        </div>
      </div>

      {/* Quick Presets including Stealth */}
      <div className="space-y-1.5 pt-1 border-t border-white/10">
        <div className="text-[11px] text-zinc-400">Quick Glass Presets</div>
        <div className="grid grid-cols-3 gap-1">
          <button
            type="button"
            onClick={() => onApplyPreset(8, 45, 'clear', true)}
            className={`rounded-lg border px-1.5 py-1.5 text-[10.5px] font-medium ${
              stealthMode
                ? 'border-amber-400/50 bg-amber-500/15 text-amber-100'
                : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
            }`}
          >
            Stealth
          </button>
          <button
            type="button"
            onClick={() => onApplyPreset(24, 90, 'acrylic', false)}
            className="rounded-lg border border-white/10 bg-white/[0.04] px-1.5 py-1.5 text-[10.5px] font-medium text-zinc-300 hover:bg-white/10"
          >
            Frosted
          </button>
          <button
            type="button"
            onClick={() => onApplyPreset(70, 100, 'mica', false)}
            className="rounded-lg border border-white/10 bg-white/[0.04] px-1.5 py-1.5 text-[10.5px] font-medium text-zinc-300 hover:bg-white/10"
          >
            Focused
          </button>
        </div>
      </div>
    </div>
  );
}
