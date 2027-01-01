import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  ALLOWED_BRIDGE_COMMANDS,
  type BridgeCommandType,
  type BridgeResponse,
  type HostPushMessage,
} from '../bridge/types';
import { createHostBridge } from '../bridge/hostBridge';
import { startHitRectReporting } from '../bridge/hitRectReporter';
import { createIslandStore } from '../state/islandStore';
import { parseSafeMarkdown } from '../utils/safeMarkdown';
import { installSmoothWheelScroll } from '../utils/smoothScroll';

describe('bridge contract & hostBridge', () => {
  it('defines the exact allowlisted commands from BridgeSecurityGuard', () => {
    const expected = [
      'island:setHitRects',
      'island:requestFocus',
      'island:releaseFocus',
      'media:control',
      'media:openLyricsStage',
      'audio:setVolume',
      'audio:toggleMute',
      'audio:listOutputs',
      'audio:setDefaultOutput',
      'audio:listAppSessions',
      'audio:setAppSessionVolume',
      'audio:setAppSessionMute',
      'system:quickAction',
      'display:setBrightness',
      'shelf:startDragOut',
      'shelf:openFile',
      'shelf:revealFile',
      'shelf:removeItem',
      'shelf:pickFiles',
      'shelf:startLanShare',
      'shelf:stopLanShare',
      'shelf:getLanShareStatus',
      'clipboard:copyItem',
      'clipboard:togglePin',
      'clipboard:deleteItem',
      'clipboard:clearUnpinned',
      'data:crud',
      'calendar:importIcs',
      'calendar:scanDocument',
      'alarm:snooze',
      'alarm:dismiss',
      'app:openSettingsWindow',
      'app:openAiStudio',
      'app:setStartup',
      'app:exportBackup',
      'app:importBackup',
      'app:openExternalLink',
      'app:openAppLocation',
      'app:runUpdate',
      'app:getUpdateState',
      'app:checkUpdate',
      'app:installUpdate',
      'app:deferUpdate',
      'ai:sendPrompt',
      'ai:translate',
      'ai:promoteToStudio',
      'ai:cancelRequest',
      'ai:captureSnip',
      'ai:listSessions',
      'ai:getSession',
      'ai:deleteSession',
      'ai:renameSession',
      'ai:exportDocument',
      'ai:getProviderStatus',
      'ai:listOllamaModels',
      'ai:listProviderModels',
      'ai:saveProviderSecret',
      'ai:deleteProviderSecret',
      'ai:testProviderConnection',
      'studio:windowControl',
      'weather:get',
      'weather:searchCities',
      'weather:setLocation',
      'notebook:list',
      'notebook:get',
      'notebook:create',
      'notebook:update',
      'notebook:delete',
      'notebook:pickFiles',
      'notebook:addNote',
      'notebook:updateNote',
      'notebook:addLink',
      'notebook:deleteSource',
      'notebook:openSource',
      'notebook:revealSource',
      'notebook:pickCover',
      'notebook:readPreview',
      'captions:getState',
      'captions:start',
      'captions:stop',
      'captions:updateConfig',
      'captions:downloadModel',
      'captions:deleteModel',
      'captions:saveApiKey',
      'captions:clearHistory',
      'captions:sendTest',
    ];
    expect(ALLOWED_BRIDGE_COMMANDS).toHaveLength(86);
    expect([...ALLOWED_BRIDGE_COMMANDS].sort()).toEqual([...expected].sort());
  });

  it('correlates WebView2 postMessage request/response and dispatches push events', async () => {
    const listeners = new Set<(event: { data: unknown }) => void>();
    const posted: Array<{ id?: string; type: string; payload: unknown }> = [];
    const mockWebView = {
      postMessage: (message: unknown) => {
        const envelope = message as { id?: string; type: string; payload: unknown };
        posted.push(envelope);
        const response: BridgeResponse<{ volume: number }> = {
          id: envelope.id,
          type: envelope.type,
          ok: true,
          data: { volume: 0.75 },
        };
        queueMicrotask(() => {
          listeners.forEach((cb) => cb({ data: response }));
        });
      },
      addEventListener: (_type: 'message', listener: (event: { data: unknown }) => void) => {
        listeners.add(listener);
      },
      removeEventListener: (_type: 'message', listener: (event: { data: unknown }) => void) => {
        listeners.delete(listener);
      },
    };

    const bridge = createHostBridge({ webview: mockWebView });
    const pushed: HostPushMessage[] = [];
    const unsubscribe = bridge.subscribe((msg) => pushed.push(msg));

    const res = await bridge.send('audio:setVolume', { volume: 0.75 });
    expect(res.ok).toBe(true);
    expect(res.data).toEqual({ volume: 0.75 });
    expect(posted).toHaveLength(1);
    expect(posted[0]?.type).toBe('audio:setVolume');

    listeners.forEach((cb) =>
      cb({
        data: JSON.stringify({
          type: 'fullscreen:state',
          payload: { isFullscreen: true },
        }),
      }),
    );

    expect(pushed).toEqual([
      {
        type: 'fullscreen:state',
        payload: { isFullscreen: true },
      },
    ]);

    unsubscribe();
    bridge.dispose();
  });

  it('rejects commands outside the allowlist client-side', async () => {
    const bridge = createHostBridge({ webview: null });
    await expect(
      bridge.send('shell:exec' as unknown as BridgeCommandType, {} as never),
    ).rejects.toThrow(/not in the bridge allowlist/i);
    bridge.dispose();
  });

  it('ignores null/array push payloads and unmatched response envelopes', () => {
    const listeners = new Set<(event: { data: unknown }) => void>();
    const mockWebView = {
      postMessage: vi.fn(),
      addEventListener: (_type: 'message', listener: (event: { data: unknown }) => void) => {
        listeners.add(listener);
      },
      removeEventListener: (_type: 'message', listener: (event: { data: unknown }) => void) => {
        listeners.delete(listener);
      },
    };

    const bridge = createHostBridge({ webview: mockWebView });
    const pushed: HostPushMessage[] = [];
    bridge.subscribe((msg) => pushed.push(msg));

    const emit = (data: unknown) => listeners.forEach((cb) => cb({ data }));

    emit({ type: 'media:state', payload: null });
    emit({ type: 'media:state', payload: ['not', 'an', 'object'] });
    emit({ id: 'timed-out-id', type: 'audio:setVolume', ok: true, payload: { volume: 0.5 } });
    emit({ id: 'unknown-id', type: 'audio:setVolume', ok: false, payload: {} });

    expect(pushed).toHaveLength(0);
    bridge.dispose();
  });
});

