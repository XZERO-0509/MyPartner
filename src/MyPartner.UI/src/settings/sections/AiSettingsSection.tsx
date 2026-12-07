import { useState } from 'react';
import {
  ArrowUpRight,
  Check,
  Copy,
  KeyRound,
  Lock,
  Moon,
  RefreshCw,
  ShieldCheck,
  Sparkles,
  Sun,
  Trash2,
} from 'lucide-react';
import { hostBridge } from '../../bridge/hostBridge';
import type {
  AiProviderStatusSnapshot,
  AiRoutingMode,
  AiStudioBackdrop,
  AiStudioTheme,
  AiSystemPersona,
  AiThinkingLevel,
  AiTranslateTone,
  SettingsSnapshot,
} from '../../bridge/types';
import { WorldLanguagePicker } from '../../components/ai/WorldLanguagePicker';
import { TRANSLATE_TONES } from '../../i18n/aiLanguages';
import { t } from '../../i18n/translations';
import { SectionHeader, SettingCard, SliderRow, ToggleRow } from '../components/SettingControls';

export interface AiSettingsSectionProps {
  settings: SettingsSnapshot;
  aiStatus: AiProviderStatusSnapshot | null;
  onUpdate: <K extends keyof SettingsSnapshot>(key: K, value: SettingsSnapshot[K]) => void;
  onRefreshAiStatus: () => void;
}

