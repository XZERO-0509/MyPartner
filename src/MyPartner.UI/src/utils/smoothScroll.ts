import { useEffect } from 'react';

export interface SmoothWheelOptions {
  selector?: string;
  target?: Document | HTMLElement;
}

interface ScrollTrackState {
  currentTop: number;
  targetTop: number;
  rafId: number | null;
  lastFrameTime: number;
}

function prefersReducedMotion(): boolean {
  if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') {
    return false;
  }
  try {
    return window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  } catch {
    return false;
  }
}

function normalizeWheelDeltaY(e: WheelEvent): number {
  if (e.deltaMode === 1) {
    return e.deltaY * 36;
  }
  if (e.deltaMode === 2) {
    const page = typeof window !== 'undefined' && window.innerHeight > 0 ? window.innerHeight : 720;
    return e.deltaY * page * 0.85;
  }
  return e.deltaY;
}

function shouldBypassTarget(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) {
    return false;
  }
  return Boolean(target.closest('textarea, select, [data-native-scroll="true"]'));
}

function canScrollInDirection(el: HTMLElement, deltaY: number, baseTop: number): boolean {
  const maxScroll = Math.max(0, el.scrollHeight - el.clientHeight);
  if (maxScroll <= 0.5) {
    return false;
  }
  if (deltaY > 0) {
    return baseTop < maxScroll - 0.5;
  }
  if (deltaY < 0) {
    return baseTop > 0.5;
  }
  return false;
}

function findScrollContainer(
  target: EventTarget | null,
  selector: string,
): HTMLElement | null {
  let cursor = target instanceof Element ? target : null;
  while (cursor) {
    if (cursor instanceof HTMLElement) {
      if (cursor.matches(selector)) {
        if (cursor.scrollHeight > cursor.clientHeight + 1) {
          return cursor;
        }
        return null;
      }

      if (typeof window !== 'undefined' && typeof window.getComputedStyle === 'function') {
        const overflowY = window.getComputedStyle(cursor).overflowY;
        if (
          (overflowY === 'auto' || overflowY === 'scroll') &&
          cursor.scrollHeight > cursor.clientHeight + 1
        ) {
          return null;
        }
      }
    }
    cursor = cursor.parentElement;
  }
  return null;
}

/**
 * Attaches a GPU-friendly 60-120fps smooth momentum wheel scroller to elements matching
 * `selector` while keeping native trackpad micro-deltas, textareas, and reduced-motion intact.
 */
export function installSmoothWheelScroll(options: SmoothWheelOptions = {}): () => void {
  const selector = options.selector ?? '.settings-scroll, .studio-scroll';
  const root: Document | HTMLElement | undefined =
    options.target ?? (typeof document !== 'undefined' ? document : undefined);

  if (!root) {
    return () => {};
  }

  const states = new WeakMap<HTMLElement, ScrollTrackState>();
  const activeElements = new Set<HTMLElement>();
  let lastRawWheelAt = 0;

  const stopAnimation = (el: HTMLElement) => {
    const state = states.get(el);
    if (!state) {
      return;
    }
    if (state.rafId !== null && typeof cancelAnimationFrame === 'function') {
      cancelAnimationFrame(state.rafId);
    }
    state.rafId = null;
    activeElements.delete(el);
  };

  const handleWheel = (event: Event) => {
    const e = event as WheelEvent;
    if (
      e.defaultPrevented ||
      e.ctrlKey ||
      e.metaKey ||
      prefersReducedMotion() ||
      Math.abs(e.deltaX) > Math.abs(e.deltaY) ||
      shouldBypassTarget(e.target)
    ) {
      return;
    }

    const now = typeof performance !== 'undefined' ? performance.now() : Date.now();
    const isLikelyTrackpad =
      e.deltaMode === 0 && Math.abs(e.deltaY) > 0 && Math.abs(e.deltaY) < 28 && now - lastRawWheelAt < 28;
    lastRawWheelAt = now;
    if (isLikelyTrackpad) {
      return;
    }

    const deltaY = normalizeWheelDeltaY(e);
    if (!Number.isFinite(deltaY) || Math.abs(deltaY) < 0.5) {
      return;
    }

    const container = findScrollContainer(e.target, selector);
    if (!container) {
      return;
    }

    const existing = states.get(container);
    const maxScroll = Math.max(0, container.scrollHeight - container.clientHeight);
    const baseTop = existing && existing.rafId !== null ? existing.targetTop : container.scrollTop;

    if (!canScrollInDirection(container, deltaY, baseTop)) {
      return;
    }

    e.preventDefault();

    const state: ScrollTrackState = existing ?? {
      currentTop: container.scrollTop,
      targetTop: container.scrollTop,
      rafId: null,
      lastFrameTime: now,
    };
    if (state.rafId === null) {
      state.currentTop = container.scrollTop;
      state.targetTop = container.scrollTop;
      state.lastFrameTime = now;
    }

    state.targetTop = Math.max(0, Math.min(maxScroll, state.targetTop + deltaY * 1.06));
    states.set(container, state);

    if (typeof requestAnimationFrame !== 'function') {
      container.scrollTop = state.targetTop;
      return;
    }

    if (state.rafId !== null) {
      return;
    }

    activeElements.add(container);

    const tick = (frameTime: number) => {
      const s = states.get(container);
      if (!s) {
        activeElements.delete(container);
        return;
      }

      const dtSec = Math.max(0.004, Math.min(0.05, (frameTime - s.lastFrameTime) / 1000));
      s.lastFrameTime = frameTime;

      const latestMax = Math.max(0, container.scrollHeight - container.clientHeight);
      s.targetTop = Math.max(0, Math.min(latestMax, s.targetTop));

      const diff = s.targetTop - s.currentTop;
      if (Math.abs(diff) <= 0.6) {
        container.scrollTop = s.targetTop;
        s.currentTop = s.targetTop;
        s.rafId = null;
        activeElements.delete(container);
        return;
      }

      const lerpFactor = 1 - Math.exp(-15 * dtSec);
      s.currentTop += diff * lerpFactor;
      container.scrollTop = s.currentTop;
      s.rafId = requestAnimationFrame(tick);
    };

    state.lastFrameTime = now;
    state.rafId = requestAnimationFrame(tick);
  };

  const handleManualInterrupt = (event: Event) => {
    const container = findScrollContainer(event.target, selector);
    if (container) {
      stopAnimation(container);
    }
  };

  root.addEventListener('wheel', handleWheel, { passive: false });
  root.addEventListener('pointerdown', handleManualInterrupt, { passive: true });
  root.addEventListener('keydown', handleManualInterrupt, { passive: true });

  return () => {
    root.removeEventListener('wheel', handleWheel);
    root.removeEventListener('pointerdown', handleManualInterrupt);
    root.removeEventListener('keydown', handleManualInterrupt);
    for (const el of activeElements) {
      stopAnimation(el);
    }
    activeElements.clear();
  };
}

/**
 * Installs smooth momentum wheel scrolling for the lifetime of the mounted window/view.
 */
export function useSmoothWheelScroll(selector = '.settings-scroll, .studio-scroll'): void {
  useEffect(() => {
    return installSmoothWheelScroll({ selector });
  }, [selector]);
}