describe('islandStore state machine', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('debounces hover open at 220ms and pauses leave collapse while typing', () => {
    const sendSpy = vi.fn().mockResolvedValue({ ok: true, type: 'island:requestFocus' });
    const store = createIslandStore({ sendCommand: sendSpy });

    store.getState().onMouseEnterPill();
    vi.advanceTimersByTime(150);
    expect(store.getState().mode).toBe('idle');
    vi.advanceTimersByTime(80);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setTyping(true);
    expect(sendSpy).toHaveBeenCalledWith('island:requestFocus', {});

    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setTyping(false);
    expect(sendSpy).toHaveBeenCalledWith('island:releaseFocus', {});

    vi.advanceTimersByTime(300);
    expect(store.getState().mode).toBe('idle');
  });

  it('interrupts active transient HUD smoothly on rapid updates without dropping back early', () => {
    const store = createIslandStore();
    store.getState().pushTransient({ kind: 'volume', label: '50%', value: 0.5 });
    expect(store.getState().mode).toBe('transient');

    vi.advanceTimersByTime(1500);
    store.getState().pushTransient({ kind: 'volume', label: '60%', value: 0.6 });
    vi.advanceTimersByTime(1000);

    expect(store.getState().mode).toBe('transient');
    expect(store.getState().transient?.label).toBe('60%');

    vi.advanceTimersByTime(1300);
    expect(store.getState().mode).toBe('idle');
    expect(store.getState().transient).toBeNull();
  });

  it('resolves all 6 modes, activity priority tiers, secondary cycling, and fullscreen suppression', () => {
    const store = createIslandStore();
    expect(store.getState().mode).toBe('idle');

    store.getState().setActivities([
      { id: 'media-1', kind: 'Media', title: 'Song', isActive: true, isPaused: false },
    ]);
    expect(store.getState().mode).toBe('compact');
    expect(store.getState().primaryActivity?.id).toBe('media-1');

    store.getState().setActivities([
      { id: 'media-1', kind: 'Media', title: 'Song', isActive: true, isPaused: false },
      { id: 'pomo-1', kind: 'Pomodoro', title: 'Focus', isActive: true, remainingSeconds: 1200 },
      { id: 'agenda-1', kind: 'Agenda', title: 'Standup', isActive: true, remainingSeconds: 300 },
    ]);
    expect(store.getState().mode).toBe('split');
    expect(store.getState().primaryActivity?.id).toBe('pomo-1');
    expect(store.getState().secondaryActivity?.id).toBe('media-1');

    store.getState().cycleSecondary(1);
    expect(store.getState().secondaryCycleIndex).toBe(1);
    expect(store.getState().secondaryActivity?.id).toBe('agenda-1');

    // Fullscreen hides island and suppresses visual transients
    store.getState().setFullscreen(true);
    expect(store.getState().mode).toBe('hidden');
    store.getState().pushTransient({ kind: 'volume', label: '80%', value: 0.8 });
    expect(store.getState().mode).toBe('hidden');

    // Summoning over fullscreen expands, and collapsing returns cleanly to hidden
    store.getState().summonOverFullscreen();
    expect(store.getState().mode).toBe('expanded');
    store.getState().collapse();
    expect(store.getState().mode).toBe('hidden');
  });

  it('returns from transient back to active compact/split mode and locks collapse while pinned or dragging', () => {
    const store = createIslandStore();
    store.getState().setActivities([
      { id: 'timer-1', kind: 'Timer', title: 'Tea', isActive: true, remainingSeconds: 180 },
    ]);
    expect(store.getState().mode).toBe('compact');

    store.getState().pushTransient({ kind: 'brightness', label: '70%', value: 0.7 });
    expect(store.getState().mode).toBe('transient');
    vi.advanceTimersByTime(2200);
    expect(store.getState().mode).toBe('compact');

    store.getState().expand('notes');
    expect(store.getState().mode).toBe('expanded');
    store.getState().setPinned(true);
    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setDragging(true);
    store.getState().setPinned(false);
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setDragging(false);
    vi.advanceTimersByTime(300);
    expect(store.getState().mode).toBe('compact');
  });

  it('applies host push messages including media:state, privacy:state, and privacyMode toggle', () => {
    const store = createIslandStore();
    store.getState().applyHostMessage({
      type: 'media:state',
      payload: {
        status: 'playing',
        title: 'Midnight City',
        artist: 'M83',
        positionSec: 12,
        durationSec: 243,
      },
    });
    expect(store.getState().mode).toBe('compact');
    expect(store.getState().primaryActivity?.title).toBe('Midnight City');

    store.getState().applyHostMessage({
      type: 'privacy:state',
      payload: { cameraActive: true, cameraApps: ['Teams'], micActive: false, micApps: [] },
    });
    expect(store.getState().privacy.cameraActive).toBe(true);

    store.getState().applyHostMessage({
      type: 'island:command',
      payload: { command: 'setPrivacyMode', enabled: true },
    });
    expect(store.getState().privacyMode).toBe(true);
  });

  it('merges host activities:updated without overwriting client-owned local or smtc-media activities', () => {
    const store = createIslandStore();
    store.getState().applyHostMessage({
      type: 'media:state',
      payload: {
        status: 'playing',
        title: 'Midnight City',
        artist: 'M83',
        positionSec: 12,
        durationSec: 243,
      },
    });
    store.getState().setActivities([
      ...store.getState().activities,
      {
        id: 'local-pomodoro',
        kind: 'Pomodoro',
        title: 'Focus',
        isActive: true,
        remainingSeconds: 1200,
      },
    ]);

    store.getState().applyHostMessage({
      type: 'activities:updated',
      payload: {
        activities: [
          {
            id: 'agenda-10-1',
            kind: 'Agenda',
            title: 'Standup',
            isActive: true,
            remainingSeconds: 300,
          },
        ],
      },
    });

    const ids = store.getState().activities.map((a) => a.id);
    expect(ids).toContain('smtc-media');
    expect(ids).toContain('local-pomodoro');
    expect(ids).toContain('agenda-10-1');
  });

  it('guards setTyping to expanded mode, resets typing on fullscreen, and ignores duplicate fullscreen events', () => {
    const sendSpy = vi.fn().mockResolvedValue({ ok: true, type: 'island:requestFocus' });
    const store = createIslandStore({ sendCommand: sendSpy });

    // Ignore setTyping(true) when idle or hidden
    store.getState().setTyping(true);
    expect(store.getState().isTyping).toBe(false);
    expect(sendSpy).not.toHaveBeenCalled();

    store.getState().expand();
    store.getState().setTyping(true);
    expect(store.getState().isTyping).toBe(true);
    expect(sendSpy).toHaveBeenCalledWith('island:requestFocus', {});

    // Entering fullscreen resets isTyping and releases focus
    store.getState().setFullscreen(true);
    expect(store.getState().mode).toBe('hidden');
    expect(store.getState().isTyping).toBe(false);
    expect(store.getState().hasFocus).toBe(false);
    expect(sendSpy).toHaveBeenCalledWith('island:releaseFocus', {});

    // Duplicate fullscreen=true must not collapse a summoned overlay
    store.getState().summonOverFullscreen();
    expect(store.getState().mode).toBe('expanded');
    store.getState().setFullscreen(true);
    expect(store.getState().mode).toBe('expanded');

    // Also guard setTyping(true) while hidden
    store.getState().collapse();
    expect(store.getState().mode).toBe('hidden');
    sendSpy.mockClear();
    store.getState().setTyping(true);
    expect(store.getState().isTyping).toBe(false);
    expect(sendSpy).not.toHaveBeenCalled();

    // hostFocusLost resets stale hasFocus/isTyping, and requestFocus(true) always re-emits focus
    store.getState().setFullscreen(false);
    store.getState().expand();
    store.getState().setTyping(true);
    expect(store.getState().hasFocus).toBe(true);
    store.getState().applyHostMessage({
      type: 'island:command',
      payload: { command: 'hostFocusLost' },
    });
    expect(store.getState().hasFocus).toBe(false);
    expect(store.getState().isTyping).toBe(false);

    sendSpy.mockClear();
    store.getState().requestFocus(true);
    expect(sendSpy).toHaveBeenCalledWith('island:requestFocus', {});
    store.getState().requestFocus(true);
    expect(sendSpy).toHaveBeenCalledTimes(2);
  });

  it('auto-collapses after desktop-top drag cancellation outside WebView bounds', () => {
    const store = createIslandStore();

    store.getState().applyHostMessage({
      type: 'shelf:dragState',
      payload: { isDraggingOverDesktopTop: true },
    });
    expect(store.getState().mode).toBe('expanded');
    expect(store.getState().activeTab).toBe('shelf');

    // Leaving pill while desktop-top drag is still active stays open
    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    // Cancelling desktop-top drag outside WebView triggers 300ms collapse grace
    store.getState().applyHostMessage({
      type: 'shelf:dragState',
      payload: { isDraggingOverDesktopTop: false },
    });
    vi.advanceTimersByTime(299);
    expect(store.getState().mode).toBe('expanded');
    vi.advanceTimersByTime(1);
    expect(store.getState().mode).toBe('idle');
  });

  it('hydrates timersAlarms and audioBrightness from bootstrap without overriding recent user slider edits', () => {
    const store = createIslandStore();

    store.getState().applyHostMessage({
      type: 'app:bootstrap',
      payload: {
        timersAlarms: [
          {
            id: 3,
            kind: 'alarm',
            label: 'Wake Up',
            durationSec: null,
            targetTime: '2026-12-02T07:30:00Z',
            recurrenceJson: 'daily',
            enabled: true,
            createdAt: '2026-12-01T00:00:00Z',
          },
        ],
        audioBrightness: {
          volumePercent: 35,
          isMuted: true,
          brightnessPercent: 50,
          brightnessSupported: false,
        },
      },
    });

    expect(store.getState().timersAlarms).toHaveLength(1);
    expect(store.getState().volumePercent).toBe(35);
    expect(store.getState().isMuted).toBe(true);
    expect(store.getState().brightnessPercent).toBe(50);
    expect(store.getState().brightnessSupported).toBe(false);

    // Recent user volume edit must not be clobbered by stale host audioBrightness probe.
    store.getState().setVolumeState(82, false);
    store.getState().applyHostMessage({
      type: 'system:audioBrightness',
      payload: {
        volumePercent: 20,
        isMuted: true,
        brightnessPercent: 90,
        brightnessSupported: true,
      },
    });
    expect(store.getState().volumePercent).toBe(82);
    expect(store.getState().isMuted).toBe(false);
    expect(store.getState().brightnessPercent).toBe(90);
    expect(store.getState().brightnessSupported).toBe(true);
  });

  it('enforces disabled module tabs by resetting activeTab to live and ignoring shelf drag auto-expand', () => {
    const store = createIslandStore();
    store.getState().expand('shelf');
    expect(store.getState().activeTab).toBe('shelf');

    // Disabling shelf resets activeTab back to 'live'
    store.getState().updateSettings({ moduleShelfClipboardEnabled: false });
    expect(store.getState().activeTab).toBe('live');

    // Drag-over must not expand shelf tab when disabled
    store.getState().collapse();
    store.getState().applyHostMessage({
      type: 'shelf:dragState',
      payload: { isDraggingOverDesktopTop: true },
    });
    expect(store.getState().mode).toBe('idle');
    expect(store.getState().activeTab).toBe('live');
  });

  it('prevents auto-collapse while isModalDialogOpen or agendaScanReview is active', () => {
    vi.useFakeTimers();
    const store = createIslandStore({ leaveCollapseDelayMs: 250 });

    store.getState().expand('agenda');
    store.getState().setModalDialogOpen(true);
    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setAgendaScanReview({
      fileName: 'E26C4827.pdf',
      events: [
        {
          title: 'PHP実習(選択)',
          notes: '対面 E306',
          startAt: '2026-12-07T13:30:00+09:00',
          endAt: '2026-12-07T15:00:00+09:00',
          recurrence: 'weekly',
        },
      ],
      selected: [true],
      warnings: [],
    });
    store.getState().setModalDialogOpen(false);
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setAgendaScanReview(null);
    vi.advanceTimersByTime(300);
    expect(store.getState().mode).toBe('idle');
    vi.useRealTimers();
  });
});

