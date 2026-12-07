import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hostBridge } from '../bridge/hostBridge';
import type { HostPushMessage } from '../bridge/types';
import { AiQuickOverlay } from '../components/AiQuickOverlay';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';
import { WorldLanguagePicker } from '../components/ai/WorldLanguagePicker';
import { ExpandedCard } from '../components/ExpandedCard';
import { islandStore } from '../state/islandStore';
import { AiStudioApp } from '../studio/AiStudioApp';

describe('Phase 2A AI Partner, Translator & Glassmorphism AI Studio UI', () => {
  let subscribers: Array<(msg: HostPushMessage) => void> = [];

  beforeEach(() => {
    subscribers = [];
    vi.restoreAllMocks();
    islandStore.getState().dispose();
    islandStore.getState().updateSettings({
      moduleAiEnabled: true,
      moduleCalculatorEnabled: true,
      privacyMode: false,
    });
    vi.spyOn(hostBridge, 'subscribe').mockImplementation((cb) => {
      subscribers.push(cb);
      return () => {
        subscribers = subscribers.filter((s) => s !== cb);
      };
    });
    vi.spyOn(hostBridge, 'send').mockImplementation(async (type) => {
      if (type === 'ai:getProviderStatus') {
        return {
          id: '1',
          type,
          ok: true,
          data: {
            networkOnline: true,
            activeProvider: 'gemini',
            activeModel: 'gemini-2.5-flash',
            routingMode: 'auto',
            ollamaRunning: true,
            ollamaModels: ['gemma3:4b'],
            geminiSecret: { providerId: 'gemini', hasKey: true, keyHint: '••••1234' },
            openAiSecret: { providerId: 'openaiCompat', hasKey: false, keyHint: '' },
            stateBadge: 'online',
            activeTier: 'auto',
            detectedCloudModels: ['gemini-2.5-flash', 'gemini-2.5-flash-lite'],
            tiers: [
              {
                tierId: 'auto',
                modelId: 'gemini-2.5-flash',
                displayModel: 'Beradaptasi dengan kebutuhan...',
                providerId: 'gemini',
                unlocked: true,
              },
              {
                tierId: 'everyday',
                modelId: 'gemini-2.5-flash-lite',
                displayModel: 'Gemini 2.5 Flash Lite',
                providerId: 'gemini',
                unlocked: true,
              },
              {
                tierId: 'deep',
                modelId: 'gemini-2.5-flash',
                displayModel: 'Gemini 2.5 Flash',
                providerId: 'gemini',
                unlocked: true,
              },
              {
                tierId: 'complex',
                modelId: '',
                displayModel: 'Pro / Complex',
                providerId: 'gemini',
                unlocked: false,
                lockReason: 'Model Pro/Complex tidak tersedia pada API key ini',
              },
            ],
          } as never,
        };
      }
      if (type === 'ai:listSessions') {
        return { id: '2', type, ok: true, data: [] as never };
      }
      return { id: '9', type, ok: true, data: {} as never };
    });
  });

  afterEach(() => {
    cleanup();
  });

  it('renders hidden AI micro-trigger in ExpandedCard and opens AiQuickOverlay', async () => {
    islandStore.getState().expand('live');
    render(<ExpandedCard />);

    const trigger = screen.getByTestId('hidden-ai-trigger');
    fireEvent.click(trigger);

    await waitFor(() => {
      expect(screen.getByTestId('ai-quick-overlay')).toBeTruthy();
    });
  });

  it('supports searching presets and entering any custom target language in WorldLanguagePicker', () => {
    const onChange = vi.fn();
    render(<WorldLanguagePicker value="Indonesian" onChange={onChange} allowAutoDetect />);

    fireEvent.click(screen.getByRole('button', { name: /select language/i }));
    const customInput = screen.getByLabelText('Custom target language');
    fireEvent.change(customInput, { target: { value: 'Japanese Keigo (Honorific)' } });
    fireEvent.click(screen.getByRole('button', { name: 'Use' }));

    expect(onChange).toHaveBeenCalledWith('Japanese Keigo (Honorific)');
  });

  it('renders Markdown tables, verified citations, degraded web warning, and confirmed action cards without HTML injection', async () => {
    const { container } = render(
      <SafeMarkdownView
        webSearchDegraded
        content={[
          '| Kanji | Reading |',
          '| --- | --- |',
          '| 講義 | こうぎ |',
          '',
          '<script>alert(1)</script> [Bad](javascript:alert(1))',
        ].join('\n')}
        citations={[{ title: 'Verified Doc', url: 'https://example.com/doc' }]}
        proposedActions={[
          {
            kind: 'saveNote',
            label: 'Save to Notes',
            params: { title: 'Lecture 1', content: 'Summary body' },
          },
        ]}
      />,
    );

    expect(container.querySelector('script')).toBeNull();
    expect(screen.getByText(/Answered offline \/ without live web search/i)).toBeTruthy();
    expect(screen.getByText('講義')).toBeTruthy();
    expect(screen.getByText('Verified Doc')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /Save to Notes/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('data:crud', expect.objectContaining({
        entity: 'scratchpad',
        action: 'create',
        title: 'Lecture 1',
      }));
    });
  });

  it('masks AiQuickOverlay output in PrivacyMode with explicit Reveal toggle', async () => {
    islandStore.getState().setPrivacyMode(true);
    render(<AiQuickOverlay onClose={vi.fn()} />);

    const textarea = screen.getByPlaceholderText(/Ask AI anything/i);
    fireEvent.change(textarea, { target: { value: 'Hello AI' } });
    fireEvent.click(screen.getByRole('button', { name: /Send AI prompt/i }));

    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith(
        'ai:sendPrompt',
        expect.objectContaining({ prompt: 'Hello AI' }),
      );
    });

    const sentPayload = vi
      .mocked(hostBridge.send)
      .mock.calls.find(([cmd]) => cmd === 'ai:sendPrompt')?.[1] as { requestId: string };

    for (const sub of subscribers) {
      sub({
        type: 'ai:streamDelta',
        payload: {
          requestId: sentPayload.requestId,
          deltaText: 'Secret answer content',
          done: true,
          usedProvider: 'gemini',
          usedModel: 'gemini-2.5-flash',
          isOfflineFallback: false,
        },
      });
    }

    await waitFor(() => {
      expect(screen.getByText(/Output hidden while Privacy Mode is active/i)).toBeTruthy();
    });
    expect(screen.queryByText('Secret answer content')).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: /Reveal/i }));
    await waitFor(() => {
      expect(screen.getByText('Secret answer content')).toBeTruthy();
    });
  });

  it('renders VisionOS spatial glass UI, Light/Dark toggle, tiered AI selector, and opacity sliders without backdrop-filter blur', async () => {
    const currentDir = dirname(fileURLToPath(import.meta.url));
    const studioCss = readFileSync(resolve(currentDir, '../styles/studio.css'), 'utf8');
    // CSS rule check (ignoring explanatory comments) ensures zero heavy backdrop-filter rules
    const withoutComments = studioCss.replace(/\/\*[\s\S]*?\*\//g, '');
    expect(withoutComments).not.toContain('backdrop-filter');

    render(<AiStudioApp />);
    expect(screen.getByText('AI Studio')).toBeTruthy();
    expect(screen.getByTestId('ai-studio-root').getAttribute('data-studio-backdrop')).toBe('clear');

    // Light -> Dark spatial glass polarity switch
    fireEvent.click(screen.getByTestId('studio-theme-dark'));
    expect(hostBridge.send).toHaveBeenCalledWith('studio:windowControl', {
      action: 'setTheme',
      value: 'dark',
    });

    // Open tiered AI & reasoning popover
    fireEvent.click(screen.getByTestId('model-capabilities-trigger'));
    await waitFor(() => {
      expect(screen.getByTestId('ai-tier-complex')).toBeTruthy();
    });

    // Clicking a locked tier shows actionable lock reason and free API key onboarding button
    fireEvent.click(screen.getByTestId('ai-tier-complex'));
    expect(screen.getByText(/Model Pro\/Complex tidak tersedia/i)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /Ambil API Key Gratis/i }));
    expect(hostBridge.send).toHaveBeenCalledWith('app:openExternalLink', {
      url: 'https://aistudio.google.com/apikey',
    });

    // Selecting an unlocked tier updates both aiModelTier & provider model
    fireEvent.click(screen.getByTestId('ai-tier-everyday'));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', expect.objectContaining({
      entity: 'settings',
      action: 'set',
      key: 'aiModelTier',
      value: 'everyday',
    }));

    // Collapsible Tingkat penalaran selection
    fireEvent.click(screen.getByTestId('reasoning-high'));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', expect.objectContaining({
      entity: 'settings',
      action: 'set',
      key: 'aiThinkingLevel',
      value: 'high',
    }));

    // Expand Provider & Kustom drawer to apply custom model (e.g. neon)
    fireEvent.click(screen.getByTestId('toggle-provider-custom'));
    const customModelInput = screen.getByLabelText('Custom model ID');
    fireEvent.change(customModelInput, { target: { value: 'neon' } });
    fireEvent.click(screen.getByRole('button', { name: 'Apply' }));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', expect.objectContaining({
      entity: 'settings',
      action: 'set',
      key: 'aiGeminiModel',
      value: 'neon',
    }));

    // Test Glass & Opacity popover (independent Window 0-100% + Text 15-100% + Clear backdrop)
    fireEvent.click(screen.getByTestId('glass-opacity-trigger'));
    const windowSlider = screen.getByLabelText('Glass window opacity');
    fireEvent.change(windowSlider, { target: { value: '5' } });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', expect.objectContaining({
      entity: 'settings',
      action: 'set',
      key: 'aiStudioOpacityPercent',
      value: 5,
    }));

    const textSlider = screen.getByLabelText('Text content opacity');
    fireEvent.change(textSlider, { target: { value: '45' } });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', expect.objectContaining({
      entity: 'settings',
      action: 'set',
      key: 'aiStudioTextOpacityPercent',
      value: 45,
    }));

    fireEvent.click(screen.getByRole('button', { name: 'Clear' }));
    expect(hostBridge.send).toHaveBeenCalledWith('studio:windowControl', {
      action: 'setBackdrop',
      value: 'clear',
    });

    fireEvent.click(screen.getByRole('button', { name: 'Bubble' }));
    expect(hostBridge.send).toHaveBeenCalledWith('studio:windowControl', {
      action: 'setBackdrop',
      value: 'bubble',
    });
    expect(screen.getByTestId('ai-studio-root').getAttribute('data-studio-backdrop')).toBe('bubble');

    fireEvent.click(screen.getByRole('button', { name: 'Translate' }));
    expect(screen.getByPlaceholderText(/Paste Japanese, English/i)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Document' }));
    expect(screen.getByRole('button', { name: /Export \.pdf/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Export \.docx/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Export \.xlsx/i })).toBeTruthy();
  });

  it('surfaces ai:streamDelta error payload as alert banner in AI Studio without losing stream', async () => {
    render(<AiStudioApp />);

    const composer = screen.getByPlaceholderText(/Tulis prompt atau tempel catatan di sini/i);
    fireEvent.change(composer, { target: { value: 'tolong jelaskan aku tentang algebra' } });
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));

    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith(
        'ai:sendPrompt',
        expect.objectContaining({ prompt: 'tolong jelaskan aku tentang algebra' }),
      );
    });

    const sendCall = vi
      .mocked(hostBridge.send)
      .mock.calls.find(([cmd]) => cmd === 'ai:sendPrompt');
    const reqId = (sendCall?.[1] as { requestId: string }).requestId;

    const errMsg: HostPushMessage = {
      type: 'ai:streamDelta',
      payload: {
        requestId: reqId,
        sessionId: 'sess-err',
        deltaText: '',
        done: true,
        usedProvider: 'gemini',
        usedModel: 'gemini-2.5-flash',
        isOfflineFallback: false,
        errorCode: 'ai_error',
        errorMessage: 'Gemini API key belum diatur dan Ollama lokal (port 11434) tidak berjalan.',
      },
    };
    subscribers.forEach((cb) => cb(errMsg));

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('Gemini API key belum diatur');
    expect(screen.getByRole('button', { name: /Buka Settings/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Ambil API Key Gratis/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Send' })).toBeTruthy();
  });

  it('triggers ai:captureSnip once from rail and does not re-trigger when switching back to Chat', async () => {
    render(<AiStudioApp />);

    fireEvent.click(screen.getByRole('button', { name: 'Rail screen snip' }));
    await waitFor(() => {
      const snipCalls = vi
        .mocked(hostBridge.send)
        .mock.calls.filter(([cmd]) => cmd === 'ai:captureSnip');
      expect(snipCalls).toHaveLength(1);
    });

    fireEvent.click(screen.getByRole('button', { name: 'Translate' }));
    expect(screen.getByPlaceholderText(/Paste Japanese, English/i)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Chat' }));
    expect(screen.getByPlaceholderText(/Tulis prompt atau tempel catatan di sini/i)).toBeTruthy();

    const snipCallsAfter = vi
      .mocked(hostBridge.send)
      .mock.calls.filter(([cmd]) => cmd === 'ai:captureSnip');
    expect(snipCallsAfter).toHaveLength(1);
  });

  it('shows Menerjemahkan... state and renders streamed translation in TranslatorStudioView', async () => {
    render(<AiStudioApp />);

    fireEvent.click(screen.getByRole('button', { name: 'Translate' }));
    const sourceBox = screen.getByPlaceholderText(/Paste Japanese, English/i);
    fireEvent.change(sourceBox, { target: { value: 'Halo dunia' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Translate' })[0]!);

    expect(screen.getByText('Menerjemahkan...')).toBeTruthy();

    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith(
        'ai:translate',
        expect.objectContaining({ text: 'Halo dunia' }),
      );
    });

    const trCall = vi
      .mocked(hostBridge.send)
      .mock.calls.find(([cmd]) => cmd === 'ai:translate');
    const reqId = (trCall?.[1] as { requestId: string }).requestId;

    subscribers.forEach((cb) =>
      cb({
        type: 'ai:streamDelta',
        payload: {
          requestId: reqId,
          sessionId: null,
          deltaText: 'Hello world',
          done: false,
          usedProvider: 'gemini',
          usedModel: 'gemini-3.5-flash',
          isOfflineFallback: false,
        },
      }),
    );

    expect(await screen.findByText(/Hello world/)).toBeTruthy();
  });
});
