import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { hostBridge } from '../bridge/hostBridge';
import type { HostPushMessage } from '../bridge/types';
import { SettingsApp } from '../settings/SettingsApp';

describe('SettingsApp & 5 Settings Sections', () => {
  let pushHandlers: Array<(msg: HostPushMessage) => void> = [];

  beforeEach(() => {
    pushHandlers = [];
    vi.restoreAllMocks();
    vi.spyOn(hostBridge, 'subscribe').mockImplementation((handler) => {
      pushHandlers.push(handler);
      return () => {
        pushHandlers = pushHandlers.filter((h) => h !== handler);
      };
    });
    vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'data:crud' && (payload as { entity?: string; action?: string }).entity === 'settings') {
        if ((payload as { action?: string }).action === 'getAll') {
          return { id: '1', type, ok: true, data: { scalePercent: 105 } as never };
        }
        return { id: '2', type, ok: true, data: undefined as never };
      }
      if (type === 'data:crud' && (payload as { entity?: string; action?: string }).entity === 'shelf') {
        return {
          id: '3',
          type,
          ok: true,
          data: [
            {
              id: 42,
              filePath: 'C:\\Users\\Demo\\report.pdf',
              displayName: 'report.pdf',
              fileSize: 2048,
              addedAt: '2026-11-29T00:00:00Z',
            },
          ] as never,
        };
      }
      if (type === 'calendar:importIcs') {
        return { id: '4', type, ok: true, data: { importedCount: 3 } as never };
      }
      if (type === 'app:exportBackup') {
        return {
          id: '5',
          type,
          ok: true,
          data: { savedPath: 'C:\\Backups\\mypartner.json', json: '{}' } as never,
        };
      }
      if (type === 'app:importBackup') {
        return {
          id: '6',
          type,
          ok: true,
          data: {
            success: true,
            importedSettings: 4,
            importedCalendarEvents: 2,
            importedChecklistItems: 1,
            importedScratchpadNotes: 1,
            importedTimersAlarms: 0,
            importedShelfItems: 0,
            skippedReasons: [],
          } as never,
        };
      }
      if (type === 'app:setStartup') {
        return {
          id: '7',
          type,
          ok: true,
          data: { enabled: (payload as { enabled: boolean }).enabled } as never,
        };
      }
      if (type === 'clipboard:clearUnpinned') {
        return { id: '8', type, ok: true, data: { deleted: 5 } as never };
      }
      return { id: '9', type, ok: true, data: undefined as never };
    });
  });

  afterEach(() => {
    cleanup();
  });

  it('renders navigation for all 5 sections and hydrates settings on mount', async () => {
    render(<SettingsApp />);

    expect(screen.getByRole('button', { name: /appearance/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /behavior & monitors/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /modules/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /privacy & security/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /data & backup/i })).toBeTruthy();

    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
        entity: 'settings',
        action: 'getAll',
      });
    });

    // Hydrated scalePercent: 105 should reflect in Appearance section
    await waitFor(() => {
      expect((screen.getByLabelText(/island scale/i) as HTMLInputElement).value).toBe('105');
    });
  });

  it('dispatches data:crud settings updates from AppearanceSection', async () => {
    render(<SettingsApp />);

    fireEvent.click(screen.getByRole('button', { name: /notch-style/i }));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'style',
      value: 'notch',
    });

    fireEvent.change(screen.getByLabelText(/island scale/i), { target: { value: '120' } });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'scalePercent',
      value: 120,
    });

    fireEvent.click(screen.getByRole('button', { name: /clock \+ pulse/i }));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'idleDisplay',
      value: 'clockPulse',
    });

    fireEvent.click(screen.getByRole('button', { name: /snappy/i }));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'animationFeel',
      value: 'snappy',
    });

    fireEvent.click(screen.getByLabelText(/album-art ambient glow/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'ambientGlow',
      value: false,
    });
  });

  it('populates monitors from app:bootstrap, edits behavior/hotkeys, and dispatches app:setStartup', async () => {
    render(<SettingsApp />);

    act(() => {
      for (const handler of pushHandlers) {
        handler({
          type: 'app:bootstrap',
          payload: {
            monitors: [
              { id: 'display-1', name: 'Primary OLED', isPrimary: true },
              { id: 'display-2', name: 'Side Ultrawide', isPrimary: false },
            ],
          },
        });
      }
    });

    fireEvent.click(screen.getByRole('button', { name: /behavior & monitors/i }));

    const monitorSelect = screen.getByLabelText(/target monitor/i) as HTMLSelectElement;
    expect(screen.getByRole('option', { name: /side ultrawide/i })).toBeTruthy();

    fireEvent.change(monitorSelect, { target: { value: 'display-2' } });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'targetMonitorId',
      value: 'display-2',
    });

    fireEvent.click(screen.getByRole('button', { name: /click only/i }));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'triggerMode',
      value: 'clickOnly',
    });

    fireEvent.change(screen.getByLabelText(/hover open delay/i), { target: { value: '300' } });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'hoverOpenDelayMs',
      value: 300,
    });

    fireEvent.change(screen.getByLabelText(/mouse-leave collapse delay/i), {
      target: { value: '450' },
    });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'leaveCollapseDelayMs',
      value: 450,
    });

    fireEvent.click(screen.getByLabelText(/wake on alarm when manually hidden/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'wakeOnAlarm',
      value: true,
    });

    // Global hotkeys present
    expect(screen.getByLabelText(/toggle expand hotkey/i)).toBeTruthy();
    expect(screen.getByLabelText(/toggle hide\/show hotkey/i)).toBeTruthy();
    expect(screen.getByLabelText(/toggle focus\/pomodoro hotkey/i)).toBeTruthy();
    expect(screen.getByLabelText(/quick note hotkey/i)).toBeTruthy();

    // Launch at Windows Startup dispatches app:setStartup
    fireEvent.click(screen.getByLabelText(/launch at windows startup/i));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('app:setStartup', { enabled: true });
    });
  });

  it('dispatches module toggles, Pomodoro/wellness/clipboard settings, and muted app filter list', () => {
    render(<SettingsApp />);

    fireEvent.click(screen.getByRole('button', { name: /modules/i }));

    fireEvent.click(screen.getByLabelText(/pomodoro auto-pause media/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'pomodoroAutoPauseMedia',
      value: true,
    });

    fireEvent.change(screen.getByLabelText(/focus duration \(min\)/i), {
      target: { value: '30' },
    });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'pomodoroFocusMinutes',
      value: 30,
    });

    fireEvent.change(screen.getByLabelText(/unpinned retention cap/i), {
      target: { value: '35' },
    });
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'clipboardMaxUnpinned',
      value: 35,
    });

    fireEvent.click(screen.getByLabelText(/privacy indicator dot/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'privacyIndicatorEnabled',
      value: false,
    });

    const muteInput = screen.getByPlaceholderText(/e\.g\. discord or whatsapp/i);
    fireEvent.change(muteInput, { target: { value: 'Discord' } });
    fireEvent.click(screen.getByRole('button', { name: /mute app/i }));

    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'mutedNotificationApps',
      value: ['Discord'],
    });
    expect(screen.getByText('Discord')).toBeTruthy();
  });

  it('renders Privacy & Security controls including DPAPI status indicator', () => {
    render(<SettingsApp />);

    fireEvent.click(screen.getByRole('button', { name: /privacy & security/i }));

    expect(screen.getByText(/windows dpapi \(currentuser\) encryption active/i)).toBeTruthy();

    fireEvent.click(screen.getByLabelText(/^privacy mode$/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'privacyMode',
      value: true,
    });

    fireEvent.click(screen.getByLabelText(/clear unpinned clipboard on windows lock/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'clipboardClearOnLock',
      value: true,
    });
  });

  it('dispatches calendar:importIcs, app:exportBackup, app:importBackup, and history clear actions', async () => {
    render(<SettingsApp />);

    fireEvent.click(screen.getByRole('button', { name: /data & backup/i }));

    fireEvent.click(screen.getByRole('button', { name: /import \.ics calendar/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('calendar:importIcs', {});
      expect(screen.getByText(/imported 3 calendar event/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /export json backup/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('app:exportBackup', {});
      expect(screen.getByText(/backup saved/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /import json backup/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('app:importBackup', {});
      expect(screen.getByText(/restored 4 settings, 2 events/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /clear unpinned clipboard/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('clipboard:clearUnpinned', {});
      expect(screen.getByText(/cleared 5 unpinned clipboard/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /clear file shelf/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('shelf:removeItem', { itemId: 42 });
    });

    expect(screen.getByText(/mypartner\.db/i)).toBeTruthy();
  });
});
