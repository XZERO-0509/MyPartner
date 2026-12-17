import { Moon, SlidersHorizontal, Sun, X } from 'lucide-react';
import type { AiStudioBackdrop, AiStudioTheme, AppLanguage } from '../bridge/types';
import { wt } from '../i18n/workspaceTranslations';

export interface GlassAppearancePopoverProps {
  language?: AppLanguage;
  theme: AiStudioTheme;
  windowOpacityPercent: number;
  textOpacityPercent: number;
  backdrop: AiStudioBackdrop;
  stealthMode: boolean;
  onThemeChange: (theme: AiStudioTheme) => void;
  onWindowOpacityChange: (percent: number) => void;
  onTextOpacityChange: (percent: number) => void;
  onBackdropChange: (backdrop: AiStudioBackdrop) => void;
  onApplyPreset: (
    windowOpacity: number,
    textOpacity: number,
    backdrop: AiStudioBackdrop,
    stealth: boolean,
    nextTheme?: AiStudioTheme,
  ) => void;
  onClose: () => void;
}

export function GlassAppearancePopover({
  language = 'en',
  theme,
  windowOpacityPercent,
  textOpacityPercent,
  backdrop,
  stealthMode,
  onThemeChange,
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
      className="studio-popover studio-view-enter absolute right-4 top-16 z-50 w-72 p-4 space-y-3.5 text-xs text-zinc-100"
    >
      <div className="flex items-center justify-between">
        <div className="inline-flex items-center gap-1.5 font-semibold text-white">
          <SlidersHorizontal className="h-3.5 w-3.5 text-sky-400" />
          <span>{wt(language, 'ws.glass.title')}</span>
        </div>
        <button
          type="button"
          aria-label={wt(language, 'ws.glass.closeAria')}
          onClick={onClose}
          className="rounded-lg p-1 text-zinc-400 hover:bg-white/10 hover:text-white"
        >
          <X className="h-3.5 w-3.5" />
        </button>
      </div>

      {/* Glass Polarity (Light / Dark) */}
      <div className="grid grid-cols-2 gap-1">
        <button
          type="button"
          onClick={() => onThemeChange('light')}
          className={`inline-flex items-center justify-center gap-1.5 rounded-lg border py-1.5 text-[11px] font-medium transition-colors ${
            theme === 'light'
              ? 'border-sky-400/60 bg-white text-zinc-900'
              : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
          }`}
        >
          <Sun className="h-3.5 w-3.5" />
          <span>{wt(language, 'ws.glass.lightGlass')}</span>
        </button>
        <button
          type="button"
          onClick={() => onThemeChange('dark')}
          className={`inline-flex items-center justify-center gap-1.5 rounded-lg border py-1.5 text-[11px] font-medium transition-colors ${
            theme === 'dark'
              ? 'border-sky-400/60 bg-sky-500/20 text-white'
              : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
          }`}
        >
          <Moon className="h-3.5 w-3.5" />
          <span>{wt(language, 'ws.glass.darkGlass')}</span>
        </button>
      </div>

      {/* Window Background Opacity (0..100%) */}
      <div className="space-y-1">
        <div className="flex items-center justify-between text-[11px] text-zinc-300">
          <span>{wt(language, 'ws.glass.windowBg')}</span>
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
          className="w-full cursor-pointer accent-[#0A84FF]"
        />
      </div>

      {/* Text & Content Opacity (15..100%) */}
      <div className="space-y-1">
        <div className="flex items-center justify-between text-[11px] text-zinc-300">
          <span>{wt(language, 'ws.glass.textOpacity')}</span>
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
          className="w-full cursor-pointer accent-[#0A84FF]"
        />
      </div>

      {/* Glass Material / Texture */}
      <div className="space-y-1.5 pt-1 border-t border-white/10">
        <div className="text-[11px] text-zinc-400">{wt(language, 'ws.glass.materialHeading')}</div>
        <div className="grid grid-cols-2 gap-1">
          {(
            [
              { id: 'clear', label: wt(language, 'ws.glass.clear') },
              { id: 'bubble', label: wt(language, 'ws.glass.bubble') },
              { id: 'acrylic', label: wt(language, 'ws.glass.acrylic') },
              { id: 'mica', label: wt(language, 'ws.glass.mica') },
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

      {/* Quick Presets */}
      <div className="space-y-1.5 pt-1 border-t border-white/10">
        <div className="text-[11px] text-zinc-400">{wt(language, 'ws.glass.presetsHeading')}</div>
        <div className="grid grid-cols-2 gap-1">
          <button
            type="button"
            onClick={() => onApplyPreset(62, 100, 'bubble', false, theme)}
            className={`rounded-lg border px-1.5 py-1.5 text-[10.5px] font-medium ${
              backdrop === 'bubble' && !stealthMode
                ? 'border-sky-400/60 bg-sky-500/20 text-white'
                : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
            }`}
          >
            {wt(language, 'ws.glass.presetBubble')}
          </button>
          <button
            type="button"
            onClick={() => onApplyPreset(8, 45, 'clear', true, theme)}
            className={`rounded-lg border px-1.5 py-1.5 text-[10.5px] font-medium ${
              stealthMode
                ? 'border-amber-400/50 bg-amber-500/15 text-amber-100'
                : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
            }`}
          >
            {wt(language, 'ws.glass.presetStealth')}
          </button>
          <button
            type="button"
            onClick={() => onApplyPreset(34, 96, 'clear', false, 'light')}
            className="rounded-lg border border-white/10 bg-white/[0.04] px-1.5 py-1.5 text-[10.5px] font-medium text-zinc-300 hover:bg-white/10"
          >
            {wt(language, 'ws.glass.presetVision')}
          </button>
          <button
            type="button"
            onClick={() => onApplyPreset(26, 92, 'clear', false, 'dark')}
            className="rounded-lg border border-white/10 bg-white/[0.04] px-1.5 py-1.5 text-[10.5px] font-medium text-zinc-300 hover:bg-white/10"
          >
            {wt(language, 'ws.glass.presetSmoked')}
          </button>
        </div>
      </div>
    </div>
  );
}
