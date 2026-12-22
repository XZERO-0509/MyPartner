import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hostBridge } from '../bridge/hostBridge';
import type { HostPushMessage, NotebookSummary, WeatherSnapshot } from '../bridge/types';
import { AiQuickOverlay } from '../components/AiQuickOverlay';
import { SafeMarkdownView } from '../components/ai/SafeMarkdownView';
import { WorldLanguagePicker } from '../components/ai/WorldLanguagePicker';
import { ExpandedCard } from '../components/ExpandedCard';
import { IslandShell } from '../components/IslandShell';
import { islandStore } from '../state/islandStore';
import { AiStudioApp } from '../studio/AiStudioApp';

const MOCK_WEATHER: WeatherSnapshot = {
  location: {
    city: 'Jakarta',
    region: 'DKI Jakarta',
    country: 'Indonesia',
    latitude: -6.2088,
    longitude: 106.8456,
    timezone: 'Asia/Jakarta',
    isAutoDetected: true,
  },
  temperatureC: 27,
  apparentTemperatureC: 30,
  tempMaxC: 31,
  tempMinC: 24,
  weatherCode: 63,
  conditionKind: 'rain',
  conditionLabel: 'Hujan',
  isDay: true,
  humidityPercent: 84,
  cloudCoverPercent: 90,
  windSpeedKmh: 16,
  windDirectionDeg: 220,
  windGustsKmh: 28,
  pressureHpa: 1009,
  precipitationMm: 2.1,
  rainMm: 2.1,
  visibilityKm: 7.5,
  uvIndex: 4,
  usAqi: 46,
  pm25: 11.2,
  pm10: 21.5,
  sunriseIso: '2026-12-07T05:30',
  sunsetIso: '2026-12-07T18:02',
  hourly: [
    {
      timeIso: '2026-12-07T12:00',
      temperatureC: 27,
      weatherCode: 63,
      conditionKind: 'rain',
      isDay: true,
      precipitationProbability: 85,
    },
  ],
  daily: [
    {
      dateIso: '2026-12-07',
      weatherCode: 63,
      conditionKind: 'rain',
      conditionLabel: 'Hujan',
      tempMaxC: 31,
      tempMinC: 24,
      precipitationProbabilityMax: 85,
      uvIndexMax: 6,
      sunriseIso: '2026-12-07T05:30',
      sunsetIso: '2026-12-07T18:02',
    },
  ],
  updatedAt: '2026-12-07T03:00:00Z',
};

