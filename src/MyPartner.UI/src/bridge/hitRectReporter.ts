import { hostBridge } from './hostBridge';
import type { BridgeCommandType, HitRectDip } from './types';

const MAX_HIT_RECTS = 256;

export type HitRectSendFn = (
  type: Extract<BridgeCommandType, 'island:setHitRects'>,
  payload: { rects: HitRectDip[] },
) => Promise<unknown>;

export interface HitRectReporter {
  scheduleMeasure: () => void;
  measureNow: () => void;
  stop: () => void;
}

function readCornerRadius(el: Element): number {
  const attr = el.getAttribute('data-island-radius');
  if (attr !== null) {
    const parsed = Number.parseFloat(attr);
    if (Number.isFinite(parsed) && parsed >= 0) {
      return Math.round(parsed);
    }
  }

  if (typeof window !== 'undefined' && typeof window.getComputedStyle === 'function') {
    const style = window.getComputedStyle(el);
    const radius = Number.parseFloat(style.borderTopLeftRadius || '0');
    if (Number.isFinite(radius) && radius >= 0) {
      return Math.round(radius);
    }
  }

  return 0;
}

/**
 * Returns true if the rounded hit rectangles changed in count or by >= 1 DIP on any coordinate.
 */
export function haveHitRectsChanged(prev: readonly HitRectDip[], next: readonly HitRectDip[]): boolean {
  if (prev.length !== next.length) {
    return true;
  }

  for (let i = 0; i < next.length; i += 1) {
    const a = prev[i]!;
    const b = next[i]!;
    if (
      Math.abs(a.x - b.x) >= 1 ||
      Math.abs(a.y - b.y) >= 1 ||
      Math.abs(a.width - b.width) >= 1 ||
      Math.abs(a.height - b.height) >= 1 ||
      Math.abs((a.cornerRadius ?? 0) - (b.cornerRadius ?? 0)) >= 1 ||
      Boolean(a.flatTop) !== Boolean(b.flatTop) ||
      Math.abs((a.notchEarDip ?? 0) - (b.notchEarDip ?? 0)) >= 1 ||
      Boolean(a.isIdle) !== Boolean(b.isIdle) ||
      Boolean(a.isExpanded) !== Boolean(b.isExpanded)
    ) {
      return true;
    }
  }

  return false;
}

function readNotchEarDip(el: Element): number {
  const attr = el.getAttribute('data-island-ear');
  if (attr !== null) {
    const parsed = Number.parseFloat(attr);
    if (Number.isFinite(parsed) && parsed > 0) {
      return Math.round(parsed);
    }
  }
  return 0;
}

function collectHitRects(root: ParentNode): HitRectDip[] {
  const elements = root.querySelectorAll('[data-island-hit]');
  const rects: HitRectDip[] = [];

  for (const el of elements) {
    if (rects.length >= MAX_HIT_RECTS) {
      break;
    }

    const domRect = el.getBoundingClientRect();
    const width = Math.round(domRect.width);
    const height = Math.round(domRect.height);
    if (width <= 0 || height <= 0) {
      continue;
    }

    const flatTop = el.getAttribute('data-island-style') === 'notch';
    const notchEarDip = flatTop ? readNotchEarDip(el) : 0;
    const modeAttr = el.getAttribute('data-island-mode');

    rects.push({
      x: Math.round(domRect.left),
      y: Math.round(domRect.top),
      width,
      height,
      cornerRadius: readCornerRadius(el),
      ...(flatTop ? { flatTop: true, notchEarDip } : {}),
      ...(modeAttr !== null ? { isIdle: modeAttr === 'idle', isExpanded: modeAttr === 'expanded' } : {}),
    });
  }

  return rects;
}

/**
 * Observes `[data-island-hit]` DOM regions via ResizeObserver + MutationObserver + requestAnimationFrame
 * and emits `island:setHitRects` only when rounded rect geometry changes by >= 1px.
 */
export function startHitRectReporting(
  root: ParentNode = document,
  sendCommand: HitRectSendFn = (type, payload) => hostBridge.send(type, payload),
): HitRectReporter {
  let stopped = false;
  let rafId: number | null = null;
  let fallbackTimer: ReturnType<typeof setTimeout> | null = null;
  let settleTimer: ReturnType<typeof setTimeout> | null = null;
  let lastEmitted: HitRectDip[] = [];
  const observedElements = new Set<Element>();

  const cancelScheduled = () => {
    if (rafId !== null && typeof cancelAnimationFrame === 'function') {
      cancelAnimationFrame(rafId);
      rafId = null;
    }
    if (fallbackTimer !== null) {
      clearTimeout(fallbackTimer);
      fallbackTimer = null;
    }
    if (settleTimer !== null) {
      clearTimeout(settleTimer);
      settleTimer = null;
    }
  };

  const syncObservedElements = () => {
    if (!resizeObserver) {
      return;
    }
    const current = new Set(root.querySelectorAll('[data-island-hit]'));
    for (const el of observedElements) {
      if (!current.has(el)) {
        resizeObserver.unobserve(el);
        observedElements.delete(el);
      }
    }
    for (const el of current) {
      if (!observedElements.has(el)) {
        resizeObserver.observe(el);
        observedElements.add(el);
      }
    }
  };

  const measureNow = () => {
    if (stopped) {
      return;
    }
    syncObservedElements();
    const next = collectHitRects(root);
    if (!haveHitRectsChanged(lastEmitted, next)) {
      return;
    }
    lastEmitted = next;
    if (settleTimer !== null) {
      clearTimeout(settleTimer);
    }
    settleTimer = setTimeout(() => {
      settleTimer = null;
      measureNow();
    }, 340);
    void sendCommand('island:setHitRects', { rects: next }).catch(() => {
      // Host might be shutting down; ignore transient bridge errors on layout ticks.
    });
  };

  const scheduleMeasure = () => {
    if (stopped || rafId !== null || fallbackTimer !== null) {
      return;
    }
    if (typeof requestAnimationFrame === 'function') {
      rafId = requestAnimationFrame(() => {
        rafId = null;
        measureNow();
      });
    } else {
      fallbackTimer = setTimeout(() => {
        fallbackTimer = null;
        measureNow();
      }, 16);
    }
  };

  const resizeObserver =
    typeof ResizeObserver === 'function'
      ? new ResizeObserver(() => {
          scheduleMeasure();
        })
      : null;

  const mutationObserver =
    typeof MutationObserver === 'function'
      ? new MutationObserver(() => {
          scheduleMeasure();
        })
      : null;

  const observeTarget = root instanceof Document ? root.body ?? root.documentElement : root;
  if (mutationObserver && observeTarget) {
    mutationObserver.observe(observeTarget, {
      childList: true,
      subtree: true,
      attributes: true,
      attributeFilter: [
        'data-island-hit',
        'data-island-radius',
        'data-island-style',
        'data-island-ear',
        'data-island-mode',
        'class',
        'style',
      ],
    });
  }

  if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
    window.addEventListener('resize', scheduleMeasure);
  }

  scheduleMeasure();

  const stop = () => {
    if (stopped) {
      return;
    }
    stopped = true;
    cancelScheduled();
    if (typeof window !== 'undefined' && typeof window.removeEventListener === 'function') {
      window.removeEventListener('resize', scheduleMeasure);
    }
    resizeObserver?.disconnect();
    mutationObserver?.disconnect();
    observedElements.clear();
  };

  return { scheduleMeasure, measureNow, stop };
}
