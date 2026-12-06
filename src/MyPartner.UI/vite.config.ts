import { resolve } from 'node:path';
import { defineConfig, type Plugin } from 'vite';
import react from '@vitejs/plugin-react';

const STRICT_CSP =
  "default-src 'self'; script-src 'self'; connect-src 'none'; object-src 'none'; base-uri 'none'; frame-src 'none'; form-action 'none'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline';";

const DEV_HMR_CSP =
  "default-src 'self'; script-src 'self' 'unsafe-inline'; connect-src 'self' ws: wss:; object-src 'none'; base-uri 'none'; frame-src 'none'; form-action 'none'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline';";

function devCspPlugin(isServe: boolean): Plugin {
  return {
    name: 'mypartner-dev-csp',
    transformIndexHtml(html) {
      if (!isServe) {
        return html;
      }
      return html.replace(STRICT_CSP, DEV_HMR_CSP);
    },
  };
}

export default defineConfig(({ command }) => ({
  plugins: [react(), devCspPlugin(command === 'serve')],
  base: './',
  build: {
    outDir: resolve(__dirname, '../MyPartner.Host/ui-dist'),
    emptyOutDir: true,
    rollupOptions: {
      input: {
        island: resolve(__dirname, 'island.html'),
        settings: resolve(__dirname, 'settings.html'),
        studio: resolve(__dirname, 'studio.html'),
      },
    },
  },
}));
