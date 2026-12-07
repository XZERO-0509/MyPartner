import {
  ALLOWED_BRIDGE_COMMAND_SET,
  type BridgeCommandPayloadMap,
  type BridgeCommandResponseMap,
  type BridgeCommandType,
  type BridgeEnvelope,
  type BridgeResponse,
  type HostPushMessage,
} from './types';

export interface WebView2HostChannel {
  postMessage: (message: unknown) => void;
  addEventListener: (type: 'message', listener: (event: { data: unknown }) => void) => void;
  removeEventListener: (type: 'message', listener: (event: { data: unknown }) => void) => void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2HostChannel;
    };
  }
}

export type HostPushHandler = (message: HostPushMessage) => void;

export interface HostBridgeOptions {
  /** Override WebView2 channel (useful in unit tests); pass `null` to force standalone mode. */
  webview?: WebView2HostChannel | null;
  /** Request timeout in milliseconds when waiting on correlated host responses (default 15_000). */
  timeoutMs?: number;
}

export interface HostBridge {
  send: <K extends BridgeCommandType>(
    type: K,
    payload: BridgeCommandPayloadMap[K],
  ) => Promise<BridgeResponse<BridgeCommandResponseMap[K]>>;
  subscribe: (handler: HostPushHandler) => () => void;
  dispose: () => void;
}

interface PendingRequest {
  type: string;
  resolve: (value: BridgeResponse<unknown>) => void;
  reject: (reason?: unknown) => void;
  timer: ReturnType<typeof setTimeout>;
}

const DEFAULT_TIMEOUT_MS = 15_000;
const INTERACTIVE_PICKER_TIMEOUT_MS = 300_000;
const INTERACTIVE_PICKER_COMMANDS: ReadonlySet<BridgeCommandType> = new Set([
  'calendar:scanDocument',
  'calendar:importIcs',
  'shelf:pickFiles',
  'app:exportBackup',
  'app:importBackup',
  'notebook:pickFiles',
  'notebook:pickCover',
]);

function resolveDefaultWebView(): WebView2HostChannel | null {
  if (typeof window === 'undefined') {
    return null;
  }
  return window.chrome?.webview ?? null;
}

function createMessageId(counter: number): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `msg-${Date.now()}-${counter}`;
}

function parseInboundMessage(rawData: unknown): Record<string, unknown> | null {
  let parsed: unknown = rawData;
  if (typeof rawData === 'string') {
    try {
      parsed = JSON.parse(rawData);
    } catch {
      return null;
    }
  }

  if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return null;
  }

  return parsed as Record<string, unknown>;
}

/**
 * Creates a hardened WebView2 JSON bridge client with strict command allowlisting,
 * request/response ID correlation, and safe push-event subscription.
 */
export function createHostBridge(options: HostBridgeOptions = {}): HostBridge {
  const webview = options.webview === undefined ? resolveDefaultWebView() : options.webview;
  const hasExplicitTimeout = options.timeoutMs !== undefined;
  const baseTimeoutMs = options.timeoutMs ?? DEFAULT_TIMEOUT_MS;
  const subscribers = new Set<HostPushHandler>();
  const pending = new Map<string, PendingRequest>();
  let sequence = 0;
  let disposed = false;

  const onMessage = (event: { data: unknown }) => {
    const obj = parseInboundMessage(event.data);
    if (!obj) {
      return;
    }

    const id = typeof obj.id === 'string' ? obj.id : undefined;
    const isResponse = typeof obj.ok === 'boolean';

    if (isResponse) {
      if (id && pending.has(id)) {
        const entry = pending.get(id)!;
        pending.delete(id);
        clearTimeout(entry.timer);
        entry.resolve(obj as unknown as BridgeResponse<unknown>);
      }
      return;
    }

    if (
      typeof obj.type === 'string' &&
      obj.payload !== null &&
      typeof obj.payload === 'object' &&
      !Array.isArray(obj.payload)
    ) {
      const push = obj as unknown as HostPushMessage;
      for (const handler of subscribers) {
        try {
          handler(push);
        } catch {
          // Isolate subscriber errors so one consumer cannot break bridge delivery.
        }
      }
    }
  };

  webview?.addEventListener('message', onMessage);

  const send = <K extends BridgeCommandType>(
    type: K,
    payload: BridgeCommandPayloadMap[K],
  ): Promise<BridgeResponse<BridgeCommandResponseMap[K]>> => {
    if (disposed) {
      return Promise.reject(new Error('HostBridge has been disposed.'));
    }

    if (!ALLOWED_BRIDGE_COMMAND_SET.has(type)) {
      return Promise.reject(new Error(`Command '${type}' is not in the bridge allowlist.`));
    }

    sequence += 1;
    const id = createMessageId(sequence);

    // In headless/test environments without WebView2 attached, resolve cleanly as a no-op ack.
    if (!webview) {
      return Promise.resolve({
        id,
        type,
        ok: true,
        data: undefined as BridgeCommandResponseMap[K],
      });
    }

    const envelope: BridgeEnvelope<BridgeCommandPayloadMap[K]> = {
      id,
      type,
      payload,
    };

    const commandTimeoutMs =
      !hasExplicitTimeout && INTERACTIVE_PICKER_COMMANDS.has(type)
        ? INTERACTIVE_PICKER_TIMEOUT_MS
        : baseTimeoutMs;

    return new Promise<BridgeResponse<BridgeCommandResponseMap[K]>>((resolve, reject) => {
      const timer = setTimeout(() => {
        if (pending.has(id)) {
          pending.delete(id);
          reject(new Error(`Bridge command '${type}' timed out after ${commandTimeoutMs}ms.`));
        }
      }, commandTimeoutMs);

      pending.set(id, {
        type,
        resolve: resolve as (value: BridgeResponse<unknown>) => void,
        reject,
        timer,
      });

      try {
        webview.postMessage(envelope);
      } catch (err) {
        pending.delete(id);
        clearTimeout(timer);
        reject(err);
      }
    });
  };

  const subscribe = (handler: HostPushHandler): (() => void) => {
    subscribers.add(handler);
    return () => {
      subscribers.delete(handler);
    };
  };

  const dispose = () => {
    if (disposed) {
      return;
    }
    disposed = true;
    webview?.removeEventListener('message', onMessage);
    for (const [id, req] of pending) {
      clearTimeout(req.timer);
      req.reject(new Error(`HostBridge disposed while '${req.type}' (${id}) was pending.`));
    }
    pending.clear();
    subscribers.clear();
  };

  return { send, subscribe, dispose };
}

export const hostBridge: HostBridge = createHostBridge();
