import { useEffect, useState } from 'react';
import {
  Check,
  ChevronDown,
  ChevronUp,
  ExternalLink,
  Lock,
  RefreshCw,
  Settings,
  Sliders,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type {
  AiModelTier,
  AiProviderId,
  AiProviderStatusSnapshot,
  AiRoutingMode,
  AiSystemPersona,
  AiThinkingLevel,
  AiTierAvailability,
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
    'gemini-3.5-flash',
    'gemini-3.6-flash',
    'gemini-3.5-flash-lite',
    'gemini-4-hydrogen',
    'gemini-4-neon',
    'gemini-4-carbon',
    'gemini-3.1-pro-preview',
    'gemini-2.5-pro',
  ],
  openaiCompat: ['gpt-4o-mini', 'gpt-4o', 'deepseek-chat', 'o4-mini', 'neon'],
  ollama: ['gemma3:4b', 'qwen2.5:7b', 'qwen2.5-coder:14b'],
};

const TIER_METADATA: Record<string, { title: string; fallbackSub: string }> = {
  auto: { title: 'Otomatis', fallbackSub: 'Beradaptasi dengan kebutuhan...' },
  everyday: { title: 'Bantuan sehari-hari', fallbackSub: 'Cepat & ringan' },
  deep: { title: 'Analisis lebih dalam', fallbackSub: 'Keseimbangan kecepatan & kualitas' },
  complex: { title: 'Kode & tugas rumit', fallbackSub: 'Model Pro / Reasoning' },
};

const REASONING_ROWS: ReadonlyArray<{
  id: AiThinkingLevel;
  title: string;
  subtitle: string;
}> = [
  { id: 'low', title: 'Rendah', subtitle: 'Cepat dan efisien' },
  { id: 'medium', title: 'Menengah', subtitle: 'Kedalaman seimbang' },
  { id: 'high', title: 'Tinggi', subtitle: 'Sangat menyeluruh' },
];

