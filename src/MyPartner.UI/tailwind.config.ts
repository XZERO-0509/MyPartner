import type { Config } from 'tailwindcss';

const config: Config = {
  content: ['./island.html', './settings.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      fontFamily: {
        sans: ["'Segoe UI Variable'", "'Segoe UI'", 'Inter', 'system-ui', 'sans-serif'],
      },
    },
  },
  plugins: [],
};

export default config;
