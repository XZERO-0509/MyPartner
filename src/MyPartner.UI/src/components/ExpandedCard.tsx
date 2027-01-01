import { useEffect, useMemo } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import {
  Calculator,
  ChevronUp,
  EyeOff,
  Languages,
  Pin,
  PinOff,
  Search,
  Settings,
  Shield,
} from 'lucide-react';
import { hostBridge } from '../bridge/hostBridge';
import type { IslandTabId } from '../bridge/types';
import { useI18n, type TranslationKey } from '../i18n/translations';
import {
  isIslandTabEnabled,
  islandStore,
  resolveEnabledIslandTab,
  useIslandStore,
} from '../state/islandStore';

const NON_TEXT_INPUT_TYPES = new Set([
  'range',
  'checkbox',
  'radio',
  'button',
  'submit',
  'reset',
  'color',
  'file',
]);

function isEditableTextElement(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) {
    return false;
  }
  if (target instanceof HTMLTextAreaElement) {
    return !target.disabled && !target.readOnly;
  }
  if (target instanceof HTMLInputElement) {
    return !target.disabled && !target.readOnly && !NON_TEXT_INPUT_TYPES.has(target.type);
  }
  return target.isContentEditable;
}
import { AiQuickOverlay } from './AiQuickOverlay';
import { CalculatorPanel } from './CalculatorPanel';
import { CommandPalettePanel } from './CommandPalettePanel';
import { PrivacyDots } from './shared/IslandPrimitives';
import { AgendaTab } from './tabs/AgendaTab';
import { FocusTab } from './tabs/FocusTab';
import { LiveTab } from './tabs/LiveTab';
import { NotesTab } from './tabs/NotesTab';
import { ShelfTab } from './tabs/ShelfTab';
import { SystemTab } from './tabs/SystemTab';

const TABS: ReadonlyArray<{ id: IslandTabId; labelKey: TranslationKey }> = [
  { id: 'live', labelKey: 'tab.live' },
  { id: 'focus', labelKey: 'tab.focus' },
  { id: 'agenda', labelKey: 'tab.agenda' },
  { id: 'notes', labelKey: 'tab.notes' },
  { id: 'shelf', labelKey: 'tab.shelf' },
  { id: 'system', labelKey: 'tab.system' },
];