const PERSONAS: ReadonlyArray<{ id: AiSystemPersona; label: string }> = [
  { id: 'default', label: 'Default' },
  { id: 'concise', label: 'Concise' },
  { id: 'tutor', label: 'Tutor' },
  { id: 'coder', label: 'Coder' },
  { id: 'academic', label: 'Academic' },
  { id: 'japanese', label: 'JP Sensei' },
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

  const [reasoningOpen, setReasoningOpen] = useState(true);
  const [advancedOpen, setAdvancedOpen] = useState(false);
  const [lockBanner, setLockBanner] = useState<string | null>(null);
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

  const tiers: AiTierAvailability[] =
    aiStatus?.tiers && aiStatus.tiers.length > 0
      ? aiStatus.tiers
      : [
          {
            tierId: 'auto',
            modelId: currentModel,
            displayModel: 'Beradaptasi dengan kebutuhan...',
            providerId: activeProvider,
            unlocked: true,
          },
          {
            tierId: 'everyday',
            modelId: currentModel,
            displayModel: currentModel,
            providerId: activeProvider,
            unlocked: true,
          },
          {
            tierId: 'deep',
            modelId: currentModel,
            displayModel: currentModel,
            providerId: activeProvider,
            unlocked: true,
          },
          {
            tierId: 'complex',
            modelId: '',
            displayModel: 'Pro / Complex',
            providerId: activeProvider,
            unlocked: false,
            lockReason: 'Klik Segarkan atau atur API Key / Ollama di Settings',
          },
        ];

  const handleSelectProvider = (provider: AiProviderId) => {
    setLockBanner(null);
    if (provider === 'ollama') {
      onUpdateSetting('aiRoutingMode', 'offlineOnly');
    } else {
      onUpdateSetting('aiActiveCloudProvider', provider);
      if (settings.aiRoutingMode === 'offlineOnly') {
        onUpdateSetting('aiRoutingMode', 'auto');
      }
    }
  };

  const applyModelToActiveProvider = (modelName: string) => {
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

  const handleSelectCustomModel = (modelName: string) => {
    const trimmed = modelName.trim();
    if (!trimmed) {
      return;
    }

    onUpdateSetting('aiModelTier', 'custom');
    applyModelToActiveProvider(trimmed);
    setLockBanner(null);
  };

  const handleSelectTier = (tier: AiTierAvailability) => {
    if (!tier.unlocked) {
      setLockBanner(
        tier.lockReason ?? 'Tingkatan ini belum tersedia pada provider/perangkat saat ini.',
      );
      return;
    }

    setLockBanner(null);
    onUpdateSetting('aiModelTier', tier.tierId as AiModelTier);
    if (tier.tierId !== 'auto' && tier.modelId) {
      applyModelToActiveProvider(tier.modelId);
    }
  };

  const handleFetchModels = async () => {
    setFetching(true);
    setLockBanner(null);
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
      ...(activeProvider !== 'ollama' && aiStatus?.detectedCloudModels
        ? aiStatus.detectedCloudModels
        : []),
      ...fetchedModels,
      ...PROVIDER_PRESETS[activeProvider],
    ]),
  ).slice(0, 10);

  const providerBadgeLabel =
    activeProvider === 'ollama'
      ? 'Ollama Lokal'
      : activeProvider === 'openaiCompat'
        ? 'OpenAI-Compat'
        : 'Gemini';

  return (
    <div
      role="dialog"
      aria-label="AI Model and Capabilities"
      className="studio-popover absolute left-4 top-16 z-50 w-[312px] overflow-hidden text-zinc-100"
    >
      {/* Top Tiered AI Capability List (matching reference Image 2) */}
      <div className="p-2 space-y-0.5">
        {tiers.map((tier) => {
          const meta = TIER_METADATA[tier.tierId] ?? {
            title: tier.tierId,
            fallbackSub: tier.displayModel,
          };
          const selected = settings.aiModelTier === tier.tierId && tier.unlocked;

          return (
            <button
              key={tier.tierId}
              type="button"
              data-testid={`ai-tier-${tier.tierId}`}
              aria-pressed={selected}
              onClick={() => handleSelectTier(tier)}
              className={`w-full flex items-center gap-2.5 rounded-xl px-2.5 py-2 text-left transition-colors ${
                !tier.unlocked
                  ? 'text-zinc-500 hover:bg-white/[0.04]'
                  : selected
                    ? 'bg-white/[0.08] text-white'
                    : 'text-zinc-100 hover:bg-white/[0.06]'
              }`}
            >
              <span className="w-5 shrink-0 flex items-center justify-center">
                {!tier.unlocked ? (
                  <Lock className="h-3.5 w-3.5 text-zinc-500" />
                ) : selected ? (
                  <Check className="h-4 w-4 text-white" />
                ) : null}
              </span>
              <span className="min-w-0 flex-1">
                <span className="block text-[13px] font-medium leading-tight truncate">
                  {meta.title}
                </span>
                <span className="mt-0.5 block text-[11px] text-zinc-400 truncate">
                  {tier.displayModel || meta.fallbackSub}
                </span>
              </span>
            </button>
          );
        })}

        {lockBanner && (
          <div
            role="status"
            className="mx-1.5 mt-1.5 rounded-xl border border-amber-400/25 bg-amber-500/10 px-2.5 py-2 text-[11px] text-amber-200 space-y-1.5"
          >
            <p className="leading-snug">{lockBanner}</p>
            <div className="flex flex-wrap items-center gap-1.5">
              <button
                type="button"
                onClick={() =>
                  void hostBridge
                    .send('app:openExternalLink', { url: 'https://aistudio.google.com/apikey' })
                    .catch(() => {})
                }
                className="inline-flex items-center gap-1 rounded-md bg-emerald-500/20 px-2 py-0.5 text-[10.5px] font-medium text-emerald-100 hover:bg-emerald-500/30"
              >
                <ExternalLink className="h-2.5 w-2.5" />
                <span>Ambil API Key Gratis</span>
              </button>
              <button
                type="button"
                onClick={() => void handleFetchModels()}
                className="inline-flex items-center gap-1 rounded-md bg-white/10 px-2 py-0.5 text-[10.5px] font-medium text-white hover:bg-white/20"
              >
                <RefreshCw className={`h-2.5 w-2.5 ${fetching ? 'animate-spin' : ''}`} />
                <span>Deteksi Ulang</span>
              </button>
              <button
                type="button"
                onClick={() => {
                  onClose();
                  void hostBridge.send('app:openSettingsWindow', {}).catch(() => {});
                }}
                className="inline-flex items-center gap-1 rounded-md bg-sky-500/25 px-2 py-0.5 text-[10.5px] font-medium text-sky-100 hover:bg-sky-500/35"
              >
                <Settings className="h-2.5 w-2.5" />
                <span>Buka Settings</span>
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Hairline Divider */}
      <div className="border-t border-white/10" />

      {/* Collapsible Reasoning Section: Tingkat penalaran */}
      <div className="p-2">
        <button
          type="button"
          aria-expanded={reasoningOpen}
          onClick={() => setReasoningOpen((v) => !v)}
          className="w-full flex items-center justify-between rounded-xl px-2.5 py-1.5 text-left hover:bg-white/[0.04] transition-colors"
        >
          <span className="pl-7 text-[12.5px] font-medium text-zinc-200">
            Tingkat penalaran
          </span>
          {reasoningOpen ? (
            <ChevronUp className="h-4 w-4 text-zinc-400" />
          ) : (
            <ChevronDown className="h-4 w-4 text-zinc-400" />
          )}
        </button>

        {reasoningOpen && (
          <div className="mt-0.5 space-y-0.5">
            {REASONING_ROWS.map((row) => {
              const selected = settings.aiThinkingLevel === row.id;
              return (
                <button
                  key={row.id}
                  type="button"
                  data-testid={`reasoning-${row.id}`}
                  aria-pressed={selected}
                  onClick={() => onUpdateSetting('aiThinkingLevel', row.id)}
                  className={`w-full flex items-center gap-2.5 rounded-xl px-2.5 py-1.5 text-left transition-colors ${
                    selected
                      ? 'bg-white/[0.08] text-white'
                      : 'text-zinc-200 hover:bg-white/[0.05]'
                  }`}
                >
                  <span className="w-5 shrink-0 flex items-center justify-center">
                    {selected && <Check className="h-4 w-4 text-white" />}
                  </span>
                  <span className="min-w-0 flex-1">
                    <span className="block text-[13px] font-medium leading-tight">
                      {row.title}
                    </span>
                    <span className="mt-0.5 block text-[11px] text-zinc-400">
                      {row.subtitle}
                    </span>
                  </span>
                </button>
              );
            })}
          </div>
        )}
      </div>

      {/* Compact Footer: Provider & Kustom + Probe Refresh */}
      <div className="border-t border-white/10 px-2.5 py-2 bg-white/[0.02]">
        <div className="flex items-center justify-between gap-1.5">
          <button
            type="button"
            data-testid="toggle-provider-custom"
            aria-expanded={advancedOpen}
            onClick={() => setAdvancedOpen((v) => !v)}
            className="flex-1 min-w-0 inline-flex items-center justify-between gap-1.5 rounded-lg px-2 py-1 text-[11px] text-zinc-300 hover:bg-white/[0.06]"
          >
            <span className="inline-flex items-center gap-1.5 truncate">
              <Sliders className="h-3 w-3 shrink-0 text-sky-400" />
              <span className="truncate font-medium">
                Provider &amp; Kustom · {providerBadgeLabel}
              </span>
            </span>
            {advancedOpen ? (
              <ChevronUp className="h-3.5 w-3.5 shrink-0 text-zinc-400" />
            ) : (
              <ChevronDown className="h-3.5 w-3.5 shrink-0 text-zinc-400" />
            )}
          </button>

          <button
            type="button"
            aria-label="Deteksi model tersedia"
            title="Probe model tersedia pada API / perangkat"
            onClick={() => void handleFetchModels()}
            className="rounded-lg p-1.5 text-sky-300 hover:bg-white/10"
          >
            <RefreshCw className={`h-3.5 w-3.5 ${fetching ? 'animate-spin' : ''}`} />
          </button>
        </div>

        {advancedOpen && (
          <div className="mt-2 pt-2 border-t border-white/10 space-y-2.5 max-h-64 overflow-y-auto studio-scroll pr-0.5">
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
                    { id: 'openaiCompat', label: 'OpenAI' },
                    { id: 'ollama', label: 'Ollama' },
                  ] as const
                ).map((item) => (
                  <button
                    key={item.id}
                    type="button"
                    onClick={() => handleSelectProvider(item.id)}
                    className={`rounded-lg border px-2 py-1 text-[11px] font-medium transition-colors ${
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

            {/* Detected Model Chips + Custom Model ID */}
            <div className="space-y-1.5">
              <div className="flex flex-wrap gap-1">
                {chips.map((m) => (
                  <button
                    key={m}
                    type="button"
                    onClick={() => handleSelectCustomModel(m)}
                    className={`rounded-md border px-2 py-0.5 text-[10px] transition-colors ${
                      currentModel === m && settings.aiModelTier === 'custom'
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
                      handleSelectCustomModel(customModelDraft);
                    }
                  }}
                  placeholder="Model ID kustom (mis. neon)..."
                  className="flex-1 rounded-lg border border-white/15 bg-black/40 px-2 py-1 text-[11px] text-white placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
                />
                <button
                  type="button"
                  onClick={() => handleSelectCustomModel(customModelDraft)}
                  className="rounded-lg bg-[#0A84FF] px-2.5 py-1 text-[11px] font-medium text-white hover:bg-[#1b8eff]"
                >
                  Apply
                </button>
              </div>
            </div>

            {/* Thinking Off + Temperature + Max Tokens */}
            <div className="grid grid-cols-2 gap-2">
              <div>
                <div className="flex items-center justify-between text-[10.5px] text-zinc-400 mb-1">
                  <span>Creativity</span>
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

              <div>
                <div className="flex items-center justify-between text-[10.5px] text-zinc-400 mb-1">
                  <span>Max Tokens</span>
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
            </div>

            <div className="flex items-center justify-between text-[10.5px] text-zinc-400">
              <span>Matikan Penalaran</span>
              <button
                type="button"
                onClick={() => onUpdateSetting('aiThinkingLevel', 'off')}
                className={`rounded-md border px-2 py-0.5 text-[10px] ${
                  settings.aiThinkingLevel === 'off'
                    ? 'border-sky-400/60 bg-sky-500/20 text-white'
                    : 'border-white/10 bg-white/[0.04] text-zinc-300'
                }`}
              >
                Off
              </button>
            </div>

            {/* Persona + Custom System Prompt */}
            <div className="space-y-1.5">
              <div className="text-[10.5px] text-zinc-400">Persona AI</div>
              <div className="grid grid-cols-3 gap-1">
                {PERSONAS.map((p) => (
                  <button
                    key={p.id}
                    type="button"
                    onClick={() => onUpdateSetting('aiSystemPersona', p.id)}
                    className={`rounded-md border px-1.5 py-1 text-[10px] font-medium ${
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
                placeholder="Instruksi kustom opsional..."
                className="w-full resize-none rounded-lg border border-white/10 bg-black/35 px-2 py-1 text-[10.5px] text-zinc-100 placeholder:text-zinc-500 focus:border-sky-400 focus:outline-none"
              />
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
