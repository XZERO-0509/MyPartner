import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hostBridge } from '../bridge/hostBridge';
import type { CaptionStatusSnapshot, HostPushMessage } from '../bridge/types';
import { islandStore } from '../state/islandStore';
import { LiveCaptionsWorkspaceView } from '../studio/LiveCaptionsWorkspaceView';
import { formatCaptionsToSrt, splitCaptionWordGroups } from '../utils/captionSrt';

const MOCK_CAPTION_STATE: CaptionStatusSnapshot = {
  isRunning: false,
  state: 'idle',
  statusMessage: null,
  engine: 'whisperLocal',
  activeBackend: 'Vulkan GPU',
  audioSource: 'mic',
  audioLevel: 0.35,
  detectedLanguage: 'id',
  overlayUrl: 'http://127.0.0.1:18765/subtitle-overlay',
  overlayConnectedClients: 1,
  modelDownloadProgress: null,
  modelDownloadingId: null,
  hasGroqApiKey: false,
  hasDeepgramApiKey: false,
  config: {
    engine: 'whisperLocal',
    whisperModel: 'large-v3-turbo-q5_0',
    audioSource: 'mic',
    inputDeviceId: null,
    languageMode: 'auto',
    bilingualEnabled: true,
    targetLanguage: 'en',
    customVocabularyPrompt: '',
    silenceThresholdDb: -42,
    chunkPauseMs: 650,
    maxSegmentSeconds: 8,
    overlayPort: 18765,
    style: {
      theme: 'spotify',
      fontSizePx: 38,
      maxVisibleLines: 2,
      highlightColor: '#ffffff',
      accentColor: '#38bdf8',
      translationColor: '#e0f2fe',
      backgroundOpacity: 0,
      verticalPosition: 'bottom',
      textAlign: 'center',
      showLanguageBadge: true,
      showTranslation: true,
      fontFamily: 'Plus Jakarta Sans',
      textShadowIntensity: 85,
      displayMode: 'sentence',
      wordsPerChunk: 3,
      autoHideAfterSec: 10,
    },
  },
  models: [
    {
      id: 'large-v3-turbo-q5_0',
      displayName: 'Large v3 Turbo Q5 (Recommended · 574 MB)',
      approxSizeMb: 574,
      recommended: true,
      installed: true,
      fileSizeBytes: 601_000_000,
    },
  ],
  inputDevices: [{ id: 'mic-1', name: 'USB Streaming Mic', isDefault: true }],
  recentLines: [
    {
      id: 'line-1',
      timestampMs: 1_760_000_000_000,
      originalText: 'Halo semuanya selamat datang!',
      translatedText: 'Hello everyone welcome!',
      detectedLanguage: 'id',
      detectedLanguageLabel: 'ID',
      isFinal: true,
      durationMs: 2200,
      confidence: 0.97,
    },
  ],
};