describe('hitRectReporter', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
    document.body.replaceChildren();
  });

  it('emits island:setHitRects only when rounded coordinates change by >= 1px', () => {
    const el = document.createElement('div');
    el.setAttribute('data-island-hit', 'pill');
    el.setAttribute('data-island-radius', '16');
    document.body.appendChild(el);

    let currentRect = { left: 100.2, top: 10.1, width: 126.4, height: 32.3 };
    el.getBoundingClientRect = () =>
      ({
        left: currentRect.left,
        top: currentRect.top,
        width: currentRect.width,
        height: currentRect.height,
        right: currentRect.left + currentRect.width,
        bottom: currentRect.top + currentRect.height,
        x: currentRect.left,
        y: currentRect.top,
        toJSON: () => ({}),
      }) as DOMRect;

    const sendSpy = vi.fn().mockResolvedValue({ ok: true, type: 'island:setHitRects' });
    const reporter = startHitRectReporting(document.body, sendSpy);

    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(1);
    expect(sendSpy).toHaveBeenLastCalledWith('island:setHitRects', {
      rects: [{ x: 100, y: 10, width: 126, height: 32, cornerRadius: 16 }],
    });

    // Subpixel jitter (< 1px change after rounding) should NOT emit
    currentRect = { left: 100.4, top: 10.4, width: 126.1, height: 32.4 };
    reporter.scheduleMeasure();
    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(1);

    // >= 1px change MUST emit
    currentRect = { left: 101.2, top: 10.1, width: 220.0, height: 36.0 };
    reporter.scheduleMeasure();
    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(2);
    expect(sendSpy).toHaveBeenLastCalledWith('island:setHitRects', {
      rects: [{ x: 101, y: 10, width: 220, height: 36, cornerRadius: 16 }],
    });

    // Removing hit elements clears rects so C# host restores full click-through
    el.remove();
    reporter.scheduleMeasure();
    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(3);
    expect(sendSpy).toHaveBeenLastCalledWith('island:setHitRects', { rects: [] });

    reporter.stop();
  });

  it('updates hit rects on window resize and removes the resize listener on stop()', () => {
    const el = document.createElement('div');
    el.setAttribute('data-island-hit', 'pill');
    document.body.appendChild(el);

    let left = 200;
    el.getBoundingClientRect = () =>
      ({
        left,
        top: 10,
        width: 126,
        height: 32,
        right: left + 126,
        bottom: 42,
        x: left,
        y: 10,
        toJSON: () => ({}),
      }) as DOMRect;

    const sendSpy = vi.fn().mockResolvedValue({ ok: true, type: 'island:setHitRects' });
    const reporter = startHitRectReporting(document.body, sendSpy);

    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(1);

    left = 260;
    window.dispatchEvent(new Event('resize'));
    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(2);
    expect(sendSpy).toHaveBeenLastCalledWith('island:setHitRects', {
      rects: [{ x: 260, y: 10, width: 126, height: 32, cornerRadius: 0 }],
    });

    reporter.stop();
    left = 320;
    window.dispatchEvent(new Event('resize'));
    vi.runOnlyPendingTimers();
    expect(sendSpy).toHaveBeenCalledTimes(2);
  });

  it('emits flatTop and notchEarDip for notch hit elements', () => {
    const el = document.createElement('div');
    el.setAttribute('data-island-hit', 'primary');
    el.setAttribute('data-island-style', 'notch');
    el.setAttribute('data-island-radius', '15');
    el.setAttribute('data-island-ear', '12');
    document.body.appendChild(el);

    el.getBoundingClientRect = () =>
      ({
        left: 170,
        top: 0,
        width: 200,
        height: 34,
        right: 370,
        bottom: 34,
        x: 170,
        y: 0,
        toJSON: () => ({}),
      }) as DOMRect;

    const sendSpy = vi.fn().mockResolvedValue({ ok: true, type: 'island:setHitRects' });
    const reporter = startHitRectReporting(document.body, sendSpy);
    vi.runOnlyPendingTimers();

    expect(sendSpy).toHaveBeenCalledWith('island:setHitRects', {
      rects: [
        {
          x: 170,
          y: 0,
          width: 200,
          height: 34,
          cornerRadius: 15,
          flatTop: true,
          notchEarDip: 12,
        },
      ],
    });
    reporter.stop();
  });
});

