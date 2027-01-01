import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hostBridge } from '../bridge/hostBridge';
import { DEFAULT_SETTINGS } from '../bridge/types';
import { focusEngineStore } from '../state/focusEngine';
import { islandStore } from '../state/islandStore';
import { publishMediaBeat } from '../state/mediaBeatBus';
import { formatTimeShort } from '../utils/formatters';
import {
  getIslandShadow,
  isSafeImageSrc,
  normalizeAccentColor,
} from '../utils/colorExtract';
import {
  IslandShell,
  NOTCH_EAR_DIP,
  buildUnifiedNotchPaths,
  getSpringTransition,
} from '../components/IslandShell';
import { CompactView } from '../components/CompactView';
import { SplitBubble } from '../components/SplitBubble';
import { TransientToast } from '../components/TransientToast';
import { ExpandedCard } from '../components/ExpandedCard';
import { LiveTab } from '../components/tabs/LiveTab';
import { FocusTab } from '../components/tabs/FocusTab';
import { AgendaTab } from '../components/tabs/AgendaTab';
import { NotesTab } from '../components/tabs/NotesTab';
import { ShelfTab } from '../components/tabs/ShelfTab';
import { SystemTab } from '../components/tabs/SystemTab';

function resetStore() {
  focusEngineStore.getState().resetAll();
  islandStore.getState().dispose();
  islandStore.setState({
    mode: 'idle',
    activeTab: 'live',
    activities: [],
    primaryActivity: null,
    secondaryActivity: null,
    secondaryCycleIndex: 0,
    transient: null,
    media: null,
    musicAppDetected: false,
    musicAppName: null,
    privacy: {
      cameraActive: false,
      cameraApps: [],
      micActive: false,
      micApps: [],
    },
    systemPulse: null,
    shelfItems: [],
    clipboardEntries: [],
    timersAlarms: [],
    settings: { ...DEFAULT_SETTINGS },
    isFullscreen: false,
    isManuallyHidden: false,
    isSummonedOverFullscreen: false,
    isDraggingOverDesktopTop: false,
    isPointerInside: false,
    isTyping: false,
    isDragging: false,
    isPinned: false,
    isModalDialogOpen: false,
    isCalculatorOpen: false,
    isCommandPaletteOpen: false,
    audioOutputs: [],
    bluetoothDevices: [],
    agendaScanBusy: false,
    agendaScanStatus: null,
    agendaScanReview: null,
    hasFocus: false,
    privacyMode: false,
    dndMode: false,
    volumePercent: 65,
    isMuted: false,
    brightnessPercent: 80,
    brightnessSupported: true,
  });
}

function collectSourceFiles(dir: string): string[] {
  const entries = readdirSync(dir);
  const files: string[] = [];
  for (const entry of entries) {
    if (entry === '__tests__' || entry === 'node_modules') {
      continue;
    }
    const full = join(dir, entry);
    if (statSync(full).isDirectory()) {
      files.push(...collectSourceFiles(full));
    } else if (/\.(ts|tsx|css)$/.test(entry)) {
      files.push(full);
    }
  }
  return files;
}

