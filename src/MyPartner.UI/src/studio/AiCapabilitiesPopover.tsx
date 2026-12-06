import { useEffect, useState } from 'react';
import { RefreshCw, Sparkles, X } from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiProviderId,
  AiProviderStatusSnapshot,
  AiRoutingMode,
  AiSystemPersona,
  AiThinkingLevel,
  SettingsSnapshot,
} from '../bridge/types';

export interface AiCapabilitiesPopoverProps {
  settings: SettingsSnapshot;
  aiStatus: AiProviderStatusSnapshot | null;
  onUpdateSetting: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
  onClose: () => void;
}

const PROVIDER_PRESETS: Record<AiProviderId, readonly string[]> = {
  gemini: [
    'gemini-2.5-flash',
    'gemini-2.5-pro',
    'gemini-2.5-flash-lite',
    'gemini-3-flash-preview',
  ],
  openaiCompat: ['gpt-4o-mini', 'gpt-4o', 'deepseek-chat', 'neon'],
  ollama: ['gemma3:4b', 'qwen2.5:7b'],
};

const PERSONAS: ReadonlyArray<{ id: AiSystemPersona; label: string }> = [
  { id: 'default', label: 'Default' },
  { id: 'concise', label: 'Concise' },
  { id: 'tutor', label: 'Tutor' },
  { id: 'coder', label: 'Coder' },
  { id: 'academic', label: 'Academic' },
  { id: 'japanese', label: 'JP Sensei' },
];

const THINKING_LEVELS: ReadonlyArray<{ id: AiThinkingLevel; label: string }> = [
  { id: 'off', label: 'Off' },
  { id: 'low', label: 'Low' },
  { id: 'medium', label: 'Med' },
  { id: 'high', label: 'High' },
];