describe('installSmoothWheelScroll', () => {
  it('interpolates wheel deltas on .settings-scroll while bypassing textarea and reduced motion', () => {
    const container = document.createElement('div');
    container.className = 'settings-scroll';
    Object.defineProperty(container, 'scrollHeight', { value: 1200, configurable: true });
    Object.defineProperty(container, 'clientHeight', { value: 400, configurable: true });
    let top = 0;
    Object.defineProperty(container, 'scrollTop', {
      get: () => top,
      set: (val: number) => {
        top = val;
      },
      configurable: true,
    });

    const child = document.createElement('div');
    const textarea = document.createElement('textarea');
    container.appendChild(child);
    container.appendChild(textarea);
    document.body.appendChild(container);

    let rafCb: FrameRequestCallback | null = null;
    vi.stubGlobal('requestAnimationFrame', (cb: FrameRequestCallback) => {
      rafCb = cb;
      return 1;
    });
    vi.stubGlobal('cancelAnimationFrame', vi.fn());

    const origMatchMedia = window.matchMedia;
    window.matchMedia = vi.fn().mockReturnValue({ matches: false }) as unknown as typeof window.matchMedia;

    const cleanupScroll = installSmoothWheelScroll({ selector: '.settings-scroll', target: container });

    // Textarea wheel is NOT prevented
    const textareaWheel = new WheelEvent('wheel', { deltaY: 120, cancelable: true, bubbles: true });
    textarea.dispatchEvent(textareaWheel);
    expect(textareaWheel.defaultPrevented).toBe(false);

    // Container wheel IS intercepted & animated smoothly
    const normalWheel = new WheelEvent('wheel', { deltaY: 100, cancelable: true, bubbles: true });
    child.dispatchEvent(normalWheel);
    expect(normalWheel.defaultPrevented).toBe(true);
    expect(rafCb).not.toBeNull();
    rafCb!(performance.now() + 16);
    expect(top).toBeGreaterThan(0);

    // Reduced-motion mode disables interception
    const prevTop = top;
    window.matchMedia = vi.fn().mockReturnValue({ matches: true }) as unknown as typeof window.matchMedia;
    const reducedWheel = new WheelEvent('wheel', { deltaY: 100, cancelable: true, bubbles: true });
    child.dispatchEvent(reducedWheel);
    expect(reducedWheel.defaultPrevented).toBe(false);
    expect(top).toBe(prevTop);

    cleanupScroll();
    window.matchMedia = origMatchMedia;
    vi.unstubAllGlobals();
    container.remove();
  });
});