export function AiSettingsSection({
  settings,
  aiStatus,
  onUpdate,
  onRefreshAiStatus,
}: AiSettingsSectionProps) {
  const [geminiKeyInput, setGeminiKeyInput] = useState('');
  const [openAiKeyInput, setOpenAiKeyInput] = useState('');
  const [testBanner, setTestBanner] = useState<{ ok: boolean; text: string } | null>(null);
  const [testingProvider, setTestingProvider] = useState<string | null>(null);
  const [refreshingOllama, setRefreshingOllama] = useState(false);
  const [fetchingCloudModels, setFetchingCloudModels] = useState<string | null>(null);
  const [cloudModelsMap, setCloudModelsMap] = useState<{ gemini: string[]; openaiCompat: string[] }>({
    gemini: [
      'gemini-3.5-flash',
      'gemini-3.6-flash',
      'gemini-3.5-flash-lite',
      'gemini-4-hydrogen',
      'gemini-4-neon',
      'gemini-2.5-pro',
    ],
    openaiCompat: ['gpt-4o-mini', 'gpt-4o', 'deepseek-chat', 'neon'],
  });
  const [copiedCmd, setCopiedCmd] = useState<string | null>(null);

  const handleFetchProviderModels = async (providerId: 'gemini' | 'openaiCompat') => {
    setFetchingCloudModels(providerId);
    try {
      const res = await hostBridge.send('ai:listProviderModels', { providerId });
      if (res.ok && Array.isArray(res.data) && res.data.length > 0) {
        setCloudModelsMap((prev) => ({ ...prev, [providerId]: res.data! }));
      }
    } catch {
      // Keep presets on transient error.
    } finally {
      setFetchingCloudModels(null);
    }
  };

  const handleSaveSecret = async (providerId: 'gemini' | 'openaiCompat', rawKey: string) => {
    const trimmed = rawKey.trim();
    if (!trimmed) {
      return;
    }
    try {
      const res = await hostBridge.send('ai:saveProviderSecret', { providerId, apiKey: trimmed });
      if (res.ok) {
        if (providerId === 'gemini') {
          setGeminiKeyInput('');
        } else {
          setOpenAiKeyInput('');
        }
        setTestBanner({ ok: true, text: 'API key encrypted and stored securely via Windows DPAPI.' });
        onRefreshAiStatus();
      } else {
        setTestBanner({ ok: false, text: res.errorMessage ?? 'Could not save API key.' });
      }
    } catch (err) {
      setTestBanner({ ok: false, text: err instanceof Error ? err.message : 'Save failed.' });
    }
  };

  const handleDeleteSecret = async (providerId: 'gemini' | 'openaiCompat') => {
    await hostBridge.send('ai:deleteProviderSecret', { providerId }).catch(() => {});
    setTestBanner({ ok: true, text: 'Stored API key removed.' });
    onRefreshAiStatus();
  };

  const handleTest = async (providerId: 'gemini' | 'openaiCompat' | 'ollama') => {
    setTestingProvider(providerId);
    setTestBanner(null);
    try {
      const res = await hostBridge.send('ai:testProviderConnection', { providerId });
      if (res.ok && res.data) {
        setTestBanner({ ok: res.data.ok, text: res.data.message });
      } else {
        setTestBanner({ ok: false, text: res.errorMessage ?? 'Connection test failed.' });
      }
    } catch (err) {
      setTestBanner({ ok: false, text: err instanceof Error ? err.message : 'Connection test failed.' });
    } finally {
      setTestingProvider(null);
    }
  };

  const handleRefreshOllama = async () => {
    setRefreshingOllama(true);
    try {
      await hostBridge.send('ai:listOllamaModels', {});
      onRefreshAiStatus();
    } catch {
      // Ignore probe error cleanly.
    } finally {
      setRefreshingOllama(false);
    }
  };

  const handleCopyCommand = (cmd: string) => {
    if (navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(cmd).catch(() => {});
    }
    setCopiedCmd(cmd);
    setTimeout(() => setCopiedCmd((cur) => (cur === cmd ? null : cur)), 1500);
  };

  const ollamaModels = aiStatus?.ollamaModels ?? [];
  const geminiHasKey = aiStatus?.geminiSecret.hasKey ?? false;
  const geminiHint = aiStatus?.geminiSecret.keyHint ?? '';
  const openAiHasKey = aiStatus?.openAiSecret.hasKey ?? false;
  const openAiHint = aiStatus?.openAiSecret.keyHint ?? '';

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <SectionHeader
          title={t(settings.language, 'aiSettings.title')}
          description={t(settings.language, 'aiSettings.description')}
        />
        <button
          type="button"
          onClick={() => void hostBridge.send('app:openAiStudio', { initialView: 'chat' }).catch(() => {})}
          className="inline-flex items-center gap-1.5 rounded-xl bg-[#0A84FF] px-3 py-2 text-xs font-medium text-white hover:bg-[#1b8eff] transition-colors"
        >
          <Sparkles className="h-3.5 w-3.5" />
          <span>{t(settings.language, 'aiSettings.openStudioBtn')}</span>
          <ArrowUpRight className="h-3.5 w-3.5" />
        </button>
      </div>

      {testBanner && (
        <div
          role="status"
          className={`rounded-xl border px-3.5 py-2 text-xs ${
            testBanner.ok
              ? 'border-emerald-400/35 bg-emerald-500/10 text-emerald-200'
              : 'border-rose-400/35 bg-rose-500/10 text-rose-200'
          }`}
        >
          {testBanner.text}
        </div>
      )}

      {/* Routing & Active Provider */}
      <SettingCard title={t(settings.language, 'aiSettings.routingCard')}>
        <div className="space-y-2">
          <div className="text-xs font-medium text-zinc-200">
            {t(settings.language, 'aiSettings.routingMode')}
          </div>
          <div className="grid grid-cols-3 gap-2">
            {(
              [
                { id: 'auto', title: 'Auto-Offline', desc: 'Cloud default, Ollama failover offline' },
                { id: 'cloudOnly', title: 'Cloud Only', desc: 'Always use Gemini or OpenAI-Compat' },
                { id: 'offlineOnly', title: '100% Offline', desc: 'Force all AI locally to Ollama' },
              ] as const
            ).map((opt) => {
              const active = settings.aiRoutingMode === opt.id;
              return (
                <button
                  key={opt.id}
                  type="button"
                  onClick={() => onUpdate('aiRoutingMode', opt.id as AiRoutingMode)}
                  className={`rounded-xl border p-2.5 text-left transition-colors ${
                    active
                      ? 'border-sky-400/50 bg-sky-500/15 text-white'
                      : 'border-white/10 bg-zinc-950/60 text-zinc-300 hover:bg-white/5'
                  }`}
                >
                  <div className="text-xs font-semibold">{opt.title}</div>
                  <div className="mt-0.5 text-[10.5px] text-zinc-400">{opt.desc}</div>
                </button>
              );
            })}
          </div>
        </div>

        <div className="space-y-1.5 pt-2 border-t border-white/10">
          <div className="text-xs font-medium text-zinc-200">
            {t(settings.language, 'aiSettings.cloudEngine')}
          </div>
          <div className="flex gap-2">
            {(
              [
                { id: 'gemini', label: 'Google Gemini (Recommended)' },
                { id: 'openaiCompat', label: 'OpenAI-Compatible (OpenAI / DeepSeek / LM Studio)' },
              ] as const
            ).map((eng) => {
              const active = settings.aiActiveCloudProvider === eng.id;
              return (
                <button
                  key={eng.id}
                  type="button"
                  onClick={() => onUpdate('aiActiveCloudProvider', eng.id)}
                  className={`flex-1 rounded-xl border px-3 py-2 text-xs font-medium transition-colors ${
                    active
                      ? 'border-sky-400/50 bg-sky-500/15 text-white'
                      : 'border-white/10 bg-zinc-950/60 text-zinc-300 hover:bg-white/5'
                  }`}
                >
                  {eng.label}
                </button>
              );
            })}
          </div>
        </div>
      </SettingCard>

      {/* Google Gemini */}
      <SettingCard
        title="Google Gemini"
        description="Includes native Web Research (Google Search Grounding) and Screen-Snip Vision."
      >
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <div>
            <div className="flex items-center justify-between text-xs text-zinc-300 mb-1">
              <label htmlFor="ai-gemini-model">Model ID (any Gemini model)</label>
              <button
                type="button"
                onClick={() => void handleFetchProviderModels('gemini')}
                className="inline-flex items-center gap-1 text-[10.5px] text-sky-300 hover:text-sky-200"
              >
                <RefreshCw className={`h-3 w-3 ${fetchingCloudModels === 'gemini' ? 'animate-spin' : ''}`} />
                <span>Fetch Models</span>
              </button>
            </div>
            <input
              id="ai-gemini-model"
              type="text"
              value={settings.aiGeminiModel}
              onChange={(e) => onUpdate('aiGeminiModel', e.target.value)}
              placeholder="gemini-3.5-flash"
              className="w-full rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
            />
            <div className="mt-1.5 flex flex-wrap gap-1">
              {cloudModelsMap.gemini.slice(0, 6).map((m) => (
                <button
                  key={m}
                  type="button"
                  onClick={() => onUpdate('aiGeminiModel', m)}
                  className={`rounded-md border px-2 py-0.5 text-[10px] ${
                    settings.aiGeminiModel === m
                      ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                      : 'border-white/10 bg-white/[0.04] text-zinc-400 hover:text-white'
                  }`}
                >
                  {m}
                </button>
              ))}
            </div>
          </div>
          <div>
            <div className="flex items-center justify-between text-xs text-zinc-300 mb-1">
              <span>API Key (DPAPI Encrypted)</span>
              <div className="flex items-center gap-2">
                {geminiHasKey && (
                  <span className="inline-flex items-center gap-1 text-[10.5px] text-emerald-300">
                    <ShieldCheck className="h-3 w-3" />
                    Saved {geminiHint}
                  </span>
                )}
                <button
                  type="button"
                  onClick={() => handleCopyCommand('https://aistudio.google.com/apikey')}
                  className="inline-flex items-center gap-1 text-[10.5px] text-sky-300 hover:text-sky-200"
                >
                  {copiedCmd === 'https://aistudio.google.com/apikey' ? (
                    <Check className="h-3 w-3 text-emerald-400" />
                  ) : (
                    <Copy className="h-3 w-3" />
                  )}
                  <span>
                    {copiedCmd === 'https://aistudio.google.com/apikey'
                      ? 'Copied AI Studio URL'
                      : 'Copy Free Key URL'}
                  </span>
                </button>
              </div>
            </div>
            <p className="mb-1.5 text-[10.5px] text-zinc-400">
              No Google sign-in needed inside app — a free Gemini Developer API key unlocks Flash &amp; 2.5 Pro tiers.
            </p>
            <div className="flex items-center gap-1.5">
              <input
                type="password"
                aria-label="Gemini API key"
                value={geminiKeyInput}
                onChange={(e) => setGeminiKeyInput(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') {
                    e.preventDefault();
                    void handleSaveSecret('gemini', geminiKeyInput);
                  }
                }}
                placeholder={geminiHasKey ? 'Replace existing key...' : 'Paste AIza... or AQ... key'}
                className="flex-1 rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
              />
              <button
                type="button"
                aria-label="Save Gemini API key"
                onClick={() => void handleSaveSecret('gemini', geminiKeyInput)}
                className="inline-flex items-center gap-1 rounded-xl bg-white/10 px-2.5 py-1.5 text-xs font-medium text-white hover:bg-white/20"
              >
                <KeyRound className="h-3.5 w-3.5" />
                <span>Save</span>
              </button>
              {geminiHasKey && (
                <button
                  type="button"
                  aria-label="Delete Gemini key"
                  onClick={() => void handleDeleteSecret('gemini')}
                  className="rounded-xl bg-rose-500/15 px-2.5 py-1.5 text-xs text-rose-200 hover:bg-rose-500/25"
                >
                  <Trash2 className="h-3.5 w-3.5" />
                </button>
              )}
            </div>
          </div>
        </div>
        <div className="flex justify-end">
          <button
            type="button"
            disabled={testingProvider === 'gemini'}
            onClick={() => void handleTest('gemini')}
            className="rounded-xl border border-white/10 bg-white/[0.06] px-3 py-1.5 text-xs text-zinc-200 hover:bg-white/10 disabled:opacity-50"
          >
            {testingProvider === 'gemini' ? 'Testing...' : 'Test Gemini Connection'}
          </button>
        </div>
      </SettingCard>

      {/* OpenAI-Compatible */}
      <SettingCard
        title="OpenAI-Compatible Endpoint"
        description="Connect OpenAI, OpenRouter, DeepSeek, Groq, or local LM Studio via HTTPS (or http://localhost)."
      >
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <div>
            <label htmlFor="ai-openai-url" className="block text-xs text-zinc-300 mb-1">
              Base URL
            </label>
            <input
              id="ai-openai-url"
              type="text"
              value={settings.aiOpenAiBaseUrl}
              onChange={(e) => onUpdate('aiOpenAiBaseUrl', e.target.value)}
              placeholder="https://api.openai.com/v1"
              className="w-full rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
            />
          </div>
          <div>
            <div className="flex items-center justify-between text-xs text-zinc-300 mb-1">
              <label htmlFor="ai-openai-model">Model ID (or custom e.g. neon)</label>
              <button
                type="button"
                onClick={() => void handleFetchProviderModels('openaiCompat')}
                className="inline-flex items-center gap-1 text-[10.5px] text-sky-300 hover:text-sky-200"
              >
                <RefreshCw className={`h-3 w-3 ${fetchingCloudModels === 'openaiCompat' ? 'animate-spin' : ''}`} />
                <span>Fetch Models</span>
              </button>
            </div>
            <input
              id="ai-openai-model"
              type="text"
              value={settings.aiOpenAiModel}
              onChange={(e) => onUpdate('aiOpenAiModel', e.target.value)}
              placeholder="gpt-4o-mini"
              className="w-full rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
            />
            <div className="mt-1.5 flex flex-wrap gap-1">
              {cloudModelsMap.openaiCompat.slice(0, 6).map((m) => (
                <button
                  key={m}
                  type="button"
                  onClick={() => onUpdate('aiOpenAiModel', m)}
                  className={`rounded-md border px-2 py-0.5 text-[10px] ${
                    settings.aiOpenAiModel === m
                      ? 'border-sky-400/50 bg-sky-500/20 text-sky-200'
                      : 'border-white/10 bg-white/[0.04] text-zinc-400 hover:text-white'
                  }`}
                >
                  {m}
                </button>
              ))}
            </div>
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex items-center gap-1.5 flex-1 min-w-[220px]">
            <input
              type="password"
              aria-label="OpenAI-Compatible API key"
              value={openAiKeyInput}
              onChange={(e) => setOpenAiKeyInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  void handleSaveSecret('openaiCompat', openAiKeyInput);
                }
              }}
              placeholder={openAiHasKey ? `Saved ${openAiHint} (replace...)` : 'Optional API key'}
              className="flex-1 rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
            />
            <button
              type="button"
              onClick={() => void handleSaveSecret('openaiCompat', openAiKeyInput)}
              className="rounded-xl bg-white/10 px-2.5 py-1.5 text-xs text-white hover:bg-white/20"
            >
              Save
            </button>
            {openAiHasKey && (
              <button
                type="button"
                aria-label="Delete OpenAI key"
                onClick={() => void handleDeleteSecret('openaiCompat')}
                className="rounded-xl bg-rose-500/15 px-2.5 py-1.5 text-xs text-rose-200"
              >
                <Trash2 className="h-3.5 w-3.5" />
              </button>
            )}
          </div>
          <button
            type="button"
            disabled={testingProvider === 'openaiCompat'}
            onClick={() => void handleTest('openaiCompat')}
            className="rounded-xl border border-white/10 bg-white/[0.06] px-3 py-1.5 text-xs text-zinc-200 hover:bg-white/10"
          >
            {testingProvider === 'openaiCompat' ? 'Testing...' : 'Test Endpoint'}
          </button>
        </div>

        <ToggleRow
          id="ai-openai-vision"
          label="Model Supports Image Vision"
          description="Enable when using gpt-4o / Vision models; disables auto Windows OCR fallback for this provider."
          checked={settings.aiOpenAiSupportsVision}
          onChange={(val) => onUpdate('aiOpenAiSupportsVision', val)}
        />
      </SettingCard>

      {/* Ollama 100% Offline */}
      <SettingCard
        title="Ollama 100% Offline Engine (127.0.0.1)"
        description={
          aiStatus?.ollamaRunning
            ? `Running locally · ${ollamaModels.length} model(s) detected`
            : 'Ollama not detected locally. Recommended for RTX 3060: gemma3:4b (Vision + Japanese/ID/EN) or qwen2.5:7b.'
        }
      >
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 items-end">
          <div>
            <label htmlFor="ai-ollama-port" className="block text-xs text-zinc-300 mb-1">
              Loopback Port
            </label>
            <input
              id="ai-ollama-port"
              type="number"
              min={1024}
              max={65535}
              value={settings.aiOllamaPort}
              onChange={(e) => onUpdate('aiOllamaPort', Math.max(1024, Math.min(65535, Number(e.target.value) || 11434)))}
              className="w-full rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
            />
          </div>

          <div className="sm:col-span-2">
            <label htmlFor="ai-ollama-model" className="block text-xs text-zinc-300 mb-1">
              Offline Model
            </label>
            <div className="flex items-center gap-1.5">
              {ollamaModels.length > 0 ? (
                <select
                  id="ai-ollama-model"
                  value={ollamaModels.includes(settings.aiOllamaModel) ? settings.aiOllamaModel : ollamaModels[0]}
                  onChange={(e) => onUpdate('aiOllamaModel', e.target.value)}
                  className="flex-1 rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
                >
                  {ollamaModels.map((m) => (
                    <option key={m} value={m}>
                      {m}
                    </option>
                  ))}
                </select>
              ) : (
                <input
                  id="ai-ollama-model"
                  type="text"
                  value={settings.aiOllamaModel}
                  onChange={(e) => onUpdate('aiOllamaModel', e.target.value)}
                  placeholder="gemma3:4b"
                  className="flex-1 rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:border-sky-400 focus:outline-none"
                />
              )}
              <button
                type="button"
                onClick={() => void handleRefreshOllama()}
                className="inline-flex items-center gap-1 rounded-xl border border-white/10 bg-white/[0.06] px-2.5 py-1.5 text-xs text-zinc-200 hover:bg-white/10"
              >
                <RefreshCw className={`h-3.5 w-3.5 ${refreshingOllama ? 'animate-spin' : ''}`} />
                <span>Detect</span>
              </button>
              <button
                type="button"
                onClick={() => void handleTest('ollama')}
                className="rounded-xl border border-white/10 bg-white/[0.06] px-2.5 py-1.5 text-xs text-zinc-200 hover:bg-white/10"
              >
                Test
              </button>
            </div>
          </div>
        </div>

        <div className="rounded-xl border border-white/10 bg-zinc-950/70 p-2.5 space-y-1.5 text-[11px] text-zinc-300">
          <div className="font-medium text-zinc-200">Quick Offline Setup Commands:</div>
          {['winget install Ollama.Ollama', 'ollama pull gemma3:4b'].map((cmd) => (
            <div key={cmd} className="flex items-center justify-between gap-2 font-mono text-[10.5px] bg-black/40 rounded-lg px-2.5 py-1">
              <code>{cmd}</code>
              <button
                type="button"
                onClick={() => handleCopyCommand(cmd)}
                className="inline-flex items-center gap-1 text-sky-300 hover:text-sky-200"
              >
                {copiedCmd === cmd ? <Check className="h-3 w-3 text-emerald-400" /> : <Copy className="h-3 w-3" />}
                <span>{copiedCmd === cmd ? 'Copied' : 'Copy'}</span>
              </button>
            </div>
          ))}
        </div>
      </SettingCard>

      {/* AI Capabilities: Thinking, Temperature, Max Tokens, Persona */}
      <SettingCard title="AI Capabilities & Personality">
        {aiStatus?.tiers && aiStatus.tiers.length > 0 && (
          <div className="space-y-1.5 pb-2 border-b border-white/10">
            <div className="text-xs font-medium text-zinc-200">
              Detected AI Tiers on This Device / Subscription
            </div>
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-1.5">
              {aiStatus.tiers.map((tier) => (
                <div
                  key={tier.tierId}
                  title={tier.lockReason ?? tier.displayModel}
                  className={`rounded-xl border px-2.5 py-1.5 text-[11px] ${
                    tier.unlocked
                      ? 'border-emerald-400/35 bg-emerald-500/10 text-emerald-100'
                      : 'border-white/10 bg-zinc-950/60 text-zinc-500'
                  }`}
                >
                  <div className="flex items-center justify-between gap-1 font-semibold">
                    <span className="capitalize">{tier.tierId}</span>
                    {tier.unlocked ? (
                      <Check className="h-3 w-3 text-emerald-400 shrink-0" />
                    ) : (
                      <Lock className="h-3 w-3 text-zinc-500 shrink-0" />
                    )}
                  </div>
                  <div className="mt-0.5 truncate text-[10px] opacity-80">
                    {tier.displayModel}
                  </div>
                </div>
              ))}
            </div>
          </div>
        )}

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <div>
            <div className="text-xs font-medium text-zinc-200 mb-1.5">Thinking / Reasoning Budget</div>
            <div className="grid grid-cols-4 gap-1.5">
              {(['off', 'low', 'medium', 'high'] as const).map((lvl) => (
                <button
                  key={lvl}
                  type="button"
                  onClick={() => onUpdate('aiThinkingLevel', lvl as AiThinkingLevel)}
                  className={`rounded-xl border py-1.5 text-xs font-medium capitalize ${
                    settings.aiThinkingLevel === lvl
                      ? 'border-sky-400/50 bg-sky-500/15 text-white'
                      : 'border-white/10 bg-zinc-950 text-zinc-300'
                  }`}
                >
                  {lvl}
                </button>
              ))}
            </div>
          </div>
          <div>
            <label htmlFor="ai-persona-select" className="block text-xs font-medium text-zinc-200 mb-1.5">
              AI Persona / Role
            </label>
            <select
              id="ai-persona-select"
              value={settings.aiSystemPersona}
              onChange={(e) => onUpdate('aiSystemPersona', e.target.value as AiSystemPersona)}
              className="w-full rounded-xl border border-white/10 bg-zinc-950 px-3 py-1.5 text-xs text-zinc-100 focus:outline-none"
            >
              <option value="default">Default Companion</option>
              <option value="concise">Ultra Concise</option>
              <option value="tutor">Study Tutor (Step-by-Step)</option>
              <option value="coder">Senior Engineer</option>
              <option value="academic">Academic Researcher</option>
              <option value="japanese">Japanese Sensei (Keigo &amp; Furigana)</option>
            </select>
          </div>
        </div>

        <SliderRow
          id="ai-temperature-pct"
          label="Creativity (Temperature ×100)"
          value={settings.aiTemperaturePercent}
          min={0}
          max={150}
          step={5}
          onChange={(val) => onUpdate('aiTemperaturePercent', val)}
        />

        <SliderRow
          id="ai-max-tokens"
          label="Max Output Tokens"
          value={settings.aiMaxOutputTokens}
          min={512}
          max={8192}
          step={256}
          onChange={(val) => onUpdate('aiMaxOutputTokens', val)}
        />
      </SettingCard>

      {/* Translator & Glassmorphism Defaults */}
      <SettingCard title="Translator & Glassmorphism AI Studio Defaults">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <div className="text-sm font-medium text-zinc-100">Default Target Language &amp; Tone</div>
            <div className="text-xs text-zinc-400">Used automatically by Select-to-Translate ({settings.hotkeySelectTranslate}).</div>
          </div>
          <div className="flex items-center gap-2">
            <WorldLanguagePicker
              value={settings.aiDefaultTargetLanguage}
              onChange={(lang) => onUpdate('aiDefaultTargetLanguage', lang)}
              ariaLabel="Default target language"
            />
            <select
              aria-label="Default translation tone"
              value={settings.aiDefaultTone}
              onChange={(e) => onUpdate('aiDefaultTone', e.target.value as AiTranslateTone)}
              className="rounded-xl border border-white/15 bg-zinc-950 px-2.5 py-1.5 text-xs text-zinc-100 focus:outline-none"
            >
              {TRANSLATE_TONES.map((tOpt) => (
                <option key={tOpt.id} value={tOpt.id}>
                  {tOpt.label}
                </option>
              ))}
            </select>
          </div>
        </div>

        <div className="flex items-center justify-between pt-2 border-t border-white/10">
          <div>
            <div className="text-sm font-medium text-zinc-100">AI Studio Glass Surface Theme</div>
            <div className="text-xs text-zinc-400">Luminous VisionOS bright glass (Light) or sleek dark glass (Dark).</div>
          </div>
          <div className="flex gap-1.5">
            {(
              [
                { id: 'light', label: 'Light', Icon: Sun },
                { id: 'dark', label: 'Dark', Icon: Moon },
              ] as const
            ).map(({ id, label, Icon }) => (
              <button
                key={id}
                type="button"
                onClick={() => onUpdate('aiStudioTheme', id as AiStudioTheme)}
                className={`inline-flex items-center gap-1.5 rounded-xl border px-3 py-1.5 text-xs font-medium ${
                  settings.aiStudioTheme === id
                    ? 'border-sky-400/50 bg-sky-500/15 text-white'
                    : 'border-white/10 bg-zinc-950 text-zinc-300'
                }`}
              >
                <Icon className="h-3.5 w-3.5" />
                <span>{label}</span>
              </button>
            ))}
          </div>
        </div>

        <div className="flex items-center justify-between pt-2 border-t border-white/10">
          <div>
            <div className="text-sm font-medium text-zinc-100">AI Studio Glass Texture</div>
            <div className="text-xs text-zinc-400">Floating clear glass, frosted liquid Bubble texture, Acrylic, or Mica.</div>
          </div>
          <div className="flex gap-1.5">
            {(['clear', 'bubble', 'acrylic', 'mica'] as const).map((mat) => (
              <button
                key={mat}
                type="button"
                onClick={() => onUpdate('aiStudioBackdrop', mat as AiStudioBackdrop)}
                className={`rounded-xl border px-3 py-1.5 text-xs font-medium capitalize ${
                  settings.aiStudioBackdrop === mat
                    ? 'border-sky-400/50 bg-sky-500/15 text-white'
                    : 'border-white/10 bg-zinc-950 text-zinc-300'
                }`}
              >
                {mat}
              </button>
            ))}
          </div>
        </div>

        <SliderRow
          id="ai-studio-opacity"
          label="AI Studio Window Background Opacity"
          value={settings.aiStudioOpacityPercent}
          min={0}
          max={100}
          step={1}
          unit="%"
          onChange={(val) => onUpdate('aiStudioOpacityPercent', val)}
        />

        <SliderRow
          id="ai-studio-text-opacity"
          label="AI Studio Text &amp; Content Opacity"
          value={settings.aiStudioTextOpacityPercent}
          min={15}
          max={100}
          step={1}
          unit="%"
          onChange={(val) => onUpdate('aiStudioTextOpacityPercent', val)}
        />
      </SettingCard>
    </div>
  );
}
