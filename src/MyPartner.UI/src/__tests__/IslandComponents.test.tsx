import { readdirSync, readFileSync, statSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hostBridge } from '../bridge/hostBridge';
import { DEFAULT_SETTINGS } from '../bridge/types';
import { focusEngineStore } from '../state/focusEngine';
import { islandStore } from '../state/islandStore';
import {
  getIslandShadow,
  isSafeImageSrc,
  normalizeAccentColor,
} from '../utils/colorExtract';
import { IslandShell, getSpringTransition } from '../components/IslandShell';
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
  islandStore.setState({
    mode: 'idle',
    activeTab: 'live',
    activities: [],
    primaryActivity: null,
    secondaryActivity: null,
    secondaryCycleIndex: 0,
    transient: null,
    media: null,
    privacy: {
      cameraActive: false,
      cameraApps: [],
      micActive: false,
      micApps: [],
    },
    systemPulse: null,
    shelfItems: [],
    clipboardEntries: [],
    settings: { ...DEFAULT_SETTINGS },
    isFullscreen: false,
    isManuallyHidden: false,
    isSummonedOverFullscreen: false,
    isDraggingOverDesktopTop: false,
    isPointerInside: false,
    isTyping: false,
    isDragging: false,
    isPinned: false,
    hasFocus: false,
    privacyMode: false,
    dndMode: false,
    volumePercent: 65,
    isMuted: false,
    brightnessPercent: 80,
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
    expect(screen.queryByTestId('notch-ear-left')).toBeNull();

    act(() => {
      islandStore.getState().updateSettings({ style: 'notch', topMarginPx: 14 });
    });
    rerender(<IslandShell />);

    const notchHit = container.querySelector('[data-island-hit="primary"]') as HTMLElement | null;
    expect(notchHit?.getAttribute('data-island-style')).toBe('notch');
    expect(screen.getByTestId('notch-ear-left')).toBeTruthy();
    expect(screen.getByTestId('notch-ear-right')).toBeTruthy();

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
      expect(screen.getByText(/25m/)).toBeTruthy();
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
});
