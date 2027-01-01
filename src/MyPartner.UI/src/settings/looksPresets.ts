import type { DesktopWidgetTheme, SettingsSnapshot } from '../bridge/types';

export interface DesktopLookPreset {
  id: DesktopWidgetTheme;
  nameKey: 'looks.minimalGlass' | 'looks.midnightCyber' | 'looks.cozyLofi' | 'looks.pixelRetro' | 'looks.cleanLight';
  descKey: 'looks.minimalGlassDesc' | 'looks.midnightCyberDesc' | 'looks.cozyLofiDesc' | 'looks.pixelRetroDesc' | 'looks.cleanLightDesc';
  swatchGradient: string;
  accentHex: string;
  patch: Partial<SettingsSnapshot>;
}

export const DESKTOP_LOOK_PRESETS: ReadonlyArray<DesktopLookPreset> = [
  {
    id: 'minimalGlass',
    nameKey: 'looks.minimalGlass',
    descKey: 'looks.minimalGlassDesc',
    swatchGradient: 'linear-gradient(135deg, #0f172a 0%, #1e293b 50%, #38bdf8 100%)',
    accentHex: '#64D2FF',
    patch: {
      style: 'pill',
      rimIntensity: 14,
      ambientGlow: true,
      musicBeatAuraEnabled: true,
      rgbHaloMode: 'idleAndMusic',
      animationFeel: 'balanced',
      aiStudioTheme: 'dark',
      aiStudioBackdrop: 'clear',
      desktopWidgetTheme: 'minimalGlass',
      desktopWidgetsOpacityPercent: 86,
    },
  },
  {
    id: 'midnightCyber',
    nameKey: 'looks.midnightCyber',
    descKey: 'looks.midnightCyberDesc',
    swatchGradient: 'linear-gradient(135deg, #050816 0%, #1e1b4b 48%, #06b6d4 100%)',
    accentHex: '#38BDF8',
    patch: {
      style: 'notch',
      rimIntensity: 24,
      ambientGlow: true,
      musicBeatAuraEnabled: true,
      rgbHaloMode: 'always',
      animationFeel: 'snappy',
      aiStudioTheme: 'dark',
      aiStudioBackdrop: 'acrylic',
      desktopWidgetTheme: 'midnightCyber',
      desktopWidgetsOpacityPercent: 92,
    },
  },
  {
    id: 'cozyLofi',
    nameKey: 'looks.cozyLofi',
    descKey: 'looks.cozyLofiDesc',
    swatchGradient: 'linear-gradient(135deg, #1c1917 0%, #451a03 55%, #f59e0b 100%)',
    accentHex: '#F59E0B',
    patch: {
      style: 'pill',
      rimIntensity: 12,
      ambientGlow: true,
      musicBeatAuraEnabled: true,
      rgbHaloMode: 'musicOnly',
      animationFeel: 'soft',
      aiStudioTheme: 'dark',
      aiStudioBackdrop: 'bubble',
      desktopWidgetTheme: 'cozyLofi',
      desktopWidgetsOpacityPercent: 88,
    },
  },
  {
    id: 'pixelRetro',
    nameKey: 'looks.pixelRetro',
    descKey: 'looks.pixelRetroDesc',
    swatchGradient: 'linear-gradient(135deg, #09090b 0%, #3b0764 52%, #10b981 100%)',
    accentHex: '#C084FC',
    patch: {
      style: 'notch',
      rimIntensity: 22,
      ambientGlow: true,
      musicBeatAuraEnabled: true,
      rgbHaloMode: 'idleAndMusic',
      animationFeel: 'snappy',
      aiStudioTheme: 'dark',
      aiStudioBackdrop: 'mica',
      desktopWidgetTheme: 'pixelRetro',
      desktopWidgetsOpacityPercent: 94,
    },
  },
  {
    id: 'cleanLight',
    nameKey: 'looks.cleanLight',
    descKey: 'looks.cleanLightDesc',
    swatchGradient: 'linear-gradient(135deg, #f8fafc 0%, #dbeafe 55%, #0ea5e9 100%)',
    accentHex: '#0EA5E9',
    patch: {
      style: 'pill',
      rimIntensity: 18,
      ambientGlow: false,
      musicBeatAuraEnabled: false,
      rgbHaloMode: 'off',
      animationFeel: 'balanced',
      aiStudioTheme: 'light',
      aiStudioBackdrop: 'clear',
      desktopWidgetTheme: 'cleanLight',
      desktopWidgetsOpacityPercent: 90,
    },
  },
];