describe('Dynamic Island UI Components', () => {
  beforeEach(() => {
    resetStore();
    vi.restoreAllMocks();
  });

  afterEach(() => {
    cleanup();
    resetStore();
  });

  it('switches between Floating Pill and Notch-style with concave SVG ears and clears hit rects when hidden', () => {
    const { container, rerender } = render(<IslandShell />);

    const primaryHit = container.querySelector('[data-island-hit="primary"]') as HTMLElement | null;
    expect(primaryHit).toBeTruthy();
    expect(primaryHit?.getAttribute('data-island-style')).toBe('pill');
    expect(screen.queryByTestId('notch-unified-svg')).toBeNull();

    act(() => {
      islandStore.getState().updateSettings({ style: 'notch', topMarginPx: 14 });
    });
    rerender(<IslandShell />);

    const notchHit = container.querySelector('[data-island-hit="primary"]') as HTMLElement | null;
    expect(notchHit?.getAttribute('data-island-style')).toBe('notch');
    expect(screen.getByTestId('notch-unified-svg')).toBeTruthy();

    act(() => {
      islandStore.getState().setManuallyHidden(true);
    });
    rerender(<IslandShell />);

    expect(container.querySelectorAll('[data-island-hit]')).toHaveLength(0);
  });

  it('defines distinct spring physics presets for snappy, balanced, and soft animation feels', () => {
    const snappy = getSpringTransition('snappy');
    const balanced = getSpringTransition('balanced');
    const soft = getSpringTransition('soft');

    expect(snappy.type).toBe('spring');
    expect(snappy.stiffness).toBeGreaterThan(balanced.stiffness);
    expect(balanced.stiffness).toBeGreaterThan(soft.stiffness);
    expect(soft.mass).toBeGreaterThan(snappy.mass);
  });

  it('renders CompactView with activity slot, tabular-nums countdown, and green/orange privacy dots', () => {
    render(
      <CompactView
        activity={{
          id: 'pomo-1',
          kind: 'Pomodoro',
          title: 'Deep Work',
          subtitle: 'Focus',
          isActive: true,
          remainingSeconds: 1500,
        }}
        media={null}
        privacy={{
          cameraActive: true,
          cameraApps: ['Microsoft Teams'],
          micActive: true,
          micApps: ['Discord'],
        }}
        ambientGlow
      />,
    );

    expect(screen.getByText('25:00')).toBeTruthy();
    expect(screen.getByTestId('privacy-dot-camera')).toBeTruthy();
    expect(screen.getByTestId('privacy-dot-mic')).toBeTruthy();
  });

  it('renders non-Latin Vietnamese and Japanese synced lyrics with typing-text animation in CompactView', () => {
    vi.useFakeTimers();
    try {
      const vietnameseLine = 'Lạc trôi giữa đời vô định ✨';
      render(
        <CompactView
          activity={{
            id: 'smtc-media',
            kind: 'Media',
            title: 'Lạc Trôi',
            isActive: true,
          }}
          media={{
            status: 'playing',
            title: 'Lạc Trôi',
            artist: 'Sơn Tùng M-TP',
            positionSec: 12,
            durationSec: 233,
            isMusic: true,
          }}
          privacy={{
            cameraActive: false,
            cameraApps: [],
            micActive: false,
            micApps: [],
          }}
          activeLyricText={vietnameseLine}
          activeLyricDurationSec={2.4}
        />,
      );

      const typingEl = screen.getByTestId('compact-typing-lyric');
      expect(typingEl.getAttribute('title')).toBe(vietnameseLine);

      act(() => {
        vi.advanceTimersByTime(3000);
      });

      expect(typingEl.textContent).toBe(vietnameseLine);
    } finally {
      vi.useRealTimers();
    }
  });

  it('renders full Vietnamese translations across ExpandedCard tabs, FocusTab, NotesTab, ShelfTab, and SystemTab without wrapping tabs', async () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: 'vi-1',
      type: 'ok',
      ok: true,
      data: [] as never,
    });

    act(() => {
      islandStore.getState().updateSettings({ language: 'vi' });
      islandStore.getState().expand('focus');
    });

    render(<ExpandedCard />);

    const tabButtons = screen.getAllByRole('tab');
    expect(tabButtons).toHaveLength(6);
    for (const btn of tabButtons) {
      expect(btn.className).toContain('whitespace-nowrap');
    }
    expect(screen.getByRole('tab', { name: 'Trực tiếp' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Tập trung' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Lịch trình' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Ghi chú' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Kệ tệp' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Hệ thống' })).toBeTruthy();

    // FocusTab Vietnamese strings
    expect(screen.getByRole('button', { name: 'Nghỉ ngắn' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Nghỉ dài' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Bắt đầu' })).toBeTruthy();
    expect(screen.getByText('Nhiệm vụ tập trung hiện tại')).toBeTruthy();
    expect(screen.getByText('Chưa liên kết nhiệm vụ')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Chọn việc' })).toBeTruthy();
    expect(screen.getByText('Phiên')).toBeTruthy();
    expect(screen.getByText('Hôm nay')).toBeTruthy();
    expect(screen.getByText('Tuần này')).toBeTruthy();

    // NotesTab Vietnamese strings
    fireEvent.click(screen.getByRole('tab', { name: 'Ghi chú' }));
    await waitFor(() => {
      expect(screen.getByText('Ghi chú nhanh')).toBeTruthy();
      expect(screen.getByText('Danh sách việc cần làm')).toBeTruthy();
    });

    // ShelfTab Vietnamese strings
    fireEvent.click(screen.getByRole('tab', { name: 'Kệ tệp' }));
    await waitFor(() => {
      expect(screen.getByText('Kệ tệp tin')).toBeTruthy();
      expect(screen.getByRole('button', { name: 'Thêm tệp' })).toBeTruthy();
    });

    // SystemTab Vietnamese strings
    fireEvent.click(screen.getByRole('tab', { name: 'Hệ thống' }));
    await waitFor(() => {
      expect(screen.getByText('Cảm biến quyền riêng tư')).toBeTruthy();
    });
  });

  it('renders SplitBubble with secondary hit target and cycles on click and wheel', () => {
    const onCycle = vi.fn();
    const { container } = render(
      <SplitBubble
        activity={{
          id: 'timer-2',
          kind: 'Timer',
          title: 'Tea',
          isActive: true,
          remainingSeconds: 180,
        }}
        media={null}
        onCycle={onCycle}
      />,
    );

    const bubble = container.querySelector('[data-island-hit="secondary"]') as HTMLElement;
    expect(bubble).toBeTruthy();
    fireEvent.click(bubble);
    expect(onCycle).toHaveBeenCalledWith(1);
    fireEvent.wheel(bubble, { deltaY: -100 });
    expect(onCycle).toHaveBeenCalledTimes(2);
  });

  it('redacts notification title and body when privacyMode is active on TransientToast', () => {
    const { rerender } = render(
      <TransientToast
        item={{
          kind: 'notification',
          appName: 'WhatsApp',
          title: 'Budi',
          body: 'Kode OTP 1234',
        }}
        privacyMode={false}
      />,
    );

    expect(screen.getByText('Kode OTP 1234')).toBeTruthy();
    expect(screen.getByText(/WhatsApp/i)).toBeTruthy();

    rerender(
      <TransientToast
        item={{
          kind: 'notification',
          appName: 'WhatsApp',
          title: 'Budi',
          body: 'Kode OTP 1234',
        }}
        privacyMode
      />,
    );

    expect(screen.queryByText('Kode OTP 1234')).toBeNull();
    expect(screen.queryByText('Budi')).toBeNull();
    expect(screen.getByText(/WhatsApp/i)).toBeTruthy();
  });

  it('renders ExpandedCard with all 6 tabs and gear button opening Settings window', () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: undefined as never,
    });

    act(() => {
      islandStore.getState().expand('live');
    });

    render(<ExpandedCard />);

    const tabNames = ['Live', 'Focus', 'Agenda', 'Notes', 'Shelf', 'System'];
    for (const label of tabNames) {
      expect(screen.getByRole('tab', { name: new RegExp(label, 'i') })).toBeTruthy();
    }

    fireEvent.click(screen.getByRole('button', { name: /open settings/i }));
    expect(sendSpy).toHaveBeenCalledWith('app:openSettingsWindow', {});
  });

  it('renders LiveTab with media controls, active timers, agenda, and privacy apps', () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: undefined as never,
    });

    act(() => {
      islandStore.setState({
        media: {
          status: 'playing',
          title: 'Starlight',
          artist: 'Muse',
          accentColor: '#38bdf8',
          positionSec: 45,
          durationSec: 240,
        },
        activities: [
          {
            id: 'pomo-1',
            kind: 'Pomodoro',
            title: 'Write Spec',
            isActive: true,
            remainingSeconds: 600,
          },
          {
            id: 'agenda-1',
            kind: 'Agenda',
            title: 'Design Sync',
            isActive: true,
            remainingSeconds: 420,
          },
        ],
        privacy: {
          cameraActive: true,
          cameraApps: ['Zoom.exe'],
          micActive: true,
          micApps: ['Zoom.exe'],
        },
      });
    });

    render(<LiveTab />);

    expect(screen.getByText('Starlight')).toBeTruthy();
    expect(screen.getByText('Muse')).toBeTruthy();
    expect(screen.getByText('Write Spec')).toBeTruthy();
    expect(screen.getByText('Design Sync')).toBeTruthy();
    expect(screen.getAllByText(/Zoom\.exe/).length).toBeGreaterThanOrEqual(1);

    fireEvent.click(screen.getByRole('button', { name: /play|pause/i }));
    expect(sendSpy).toHaveBeenCalledWith('media:control', { action: 'playPause' });

    fireEvent.click(screen.getByRole('button', { name: /next/i }));
    expect(sendSpy).toHaveBeenCalledWith('media:control', { action: 'next' });
  });

  it('renders FocusTab with Pomodoro controls, focus task, and stats', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const crud = payload as { entity: string; action: string };
        if (crud.entity === 'checklist' && crud.action === 'list') {
          return {
            id: '1',
            type,
            ok: true,
            data: [
              {
                id: 7,
                text: 'Ship Phase 1 UI',
                completed: false,
                isFocusTask: true,
                sortOrder: 0,
                createdAt: '2026-11-29T00:00:00Z',
              },
            ] as never,
          };
        }
        if (crud.entity === 'pomodoro' && crud.action === 'stats') {
          return {
            id: '2',
            type,
            ok: true,
            data: {
              totalSessions: 4,
              completedSessions: 3,
              totalFocusSeconds: 4500,
              todayFocusSeconds: 1500,
              weekFocusSeconds: 4500,
            } as never,
          };
        }
      }
      return { id: '3', type, ok: true, data: undefined as never };
    });

    render(<FocusTab />);

    await waitFor(() => {
      expect(screen.getByText('Ship Phase 1 UI')).toBeTruthy();
      expect(screen.getByText(/^25m$/)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /start/i }));
    expect(screen.getByRole('button', { name: /pause/i })).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /skip/i }));
    expect(sendSpy).toHaveBeenCalledWith(
      'data:crud',
      expect.objectContaining({ entity: 'pomodoro', action: 'log' }),
    );
  });

  it('renders AgendaTab with monthly grid, quick-add event, and .ics import', async () => {
    const todayIso = new Date().toISOString();
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const crud = payload as { entity: string; action: string };
        if (crud.entity === 'calendar' && crud.action === 'occurrences') {
          return {
            id: '1',
            type,
            ok: true,
            data: [
              {
                event: {
                  id: 1,
                  title: 'Morning Standup',
                  notes: '',
                  startAt: todayIso,
                  endAt: todayIso,
                  recurrence: 'daily',
                  reminderMinutes: 15,
                  source: 'local',
                },
                startAt: todayIso,
                endAt: todayIso,
              },
            ] as never,
          };
        }
      }
      if (type === 'calendar:importIcs') {
        return { id: '2', type, ok: true, data: { importedCount: 2 } as never };
      }
      return { id: '3', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().expand('agenda');
    });

    render(<AgendaTab />);

    await waitFor(() => {
      expect(screen.getByText('Morning Standup')).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /import \.ics/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('calendar:importIcs', {});
    });

    fireEvent.click(screen.getByRole('button', { name: /\+ event|new event/i }));
    const titleInput = screen.getByPlaceholderText(/event title/i);
    fireEvent.focus(titleInput);
    expect(islandStore.getState().isTyping).toBe(true);
    fireEvent.change(titleInput, { target: { value: '1:1 Sync' } });
    fireEvent.click(screen.getByRole('button', { name: /save event/i }));

    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'data:crud',
        expect.objectContaining({
          entity: 'calendar',
          action: 'create',
          title: '1:1 Sync',
        }),
      );
    });
  });

  it('renders NotesTab safely with parseSafeMarkdown, app:openExternalLink routing, privacyMode mask, and checklist Set Focus', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const crud = payload as { entity: string; action: string };
        if (crud.entity === 'scratchpad' && crud.action === 'list') {
          return {
            id: '1',
            type,
            ok: true,
            data: [
              {
                id: 1,
                title: 'Quick Note',
                content: 'Check [Docs](https://example.com) and [Evil](javascript:alert(1)) <script>xss()</script>',
                pinned: true,
                updatedAt: '2026-11-29T00:00:00Z',
              },
            ] as never,
          };
        }
        if (crud.entity === 'checklist' && crud.action === 'list') {
          return {
            id: '2',
            type,
            ok: true,
            data: [
              {
                id: 11,
                text: 'Review PR',
                completed: false,
                isFocusTask: false,
                sortOrder: 0,
                createdAt: '2026-11-29T00:00:00Z',
              },
            ] as never,
          };
        }
      }
      return { id: '3', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().expand('notes');
    });

    const { rerender } = render(<NotesTab />);

    await waitFor(() => {
      expect(screen.getByText('Docs')).toBeTruthy();
      expect(screen.getByText('Review PR')).toBeTruthy();
    });

    // Safe Markdown strips javascript: URL and escapes raw script text
    const links = document.querySelectorAll('a[href^="javascript:"]');
    expect(links).toHaveLength(0);
    expect(screen.getByText(/<script>xss\(\)<\/script>/)).toBeTruthy();

    fireEvent.click(screen.getByText('Docs'));
    expect(sendSpy).toHaveBeenCalledWith('app:openExternalLink', {
      url: 'https://example.com/',
    });

    fireEvent.click(screen.getByRole('button', { name: /set as focus|focus/i }));
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'checklist',
      action: 'setFocus',
      id: 11,
    });

    act(() => {
      islandStore.getState().setPrivacyMode(true);
    });
    rerender(<NotesTab />);
    expect(screen.queryByText('Docs')).toBeNull();
    expect(screen.getByText(/hidden in privacy mode/i)).toBeTruthy();
  });

  it('renders ShelfTab with pointer drag-out threshold, file actions, and clipboard history actions', () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: undefined as never,
    });

    act(() => {
      islandStore.setState({
        shelfItems: [
          {
            id: 42,
            filePath: 'C:\\Users\\Demo\\report.pdf',
            displayName: 'report.pdf',
            fileSize: 2048,
            addedAt: '2026-11-29T00:00:00Z',
          },
        ],
        clipboardEntries: [
          {
            id: 99,
            contentType: 'text',
            textContent: 'npm test -- --run',
            imagePath: null,
            pinned: false,
            createdAt: '2026-11-29T00:00:00Z',
          },
        ],
      });
    });

    render(<ShelfTab />);

    const fileRow = screen.getByTestId('shelf-item-42');
    fireEvent.mouseDown(fileRow, { clientX: 100, clientY: 100 });
    fireEvent.mouseMove(window, { clientX: 120, clientY: 100 });
    expect(sendSpy).toHaveBeenCalledWith('shelf:startDragOut', { itemId: 42 });
    fireEvent.mouseUp(window);

    fireEvent.click(screen.getByRole('button', { name: /^open$/i }));
    expect(sendSpy).toHaveBeenCalledWith('shelf:openFile', { itemId: 42 });

    fireEvent.click(screen.getByRole('button', { name: /^reveal$/i }));
    expect(sendSpy).toHaveBeenCalledWith('shelf:revealFile', { itemId: 42 });

    fireEvent.click(screen.getByRole('button', { name: /copy clip/i }));
    expect(sendSpy).toHaveBeenCalledWith('clipboard:copyItem', { itemId: 99 });

    fireEvent.click(screen.getByRole('button', { name: /pin clip/i }));
    expect(sendSpy).toHaveBeenCalledWith('clipboard:togglePin', { itemId: 99 });

    fireEvent.click(screen.getByRole('button', { name: /clear unpinned/i }));
    expect(sendSpy).toHaveBeenCalledWith('clipboard:clearUnpinned', {});
  });

  it('renders SystemTab with live metrics, audio/brightness sliders, and privacy apps', () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: undefined as never,
    });

    act(() => {
      islandStore.setState({
        systemPulse: {
          cpuPercent: 34.5,
          ramUsedGb: 9.2,
          ramTotalGb: 16.0,
          batteryPercent: 82,
          isCharging: true,
          netUpKbps: 120,
          netDownKbps: 1450,
        },
        privacy: {
          cameraActive: true,
          cameraApps: ['OBS Studio'],
          micActive: true,
          micApps: ['Discord'],
        },
      });
    });

    render(<SystemTab />);

    expect(screen.getByText(/35%|34\.5%/)).toBeTruthy();
    expect(screen.getByText(/9\.2.*16(\.0)?/)).toBeTruthy();
    expect(screen.getByText(/82%/)).toBeTruthy();
    expect(screen.getByText(/OBS Studio/)).toBeTruthy();
    expect(screen.getByText(/Discord/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /mute/i }));
    expect(sendSpy).toHaveBeenCalledWith('audio:toggleMute', {});

    const volumeSlider = screen.getByLabelText(/volume/i);
    fireEvent.change(volumeSlider, { target: { value: '70' } });
    expect(sendSpy).toHaveBeenCalledWith('audio:setVolume', { volume: 0.7 });

    const brightnessSlider = screen.getByLabelText(/brightness/i);
    fireEvent.change(brightnessSlider, { target: { value: '60' } });
    expect(sendSpy).toHaveBeenCalledWith('display:setBrightness', { brightness: 0.6 });
  });

  it('switches across all 6 tabs inside ExpandedCard and collapses on Escape key', async () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: [] as never,
    });

    act(() => {
      islandStore.getState().expand('live');
    });

    render(<IslandShell />);

    for (const tabLabel of ['Focus', 'Agenda', 'Notes', 'Shelf', 'System', 'Live']) {
      fireEvent.click(screen.getByRole('tab', { name: new RegExp(`^${tabLabel}$`, 'i') }));
      await waitFor(() => {
        expect(
          screen
            .getByRole('tab', { name: new RegExp(`^${tabLabel}$`, 'i') })
            .getAttribute('aria-selected'),
        ).toBe('true');
      });
    }

    fireEvent.keyDown(window, { key: 'Escape' });
    expect(islandStore.getState().mode).toBe('idle');
  });

  it('renders split mode with both primary and secondary hit targets and keeps isDragging locked while startDragOut is pending', async () => {
    let resolveDrag: (() => void) | undefined;
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type) => {
      if (type === 'shelf:startDragOut') {
        await new Promise<void>((res) => {
          resolveDrag = res;
        });
      }
      return { id: '1', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().setActivities([
        { id: 'm1', kind: 'Media', title: 'Track A', isActive: true },
        { id: 't1', kind: 'Timer', title: 'Tea', isActive: true, remainingSeconds: 120 },
      ]);
    });

    const { container } = render(<IslandShell />);
    expect(container.querySelector('[data-island-hit="primary"]')).toBeTruthy();
    expect(container.querySelector('[data-island-hit="secondary"]')).toBeTruthy();

    act(() => {
      islandStore.setState({
        shelfItems: [
          {
            id: 7,
            filePath: 'C:\\demo\\notes.txt',
            displayName: 'notes.txt',
            fileSize: 512,
            addedAt: '2026-11-29T00:00:00Z',
          },
        ],
      });
    });

    render(<ShelfTab />);
    const row = screen.getByTestId('shelf-item-7');
    fireEvent.mouseDown(row, { clientX: 50, clientY: 50 });
    fireEvent.mouseMove(window, { clientX: 65, clientY: 50 });

    expect(sendSpy).toHaveBeenCalledWith('shelf:startDragOut', { itemId: 7 });
    expect(islandStore.getState().isDragging).toBe(true);

    await act(async () => {
      resolveDrag?.();
    });
    expect(islandStore.getState().isDragging).toBe(false);
  });

  it('validates accent colors and rejects unsafe SVG image URIs in colorExtract', () => {
    expect(normalizeAccentColor('#ABC')).toBe('#aabbcc');
    expect(normalizeAccentColor('expression(alert(1))')).toBe('#38bdf8');
    expect(isSafeImageSrc('data:image/png;base64,AAAA')).toBe(true);
    expect(isSafeImageSrc('data:image/svg+xml;base64,PHN2Zz4=')).toBe(false);
    expect(isSafeImageSrc('https://evil.example/a.png')).toBe(false);
    expect(getIslandShadow('#ff0000', true, true)).toContain('rgba(255, 0, 0, 0.34)');
  });

  it('gives SplitBubble pointer-events-auto so clicks and wheel events reach it inside pointer-events-none shell', () => {
    const onCycle = vi.fn();
    const { container } = render(
      <SplitBubble
        activity={{
          id: 'timer-3',
          kind: 'Timer',
          title: 'Laundry',
          isActive: true,
          remainingSeconds: 300,
        }}
        media={null}
        onCycle={onCycle}
      />,
    );

    const bubble = container.querySelector('[data-island-hit="secondary"]') as HTMLElement;
    expect(bubble.className).toContain('pointer-events-auto');
    fireEvent.click(bubble);
    fireEvent.wheel(bubble, { deltaY: 100 });
    expect(onCycle).toHaveBeenCalledTimes(2);
  });

  it('flushes pending Scratchpad debounce edits on unmount without dropping content or duplicating notes', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const crud = payload as { entity: string; action: string };
        if (crud.entity === 'scratchpad' && crud.action === 'list') {
          return {
            id: '1',
            type,
            ok: true,
            data: [
              {
                id: 5,
                title: 'Draft',
                content: 'Initial text',
                pinned: true,
                updatedAt: '2026-11-29T00:00:00Z',
              },
            ] as never,
          };
        }
        if (crud.entity === 'checklist' && crud.action === 'list') {
          return { id: '2', type, ok: true, data: [] as never };
        }
      }
      return { id: '3', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().expand('notes');
    });

    const { unmount } = render(<NotesTab />);
    await waitFor(() => {
      expect(screen.getByText('Initial text')).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /edit/i }));
    const editor = screen.getByLabelText(/scratchpad markdown editor/i);
    fireEvent.focus(editor);
    expect(islandStore.getState().isTyping).toBe(true);
    fireEvent.change(editor, { target: { value: 'Unsaved urgent note' } });

    // Unmount before debounce timer fires (simulating Escape collapse)
    unmount();

    expect(islandStore.getState().isTyping).toBe(false);
    expect(sendSpy).toHaveBeenCalledWith(
      'data:crud',
      expect.objectContaining({
        entity: 'scratchpad',
        action: 'update',
        id: 5,
        content: 'Unsaved urgent note',
      }),
    );
  });

  it('shows empty state when selecting an Agenda date with 0 events and supports event notes and editing', async () => {
    const now = new Date();
    const todayDate = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 9, 0, 0);
    const emptyDay = now.getDate() === 1 ? 2 : 1;

    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const crud = payload as { entity: string; action: string };
        if (crud.entity === 'calendar' && crud.action === 'occurrences') {
          return {
            id: '1',
            type,
            ok: true,
            data: [
              {
                event: {
                  id: 10,
                  title: 'Today Review',
                  notes: 'Bring metrics',
                  startAt: todayDate.toISOString(),
                  endAt: new Date(todayDate.getTime() + 30 * 60_000).toISOString(),
                  recurrence: 'none',
                  reminderMinutes: 15,
                  source: 'local',
                },
                startAt: todayDate.toISOString(),
                endAt: new Date(todayDate.getTime() + 30 * 60_000).toISOString(),
              },
            ] as never,
          };
        }
      }
      return { id: '2', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().expand('agenda');
    });

    render(<AgendaTab />);

    await waitFor(() => {
      expect(screen.getByText('Today Review')).toBeTruthy();
      expect(screen.getByText('Bring metrics')).toBeTruthy();
    });

    // Click another day with 0 events -> must show empty state, NOT Today Review
    fireEvent.click(screen.getByRole('button', { name: String(emptyDay) }));
    expect(screen.queryByText('Today Review')).toBeNull();
    expect(screen.getByText(/no scheduled events for/i)).toBeTruthy();

    // Switch back to today and edit event with updated notes
    fireEvent.click(screen.getByRole('button', { name: String(now.getDate()) }));
    expect(screen.getByText('Today Review')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /edit event today review/i }));
    const notesInput = screen.getByPlaceholderText(/notes/i);
    fireEvent.change(notesInput, { target: { value: 'Updated agenda notes' } });
    fireEvent.click(screen.getByRole('button', { name: /update event/i }));

    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'data:crud',
        expect.objectContaining({
          entity: 'calendar',
          action: 'update',
          id: 10,
          notes: 'Updated agenda notes',
        }),
      );
    });
  });

  it('persists SystemTab volume, mute, and brightness slider state across tab switches', () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: undefined as never,
    });

    const { unmount } = render(<SystemTab />);

    fireEvent.change(screen.getByLabelText(/volume/i), { target: { value: '42' } });
    fireEvent.change(screen.getByLabelText(/brightness/i), { target: { value: '88' } });
    fireEvent.click(screen.getByRole('button', { name: /mute/i }));

    unmount();

    // Re-mount SystemTab (simulating switching away and back)
    render(<SystemTab />);
    expect((screen.getByLabelText(/volume/i) as HTMLInputElement).value).toBe('42');
    expect((screen.getByLabelText(/brightness/i) as HTMLInputElement).value).toBe('88');
    expect(screen.getByRole('button', { name: /unmute/i })).toBeTruthy();

    // Host transient updates sync store & SystemTab sliders immediately
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'hud:transient',
        payload: { kind: 'volume', value: 0.77, muted: false },
      });
      islandStore.getState().applyHostMessage({
        type: 'hud:transient',
        payload: { kind: 'brightness', value: 0.55 },
      });
    });

    expect((screen.getByLabelText(/volume/i) as HTMLInputElement).value).toBe('77');
    expect((screen.getByLabelText(/brightness/i) as HTMLInputElement).value).toBe('55');
  });

  it('renders stopwatch laps and custom timer input in FocusTab, auto-pauses media on transition, and shows missing notice in ShelfTab', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type) => {
      if (type === 'shelf:openFile') {
        return { id: '1', type, ok: true, data: { action: 'Missing' } as never };
      }
      return { id: '2', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.setState({
        media: {
          status: 'playing',
          title: 'Ambient',
          artist: 'Artist',
          positionSec: 10,
          durationSec: 180,
        },
        settings: {
          ...DEFAULT_SETTINGS,
          pomodoroAutoPauseMedia: true,
        },
        shelfItems: [
          {
            id: 88,
            filePath: 'C:\\missing\\ghost.pdf',
            displayName: 'ghost.pdf',
            fileSize: 1024,
            addedAt: '2026-11-29T00:00:00Z',
          },
        ],
      });
    });

    render(<FocusTab />);

    // Stopwatch Go -> Lap -> displays recorded lap
    fireEvent.click(screen.getByRole('button', { name: /^go$/i }));
    fireEvent.click(screen.getByRole('button', { name: /^lap$/i }));
    expect(screen.getByText(/lap 1/i)).toBeTruthy();

    // Custom timer input
    const customInput = screen.getByLabelText(/custom timer minutes/i);
    fireEvent.change(customInput, { target: { value: '12' } });
    fireEvent.click(screen.getByRole('button', { name: /add custom timer/i }));
    expect(screen.getByText('12m Timer')).toBeTruthy();

    // Phase transition honors pomodoroAutoPauseMedia
    fireEvent.click(screen.getByRole('button', { name: /skip phase/i }));
    expect(sendSpy).toHaveBeenCalledWith('media:control', { action: 'playPause' });

    // ShelfTab marks missing file when shelf:openFile returns action: 'Missing'
    render(<ShelfTab />);
    fireEvent.click(screen.getByRole('button', { name: /^open$/i }));
    await waitFor(() => {
      expect(screen.getByText('Missing')).toBeTruthy();
      expect(screen.getByText(/Missing on disk: ghost\.pdf/i)).toBeTruthy();
    });
  });

  it('persists Privacy Mode toggle in ExpandedCard via data:crud settings set and handles rejections safely', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockRejectedValue(new Error('Disposed'));

    act(() => {
      islandStore.getState().expand('live');
    });

    render(<ExpandedCard />);

    const privacyBtn = screen.getByRole('button', { name: /enable privacy mode/i });
    fireEvent.click(privacyBtn);

    expect(islandStore.getState().privacyMode).toBe(true);
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'privacyMode',
      value: true,
    });

    // Toggling off dispatches false and never raises unhandled rejection even when bridge rejects.
    fireEvent.click(screen.getByRole('button', { name: /disable privacy mode/i }));
    expect(islandStore.getState().privacyMode).toBe(false);
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'privacyMode',
      value: false,
    });
  });

  it('formats midnight 00:15 as 00:15 (never 24:15) in Idle clock, formatTimeShort, and Agenda edits', async () => {
    const now = new Date();
    const midnightStart = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 0, 15, 0);
    const midnightEnd = new Date(now.getFullYear(), now.getMonth(), now.getDate(), 0, 45, 0);

    expect(formatTimeShort(midnightStart.toISOString())).toBe('00:15');

    // Idle clock display at 00:15 shows 00:15
    vi.useFakeTimers();
    try {
      vi.setSystemTime(midnightStart);
      act(() => {
        islandStore.getState().updateSettings({ idleDisplay: 'clock' });
      });
      const { unmount } = render(<IslandShell />);
      expect(screen.getByText('00:15')).toBeTruthy();
      unmount();
    } finally {
      vi.useRealTimers();
    }

    // Agenda edit preserves 00:15 start time without corrupting to 24:15 or current clock
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud' && (payload as { entity: string; action: string }).action === 'occurrences') {
        return {
          id: '1',
          type,
          ok: true,
          data: [
            {
              event: {
                id: 51,
                title: 'Midnight Deploy',
                notes: '',
                startAt: midnightStart.toISOString(),
                endAt: midnightEnd.toISOString(),
                recurrence: 'none',
                reminderMinutes: 15,
                source: 'local',
              },
              startAt: midnightStart.toISOString(),
              endAt: midnightEnd.toISOString(),
            },
          ] as never,
        };
      }
      return { id: '2', type, ok: true, data: undefined as never };
    });

    render(<AgendaTab />);
    await waitFor(() => {
      expect(screen.getByText('Midnight Deploy')).toBeTruthy();
    });
    expect(screen.getByText(/00:15\s*[–-]\s*00:45/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /edit event midnight deploy/i }));
    const startInput = screen.getByLabelText(/start time/i) as HTMLInputElement;
    expect(startInput.value).toBe('00:15');

    fireEvent.click(screen.getByRole('button', { name: /update event/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'data:crud',
        expect.objectContaining({
          entity: 'calendar',
          action: 'update',
          id: 51,
          startAt: midnightStart.toISOString(),
          endAt: midnightEnd.toISOString(),
        }),
      );
    });
  });

  it('supports alarm creation/toggle/delete in FocusTab and Snooze/Dismiss in LiveTab and TransientToast', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const crud = payload as { entity: string; action: string; label?: string; targetTime?: string; recurrenceJson?: string | null };
        if (crud.entity === 'timerAlarm' && crud.action === 'list') {
          return {
            id: '1',
            type,
            ok: true,
            data: [
              {
                id: 9,
                kind: 'alarm',
                label: 'Standup',
                durationSec: null,
                targetTime: new Date(Date.now() + 3600_000).toISOString(),
                recurrenceJson: 'daily',
                enabled: true,
                createdAt: '2026-12-01T00:00:00Z',
              },
            ] as never,
          };
        }
        if (crud.entity === 'timerAlarm' && crud.action === 'create') {
          return {
            id: '2',
            type,
            ok: true,
            data: {
              id: 10,
              kind: 'alarm',
              label: crud.label ?? 'Alarm',
              durationSec: null,
              targetTime: crud.targetTime ?? new Date().toISOString(),
              recurrenceJson: crud.recurrenceJson ?? null,
              enabled: true,
              createdAt: '2026-12-02T00:00:00Z',
            } as never,
          };
        }
      }
      return { id: '3', type, ok: true, data: undefined as never };
    });

    const focusView = render(<FocusTab />);
    await waitFor(() => {
      expect(screen.getByText('Standup')).toBeTruthy();
    });

    fireEvent.change(screen.getByLabelText(/alarm time/i), { target: { value: '07:45' } });
    fireEvent.change(screen.getByLabelText(/alarm label/i), { target: { value: 'Take Meds' } });
    fireEvent.change(screen.getByLabelText(/alarm recurrence/i), { target: { value: 'daily' } });
    fireEvent.click(screen.getByRole('button', { name: /add alarm/i }));

    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'data:crud',
        expect.objectContaining({
          entity: 'timerAlarm',
          action: 'create',
          kind: 'alarm',
          label: 'Take Meds',
          recurrenceJson: 'daily',
        }),
      );
      expect(screen.getByText('Take Meds')).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('switch', { name: /toggle alarm standup/i }));
    expect(sendSpy).toHaveBeenCalledWith(
      'data:crud',
      expect.objectContaining({ entity: 'timerAlarm', action: 'update', id: 9, enabled: false }),
    );

    fireEvent.click(screen.getByRole('button', { name: /delete alarm take meds/i }));
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'timerAlarm',
      action: 'delete',
      id: 10,
    });
    focusView.unmount();

    // LiveTab renders Snooze / Dismiss for ringing alarms
    act(() => {
      islandStore.getState().setActivities([
        {
          id: 'host-alarm-21',
          kind: 'Alarm',
          title: 'Wake Up',
          subtitle: 'Alarm',
          isActive: true,
          isActionableAlert: true,
        },
      ]);
    });

    const liveView = render(<LiveTab />);
    fireEvent.click(screen.getByRole('button', { name: /snooze alarm wake up/i }));
    expect(sendSpy).toHaveBeenCalledWith('alarm:snooze', { alarmId: 21, snoozeMinutes: 5 });

    act(() => {
      islandStore.getState().setActivities([
        {
          id: 'host-alarm-22',
          kind: 'Alarm',
          title: 'Stretch',
          subtitle: 'Alarm',
          isActive: true,
          isActionableAlert: true,
        },
      ]);
    });
    fireEvent.click(screen.getByRole('button', { name: /dismiss alarm stretch/i }));
    expect(sendSpy).toHaveBeenCalledWith('alarm:dismiss', { alarmId: 22 });
    liveView.unmount();

    // TransientToast also dispatches Snooze / Dismiss for interactive alarm toast
    render(
      <TransientToast
        item={{
          kind: 'alarm',
          alarmId: 33,
          title: 'Tea Ready',
          label: '08:00',
        }}
      />,
    );
    fireEvent.click(screen.getByRole('button', { name: /snooze alarm tea ready/i }));
    expect(sendSpy).toHaveBeenCalledWith('alarm:snooze', { alarmId: 33, snoozeMinutes: 5 });
    fireEvent.click(screen.getByRole('button', { name: /dismiss alarm tea ready/i }));
    expect(sendSpy).toHaveBeenCalledWith('alarm:dismiss', { alarmId: 33 });
  });

  it('enforces module toggles in ExpandedCard and FocusTab and auto-switches disabled active tab to live', () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: [] as never,
    });

    act(() => {
      islandStore.getState().expand('agenda');
      islandStore.getState().updateSettings({
        moduleCalendarEnabled: false,
        moduleNotesEnabled: false,
        moduleShelfClipboardEnabled: false,
      });
    });

    const { rerender } = render(<ExpandedCard />);
    expect(screen.queryByRole('tab', { name: /agenda/i })).toBeNull();
    expect(screen.queryByRole('tab', { name: /notes/i })).toBeNull();
    expect(screen.queryByRole('tab', { name: /shelf/i })).toBeNull();
    expect(screen.getByRole('tab', { name: /live/i }).getAttribute('aria-selected')).toBe('true');
    expect(screen.getByRole('tab', { name: /focus/i })).toBeTruthy();

    // Disabling both Pomodoro and Timers/Alarms hides Focus tab too
    act(() => {
      islandStore.getState().updateSettings({
        modulePomodoroEnabled: false,
        moduleTimersAlarmsEnabled: false,
      });
    });
    rerender(<ExpandedCard />);
    expect(screen.queryByRole('tab', { name: /focus/i })).toBeNull();

    // FocusTab hides Pomodoro section independently when only Timers/Alarms is enabled
    act(() => {
      islandStore.getState().updateSettings({
        modulePomodoroEnabled: false,
        moduleTimersAlarmsEnabled: true,
      });
    });
    const focusOnlyTimers = render(<FocusTab />);
    expect(screen.queryByRole('button', { name: /^start$/i })).toBeNull();
    expect(screen.getByText(/quick timers/i)).toBeTruthy();
    expect(screen.getByLabelText(/alarm time/i)).toBeTruthy();
    focusOnlyTimers.unmount();
  });

  it('hides SystemTab brightness slider on unsupported displays and hydrates real OS audio/brightness values', async () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'display:setBrightness',
      ok: true,
      data: { brightness: 0.4, supported: false } as never,
    });

    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'app:bootstrap',
        payload: {
          audioBrightness: {
            volumePercent: 28,
            isMuted: false,
            brightnessPercent: 72,
            brightnessSupported: true,
          },
        },
      });
    });

    render(<SystemTab />);
    expect((screen.getByLabelText(/system volume/i) as HTMLInputElement).value).toBe('28');
    expect((screen.getByLabelText(/display brightness/i) as HTMLInputElement).value).toBe('72');

    // display:setBrightness reporting supported: false hides brightness slider cleanly
    fireEvent.change(screen.getByLabelText(/display brightness/i), { target: { value: '40' } });
    await waitFor(() => {
      expect(screen.queryByLabelText(/display brightness/i)).toBeNull();
      expect(screen.getByText(/brightness control unavailable for this display/i)).toBeTruthy();
    });

    // Host push system:audioBrightness with brightnessSupported: true restores slider
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'system:audioBrightness',
        payload: {
          volumePercent: 55,
          isMuted: true,
          brightnessPercent: 64,
          brightnessSupported: true,
        },
      });
    });
    expect(screen.getByLabelText(/display brightness/i)).toBeTruthy();
  });

  it('renders dynamic media album-art backdrop and synced lyrics with intro dots and active line highlight', () => {
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Never Mine',
          artist: 'After Nourway',
          albumArtDataUrl: 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=',
          accentColor: '#e11d48',
          positionSec: 5,
          durationSec: 327,
        },
      });
      islandStore.getState().applyHostMessage({
        type: 'media:lyrics',
        payload: {
          trackKey: 'spotify|Never Mine|After Nourway|',
          status: 'ready',
          isSynced: true,
          source: 'lrclib',
          lines: [
            { timeSec: 18, text: 'Your eyes was blue' },
            { timeSec: 22, text: 'And the way you look at me' },
          ],
        },
      });
      islandStore.getState().expand('live');
    });

    const { unmount } = render(<IslandShell />);
    expect(screen.getByTestId('media-dynamic-backdrop')).toBeTruthy();
    expect(screen.queryByTestId('live-lyrics-pane')).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: /toggle synced lyrics/i }));
    expect(screen.getByTestId('lyrics-intro-dots')).toBeTruthy();

    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Never Mine',
          artist: 'After Nourway',
          albumArtDataUrl: 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=',
          accentColor: '#e11d48',
          positionSec: 19,
          durationSec: 327,
        },
      });
    });

    const activeLine = screen.getByText('Your eyes was blue');
    expect(activeLine.className).toContain('font-semibold');
    expect(activeLine.className).toContain('lyric-sweep-text');
    expect(screen.queryByTestId('lyrics-intro-dots')).toBeNull();
    unmount();
  });

  it('shows animated mid-song interlude dots during long gaps between lyric lines', () => {
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'I Would Do Anything',
          artist: 'Artist',
          positionSec: 14,
          durationSec: 210,
          isMusic: true,
        },
      });
      islandStore.getState().applyHostMessage({
        type: 'media:lyrics',
        payload: {
          trackKey: 'spotify|I Would Do Anything|Artist|',
          status: 'ready',
          isSynced: true,
          source: 'lrclib',
          lines: [
            { timeSec: 10, text: "I'll do anything for you" },
            { timeSec: 20, text: 'You know the house I grew up in' },
          ],
        },
      });
      islandStore.getState().expand('live');
    });

    const { unmount } = render(<IslandShell />);
    expect(screen.queryByTestId('live-lyrics-pane')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /toggle synced lyrics/i }));
    expect(screen.getByTestId('lyrics-intro-dots')).toBeTruthy();
    expect(screen.getByText("I'll do anything for you").className).toContain('lyric-active-glow');
    unmount();
  });

  it('does not change system volume when scrolling inside LiveTab lyrics or CompactView', () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: '1',
      type: 'ok',
      ok: true,
      data: {} as never,
    });

    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Never Mine',
          artist: 'After Nourway',
          positionSec: 19,
          durationSec: 327,
        },
      });
      islandStore.getState().applyHostMessage({
        type: 'media:lyrics',
        payload: {
          trackKey: 'spotify|Never Mine|After Nourway|',
          status: 'ready',
          isSynced: true,
          source: 'lrclib',
          lines: [{ timeSec: 18, text: 'Your eyes was blue' }],
        },
      });
      islandStore.getState().expand('live');
    });

    const expanded = render(<IslandShell />);
    fireEvent.click(screen.getByRole('button', { name: /toggle synced lyrics/i }));
    fireEvent.wheel(screen.getByTestId('live-lyrics-pane'), { deltaY: -120 });
    expect(sendSpy).not.toHaveBeenCalledWith('audio:setVolume', expect.anything());
    expanded.unmount();

    act(() => {
      islandStore.getState().collapse();
    });

    const compact = render(<IslandShell />);
    fireEvent.wheel(screen.getByTestId('compact-typing-lyric'), { deltaY: 120 });
    expect(sendSpy).not.toHaveBeenCalledWith('audio:setVolume', expect.anything());
    compact.unmount();
  });

  it('hides lyrics toggle and pane when non-music video such as Netflix is playing', () => {
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Stranger Things',
          artist: 'Netflix',
          positionSec: 45,
          durationSec: 2800,
          isMusic: false,
        },
      });
      islandStore.getState().expand('live');
    });

    const { unmount } = render(<IslandShell />);
    expect(screen.getByText('Stranger Things')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /toggle synced lyrics/i })).toBeNull();
    expect(screen.queryByTestId('live-lyrics-pane')).toBeNull();
    unmount();
  });

  it('shows clear unreachable message when lyrics status is offline', () => {
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Yellow',
          artist: 'Coldplay',
          positionSec: 12,
          durationSec: 266,
          isMusic: true,
        },
      });
      islandStore.getState().applyHostMessage({
        type: 'media:lyrics',
        payload: {
          trackKey: 'spotify|Yellow|Coldplay|',
          status: 'offline',
          isSynced: false,
          source: 'none',
          lines: [],
        },
      });
      islandStore.getState().expand('live');
    });

    const { unmount } = render(<IslandShell />);
    fireEvent.click(screen.getByRole('button', { name: /toggle synced lyrics/i }));
    expect(screen.getByText(/lyrics server unreachable/i)).toBeTruthy();
    unmount();
  });

  it('types full compact lyric line progressively without ellipsis truncation', () => {
    vi.useFakeTimers();
    const fullLyric = 'But I know I was happier with you';

    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Happier',
          artist: 'Ed Sheeran',
          positionSec: 42,
          durationSec: 207,
          isMusic: true,
        },
      });
      islandStore.getState().applyHostMessage({
        type: 'media:lyrics',
        payload: {
          trackKey: 'spotify|Happier|Ed Sheeran|',
          status: 'ready',
          isSynced: true,
          source: 'lrclib',
          lines: [
            { timeSec: 40, text: fullLyric },
            { timeSec: 46, text: 'Next lyric line' },
          ],
        },
      });
    });

    const { unmount } = render(<IslandShell />);
    const typingEl = screen.getByTestId('compact-typing-lyric');
    expect(typingEl.className).not.toContain('truncate');
    expect(typingEl.textContent?.length ?? 0).toBeLessThan(fullLyric.length);

    act(() => {
      vi.advanceTimersByTime(3000);
    });

    expect(typingEl.textContent).toBe(fullLyric);
    unmount();
    vi.useRealTimers();
  });

  it('applies activeOpacityPercent and translates Island UI when language changes', () => {
    act(() => {
      islandStore.getState().updateSettings({
        activeOpacityPercent: 55,
        language: 'id',
      });
      islandStore.getState().expand('live');
    });

    const { container, unmount } = render(<IslandShell />);
    const primary = container.querySelector('[data-island-hit="primary"]') as HTMLElement | null;
    expect(primary).toBeTruthy();
    expect(primary!.style.opacity).toBe('0.55');
    expect(screen.getByRole('tab', { name: 'Fokus' })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Catatan' })).toBeTruthy();
    expect(screen.getByText('Tidak ada media yang diputar')).toBeTruthy();

    act(() => {
      islandStore.getState().updateSettings({ language: 'ja' });
    });
    expect(screen.getByRole('tab', { name: '集中' })).toBeTruthy();
    expect(screen.getByText('再生中のメディアはありません')).toBeTruthy();
    unmount();
  });

  it('scans PDF/photo schedule into review list before importing selected events in AgendaTab', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'calendar:scanDocument') {
        return {
          id: 'scan-1',
          type,
          ok: true,
          data: {
            cancelled: false,
            fileName: 'jadwal.pdf',
            warnings: [],
            truncated: false,
            events: [
              {
                title: 'Kuliah Algoritma',
                notes: 'Senin 08.00 - 10.30 Kuliah Algoritma',
                startAt: '2026-12-07T08:00:00.000Z',
                endAt: '2026-12-07T10:30:00.000Z',
                recurrence: 'weekly',
              },
            ],
          } as never,
        };
      }
      if (
        type === 'data:crud' &&
        (payload as { entity?: string; action?: string }).entity === 'calendar' &&
        (payload as { action?: string }).action === 'occurrences'
      ) {
        return { id: 'occ-1', type, ok: true, data: [] as never };
      }
      return { id: 'ok-1', type, ok: true, data: {} as never };
    });

    const { unmount } = render(<AgendaTab />);
    fireEvent.click(screen.getByRole('button', { name: /scan pdf\/photo/i }));

    await waitFor(() => {
      expect(screen.getByTestId('scanned-schedule-review')).toBeTruthy();
      expect(screen.getByText('Kuliah Algoritma')).toBeTruthy();
    });

    // Ensure calendar:create is NOT dispatched before user clicks "Import Selected".
    expect(sendSpy).not.toHaveBeenCalledWith(
      'data:crud',
      expect.objectContaining({ entity: 'calendar', action: 'create' }),
    );

    fireEvent.click(screen.getByRole('button', { name: /import selected/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith(
        'data:crud',
        expect.objectContaining({
          entity: 'calendar',
          action: 'create',
          title: 'Kuliah Algoritma',
          recurrence: 'weekly',
        }),
      );
    });
    unmount();
  });

  it('preserves pending scanned schedule review across AgendaTab unmount and remount', async () => {
    vi.spyOn(hostBridge, 'send').mockImplementation(async (type) => {
      if (type === 'calendar:scanDocument') {
        return {
          id: 'scan-persist-1',
          type,
          ok: true,
          data: {
            cancelled: false,
            fileName: 'E26C4827.pdf',
            warnings: [],
            truncated: false,
            events: [
              {
                title: 'JavaScript実習(選択)',
                notes: '対面 EW22 · 渡邉毅',
                startAt: '2026-12-08T09:30:00+09:00',
                endAt: '2026-12-08T11:00:00+09:00',
                recurrence: 'weekly',
              },
            ],
          },
        };
      }
      return { id: 'ok', type, ok: true, data: [] };
    });

    islandStore.getState().expand('agenda');
    const firstRender = render(<AgendaTab />);
    fireEvent.click(screen.getByRole('button', { name: /scan pdf\/photo/i }));

    await waitFor(() => {
      expect(screen.getByTestId('scanned-schedule-review')).toBeTruthy();
      expect(screen.getByText('JavaScript実習(選択)')).toBeTruthy();
    });

    firstRender.unmount();

    const secondRender = render(<AgendaTab />);
    await waitFor(() => {
      expect(screen.getByTestId('scanned-schedule-review')).toBeTruthy();
      expect(screen.getByText('JavaScript実習(選択)')).toBeTruthy();
    });
    secondRender.unmount();
  });

  it('contains zero unsafe DOM sinks across all UI source files', () => {
    const currentDir = dirname(fileURLToPath(import.meta.url));
    const srcRoot = resolve(currentDir, '..');
    const files = collectSourceFiles(srcRoot);
    const forbidden = [
      'dangerouslySetInnerHTML',
      'innerHTML',
      'outerHTML',
      'document.write',
      'eval(',
      'new Function(',
    ];

    for (const file of files) {
      const content = readFileSync(file, 'utf8');
      for (const sink of forbidden) {
        expect(content, `${file} must not contain ${sink}`).not.toContain(sink);
      }
    }
  });

  it('opens the subtle bottom-right calculator, supports BIN/OCT/DEC/HEX mode, and pauses auto-collapse', async () => {
    act(() => {
      islandStore.getState().expand('live');
    });
    render(<IslandShell />);

    const trigger = screen.getByTestId('hidden-calculator-trigger');
    expect(trigger.className).toContain('opacity-75');
    fireEvent.click(trigger);

    expect(screen.getByTestId('calculator-panel')).toBeTruthy();

    // Switch to Programmer mode and compute FF AND 0F
    fireEvent.click(screen.getByRole('button', { name: 'Prog' }));
    fireEvent.click(screen.getByTestId('calc-radix-hex'));

    expect((screen.getByRole('button', { name: 'F' }) as HTMLButtonElement).disabled).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: 'F' }));
    fireEvent.click(screen.getByRole('button', { name: 'F' }));
    fireEvent.click(screen.getByRole('button', { name: 'AND' }));
    fireEvent.click(screen.getByRole('button', { name: '0' }));
    fireEvent.click(screen.getByRole('button', { name: 'F' }));
    fireEvent.click(screen.getByRole('button', { name: '=' }));

    expect(screen.getByTestId('calculator-display').textContent).toBe('F');
    expect(screen.getByTestId('calc-radix-dec').textContent).toContain('15');
    expect(screen.getByTestId('calc-radix-oct').textContent).toContain('17');
    expect(screen.getByTestId('calc-radix-bin').textContent).toContain('1111');

    // Escape closes calculator first without collapsing Expanded Island
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(islandStore.getState().isCalculatorOpen).toBe(false);
    expect(islandStore.getState().mode).toBe('expanded');
  });

  it('hides calculator trigger when moduleCalculatorEnabled is disabled', () => {
    islandStore.getState().updateSettings({ moduleCalculatorEnabled: false });
    islandStore.getState().expand('live');
    render(<ExpandedCard />);
    expect(screen.queryByTestId('hidden-calculator-trigger')).toBeNull();
  });

  it('distinguishes seamless unified MacBook Notch silhouette from Floating Pill', () => {
    // Pill mode: no unified SVG overlay, no camera dot, data-island-ear="0"
    render(<IslandShell />);
    const primaryPill = document.querySelector('[data-island-hit="primary"]');
    expect(primaryPill?.getAttribute('data-island-style')).toBe('pill');
    expect(primaryPill?.getAttribute('data-island-ear')).toBe('0');
    expect(screen.queryByTestId('notch-unified-svg')).toBeNull();
    expect(screen.queryByTestId('notch-camera-dot')).toBeNull();

    // Switch to Notch mode -> single unified SVG path + 12px concave ear shoulders + camera dot
    act(() => {
      islandStore.getState().updateSettings({ style: 'notch', idleDisplay: 'minimal', idleShowWeather: false });
    });
    const primaryNotch = document.querySelector('[data-island-hit="primary"]');
    expect(primaryNotch?.getAttribute('data-island-style')).toBe('notch');
    expect(primaryNotch?.getAttribute('data-island-ear')).toBe(String(NOTCH_EAR_DIP));
    expect(screen.getByTestId('notch-unified-svg')).toBeTruthy();
    expect(screen.getByTestId('notch-camera-dot')).toBeTruthy();

    const paths = buildUnifiedNotchPaths(200, 34, 12, 15);
    expect(paths.clipPath).toContain('M 0 0');
    expect(paths.clipPath).toContain('Z');
    expect(paths.strokePath).not.toContain('Z');
  });

  it('auto-hides RGB halo during plain full faded idle, shows on idle when music app is open, and hides when expanded', () => {
    render(<IslandShell />);
    act(() => {
      islandStore.getState().updateSettings({ rgbHaloMode: 'idleAndMusic', idleFadeEnabled: true });
      islandStore.getState().applyHostMessage({
        type: 'media:playerPresence',
        payload: { musicAppDetected: false, appName: null },
      });
    });

    // Plain full faded idle (not hovered, no music app) hides RGB halo completely
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();

    // Hovering reveals the pill and shows the RGB halo; mouse leave hides again in plain idle
    const primaryHit = document.querySelector('[data-island-hit="primary"]')!;
    fireEvent.mouseEnter(primaryHit);
    expect(screen.getByTestId('island-rgb-ring')).toBeTruthy();
    fireEvent.mouseLeave(primaryHit);
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();

    // Opening a music player keeps Gemini RGB halo visible even in idle without hover
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:playerPresence',
        payload: { musicAppDetected: true, appName: 'Spotify' },
      });
    });
    expect(screen.getByTestId('island-rgb-ring')).toBeTruthy();

    // Expanding hides RGB halo even while music app is detected
    act(() => {
      islandStore.getState().expand('live');
    });
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();

    // Collapsing back restores RGB halo while music app is still open; closing app hides again
    act(() => {
      islandStore.getState().collapse();
    });
    expect(screen.getByTestId('island-rgb-ring')).toBeTruthy();
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:playerPresence',
        payload: { musicAppDetected: false, appName: null },
      });
    });
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();
  });

  it('controls RGB halo by mode & music player detection, and switches to beat ring with CSS variables while playing', () => {
    render(<IslandShell />);

    // Disable idleFadeEnabled so collapsed idle remains visible for mode matrix checks
    act(() => {
      islandStore.getState().updateSettings({ idleFadeEnabled: false });
    });

    // Default idleAndMusic shows soft RGB ring on visible idle
    const idleRgb = screen.getByTestId('island-rgb-ring');
    expect(idleRgb.getAttribute('data-rgb-intensity')).toBe('idle');

    // musicOnly hides RGB when idle and no music player open, then shows when music app is detected
    act(() => {
      islandStore.getState().updateSettings({ rgbHaloMode: 'musicOnly' });
    });
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();

    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:playerPresence',
        payload: { musicAppDetected: true, appName: 'Spotify' },
      });
    });
    const musicRgb = screen.getByTestId('island-rgb-ring');
    expect(musicRgb.getAttribute('data-rgb-intensity')).toBe('music');

    // When playing with musicBeatAuraEnabled, beat ring takes precedence and media:beat updates CSS vars
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Nightcall',
          artist: 'Kavinsky',
          albumTitle: 'OutRun',
          accentColor: '#ec4899',
          secondaryAccentColor: '#6366f1',
          positionSec: 12,
          durationSec: 258,
        },
      });
    });
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();
    expect(screen.getByTestId('island-beat-ring')).toBeTruthy();

    act(() => {
      publishMediaBeat({ energy: 0.72, bass: 0.85, pulse: 0.91 });
    });
    const shellEl = document.querySelector('[data-island-hit="primary"]') as HTMLElement;
    expect(shellEl.style.getPropertyValue('--island-beat')).toBe('0.910');
    expect(shellEl.style.getPropertyValue('--island-bass')).toBe('0.850');
    expect(shellEl.style.getPropertyValue('--beat-c1')).toBe('#ec4899');
    expect(shellEl.style.getPropertyValue('--beat-c2')).toBe('#6366f1');

    // rgbHaloMode 'off' disables RGB even on idle
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'stopped',
          title: '',
          artist: '',
          albumTitle: '',
          positionSec: 0,
          durationSec: 0,
        },
      });
      islandStore.getState().updateSettings({ rgbHaloMode: 'off' });
    });
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();
    expect(screen.queryByTestId('island-beat-ring')).toBeNull();
  });

  it('honors Surface & Idle Display settings (ambientGlow, rimIntensity, idleOpacity, rgbHalo always, clockPulse, and pointerLeave)', async () => {
    render(<IslandShell />);
    const primaryHit = () => document.querySelector('[data-island-hit="primary"]') as HTMLElement;

    // 1. rimIntensity: 0 hides border and inset rim, 35% reveals crisp rim + inset highlight
    act(() => {
      islandStore.getState().updateSettings({ rimIntensity: 0, idleFadeEnabled: false });
    });
    expect(primaryHit().style.borderColor).toBe('transparent');

    act(() => {
      islandStore.getState().updateSettings({ rimIntensity: 35 });
    });
    expect(primaryHit().style.borderColor).toContain('0.35');
    expect(primaryHit().style.boxShadow).toContain('inset 0 1px 0');

    // 2. clockPulse shows live time + CPU% when system:pulse arrives
    act(() => {
      islandStore.getState().updateSettings({ idleDisplay: 'clockPulse' });
      islandStore.getState().applyHostMessage({
        type: 'system:pulse',
        payload: {
          cpuPercent: 42.4,
          ramUsedGb: 8,
          ramTotalGb: 16,
          batteryPercent: 90,
          isCharging: true,
          netUpKbps: 10,
          netDownKbps: 20,
        },
      });
    });
    expect(screen.getByText('42%')).toBeTruthy();

    // 3. rgbHaloMode: 'always' stays visible on plain faded idle; 'idleAndMusic' hides on plain faded idle
    act(() => {
      islandStore.getState().updateSettings({
        idleFadeEnabled: true,
        idleOpacityPercent: 15,
        rgbHaloMode: 'always',
      });
    });
    expect(primaryHit().getAttribute('data-idle-faded')).toBe('true');
    await waitFor(() => {
      expect(primaryHit().style.opacity).toBe('0.15');
    });
    expect(screen.getByTestId('island-rgb-ring')).toBeTruthy();

    act(() => {
      islandStore.getState().updateSettings({ rgbHaloMode: 'idleAndMusic' });
    });
    expect(screen.queryByTestId('island-rgb-ring')).toBeNull();

    // 4. musicAppDetected keeps RGB visible while still honoring idleOpacityPercent (15%)
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'media:playerPresence',
        payload: { musicAppDetected: true, appName: 'Spotify' },
      });
    });
    expect(screen.getByTestId('island-rgb-ring')).toBeTruthy();
    await waitFor(() => {
      expect(primaryHit().style.opacity).toBe('0.15');
    });

    // 5. pointerLeave host command clears hover even if OS click-through skipped DOM mouseleave
    fireEvent.mouseEnter(primaryHit());
    expect(primaryHit().getAttribute('data-idle-faded')).toBe('false');
    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'island:command',
        payload: { command: 'pointerLeave' },
      });
    });
    expect(primaryHit().getAttribute('data-idle-faded')).toBe('true');

    // 6. ambientGlow: false disables media-dynamic-backdrop even with albumArtDataUrl
    act(() => {
      islandStore.getState().updateSettings({ ambientGlow: false });
      islandStore.getState().applyHostMessage({
        type: 'media:state',
        payload: {
          status: 'playing',
          title: 'Starboy',
          artist: 'The Weeknd',
          albumArtDataUrl:
            'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=',
          accentColor: '#ef4444',
          positionSec: 10,
          durationSec: 200,
        },
      });
    });
    expect(screen.queryByTestId('media-dynamic-backdrop')).toBeNull();

    act(() => {
      islandStore.getState().updateSettings({ ambientGlow: true });
    });
    expect(screen.getByTestId('media-dynamic-backdrop')).toBeTruthy();
  });

  it('switches audio outputs and displays connected Bluetooth battery in SystemTab', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'audio:listOutputs') {
        return {
          id: 'ao-list',
          type,
          ok: true,
          data: {
            devices: [
              { id: 'spk-1', name: 'Laptop Speakers', isDefault: true, kind: 'speaker' },
              { id: 'bt-1', name: 'Sony WH-1000XM5', isDefault: false, kind: 'bluetooth' },
            ],
          } as never,
        };
      }
      if (type === 'audio:setDefaultOutput') {
        const deviceId = (payload as { deviceId: string }).deviceId;
        return {
          id: 'ao-set',
          type,
          ok: true,
          data: {
            switched: true,
            devices: [
              { id: 'spk-1', name: 'Laptop Speakers', isDefault: deviceId === 'spk-1', kind: 'speaker' },
              { id: 'bt-1', name: 'Sony WH-1000XM5', isDefault: deviceId === 'bt-1', kind: 'bluetooth' },
            ],
          } as never,
        };
      }
      return { id: 'ok', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().applyHostMessage({
        type: 'system:bluetooth',
        payload: {
          devices: [{ id: 'dev-1', name: 'AirPods Pro', isConnected: true, batteryPercent: 92 }],
        },
      });
    });

    render(<SystemTab />);
    await waitFor(() => {
      expect(screen.getByText('Sony WH-1000XM5')).toBeTruthy();
    });
    expect(screen.getByText('AirPods Pro')).toBeTruthy();
    expect(screen.getByText('92%')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /Sony WH-1000XM5/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('audio:setDefaultOutput', { deviceId: 'bt-1' });
    });
  });

  it('controls Focus Soundscape presets, volume, and auto-sync with Pomodoro in FocusTab', () => {
    render(<FocusTab />);
    expect(screen.getByTestId('focus-soundscape-card')).toBeTruthy();

    // Selecting a preset starts soundscape, pausing Pomodoro stops it when auto-sync is active
    fireEvent.click(screen.getByRole('button', { name: 'Café' }));
    expect(focusEngineStore.getState().soundscapePreset).toBe('cafe');
    expect(focusEngineStore.getState().soundscapePlaying).toBe(true);

    const slider = screen.getByLabelText('Soundscape volume') as HTMLInputElement;
    fireEvent.change(slider, { target: { value: '70' } });
    expect(focusEngineStore.getState().soundscapeVolume).toBe(70);

    fireEvent.click(screen.getByRole('button', { name: /Stop soundscape/i }));
    expect(focusEngineStore.getState().soundscapePlaying).toBe(false);

    // Starting Pomodoro auto-starts Focus Soundscape and pausing stops it
    fireEvent.click(screen.getByRole('button', { name: 'Start' }));
    expect(focusEngineStore.getState().soundscapePlaying).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
    expect(focusEngineStore.getState().soundscapePlaying).toBe(false);
  });

  it('opens Command Palette in ExpandedCard, evaluates conversions, and runs Windows Quick Actions', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const p = payload as { entity: string };
        if (p.entity === 'notes') {
          return {
            id: 'n1',
            type,
            ok: true,
            data: [{ id: 1, title: 'Exam Prep Notes', content: 'Review TCP/IP', pinned: false, updatedAt: '' }] as never,
          };
        }
        return { id: 'c1', type, ok: true, data: [] as never };
      }
      if (type === 'notebook:list') {
        return { id: 'nb1', type, ok: true, data: [] as never };
      }
      if (type === 'system:quickAction') {
        return {
          id: 'qa1',
          type,
          ok: true,
          data: { executed: true, action: 'toggleDarkMode', message: 'Windows Dark Mode enabled.', darkModeEnabled: true } as never,
        };
      }
      return { id: 'ok', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.getState().expand('live');
    });
    render(<ExpandedCard />);

    fireEvent.click(screen.getByTestId('command-palette-trigger'));
    expect(screen.getByTestId('command-palette-panel')).toBeTruthy();

    const searchInput = screen.getByRole('textbox') as HTMLInputElement;
    fireEvent.change(searchInput, { target: { value: '5 km to mi' } });
    expect(screen.getByTestId('palette-conversion-result').textContent).toContain('3.1069 mi');

    fireEvent.change(searchInput, { target: { value: 'Dark Mode' } });
    fireEvent.click(screen.getByRole('button', { name: /Toggle Dark Mode/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('system:quickAction', { action: 'toggleDarkMode' });
    });
    await waitFor(() => {
      expect(screen.getByText('Windows Dark Mode enabled.')).toBeTruthy();
    });
  });

  it('renders Morning Briefing Card with rain alert, today agenda, 1-click task check-off, and dismiss/reopen', async () => {
    window.localStorage.clear();
    const sendSpy = vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud') {
        const p = payload as { entity: string; action: string };
        if (p.entity === 'calendar' && p.action === 'occurrences') {
          const todayIso = new Date().toISOString();
          return {
            id: 'cal1',
            type,
            ok: true,
            data: [
              {
                event: { id: 10, title: 'Morning Standup', notes: '', startAt: todayIso, endAt: todayIso, recurrence: 'none', reminderMinutes: 15, source: 'local' },
                startAt: todayIso,
                endAt: todayIso,
              },
            ] as never,
          };
        }
        if (p.entity === 'checklist' && p.action === 'list') {
          return {
            id: 'chk1',
            type,
            ok: true,
            data: [{ id: 7, text: 'Submit lab report', completed: false, isFocusTask: true, sortOrder: 1, createdAt: '' }] as never,
          };
        }
      }
      return { id: 'ok', type, ok: true, data: undefined as never };
    });

    act(() => {
      islandStore.setState({
        weather: {
          location: { city: 'Tokyo', region: 'Tokyo', country: 'Japan', latitude: 35.68, longitude: 139.69, timezone: 'Asia/Tokyo' },
          temperatureC: 12,
          apparentTemperatureC: 10,
          tempMaxC: 14,
          tempMinC: 7,
          weatherCode: 61,
          conditionKind: 'rain',
          conditionLabel: 'Rain',
          isDay: true,
          humidityPercent: 80,
          cloudCoverPercent: 90,
          windSpeedKmh: 15,
          windDirectionDeg: 180,
          windGustsKmh: 25,
          pressureHpa: 1012,
          precipitationMm: 2.4,
          rainMm: 2.4,
          visibilityKm: 8,
          uvIndex: 1,
          sunriseIso: '',
          sunsetIso: '',
          hourly: [],
          daily: [{ dateIso: '2026-12-18', weatherCode: 61, conditionKind: 'rain', conditionLabel: 'Rain', tempMaxC: 14, tempMinC: 7, precipitationProbabilityMax: 85, uvIndexMax: 1, sunriseIso: '', sunsetIso: '' }],
          updatedAt: new Date().toISOString(),
        },
      });
    });

    render(<LiveTab />);
    expect(screen.getByTestId('morning-briefing-card')).toBeTruthy();
    expect(screen.getByTestId('briefing-rain-alert')).toBeTruthy();
    // No duplicate weather bar while Morning Briefing is visible.
    expect(screen.queryByTestId('live-weather-summary')).toBeNull();

    fireEvent.click(screen.getByTestId('briefing-weather-btn'));
    expect(sendSpy).toHaveBeenCalledWith('app:openAiStudio', { initialView: 'weather' });

    await waitFor(() => {
      expect(screen.getByText('Morning Standup')).toBeTruthy();
      expect(screen.getByText('Submit lab report')).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /Complete briefing task Submit lab report/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('data:crud', {
        entity: 'checklist',
        action: 'update',
        id: 7,
        text: 'Submit lab report',
        completed: true,
        sortOrder: 1,
      });
    });

    // When all tasks are completed, header shows "Tasks" and "All tasks done" appears only once.
    expect(screen.getByText('Tasks')).toBeTruthy();
    expect(screen.getAllByText('All tasks done')).toHaveLength(1);

    // Dismissing briefing restores the bottom weather summary so weather is always shown exactly once.
    fireEvent.click(screen.getByRole('button', { name: 'Hide briefing' }));
    expect(screen.queryByTestId('morning-briefing-card')).toBeNull();
    expect(screen.getByTestId('live-weather-summary')).toBeTruthy();

    fireEvent.click(screen.getByTestId('briefing-reopen-btn'));
    expect(screen.getByTestId('morning-briefing-card')).toBeTruthy();
    expect(screen.queryByTestId('live-weather-summary')).toBeNull();
  });

  it('supports layering Lo-Fi, Jazz, Relaxation, and Rain simultaneously with per-channel mixer sliders', () => {
    render(<FocusTab />);

    // Start Rain, then layer Lo-Fi and Jazz on top while already playing
    fireEvent.click(screen.getByRole('button', { name: 'Rain' }));
    fireEvent.click(screen.getByRole('button', { name: 'Lo-Fi' }));
    fireEvent.click(screen.getByRole('button', { name: 'Jazz' }));
    fireEvent.click(screen.getByRole('button', { name: 'Relaxation' }));

    const state = focusEngineStore.getState();
    expect(state.soundscapePlaying).toBe(true);
    expect(state.soundscapeActiveChannels).toEqual(['rain', 'lofi', 'jazz', 'relax']);

    expect(screen.getByTestId('soundscape-mixer-panel')).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Lo-Fi volume'), { target: { value: '82' } });
    fireEvent.change(screen.getByLabelText('Rain volume'), { target: { value: '35' } });
    expect(focusEngineStore.getState().soundscapeChannelVolumes.lofi).toBe(82);
    expect(focusEngineStore.getState().soundscapeChannelVolumes.rain).toBe(35);

    // Turning off one channel keeps the remaining active mix playing
    fireEvent.click(screen.getByRole('button', { name: 'Remove Jazz' }));
    expect(focusEngineStore.getState().soundscapeActiveChannels).toEqual(['rain', 'lofi', 'relax']);
    expect(focusEngineStore.getState().soundscapePlaying).toBe(true);
  });

  it('renders connected Bluetooth battery indicators across SystemTab, LiveTab, and idle IslandShell', () => {
    vi.spyOn(hostBridge, 'send').mockResolvedValue({ id: 'bt', type: 'audio:listOutputs', ok: true, data: { devices: [] } });
    act(() => {
      islandStore.setState({
        bluetoothDevices: [
          { id: 'bt-xm5', name: 'Sony WH-1000XM5', isConnected: true, batteryPercent: 68 },
          { id: 'bt-mouse', name: 'MX Master 3S', isConnected: true, batteryPercent: null },
        ],
        mode: 'idle',
      });
    });

    const systemView = render(<SystemTab />);
    const chips = screen.getAllByTestId('bluetooth-device-chip');
    expect(chips.length).toBe(2);
    expect(chips[0]?.textContent).toContain('Sony WH-1000XM5');
    expect(chips[0]?.textContent).toContain('68%');
    expect(chips[1]?.textContent).toContain('Connected');
    systemView.unmount();

    const liveView = render(<LiveTab />);
    const livePill = screen.getByTestId('live-bluetooth-battery-pill');
    expect(livePill.textContent).toContain('68%');
    fireEvent.click(livePill);
    expect(islandStore.getState().activeTab).toBe('system');
    liveView.unmount();

    const shellView = render(<IslandShell />);
    const idlePill = screen.getByTestId('idle-bt-battery-pill');
    expect(idlePill.textContent).toContain('68%');
    shellView.unmount();
  });

  it('shows Update Now and Ask Me Later banner in LiveTab when a newer release is available', async () => {
    const sendSpy = vi.spyOn(hostBridge, 'send').mockResolvedValue({
      id: 'upd',
      type: 'app:deferUpdate',
      ok: true,
      data: { currentVersion: '2.6.0', status: 'idle', updateMode: 'ask' },
    });

    act(() => {
      islandStore.setState({
        appUpdate: {
          currentVersion: '2.6.0',
          status: 'available',
          latestVersion: '2.7.0',
          releaseNotes: 'Better update flow',
          updateMode: 'ask',
        },
      });
    });

    render(<LiveTab />);
    expect(screen.getByTestId('island-update-banner')).toBeTruthy();
    expect(screen.getByText(/v2\.7\.0/i)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Update Now' }));
    expect(sendSpy).toHaveBeenCalledWith('app:installUpdate', {});

    fireEvent.click(screen.getByRole('button', { name: 'Ask Me Later' }));
    expect(sendSpy).toHaveBeenCalledWith('app:deferUpdate', {
      version: '2.7.0',
      deferHours: 24,
    });
  });

  it('keeps exact 28px border-radius in expanded Floating Pill mode and renders all header controls', () => {
    act(() => {
      islandStore.setState({
        mode: 'expanded',
        activeTab: 'live',
      });
      islandStore.getState().updateSettings({ style: 'pill' });
    });

    const { container } = render(<IslandShell />);
    const shell = container.querySelector('[data-island-hit="primary"]') as HTMLElement | null;
    expect(shell).not.toBeNull();
    expect(shell!.getAttribute('data-island-radius')).toBe('28');
    expect(shell!.style.borderRadius).toBe('28px');
    expect(shell!.style.borderRadius).not.toContain('%');

    expect(screen.getAllByRole('tab')).toHaveLength(6);
    expect(screen.getByTestId('command-palette-trigger')).toBeTruthy();
    expect(screen.getByRole('button', { name: /privacy mode/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /pin island open/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Open Settings' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Collapse island' })).toBeTruthy();
  });
});
