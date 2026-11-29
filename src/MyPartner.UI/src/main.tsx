import { StrictMode, useEffect } from 'react';
import { createRoot } from 'react-dom/client';
import { startHitRectReporting } from './bridge/hitRectReporter';
import { hostBridge } from './bridge/hostBridge';
import { IslandShell } from './components/IslandShell';
import { islandStore } from './state/islandStore';
import './styles/island.css';

function IslandRoot() {
  useEffect(() => {
    const unsubscribe = hostBridge.subscribe((message) => {
      islandStore.getState().applyHostMessage(message);
    });
    const reporter = startHitRectReporting(document.body);

    return () => {
      reporter.stop();
      unsubscribe();
      islandStore.getState().dispose();
    };
  }, []);

  return <IslandShell />;
}

const rootElement = document.getElementById('root');
if (rootElement) {
  createRoot(rootElement).render(
    <StrictMode>
      <IslandRoot />
    </StrictMode>,
  );
}
