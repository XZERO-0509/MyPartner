import '@testing-library/jest-dom/vitest';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { DEFAULT_SETTINGS, type ClipboardEntry } from '../bridge/types';
import {
  classifyClipboardEntry,
  countClipboardCategories,
  filterClipboardEntries,
} from '../utils/clipboardFilter';
import { DESKTOP_LOOK_PRESETS } from '../settings/looksPresets';
import { AppearanceSection } from '../settings/sections/AppearanceSection';
import { SystemTab } from '../components/tabs/SystemTab';
import { ShelfTab } from '../components/tabs/ShelfTab';
import { FocusTab } from '../components/tabs/FocusTab';
import { LiveTab } from '../components/tabs/LiveTab';
import { islandStore } from '../state/islandStore';
import { hostBridge } from '../bridge/hostBridge';

describe('v3.0.0 Paket All-Rounder', () => {
  afterEach(() => {
    cleanup();
  });

  beforeEach(() => {
    vi.restoreAllMocks();
    islandStore.setState({
      settings: { ...DEFAULT_SETTINGS },
      shelfItems: [],
      clipboardEntries: [],
      audioOutputs: [],
      bluetoothDevices: [],
    });
  });

  it('classifies, counts, and filters clipboard entries accurately', () => {
    const entries: ClipboardEntry[] = [
      { id: 1, contentType: 'text', textContent: 'hello world', pinned: false, createdAt: '2027-01-01' },
      { id: 2, contentType: 'text', textContent: 'https://github.com/XZERO-0509/MyPartner', pinned: false, createdAt: '2027-01-01' },
      { id: 3, contentType: 'image', imagePath: 'data:image/png;base64,AA==', pinned: false, createdAt: '2027-01-01' },
      { id: 4, contentType: 'text', textContent: 'javascript:alert(1)', pinned: false, createdAt: '2027-01-01' },
    ];

    expect(classifyClipboardEntry(entries[0]!)).toBe('text');
    expect(classifyClipboardEntry(entries[1]!)).toBe('link');
    expect(classifyClipboardEntry(entries[2]!)).toBe('image');
    // Non-http(s) pseudo-scheme must be treated as plain text, not a link.
    expect(classifyClipboardEntry(entries[3]!)).toBe('text');

    expect(countClipboardCategories(entries)).toEqual({
      all: 4,
      text: 2,
      links: 1,
      images: 1,
    });

    expect(filterClipboardEntries(entries, 'links').map((e) => e.id)).toEqual([2]);
    expect(filterClipboardEntries(entries, 'images').map((e) => e.id)).toEqual([3]);
    expect(filterClipboardEntries(entries, 'text').map((e) => e.id)).toEqual([1, 4]);
  });

  it('applies coordinated Looks Preset patch and exposes Desktop Widgets toggles in AppearanceSection', () => {
    const onUpdate = vi.fn();
    render(<AppearanceSection settings={{ ...DEFAULT_SETTINGS }} onUpdate={onUpdate} />);

    expect(DESKTOP_LOOK_PRESETS).toHaveLength(5);
    fireEvent.click(screen.getByTestId('look-preset-midnightCyber'));
    expect(onUpdate).toHaveBeenCalledWith('style', 'notch');
    expect(onUpdate).toHaveBeenCalledWith('desktopWidgetTheme', 'midnightCyber');
    expect(onUpdate).toHaveBeenCalledWith('aiStudioBackdrop', 'acrylic');

    const enableWidgets = screen.getByLabelText(/Enable Desktop Widgets/i);
    fireEvent.click(enableWidgets);
    expect(onUpdate).toHaveBeenCalledWith('desktopWidgetsEnabled', true);
  });

  it('renders Per-App Volume Mixer in SystemTab and dispatches volume/mute updates', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type: string) => {
      if (type === 'audio:listOutputs') {
        return { ok: true, type, data: { devices: [] } } as never;
      }
      if (type === 'audio:listAppSessions') {
        return {
          ok: true,
          type,
          data: {
            sessions: [
              {
                sessionId: 'sess-spotify',
                processId: 1234,
                displayName: 'Spotify',
                processName: 'spotify',
                volumePercent: 72,
                isMuted: false,
                isActive: true,
                accentColor: '#1DB954',
              },
            ],
          },
        } as never;
      }
      return { ok: true, type, data: { updated: true } } as never;
    });

    render(<SystemTab />);
    await waitFor(() => {
      expect(screen.getByTestId('app-mixer-row-spotify')).toBeInTheDocument();
    });

    fireEvent.change(screen.getByLabelText('Spotify volume'), { target: { value: '50' } });
    expect(sendSpy).toHaveBeenCalledWith('audio:setAppSessionVolume', {
      sessionId: 'sess-spotify',
      volume: 0.5,
    });

    fireEvent.click(screen.getByLabelText('Mute Spotify'));
    expect(sendSpy).toHaveBeenCalledWith('audio:setAppSessionMute', {
      sessionId: 'sess-spotify',
      muted: true,
    });
  });

  it('renders offline QR card for Send to Phone and filters clipboard in ShelfTab', async () => {
    islandStore.setState({
      shelfItems: [
        { id: 7, filePath: 'C:\\Temp\\note.txt', displayName: 'note.txt', fileSize: 120, addedAt: '2027-01-01' },
      ],
      clipboardEntries: [
        { id: 1, contentType: 'text', textContent: 'Plain note', pinned: false, createdAt: '2027-01-01' },
        { id: 2, contentType: 'text', textContent: 'https://example.com', pinned: false, createdAt: '2027-01-01' },
      ],
    });

    vi.spyOn(hostBridge, 'send').mockImplementation(async (type: string) => {
      if (type === 'shelf:getLanShareStatus') {
        return { ok: true, type, data: { active: false, fileSize: 0, port: 0, maxDownloads: 0, downloadsUsed: 0, qrSize: 0 } } as never;
      }
      if (type === 'shelf:startLanShare') {
        return {
          ok: true,
          type,
          data: {
            active: true,
            shareId: 'abcd1234',
            fileName: 'note.txt',
            fileSize: 120,
            url: 'http://192.168.1.10:50000/d/token',
            lanIp: '192.168.1.10',
            port: 50000,
            expiresAtUtc: new Date(Date.now() + 180_000).toISOString(),
            maxDownloads: 3,
            downloadsUsed: 0,
            qrSize: 3,
            qrModules: '101010101',
          },
        } as never;
      }
      return { ok: true, type, data: {} } as never;
    });

    render(<ShelfTab />);

    fireEvent.click(screen.getByLabelText('Send to Phone note.txt'));
    await waitFor(() => {
      expect(screen.getByTestId('lan-share-qr-card')).toBeInTheDocument();
    });
    expect(screen.getByRole('img', { name: /QR code/i })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('tab', { name: /Links/i }));
    expect(screen.getByText('https://example.com')).toBeInTheDocument();
    expect(screen.queryByText('Plain note')).not.toBeInTheDocument();
  });

  it('shows updated quick timer preset pills (5, 10, 25, 45) in FocusTab', () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({ ok: true, type: 'data:crud', data: [] } as never);
    render(<FocusTab />);
    expect(screen.getByRole('button', { name: '+5m' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '+10m' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '+25m' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '+45m' })).toBeInTheDocument();
  });

  it('exposes Full-Screen Lyrics Stage look, animation, toggles, and font scale controls in AppearanceSection', () => {
    const onUpdate = vi.fn();
    render(<AppearanceSection settings={{ ...DEFAULT_SETTINGS }} onUpdate={onUpdate} />);

    fireEvent.click(screen.getByRole('button', { name: /Vinyl Ambient/i }));
    expect(onUpdate).toHaveBeenCalledWith('lyricsStageLayout', 'vinylAmbient');

    fireEvent.click(screen.getByRole('button', { name: /Typewriter/i }));
    expect(onUpdate).toHaveBeenCalledWith('lyricsStageAnimation', 'typewriter');

    fireEvent.click(screen.getByLabelText(/Beat Visualizer & Particles/i));
    expect(onUpdate).toHaveBeenCalledWith('lyricsStageVisualizerEnabled', false);

    fireEvent.click(screen.getByLabelText(/Uppercase Poster Style/i));
    expect(onUpdate).toHaveBeenCalledWith('lyricsStageUppercase', false);

    fireEvent.change(screen.getByLabelText(/Lyrics Font Scale/i), { target: { value: '120' } });
    expect(onUpdate).toHaveBeenCalledWith('lyricsStageFontScalePercent', 120);
  });

  it('renders Drapeo 36-bar AudioWaveformScrubber inside LiveTab and dispatches seek', () => {
    islandStore.setState({
      media: {
        status: 'playing',
        title: 'Dusk Till Dawn',
        artist: 'ZAYN',
        positionSec: 120,
        durationSec: 240,
        isMusic: true,
      },
    });
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({ ok: true, type: 'media:control' } as never);

    render(<LiveTab />);
    const waveform = screen.getByTestId('audio-waveform-scrubber');
    expect(waveform.querySelectorAll('[data-waveform-bar]')).toHaveLength(36);

    fireEvent.change(screen.getByLabelText('Seek media position'), { target: { value: '180' } });
    expect(sendSpy).toHaveBeenCalledWith('media:control', {
      action: 'seek',
      positionSec: 180,
    });
  });
});