describe('MP Workspace, Animated Weather, Keyless Translator & Topic Notebooks UI', () => {
  let subscribers: Array<(msg: HostPushMessage) => void> = [];
  let notebookStore: NotebookSummary[] = [];

  beforeEach(() => {
    subscribers = [];
    notebookStore = [
      {
        id: 'nb-1',
        title: 'JAVA : semester 2',
        emoji: '💻',
        coverImageDataUrl: null,
        colorAccent: null,
        pinned: false,
        sourceCount: 3,
        createdAt: '2026-11-26T00:00:00Z',
        updatedAt: '2026-12-06T00:00:00Z',
      },
    ];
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
    vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'weather:get') {
        return { id: 'w-1', type, ok: true, data: MOCK_WEATHER as never };
      }
      if (type === 'notebook:list') {
        return { id: 'n-1', type, ok: true, data: notebookStore as never };
      }
      if (type === 'notebook:create') {
        const p = payload as { title?: string; emoji?: string };
        const created: NotebookSummary = {
          id: 'nb-2',
          title: p.title || 'Notebook baru',
          emoji: p.emoji || '📘',
          coverImageDataUrl: null,
          colorAccent: null,
          pinned: false,
          sourceCount: 0,
          createdAt: '2026-12-07T03:00:00Z',
          updatedAt: '2026-12-07T03:00:00Z',
        };
        notebookStore = [created, ...notebookStore];
        return { id: 'n-2', type, ok: true, data: created as never };
      }
      if (type === 'notebook:get') {
        const p = payload as { notebookId: string };
        const nb = notebookStore.find((n) => n.id === p.notebookId) ?? notebookStore[0]!;
        return {
          id: 'n-3',
          type,
          ok: true,
          data: { notebook: nb, sources: [] } as never,
        };
      }
      if (type === 'data:crud') {
        const p = payload as { entity?: string; action?: string };
        if (p.action === 'list') {
          return { id: 'd-1', type, ok: true, data: [] as never };
        }
      }
      return { id: '9', type, ok: true, data: {} as never };
    });
  });

  afterEach(() => {
    cleanup();
  });

  it('renders hidden Quick Translate trigger in ExpandedCard and opens AiQuickOverlay without AI Chat tab', async () => {
    islandStore.getState().expand('live');
    render(<ExpandedCard />);

    const trigger = screen.getByTestId('hidden-ai-trigger');
    fireEvent.click(trigger);

    await waitFor(() => {
      expect(screen.getByTestId('ai-quick-overlay')).toBeTruthy();
    });
    expect(screen.getByRole('button', { name: 'Translate' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Snip OCR' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: /^AI$/i })).toBeNull();
  });

  it('supports searching presets and entering any custom target language in WorldLanguagePicker', () => {
    const onChange = vi.fn();
    render(
      <WorldLanguagePicker
        value="Japanese"
        onChange={onChange}
        allowAutoDetect
        ariaLabel="Target language"
      />,
    );

    fireEvent.click(screen.getByRole('button', { name: 'Target language' }));
    const search = screen.getByPlaceholderText(/Search any language/i);
    fireEvent.change(search, { target: { value: 'Japanese' } });

    const customInput = screen.getByLabelText('Custom target language');
    fireEvent.change(customInput, { target: { value: 'Javanese' } });

    const useCustom = screen.getByRole('button', { name: 'Use' });
    fireEvent.click(useCustom);

    expect(onChange).toHaveBeenCalledWith('Javanese');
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
      expect(
        hostBridge.send,
      ).toHaveBeenCalledWith(
        'data:crud',
        expect.objectContaining({
          entity: 'scratchpad',
          action: 'create',
          title: 'Lecture 1',
        }),
      );
    });
  });

  it('masks AiQuickOverlay keyless translation output in PrivacyMode with explicit Reveal toggle', async () => {
    islandStore.getState().setPrivacyMode(true);
    render(<AiQuickOverlay onClose={vi.fn()} />);

    const textarea = screen.getByPlaceholderText(/Tempel atau tulis teks/i);
    fireEvent.change(textarea, { target: { value: 'Halo dunia' } });
    fireEvent.click(screen.getByRole('button', { name: /Send AI prompt/i }));

    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith(
        'ai:translate',
        expect.objectContaining({ text: 'Halo dunia' }),
      );
    });

    const sentPayload = vi
      .mocked(hostBridge.send)
      .mock.calls.find(([cmd]) => cmd === 'ai:translate')?.[1] as { requestId: string };

    for (const sub of subscribers) {
      sub({
        type: 'ai:streamDelta',
        payload: {
          requestId: sentPayload.requestId,
          deltaText: 'Hello secret world',
          done: true,
          usedProvider: 'keylessTranslate',
          usedModel: 'Instant Translate',
          isOfflineFallback: false,
        },
      });
    }

    await waitFor(() => {
      expect(screen.getByText(/Output hidden while Privacy Mode is active/i)).toBeTruthy();
    });
    expect(screen.queryByText('Hello secret world')).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: /Reveal/i }));
    await waitFor(() => {
      expect(screen.getByText('Hello secret world')).toBeTruthy();
    });
  });

  it('renders MP Workspace following parent language across Weather, Topic Notebooks, Agenda, Keyless Translate & Documents without backdrop-filter', async () => {
    const currentDir = dirname(fileURLToPath(import.meta.url));
    const studioCss = readFileSync(resolve(currentDir, '../styles/studio.css'), 'utf8');
    const withoutComments = studioCss.replace(/\/\*[\s\S]*?\*\//g, '');
    expect(withoutComments).not.toContain('backdrop-filter');

    render(<AiStudioApp />);
    expect(screen.getByText('MP Workspace')).toBeTruthy();

    // Wait for animated Weather dashboard & live rain animation (default 'en')
    const canvas = await screen.findByTestId('weather-animation-canvas');
    await waitFor(() => {
      expect(canvas.getAttribute('data-weather-condition')).toBe('rain');
    });
    expect(screen.getByText('Jakarta')).toBeTruthy();

    // Preview animation switching (Clear / Rain) in default 'en'
    fireEvent.click(screen.getByRole('button', { name: 'Clear' }));
    expect(canvas.getAttribute('data-weather-condition')).toBe('clear');

    // Push parent language change -> 'id'
    act(() => {
      for (const sub of subscribers) {
        sub({ type: 'app:bootstrap', payload: { settings: { language: 'id' } } });
      }
    });
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Cerah' })).toBeTruthy();
    });

    // Switch to Topic Notebooks ("Notebook saya" in 'id')
    fireEvent.click(screen.getByRole('button', { name: 'Notebook' }));
    expect(await screen.findByText('JAVA : semester 2')).toBeTruthy();
    expect(screen.getByRole('button', { name: /Notebook saya/i })).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /\+ Notebook baru/i }));
    const titleInput = screen.getByLabelText('Nama notebook baru');
    fireEvent.change(titleInput, { target: { value: 'DATABASE(SEM2)' } });
    fireEvent.click(screen.getByRole('button', { name: 'Buat Notebook' }));

    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith(
        'notebook:create',
        expect.objectContaining({ title: 'DATABASE(SEM2)' }),
      );
    });

    // Switch to Agenda in 'id', then push 'ja'
    fireEvent.click(screen.getByRole('button', { name: 'Agenda' }));
    expect(await screen.findByText(/Agenda & Daftar Tugas/i)).toBeTruthy();

    act(() => {
      for (const sub of subscribers) {
        sub({ type: 'app:bootstrap', payload: { settings: { language: 'ja' } } });
      }
    });
    await waitFor(() => {
      expect(screen.getByText(/予定とタスクリスト/i)).toBeTruthy();
    });
    expect(screen.getByRole('button', { name: '天気' })).toBeTruthy();

    // Switch back to 'en' and verify Translate & Documents
    act(() => {
      for (const sub of subscribers) {
        sub({ type: 'app:bootstrap', payload: { settings: { language: 'en' } } });
      }
    });

    fireEvent.click(await screen.findByRole('button', { name: 'Translate' }));
    const sourceBox = screen.getByPlaceholderText(/Paste Japanese, English/i);
    fireEvent.change(sourceBox, { target: { value: 'Selamat pagi' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Translate' })[0]!);
    expect(screen.getByText('Translating...')).toBeTruthy();

    // Switch to Documents
    fireEvent.click(screen.getByRole('button', { name: 'Documents' }));
    expect(screen.getByRole('button', { name: /Export \.pdf/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Export \.docx/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Export \.xlsx/i })).toBeTruthy();
  });

  it('displays weather icon and temperature inside idle IslandShell only when idleShowWeather is enabled', () => {
    islandStore.setState({
      mode: 'idle',
      primaryActivity: null,
      secondaryActivity: null,
      transient: null,
      weather: MOCK_WEATHER,
    });
    islandStore.getState().updateSettings({
      idleDisplay: 'minimal',
      idleShowWeather: false,
      weatherUnit: 'C',
    });

    render(<IslandShell />);
    expect(screen.queryByTestId('idle-weather-pill')).toBeNull();

    act(() => {
      islandStore.getState().updateSettings({ idleShowWeather: true });
    });
    const pillC = screen.getByTestId('idle-weather-pill');
    expect(pillC.textContent).toContain('27°C');

    act(() => {
      islandStore.getState().updateSettings({ weatherUnit: 'F' });
    });
    expect(screen.getByTestId('idle-weather-pill').textContent).toContain('81°F');
  });

  it('keeps MP Workspace HUD chrome readable in Light Clear (0%) and Stealth Mode', async () => {
    render(<AiStudioApp />);
    const root = screen.getByTestId('ai-studio-root');

    act(() => {
      for (const sub of subscribers) {
        sub({
          type: 'app:bootstrap',
          payload: {
            settings: {
              aiStudioTheme: 'light',
              aiStudioBackdrop: 'clear',
              aiStudioOpacityPercent: 0,
              aiStudioTextOpacityPercent: 20,
              aiStudioStealthMode: false,
            },
          },
        });
      }
    });

    await waitFor(() => {
      expect(root.getAttribute('data-studio-low-alpha')).toBe('true');
    });

    expect(Number(root.style.getPropertyValue('--studio-chrome-alpha'))).toBeGreaterThanOrEqual(0.8);
    expect(Number(root.style.getPropertyValue('--studio-chrome-opacity'))).toBeGreaterThanOrEqual(0.94);

    const minimizeBtn = screen.getByRole('button', { name: 'Minimize' });
    expect(minimizeBtn.className).toContain('text-zinc-900');

    // Toggle Stealth Mode -> chrome stays visible (>= 0.60 alpha, >= 0.88 opacity)
    fireEvent.click(screen.getByTestId('stealth-mode-toggle'));
    await waitFor(() => {
      expect(Number(root.style.getPropertyValue('--studio-chrome-alpha'))).toBeGreaterThanOrEqual(0.6);
      expect(Number(root.style.getPropertyValue('--studio-chrome-opacity'))).toBeGreaterThanOrEqual(0.88);
    });
  });
});
