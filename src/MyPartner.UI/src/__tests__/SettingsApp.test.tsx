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
      if (type === 'app:openAppLocation') {
        const target = (payload as { target: 'install' | 'data' }).target;
        return {
          id: '10',
          type,
          ok: true,
          data: {
            target,
            path: target === 'install' ? 'C:\\Code\\MyPartner' : 'C:\\AppData\\MyPartner',
            hasUpdater: target === 'install',
          } as never,
        };
      }
      if (type === 'app:runUpdate') {
        return {
          id: '11',
          type,
          ok: true,
          data: { started: true, reason: 'started', repoPath: 'C:\\Code\\MyPartner' } as never,
        };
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
    expect(screen.getByRole('button', { name: /mp workspace & weather/i })).toBeTruthy();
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

    fireEvent.click(screen.getByLabelText(/show weather & temp when idle/i));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'idleShowWeather',
      value: true,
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

    // Case-insensitive deduplication: adding 'discord' does not duplicate
    fireEvent.change(muteInput, { target: { value: 'discord' } });
    fireEvent.click(screen.getByRole('button', { name: /mute app/i }));
    expect(screen.getAllByText(/discord/i)).toHaveLength(1);

    // Removing muted app persists empty list
    fireEvent.click(screen.getByRole('button', { name: /remove discord/i }));
    expect(hostBridge.send).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'mutedNotificationApps',
      value: [],
    });
    expect(screen.queryByText('Discord')).toBeNull();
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
    expect(hostBridge.send).not.toHaveBeenCalledWith('clipboard:clearUnpinned', {});
    fireEvent.click(screen.getByRole('button', { name: /confirm clear clipboard/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('clipboard:clearUnpinned', {});
      expect(screen.getByText(/cleared 5 unpinned clipboard/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /clear file shelf/i }));
    expect(hostBridge.send).not.toHaveBeenCalledWith('shelf:removeItem', { itemId: 42 });
    fireEvent.click(screen.getByRole('button', { name: /confirm clear file shelf/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('shelf:removeItem', { itemId: 42 });
    });

    fireEvent.click(screen.getByRole('button', { name: /open install folder/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('app:openAppLocation', { target: 'install' });
      expect(screen.getByText(/opened folder: C:\\Code\\MyPartner/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /open data folder/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('app:openAppLocation', { target: 'data' });
      expect(screen.getByText(/opened folder: C:\\AppData\\MyPartner/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /update mypartner/i }));
    await waitFor(() => {
      expect(hostBridge.send).toHaveBeenCalledWith('app:runUpdate', {});
      expect(screen.getByText(/updater terminal opened/i)).toBeTruthy();
    });

    expect(screen.getByText(/mypartner\.db/i)).toBeTruthy();
  });

  it('reverts/preserves startup state and shows error banner when app:setStartup fails or rejects', async () => {
    vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'app:setStartup') {
        if ((payload as { enabled: boolean }).enabled) {
          return {
            id: 's1',
            type,
            ok: false,
            errorCode: 'startup_denied',
            errorMessage: 'Startup disabled by Windows policy.',
          };
        }
      }
      return { id: 's2', type, ok: true, data: {} as never };
    });

    render(<SettingsApp />);
    fireEvent.click(screen.getByRole('button', { name: /behavior & monitors/i }));

    const startupToggle = screen.getByLabelText(/launch at windows startup/i) as HTMLInputElement;
    expect(startupToggle.checked).toBe(false);

    fireEvent.click(startupToggle);
    await waitFor(() => {
      expect(screen.getByRole('alert').textContent).toContain('Startup disabled by Windows policy.');
    });
    expect(startupToggle.checked).toBe(false);

    // Also test rejected promise path without unhandled rejection
    vi.spyOn(hostBridge, 'send').mockRejectedValueOnce(new Error('Bridge disconnected'));
    fireEvent.click(startupToggle);
    await waitFor(() => {
      expect(screen.getByRole('alert').textContent).toContain('Bridge disconnected');
    });
    expect(startupToggle.checked).toBe(false);
  });

  it('handles export/import/ics cancellations, failed backup import, two-step cancel, and partial shelf failure', async () => {
    vi.spyOn(hostBridge, 'send').mockImplementation(async (type, payload) => {
      if (type === 'calendar:importIcs') {
        return { id: '1', type, ok: true, data: { importedCount: 0, cancelled: true } as never };
      }
      if (type === 'app:exportBackup') {
        return { id: '2', type, ok: true, data: { savedPath: null, json: '{}' } as never };
      }
      if (type === 'app:importBackup') {
        return {
          id: '3',
          type,
          ok: true,
          data: {
            success: false,
            importedSettings: 0,
            importedCalendarEvents: 0,
            importedChecklistItems: 0,
            importedScratchpadNotes: 0,
            importedTimersAlarms: 0,
            importedShelfItems: 0,
            skippedReasons: [],
            errorMessage: 'Unsupported backup schema version.',
          } as never,
        };
      }
      if (type === 'data:crud' && (payload as { entity?: string }).entity === 'shelf') {
        return {
          id: '4',
          type,
          ok: true,
          data: [
            { id: 10, filePath: 'C:\\a.txt', displayName: 'a.txt', fileSize: 10, addedAt: '2026-11-29T00:00:00Z' },
            { id: 11, filePath: 'C:\\b.txt', displayName: 'b.txt', fileSize: 20, addedAt: '2026-11-29T00:00:00Z' },
          ] as never,
        };
      }
      if (type === 'shelf:removeItem') {
        const itemId = (payload as { itemId: number }).itemId;
        if (itemId === 11) {
          return { id: '5', type, ok: false, errorMessage: 'Item locked' };
        }
        return { id: '6', type, ok: true, data: { removed: true } as never };
      }
      return { id: '7', type, ok: true, data: {} as never };
    });

    render(<SettingsApp />);
    fireEvent.click(screen.getByRole('button', { name: /data & backup/i }));

    fireEvent.click(screen.getByRole('button', { name: /import \.ics calendar/i }));
    await waitFor(() => {
      expect(screen.getByText(/calendar \.ics import cancelled/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /export json backup/i }));
    await waitFor(() => {
      expect(screen.getByText(/backup export cancelled/i)).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /import json backup/i }));
    await waitFor(() => {
      expect(screen.getByText(/unsupported backup schema version/i)).toBeTruthy();
    });

    // Two-step confirmation Cancel aborts clear clipboard
    fireEvent.click(screen.getByRole('button', { name: /clear unpinned clipboard/i }));
    fireEvent.click(screen.getByRole('button', { name: /^cancel$/i }));
    expect(hostBridge.send).not.toHaveBeenCalledWith('clipboard:clearUnpinned', {});
    expect(screen.queryByRole('button', { name: /confirm clear clipboard/i })).toBeNull();

    // Partial shelf removal failure surfaces error status
    fireEvent.click(screen.getByRole('button', { name: /clear file shelf/i }));
    fireEvent.click(screen.getByRole('button', { name: /confirm clear file shelf/i }));
    await waitFor(() => {
      expect(screen.getByText(/removed 1 of 2 file shelf item\(s\); 1 failed to remove/i)).toBeTruthy();
    });
  });

  it('enforces disabled states for top margin in notch mode, hover delay in clickOnly mode, and disabled wellness toggles', () => {
    render(<SettingsApp />);

    const topMarginSlider = screen.getByLabelText(/vertical top margin/i) as HTMLInputElement;
    expect(topMarginSlider.disabled).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: /notch-style/i }));
    expect(topMarginSlider.disabled).toBe(true);

    fireEvent.click(screen.getByRole('button', { name: /behavior & monitors/i }));
    const hoverDelaySlider = screen.getByLabelText(/hover open delay/i) as HTMLInputElement;
    expect(hoverDelaySlider.disabled).toBe(false);
    fireEvent.click(screen.getByRole('button', { name: /click only/i }));
    expect(hoverDelaySlider.disabled).toBe(true);

    fireEvent.click(screen.getByRole('button', { name: /modules/i }));
    const waterSlider = screen.getByLabelText(/water reminder interval/i) as HTMLInputElement;
    const eyeSlider = screen.getByLabelText(/eye break interval/i) as HTMLInputElement;
    const stretchSlider = screen.getByLabelText(/stretch reminder interval/i) as HTMLInputElement;
    expect(waterSlider.disabled).toBe(false);
    expect(eyeSlider.disabled).toBe(false);
    expect(stretchSlider.disabled).toBe(false);

    fireEvent.click(screen.getByLabelText(/drink water nudge/i));
    fireEvent.click(screen.getByLabelText(/20-20-20 eye break nudge/i));
    fireEvent.click(screen.getByLabelText(/stretch \/ posture nudge/i));

    expect(waterSlider.disabled).toBe(true);
    expect(eyeSlider.disabled).toBe(true);
    expect(stretchSlider.disabled).toBe(true);
  });

  it('validates HotkeyField drafts on commit/capture, rejects invalid and duplicate hotkeys, and resets', () => {
    render(<SettingsApp />);
    fireEvent.click(screen.getByRole('button', { name: /behavior & monitors/i }));

    const sendSpy = vi.mocked(hostBridge.send);
    sendSpy.mockClear();

    const expandHotkeyInput = screen.getByLabelText(/toggle expand hotkey/i) as HTMLInputElement;

    // Partial keystroke edit does NOT immediately dispatch data:crud
    fireEvent.change(expandHotkeyInput, { target: { value: 'Ctrl+' } });
    expect(sendSpy).not.toHaveBeenCalled();

    // Blur with invalid partial hotkey shows inline validation error and does NOT dispatch data:crud
    fireEvent.blur(expandHotkeyInput);
    expect(screen.getByRole('alert').textContent).toContain('Use Modifier+Key');
    expect(sendSpy).not.toHaveBeenCalled();

    // Duplicate hotkey matching Toggle Hide/Show ('Ctrl+Alt+H') is rejected
    fireEvent.change(expandHotkeyInput, { target: { value: 'Ctrl+Alt+H' } });
    fireEvent.click(screen.getByRole('button', { name: /^apply$/i }));
    expect(screen.getByRole('alert').textContent).toContain('already assigned');
    expect(sendSpy).not.toHaveBeenCalled();

    // Valid shortcut capture via keyDown commits normalized combo
    fireEvent.keyDown(expandHotkeyInput, {
      key: 'k',
      ctrlKey: true,
      shiftKey: true,
    });
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'hotkeyToggleExpand',
      value: 'Ctrl+Shift+K',
    });
    expect(expandHotkeyInput.value).toBe('Ctrl+Shift+K');

    // Reset button restores default Ctrl+Alt+Space
    fireEvent.click(screen.getByRole('button', { name: /^reset$/i }));
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'hotkeyToggleExpand',
      value: 'Ctrl+Alt+Space',
    });
  });

  it('supports switching UI languages and adjusting Island Opacity', () => {
    render(<SettingsApp />);

    const sendSpy = vi.mocked(hostBridge.send);
    sendSpy.mockClear();

    fireEvent.change(screen.getByLabelText(/island opacity/i), { target: { value: '55' } });
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'activeOpacityPercent',
      value: 55,
    });

    const langSelect = screen.getByLabelText(/^language$/i) as HTMLSelectElement;
    fireEvent.change(langSelect, { target: { value: 'id' } });
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'language',
      value: 'id',
    });
    expect(screen.getByRole('button', { name: /perilaku & layar/i })).toBeTruthy();
    expect(screen.getByRole('heading', { level: 2, name: /tampilan/i })).toBeTruthy();

    fireEvent.change(langSelect, { target: { value: 'ja' } });
    expect(screen.getByRole('button', { name: /動作とモニター/i })).toBeTruthy();
    expect(screen.getByRole('heading', { level: 2, name: /外観/i })).toBeTruthy();

    fireEvent.change(langSelect, { target: { value: 'vi' } });
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'language',
      value: 'vi',
    });
    expect(screen.getByRole('button', { name: /Hành vi & Màn hình/i })).toBeTruthy();
    expect(screen.getByRole('heading', { level: 2, name: /Giao diện/i })).toBeTruthy();

    // Navigate all remaining settings tabs in Vietnamese mode to confirm full translation coverage
    fireEvent.click(screen.getByRole('button', { name: /Hành vi & Màn hình/i }));
    expect(screen.getByText('Vị trí màn hình')).toBeTruthy();
    expect(screen.getByText('Chạy cùng Windows khi khởi động')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /Mô-đun/i }));
    expect(screen.getByText('Công tắc mô-đun')).toBeTruthy();
    expect(screen.getByText('Lời bài hát đồng bộ')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /Quyền riêng tư & Bảo mật/i }));
    expect(screen.getByText('Bảo vệ khi chia sẻ màn hình')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /Dữ liệu & Sao lưu/i }));
    expect(screen.getByRole('button', { name: /Nhập lịch \.ics/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Mở thư mục cài đặt/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Cập nhật MyPartner/i })).toBeTruthy();
    expect(screen.getByRole('button', { name: /Mở thư mục dữ liệu/i })).toBeTruthy();
  });

  it('dispatches musicBeatAuraEnabled and rgbHaloMode changes from Appearance section', () => {
    render(<SettingsApp />);
    const sendSpy = vi.mocked(hostBridge.send);
    sendSpy.mockClear();

    fireEvent.click(screen.getByLabelText(/beat-reactive music aura/i));
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'musicBeatAuraEnabled',
      value: false,
    });

    fireEvent.click(screen.getByRole('button', { name: /music app only/i }));
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'rgbHaloMode',
      value: 'musicOnly',
    });
  });

  it('supports toggling Auto-Update / Ask me first and clicking Check for Updates in Data & Backup', async () => {
    render(<SettingsApp />);
    const sendSpy = vi.mocked(hostBridge.send);
    sendSpy.mockImplementation(async (type) => {
      if (type === 'app:checkUpdate') {
        return {
          id: 'u1',
          type,
          ok: true,
          data: {
            currentVersion: '2.6.0',
            status: 'available',
            latestVersion: '2.7.0',
            updateMode: 'auto',
          },
        };
      }
      return { id: 'ok', type, ok: true, data: {} };
    });

    fireEvent.click(screen.getByRole('button', { name: /data & backup/i }));
    expect(screen.getByTestId('settings-update-card')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /auto-update/i }));
    expect(sendSpy).toHaveBeenCalledWith('data:crud', {
      entity: 'settings',
      action: 'set',
      key: 'updateMode',
      value: 'auto',
    });

    fireEvent.click(screen.getByRole('button', { name: /check for updates/i }));
    await waitFor(() => {
      expect(sendSpy).toHaveBeenCalledWith('app:checkUpdate', { manual: true });
      expect(screen.getByRole('button', { name: /update now/i })).toBeTruthy();
      expect(screen.getByRole('button', { name: /ask me later/i })).toBeTruthy();
    });
  });
});