describe('safeMarkdown & strict CSP', () => {
  it('blocks raw HTML and javascript: links in safeMarkdown', () => {
    const blocks = parseSafeMarkdown(
      '<img src=x onerror=alert(1)> [bad](javascript:alert(1)) [ok](https://example.com)',
    );
    const serialized = JSON.stringify(blocks);
    expect(serialized).not.toContain('javascript:');
    expect(serialized).toContain('https://example.com');
  });

  it('rejects file:, data:, ms-settings:, and whitespace-obfuscated schemes while keeping markdown formatting', () => {
    const blocks = parseSafeMarkdown(
      [
        '# Heading **Bold**',
        '',
        '- [win](ms-settings:privacy) and [local](file:///C:/Windows/win.ini)',
        '- [obf](jav\tascript:alert(1)) and [valid](http://localhost:5173/docs)',
        '',
        '```ts',
        'const safe = "<script>alert(1)</script>";',
        '```',
      ].join('\n'),
    );
    const serialized = JSON.stringify(blocks);
    expect(serialized).not.toContain('ms-settings:');
    expect(serialized).not.toContain('file:');
    expect(serialized).not.toContain('javascript');
    expect(serialized).toContain('http://localhost:5173/docs');
    expect(blocks.some((b) => b.type === 'heading')).toBe(true);
    expect(blocks.some((b) => b.type === 'list')).toBe(true);
    expect(blocks.some((b) => b.type === 'code')).toBe(true);
  });

  it('enforces the exact strict connect-src none CSP meta tag in island.html, settings.html, and studio.html', () => {
    const expectedCsp =
      "default-src 'self'; script-src 'self'; connect-src 'none'; object-src 'none'; base-uri 'none'; frame-src 'none'; form-action 'none'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline';";
    const currentDir = dirname(fileURLToPath(import.meta.url));
    const uiRoot = resolve(currentDir, '../..');
    const islandHtml = readFileSync(resolve(uiRoot, 'island.html'), 'utf8');
    const settingsHtml = readFileSync(resolve(uiRoot, 'settings.html'), 'utf8');
    const studioHtml = readFileSync(resolve(uiRoot, 'studio.html'), 'utf8');

    expect(islandHtml).toContain(expectedCsp);
    expect(settingsHtml).toContain(expectedCsp);
    expect(studioHtml).toContain(expectedCsp);
  });
});

