import { describe, expect, it } from 'vitest';
import {
  ALL_SOUNDSCAPE_IDS,
  DEFAULT_CHANNEL_VOLUMES,
  generateSeamlessNoiseChannelData,
  soundscapeEngine,
} from '../utils/soundscapeEngine';

describe('soundscapeEngine DSP & polyphonic mixer', () => {
  it('generates DC-blocked, bounded, click-free crossfaded noise buffers for pink, brown, and air', () => {
    for (const flavor of ['pink', 'brown', 'air'] as const) {
      const ch0 = generateSeamlessNoiseChannelData(48000, flavor, 4, 17);
      const ch1 = generateSeamlessNoiseChannelData(48000, flavor, 4, 118);

      expect(ch0.length).toBe(48000 * 4);
      expect(ch1.length).toBe(48000 * 4);

      let maxAbs = 0;
      let sum = 0;
      let sameCount = 0;
      let nonFiniteCount = 0;
      for (let i = 0; i < ch0.length; i += 1) {
        const s = ch0[i]!;
        if (!Number.isFinite(s)) {
          nonFiniteCount += 1;
        }
        const abs = Math.abs(s);
        if (abs > maxAbs) maxAbs = abs;
        sum += s;
        if (s === ch1[i]) sameCount += 1;
      }

      // Bounded below soft-clipping ceiling, near-zero DC offset, stereo channels decorrelated.
      expect(nonFiniteCount).toBe(0);
      expect(maxAbs).toBeGreaterThan(0.05);
      expect(maxAbs).toBeLessThanOrEqual(0.75);
      expect(Math.abs(sum / ch0.length)).toBeLessThan(0.02);
      expect(sameCount).toBeLessThan(ch0.length * 0.05);

      // Equal-power overlap crossfade keeps loop seam continuity smooth (no sharp pop).
      const seamStepDiff = Math.abs(ch0[0]! - ch0[ch0.length - 1]!);
      expect(seamStepDiff).toBeLessThan(0.25);
    }
  });

  it('supports all 7 soundscape channels and manages mix calls safely without AudioContext', () => {
    expect(ALL_SOUNDSCAPE_IDS).toEqual(['rain', 'brown', 'white', 'cafe', 'lofi', 'relax', 'jazz']);
    expect(() =>
      soundscapeEngine.syncMix(['rain', 'lofi', 'jazz'], { ...DEFAULT_CHANNEL_VOLUMES }, 60),
    ).not.toThrow();
    expect(() => soundscapeEngine.setChannelVolume('lofi', 85)).not.toThrow();
    expect(() => soundscapeEngine.stop()).not.toThrow();
  });
});