export function ExpandedCard() {
  const tr = useI18n();
  const activeTab = useIslandStore((s) => s.activeTab);
  const setActiveTab = useIslandStore((s) => s.setActiveTab);
  const settings = useIslandStore((s) => s.settings);
  const isPinned = useIslandStore((s) => s.isPinned);
  const setPinned = useIslandStore((s) => s.setPinned);
  const privacyMode = useIslandStore((s) => s.privacyMode);
  const setPrivacyMode = useIslandStore((s) => s.setPrivacyMode);
  const privacy = useIslandStore((s) => s.privacy);
  const collapse = useIslandStore((s) => s.collapse);
  const isCalculatorOpen = useIslandStore((s) => s.isCalculatorOpen);
  const openCalculator = useIslandStore((s) => s.openCalculator);
  const closeCalculator = useIslandStore((s) => s.closeCalculator);
  const isCommandPaletteOpen = useIslandStore((s) => s.isCommandPaletteOpen);
  const openCommandPalette = useIslandStore((s) => s.openCommandPalette);
  const closeCommandPalette = useIslandStore((s) => s.closeCommandPalette);
  const isAiOverlayOpen = useIslandStore((s) => s.isAiOverlayOpen);
  const openAiOverlay = useIslandStore((s) => s.openAiOverlay);
  const closeAiOverlay = useIslandStore((s) => s.closeAiOverlay);

  const visibleTabs = useMemo(
    () => TABS.filter((tab) => isIslandTabEnabled(tab.id, settings)),
    [settings],
  );
  const effectiveTab: IslandTabId = resolveEnabledIslandTab(activeTab, settings);

  useEffect(() => {
    if (activeTab !== effectiveTab) {
      setActiveTab(effectiveTab);
    }
  }, [activeTab, effectiveTab, setActiveTab]);

  useEffect(() => {
    const handleShortcut = (e: globalThis.KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        islandStore.getState().toggleCommandPalette();
      }
    };
    window.addEventListener('keydown', handleShortcut);
    return () => window.removeEventListener('keydown', handleShortcut);
  }, []);

  const handleTogglePrivacyMode = () => {
    const next = !privacyMode;
    setPrivacyMode(next);
    void hostBridge
      .send('data:crud', {
        entity: 'settings',
        action: 'set',
        key: 'privacyMode',
        value: next,
      })
      .catch(() => {});
  };

  const renderTabPanel = () => {
    switch (effectiveTab) {
      case 'live':
        return <LiveTab />;
      case 'focus':
        return <FocusTab />;
      case 'agenda':
        return <AgendaTab />;
      case 'notes':
        return <NotesTab />;
      case 'shelf':
        return <ShelfTab />;
      case 'system':
        return <SystemTab />;
    }
  };

  const handleEditableFocusCapture = (target: EventTarget | null) => {
    if (isEditableTextElement(target)) {
      islandStore.getState().setTyping(true);
    }
  };

  return (
    <div
      onFocusCapture={(e) => handleEditableFocusCapture(e.target)}
      className="relative w-[476px] p-3 text-white select-none"
    >
      {/* Top Pill-Tab Bar + Utilities */}
      <div className="flex items-center justify-between gap-1.5 pb-2.5 border-b border-white/[0.11] shadow-[0_1px_0_rgba(255,255,255,0.04)]">
        <div
          role="tablist"
          aria-label="Dynamic Island sections"
          className="flex items-center gap-0.5 rounded-full bg-white/[0.06] p-0.5 border border-white/10"
        >
          {visibleTabs.map((tab) => {
            const selected = effectiveTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={selected}
                onClick={() => setActiveTab(tab.id)}
                className={`cursor-pointer relative whitespace-nowrap rounded-full px-2 py-1 text-[10.5px] font-medium transition-colors ${
                  selected
                    ? 'text-black'
                    : 'text-white/70 hover:text-white'
                }`}
              >
                {selected && (
                  <motion.span
                    layoutId="island-tab-pill"
                    transition={{ type: 'spring', stiffness: 460, damping: 34, mass: 0.7 }}
                    aria-hidden="true"
                    className="absolute inset-0 rounded-full bg-white shadow-sm"
                  />
                )}
                <span className="relative z-10">{tr(tab.labelKey)}</span>
              </button>
            );
          })}
        </div>

        <div className="flex items-center gap-0.5 shrink-0">
          <PrivacyDots privacy={privacy} size="sm" />
          <button
            type="button"
            data-testid="command-palette-trigger"
            aria-label={tr('palette.title')}
            title={`${tr('palette.title')} (Ctrl+K)`}
            onClick={() => (isCommandPaletteOpen ? closeCommandPalette() : openCommandPalette())}
            className={`cursor-pointer p-1 rounded-full transition-all active:scale-95 ${
              isCommandPaletteOpen
                ? 'bg-sky-500/25 text-[#64D2FF]'
                : 'text-white/55 hover:text-white hover:bg-white/10'
            }`}
          >
            <Search className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            aria-label={privacyMode ? 'Disable privacy mode' : 'Enable privacy mode'}
            title={`${tr('summary.privacyMode')}: ${privacyMode ? tr('summary.on') : tr('summary.off')}`}
            onClick={handleTogglePrivacyMode}
            className={`cursor-pointer p-1 rounded-full transition-all active:scale-95 ${
              privacyMode
                ? 'bg-amber-500/20 text-amber-300'
                : 'text-white/55 hover:text-white hover:bg-white/10'
            }`}
          >
            {privacyMode ? <EyeOff className="h-3.5 w-3.5" /> : <Shield className="h-3.5 w-3.5" />}
          </button>
          <button
            type="button"
            aria-label={isPinned ? 'Unpin island' : 'Pin island open'}
            title={isPinned ? tr('island.unpin') : tr('island.pinOpen')}
            onClick={() => setPinned(!isPinned)}
            className={`cursor-pointer p-1 rounded-full transition-all active:scale-95 ${
              isPinned
                ? 'bg-[#0A84FF]/25 text-[#64D2FF]'
                : 'text-white/55 hover:text-white hover:bg-white/10'
            }`}
          >
            {isPinned ? <Pin className="h-3.5 w-3.5" /> : <PinOff className="h-3.5 w-3.5" />}
          </button>
          <button
            type="button"
            aria-label="Open Settings"
            title={tr('island.settings')}
            onClick={() => void hostBridge.send('app:openSettingsWindow', {}).catch(() => {})}
            className="cursor-pointer p-1 rounded-full text-white/65 hover:text-white hover:bg-white/10 transition-all active:scale-95"
          >
            <Settings className="h-3.5 w-3.5" />
          </button>
          <button
            type="button"
            aria-label="Collapse island"
            title={tr('island.collapse')}
            onClick={() => collapse()}
            className="cursor-pointer p-1 rounded-full text-white/55 hover:text-white hover:bg-white/10 transition-all active:scale-95"
          >
            <ChevronUp className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* Tab Content or Quick Overlays (AI / Calculator / Command Palette) */}
      <div
        className={`pt-2.5 max-h-[355px] overflow-y-auto island-scroll pr-0.5 ${
          !isCalculatorOpen &&
          !isAiOverlayOpen &&
          !isCommandPaletteOpen &&
          (settings.moduleAiEnabled || settings.moduleCalculatorEnabled)
            ? 'pb-7'
            : ''
        }`}
      >
        {isCommandPaletteOpen ? (
          <motion.div
            key="command-palette"
            initial={{ opacity: 0, y: 4 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: 0.12, ease: 'easeOut' }}
          >
            <CommandPalettePanel onClose={closeCommandPalette} />
          </motion.div>
        ) : isAiOverlayOpen && settings.moduleAiEnabled ? (
          <motion.div
            key="ai-overlay"
            initial={{ opacity: 0, y: 4 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: 0.12, ease: 'easeOut' }}
          >
            <AiQuickOverlay onClose={closeAiOverlay} />
          </motion.div>
        ) : isCalculatorOpen && settings.moduleCalculatorEnabled ? (
          <motion.div
            key="calculator"
            initial={{ opacity: 0, y: 4 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: 0.12, ease: 'easeOut' }}
          >
            <CalculatorPanel onClose={closeCalculator} />
          </motion.div>
        ) : (
          <AnimatePresence mode="wait" initial={false}>
            <motion.div
              key={effectiveTab}
              initial={{ opacity: 0, y: 5, scale: 0.99 }}
              animate={{ opacity: 1, y: 0, scale: 1 }}
              exit={{ opacity: 0, y: -4, scale: 0.99 }}
              transition={{ duration: 0.16, ease: [0.22, 1, 0.36, 1] }}
            >
              {renderTabPanel()}
            </motion.div>
          </AnimatePresence>
        )}
      </div>

      {!isCalculatorOpen && !isAiOverlayOpen && !isCommandPaletteOpen && (settings.moduleAiEnabled || settings.moduleCalculatorEnabled) && (
        <div className="absolute bottom-2.5 right-3 flex items-center gap-1">
          {settings.moduleAiEnabled && (
            <button
              type="button"
              data-testid="hidden-ai-trigger"
              aria-label={tr('ai.quickTitle')}
              title={`${tr('ai.quickTitle')} (${settings.hotkeyAiQuickOverlay})`}
              onClick={() => openAiOverlay()}
              className="cursor-pointer p-1.5 rounded-full text-sky-300 bg-white/[0.07] border border-white/15 opacity-75 hover:opacity-100 focus-visible:opacity-100 hover:bg-white/15 transition-all active:scale-95"
            >
              <Languages className="h-3.5 w-3.5" />
            </button>
          )}
          {settings.moduleCalculatorEnabled && (
            <button
              type="button"
              data-testid="hidden-calculator-trigger"
              aria-label={tr('calc.title')}
              title={`${tr('calc.title')} (${settings.hotkeyCalculator})`}
              onClick={() => openCalculator()}
              className="cursor-pointer p-1.5 rounded-full text-white/90 bg-white/[0.07] border border-white/15 opacity-75 hover:opacity-100 focus-visible:opacity-100 hover:bg-white/15 transition-all active:scale-95"
            >
              <Calculator className="h-3.5 w-3.5" />
            </button>
          )}
        </div>
      )}
    </div>
  );
}