export function AiCapabilitiesPopover({
  settings,
  aiStatus,
  onUpdateSetting,
  onClose,
}: AiCapabilitiesPopoverProps) {
  const activeProvider: AiProviderId =
    settings.aiRoutingMode === 'offlineOnly' ? 'ollama' : settings.aiActiveCloudProvider;

  const currentModel =
    activeProvider === 'ollama'
      ? settings.aiOllamaModel
      : activeProvider === 'openaiCompat'
        ? settings.aiOpenAiModel
        : settings.aiGeminiModel;

  const [fetchedModels, setFetchedModels] = useState<string[]>([]);
  const [fetching, setFetching] = useState(false);
  const [customModelDraft, setCustomModelDraft] = useState(currentModel);
  const [customPromptDraft, setCustomPromptDraft] = useState(settings.aiCustomSystemPrompt);

  useEffect(() => {
    setCustomModelDraft(currentModel);
  }, [currentModel]);

  useEffect(() => {
    setCustomPromptDraft(settings.aiCustomSystemPrompt);
  }, [settings.aiCustomSystemPrompt]);

  const handleSelectProvider = (provider: AiProviderId) => {
    if (provider === 'ollama') {
      onUpdateSetting('aiRoutingMode', 'offlineOnly');
    } else {
      onUpdateSetting('aiActiveCloudProvider', provider);
      if (settings.aiRoutingMode === 'offlineOnly') {
        onUpdateSetting('aiRoutingMode', 'auto');
      }
    }
  };

  const handleSelectModel = (modelName: string) => {
    const trimmed = modelName.trim();
    if (!trimmed) {
      return;
    }

    setCustomModelDraft(trimmed);
    if (activeProvider === 'ollama') {
      onUpdateSetting('aiOllamaModel', trimmed);
    } else if (activeProvider === 'openaiCompat') {
      onUpdateSetting('aiOpenAiModel', trimmed);
    } else {
      onUpdateSetting('aiGeminiModel', trimmed);
    }
  };

  const handleFetchModels = async () => {
    setFetching(true);
    try {
      const res = await hostBridge.send('ai:listProviderModels', { providerId: activeProvider });
      if (res.ok && Array.isArray(res.data)) {
        setFetchedModels(res.data);
      }
    } catch {
      // Keep preset chips if network probe fails cleanly.
    } finally {
      setFetching(false);
    }
  };

  const chips = Array.from(
    new Set([
      ...(activeProvider === 'ollama' && aiStatus?.ollamaModels ? aiStatus.ollamaModels : []),
      ...fetchedModels,
      ...PROVIDER_PRESETS[activeProvider],
    ]),
  ).slice(0, 10);

  return (
    <div
      role="dialog"
      aria-label="AI Model and Capabilities"
      className="studio-popover absolute left-3 top-12 z-50 w-[360px] rounded-2xl p-3.5 shadow-2xl space-y-3 text-xs text-zinc-100"
    >
      <div className="flex items-center justify-between">
        <div className="inline-flex items-center gap-1.5 font-semibold text-white">
          <Sparkles className="h-3.5 w-3.5 text-sky-400" />
          <span>Model &amp; Capabilities</span>
        </div>
        <button
          type="button"
          aria-label="Close capabilities menu"
          onClick={onClose}
          className="rounded-lg p-1 text-zinc-400 hover:bg-white/10 hover:text-white"
        >
          <X className="h-3.5 w-3.5" />
        </button>
      </div>

      {/* Engine + Routing */}
      <div className="space-y-1.5">
        <div className="flex items-center justify-between text-[11px] text-zinc-400">
          <span>Engine</span>
          <select
            aria-label="Popover routing mode"
            value={settings.aiRoutingMode}
            onChange={(e) => onUpdateSetting('aiRoutingMode', e.target.value as AiRoutingMode)}
            className="rounded-md border border-white/15 bg-zinc-900 px-2 py-0.5 text-[10.5px] text-zinc-200 focus:outline-none"
          >
            <option value="auto">Auto-Offline</option>
            <option value="cloudOnly">Cloud Only</option>
            <option value="offlineOnly">Offline Only</option>
          </select>
        </div>
        <div className="grid grid-cols-3 gap-1">
          {(
            [
              { id: 'gemini', label: 'Gemini' },
              { id: 'openaiCompat', label: 'OpenAI-Compat' },
              { id: 'ollama', label: 'Ollama Local' },
            ] as const
          ).map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => handleSelectProvider(item.id)}
              className={`rounded-lg border px-2 py-1.5 text-[11px] font-medium transition-colors ${
                activeProvider === item.id
                  ? 'border-sky-400/60 bg-sky-500/20 text-white'
                  : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
              }`}
            >
              {item.label}
            </button>
          ))}
        </div>
      </div>

      {/* Model Switcher + Custom Input (e.g. gemini-2.5-pro, neon, etc.) */}
      <div className="space-y-1.5">
        <div className="flex items-center justify-between text-[11px] text-zinc-400">
          <span>Model ID</span>
          <button
            type="button"
            onClick={() => void handleFetchModels()}
            className="inline-flex items-center gap-1 text-[10.5px] text-sky-300 hover:text-sky-200"
          >
            <RefreshCw className={`h-3 w-3 ${fetching ? 'animate-spin' : ''}`} />
            <span>Fetch Live Models</span>
          </button>
        </div>

        <div className="flex flex-wrap gap-1 max-h-20 overflow-y-auto studio-scroll">
          {chips.map((m) => (
            <button
              key={m}
              type="button"
              onClick={() => handleSelectModel(m)}
              className={`rounded-md border px-2 py-0.5 text-[10.5px] transition-colors ${
                currentModel === m
                  ? 'border-sky-400/60 bg-sky-500/20 text-sky-100'
                  : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
              }`}
            >
              {m}
            </button>
          ))}
        </div>

        <div className="flex items-center gap-1.5">
          <input
            type="text"
            aria-label="Custom model ID"
            value={customModelDraft}
            onChange={(e) => setCustomModelDraft(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                handleSelectModel(customModelDraft);
              }
            }}
            placeholder="Type any model (e.g. gemini-2.5-pro, neon)..."
            className="flex-1 rounded-lg border border-white/15 bg-black/40 px-2.5 py-1 text-[11px] text-white placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
          />
          <button
            type="button"
            onClick={() => handleSelectModel(customModelDraft)}
            className="rounded-lg bg-[#0A84FF] px-2.5 py-1 text-[11px] font-medium text-white hover:bg-[#1b8eff]"
          >
            Apply
          </button>
        </div>
      </div>

      {/* Thinking Depth + Temperature + Max Tokens */}
      <div className="grid grid-cols-2 gap-2.5 pt-1 border-t border-white/10">
        <div>
          <div className="text-[11px] text-zinc-400 mb-1">Thinking Depth</div>
          <div className="grid grid-cols-4 gap-1">
            {THINKING_LEVELS.map((lvl) => (
              <button
                key={lvl.id}
                type="button"
                onClick={() => onUpdateSetting('aiThinkingLevel', lvl.id)}
                className={`rounded-md border py-1 text-[10px] font-medium ${
                  settings.aiThinkingLevel === lvl.id
                    ? 'border-sky-400/60 bg-sky-500/20 text-white'
                    : 'border-white/10 bg-white/[0.04] text-zinc-300'
                }`}
              >
                {lvl.label}
              </button>
            ))}
          </div>
        </div>

        <div>
          <div className="flex items-center justify-between text-[11px] text-zinc-400 mb-1">
            <span>Temperature</span>
            <span className="tabular-nums text-zinc-200">
              {(settings.aiTemperaturePercent / 100).toFixed(1)}
            </span>
          </div>
          <input
            type="range"
            aria-label="AI temperature"
            min={0}
            max={150}
            step={5}
            value={settings.aiTemperaturePercent}
            onChange={(e) => onUpdateSetting('aiTemperaturePercent', Number(e.target.value))}
            className="w-full accent-[#0A84FF]"
          />
        </div>
      </div>

      <div className="space-y-1.5">
        <div className="flex items-center justify-between text-[11px] text-zinc-400">
          <span>Max Output Tokens</span>
          <span className="tabular-nums text-zinc-200">{settings.aiMaxOutputTokens}</span>
        </div>
        <input
          type="range"
          aria-label="Max output tokens"
          min={512}
          max={8192}
          step={256}
          value={settings.aiMaxOutputTokens}
          onChange={(e) => onUpdateSetting('aiMaxOutputTokens', Number(e.target.value))}
          className="w-full accent-[#0A84FF]"
        />
      </div>

      {/* Persona & Custom Instructions */}
      <div className="space-y-1.5 pt-1 border-t border-white/10">
        <div className="text-[11px] text-zinc-400">AI Persona / Role</div>
        <div className="grid grid-cols-3 gap-1">
          {PERSONAS.map((p) => (
            <button
              key={p.id}
              type="button"
              onClick={() => onUpdateSetting('aiSystemPersona', p.id)}
              className={`rounded-md border px-2 py-1 text-[10.5px] font-medium ${
                settings.aiSystemPersona === p.id
                  ? 'border-sky-400/60 bg-sky-500/20 text-white'
                  : 'border-white/10 bg-white/[0.04] text-zinc-300 hover:bg-white/10'
              }`}
            >
              {p.label}
            </button>
          ))}
        </div>

        <textarea
          rows={2}
          aria-label="Custom system instructions"
          value={customPromptDraft}
          onChange={(e) => setCustomPromptDraft(e.target.value)}
          onBlur={() => onUpdateSetting('aiCustomSystemPrompt', customPromptDraft)}
          placeholder="Optional custom instructions (e.g. reply in Indonesian + Japanese terms)..."
          className="w-full resize-none rounded-lg border border-white/10 bg-black/35 px-2.5 py-1.5 text-[11px] text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
        />
      </div>
    </div>
  );
}