describe('hidden calculator store behavior', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('toggles via island:command toggleCalculator and prevents auto-collapse on mouse leave while open', () => {
    const sendMock = vi.fn(async () => ({ ok: true }));
    const store = createIslandStore({
      sendCommand: sendMock as never,
      leaveCollapseDelayMs: 300,
    });

    store.getState().applyHostMessage({
      type: 'island:command',
      payload: { command: 'toggleCalculator' },
    });

    expect(store.getState().mode).toBe('expanded');
    expect(store.getState().isCalculatorOpen).toBe(true);

    // Leaving pill while calculator is open must NOT collapse
    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');
    expect(store.getState().isCalculatorOpen).toBe(true);

    // Toggle off restores tab view and allows normal collapse timing
    store.getState().applyHostMessage({
      type: 'island:command',
      payload: { command: 'toggleCalculator' },
    });
    expect(store.getState().isCalculatorOpen).toBe(false);
    vi.advanceTimersByTime(400);
    expect(store.getState().mode).toBe('idle');
  });

  it('maintains mutual exclusion between AiQuickOverlay and CalculatorPanel and holds expanded state', () => {
    const sendMock = vi.fn(async () => ({ ok: true }));
    const store = createIslandStore({
      sendCommand: sendMock as never,
      leaveCollapseDelayMs: 300,
    });

    store.getState().openCalculator();
    expect(store.getState().isCalculatorOpen).toBe(true);
    expect(store.getState().isAiOverlayOpen).toBe(false);

    store.getState().applyHostMessage({
      type: 'island:command',
      payload: { command: 'openAiOverlay', mode: 'translate', text: 'おはようございます' },
    });

    expect(store.getState().isAiOverlayOpen).toBe(true);
    expect(store.getState().isCalculatorOpen).toBe(false);
    expect(store.getState().aiOverlayMode).toBe('translate');
    expect(store.getState().aiOverlayPrefillText).toBe('おはようございます');

    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');

    store.getState().closeAiOverlay();
    vi.advanceTimersByTime(350);
    expect(store.getState().mode).toBe('idle');
  });
});
