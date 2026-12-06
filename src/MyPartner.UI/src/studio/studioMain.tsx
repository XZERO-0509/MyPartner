import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '../styles/studio.css';
import { AiStudioApp } from './AiStudioApp';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AiStudioApp />
  </StrictMode>,
);