describe('Live Captions Studio & SRT Export', () => {
  let subscribers: Array<(msg: HostPushMessage) => void> = [];

  beforeEach(() => {
    subscribers = [];
    vi.restoreAllMocks();
    islandStore.getState().dispose();
    vi.spyOn(hostBridge, 'subscribe').mockImplementation((cb) => {
      subscribers.push(cb);
      return () => {
        subscribers = subscribers.filter((s) => s !== cb);
      };
    });
  });

  afterEach(() => {
    cleanup();
  });

  it('formats bilingual caption entries cleanly into valid SubRip (.srt)', () => {
    const srt = formatCaptionsToSrt([
      {
        id: '1',
        timestampMs: 1000,
        originalText: 'Selamat datang di live',
        translatedText: 'Welcome to the live stream',
        detectedLanguage: 'id',
        detectedLanguageLabel: 'ID',
        isFinal: true,
        durationMs: 2400,
        confidence: 0.98,
      },
      {
        id: '2',
        timestampMs: 4000,
        originalText: 'みなさんこんばんは',
        translatedText: 'Good evening everyone',
        detectedLanguage: 'ja',
        detectedLanguageLabel: 'JA',
        isFinal: true,
        durationMs: 1800,
        confidence: 0.95,
      },
    ]);

    expect(srt).toContain('1\r\n00:00:00,000 --> 00:00:02,400\r\nSelamat datang di live\r\nWelcome to the live stream');
    expect(srt).toContain('2\r\n00:00:03,000 --> 00:00:04,800\r\nみなさんこんばんは\r\nGood evening everyone');
  });

  it('splits caption phrases into configured word chunks and CJK glyph chunks', () => {
    expect(splitCaptionWordGroups('Halo semua selamat datang', 1)).toEqual(['Halo', 'semua', 'selamat', 'datang']);
    expect(splitCaptionWordGroups('Halo semua selamat datang', 2)).toEqual(['Halo semua', 'selamat datang']);
    expect(splitCaptionWordGroups('皆さんこんにちは！', 2)).toEqual(['皆さんこ', 'んにちは', '！']);
  });

  it('updates islandStore liveCaptionsRunning when captions:state arrives', () => {
    expect(islandStore.getState().liveCaptionsRunning).toBe(false);
    islandStore.getState().applyHostMessage({
      type: 'captions:state',
      payload: { ...MOCK_CAPTION_STATE, isRunning: true, detectedLanguage: 'ja' },
    });
    expect(islandStore.getState().liveCaptionsRunning).toBe(true);
    expect(islandStore.getState().liveCaptionsDetectedLang).toBe('ja');
  });

  it('renders OBS overlay URL, Spotify preview stage, starts/stops captions, and switches overlay theme', async () => {
    let stateSnapshot: CaptionStatusSnapshot = {
      ...MOCK_CAPTION_STATE,
      config: {
        ...MOCK_CAPTION_STATE.config,
        style: { ...MOCK_CAPTION_STATE.config.style },
      },
    };
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'captions:getState') {
        return { id: '1', type, ok: true, data: stateSnapshot as never };
      }
      if (type === 'captions:start') {
        stateSnapshot = { ...stateSnapshot, isRunning: true, state: 'listening' };
        return {
          id: '2',
          type,
          ok: true,
          data: stateSnapshot as never,
        };
      }
      if (type === 'captions:sendTest') {
        return {
          id: '3',
          type,
          ok: true,
          data: {
            id: 'test-2',
            timestampMs: 1_760_000_005_000,
            originalText: 'Audio check clear!',
            translatedText: 'Cek audio jernih!',
            detectedLanguage: 'en',
            detectedLanguageLabel: 'EN',
            isFinal: true,
            durationMs: 2100,
            confidence: 0.99,
          } as never,
        };
      }
      if (type === 'captions:updateConfig') {
        stateSnapshot = {
          ...stateSnapshot,
          config: (payload as { config: CaptionStatusSnapshot['config'] }).config,
        };
        return { id: '4', type, ok: true, data: stateSnapshot as never };
      }
      return { id: 'x', type, ok: true, data: undefined as never };
    });

    const onSendToDoc = vi.fn();
    render(
      <LiveCaptionsWorkspaceView
        language="en"
        surfaceTheme="dark"
        onSendToDocument={onSendToDoc}
      />,
    );

    await waitFor(() => {
      expect(screen.getByText('http://127.0.0.1:18765/subtitle-overlay')).toBeTruthy();
    });

    expect(screen.getByTestId('captions-obs-clients').textContent).toContain('1 overlay connected');
    expect(screen.getByTestId('captions-preview-stage').textContent).toContain('Halo semuanya selamat datang!');
    expect(screen.getByTestId('captions-preview-stage').textContent).toContain('Hello everyone welcome!');

    fireEvent.click(screen.getByTestId('captions-toggle-btn'));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('captions:start', {});
    });

    subscribers.forEach((cb) => cb({ type: 'captions:level', payload: { audioLevel: 0.72 } }));
    await waitFor(() => {
      expect(document.body.textContent).toContain('Audio 72%');
    });

    fireEvent.click(screen.getByTestId('captions-test-btn'));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('captions:sendTest', {});
      expect(screen.getByTestId('captions-preview-stage').textContent).toContain('Audio check clear!');
    });

    fireEvent.click(screen.getByText('Overlay Style'));
    fireEvent.click(screen.getByTestId('captions-theme-karaoke'));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'captions:updateConfig',
        expect.objectContaining({
          config: expect.objectContaining({
            style: expect.objectContaining({ theme: 'karaoke' }),
          }),
        }),
      );
    });

    fireEvent.click(screen.getByText('Audio & Translate'));
    fireEvent.click(screen.getByTestId('captions-cadence-words'));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'captions:updateConfig',
        expect.objectContaining({
          config: expect.objectContaining({
            style: expect.objectContaining({ displayMode: 'words' }),
          }),
        }),
      );
    });

    fireEvent.change(screen.getByTestId('captions-words-slider'), { target: { value: '1' } });
    fireEvent.click(screen.getByTestId('captions-pause-4000'));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'captions:updateConfig',
        expect.objectContaining({
          config: expect.objectContaining({
            chunkPauseMs: 4000,
          }),
        }),
      );
    });

    fireEvent.click(screen.getByTestId('captions-export-srt-btn'));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'ai:exportDocument',
        expect.objectContaining({
          format: 'srt',
          content: expect.stringContaining('-->'),
        }),
      );
    });

    fireEvent.click(screen.getByText('To Documents'));
    expect(onSendToDoc).toHaveBeenCalledTimes(1);
    expect(subscribers.length).toBeGreaterThan(0);
  });
});
