export type SoundscapeId = 'rain' | 'brown' | 'white' | 'cafe' | 'lofi' | 'relax' | 'jazz';

export const ALL_SOUNDSCAPE_IDS: readonly SoundscapeId[] = [
  'rain',
  'brown',
  'white',
  'cafe',
  'lofi',
  'relax',
  'jazz',
];

export const DEFAULT_CHANNEL_VOLUMES: Record<SoundscapeId, number> = {
  rain: 65,
  brown: 55,
  white: 40,
  cafe: 55,
  lofi: 75,
  relax: 70,
  jazz: 75,
};

type NoiseFlavor = 'pink' | 'brown' | 'air';

interface ChannelRuntime {
  id: SoundscapeId;
  gainNode: GainNode;
  volumePercent: number;
  nodes: AudioNode[];
  timers: number[];
}

/**
 * Generates a warm, DC-blocked, equal-power overlap-crossfaded PCM noise array
 * so `AudioBufferSourceNode.loop = true` plays with zero seam clicks or radio-static bursts.
 */
export function generateSeamlessNoiseChannelData(
  sampleRate: number,
  flavor: NoiseFlavor,
  durationSec = 8,
  seedOffset = 1,
): Float32Array<ArrayBuffer> {
  const sr = Math.max(8000, Math.round(sampleRate));
  const length = Math.max(sr, Math.round(sr * durationSec));
  const fadeSamples = Math.min(Math.round(sr * 1.5), Math.floor(length / 3));
  const warmupSamples = 2048;
  const rawLength = length + fadeSamples + warmupSamples;
  const raw = new Float32Array(rawLength);

  // Deterministic Mulberry32 PRNG per channel gives decorrelated stereo channels without Math.random bias.
  let seed = (0x9e3779b9 ^ Math.imul(seedOffset, 0x85ebca6b)) >>> 0;
  const nextBipolar = (): number => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    const u = ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    return u * 2 - 1;
  };

  if (flavor === 'brown') {
    let brownOut = 0;
    let dcPrevX = 0;
    let dcPrevY = 0;
    for (let i = 0; i < rawLength; i += 1) {
      const w = nextBipolar();
      brownOut = (brownOut + 0.015 * w) / 1.015;
      // 1-pole DC blocker (~10 Hz @ 48 kHz) eliminates subsonic rumble and wrap jumps.
      const dcBlocked = brownOut - dcPrevX + 0.996 * dcPrevY;
      dcPrevX = brownOut;
      dcPrevY = dcBlocked;
      raw[i] = dcBlocked * 2.1;
    }
  } else {
    // Paul Kellet refined 7-pole pink noise filter
    let b0 = 0;
    let b1 = 0;
    let b2 = 0;
    let b3 = 0;
    let b4 = 0;
    let b5 = 0;
    let b6 = 0;
    let dcPrevX = 0;
    let dcPrevY = 0;
    for (let i = 0; i < rawLength; i += 1) {
      const white = nextBipolar();
      b0 = 0.99886 * b0 + white * 0.0555179;
      b1 = 0.99332 * b1 + white * 0.0750759;
      b2 = 0.96900 * b2 + white * 0.1538520;
      b3 = 0.86650 * b3 + white * 0.3104856;
      b4 = 0.55000 * b4 + white * 0.5329522;
      b5 = -0.7616 * b5 - white * 0.0168980;
      const pink = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362) * 0.055;
      b6 = white * 0.115926;

      const sample = flavor === 'air' ? pink * 0.78 + white * 0.045 : pink;
      const dcBlocked = sample - dcPrevX + 0.995 * dcPrevY;
      dcPrevX = sample;
      dcPrevY = dcBlocked;
      raw[i] = dcBlocked;
    }
  }

  // Equal-power overlap crossfade from the extra tail back into [0..fadeSamples)
  const out = new Float32Array(length);
  const bodyStart = warmupSamples;
  for (let i = 0; i < length; i += 1) {
    out[i] = raw[bodyStart + i]!;
  }
  for (let i = 0; i < fadeSamples; i += 1) {
    const t = i / fadeSamples; // 0 -> 1
    const fadeIn = Math.sin(t * Math.PI * 0.5);
    const fadeOut = Math.cos(t * Math.PI * 0.5);
    const head = raw[bodyStart + i]!;
    const tail = raw[bodyStart + length + i]!;
    out[i] = head * fadeIn + tail * fadeOut;
  }

  // RMS normalization + gentle soft-clip ceiling so all noise flavors sit comfortably without peaking.
  let sumSq = 0;
  for (let i = 0; i < length; i += 1) {
    const v = out[i]!;
    sumSq += v * v;
  }
  const rms = Math.sqrt(sumSq / length) || 1;
  const gain = 0.16 / rms;
  for (let i = 0; i < length; i += 1) {
    out[i] = Math.tanh(out[i]! * gain * 0.95) * 0.72;
  }

  return out;
}

const NOTE_FREQ: Record<string, number> = {
  C2: 65.41, D2: 73.42, E2: 82.41, F2: 87.31, G2: 98.0, A2: 110.0, Bb2: 116.54, B2: 123.47,
  C3: 130.81, D3: 146.83, Eb3: 155.56, E3: 164.81, F3: 174.61, Fs3: 185.0, G3: 196.0, A3: 220.0, Bb3: 233.08, B3: 246.94,
  C4: 261.63, D4: 293.66, Eb4: 311.13, E4: 329.63, F4: 349.23, Fs4: 369.99, G4: 392.0, A4: 440.0, Bb4: 466.16, B4: 493.88,
  C5: 523.25, D5: 587.33, E5: 659.25, F5: 698.46, G5: 783.99, A5: 880.0, C6: 1046.5,
};

function hz(note: string): number {
  return NOTE_FREQ[note] ?? 440;
}

const LOFI_PROGRESSIONS: ReadonlyArray<ReadonlyArray<{ bass: string; chord: readonly string[]; melody?: string }>> = [
  [
    { bass: 'F2', chord: ['A3', 'C4', 'E4', 'G4'], melody: 'A4' },
    { bass: 'E2', chord: ['G3', 'B3', 'D4', 'G4'], melody: 'G4' },
    { bass: 'D2', chord: ['F3', 'A3', 'C4', 'E4'], melody: 'E4' },
    { bass: 'C2', chord: ['E3', 'G3', 'B3', 'D4'], melody: 'D4' },
  ],
  [
    { bass: 'D2', chord: ['F3', 'A3', 'C4', 'E4'], melody: 'F4' },
    { bass: 'G2', chord: ['F3', 'B3', 'D4', 'E4'], melody: 'E4' },
    { bass: 'E2', chord: ['G3', 'B3', 'D4', 'G4'], melody: 'D4' },
    { bass: 'A2', chord: ['G3', 'C4', 'E4', 'B4'], melody: 'C5' },
  ],
];

const RELAX_PROGRESSION: ReadonlyArray<{ pad: readonly string[]; chime: readonly string[] }> = [
  { pad: ['F2', 'C3', 'A3', 'E4', 'G4'], chime: ['C5', 'E5', 'A5'] },
  { pad: ['C3', 'G3', 'D4', 'E4', 'B4'], chime: ['D5', 'G5', 'C6'] },
  { pad: ['A2', 'E3', 'B3', 'C4', 'G4'], chime: ['E5', 'A5', 'D5'] },
  { pad: ['G2', 'D3', 'A3', 'B3', 'E4'], chime: ['G5', 'D5', 'C5'] },
];

const JAZZ_PROGRESSIONS: ReadonlyArray<
  ReadonlyArray<{ chords: readonly string[]; walk: readonly string[]; vibraphone?: string }>
> = [
  [
    { chords: ['F3', 'A3', 'Bb3', 'D4'], walk: ['G2', 'Bb2', 'D3', 'Fs3'], vibraphone: 'A4' },
    { chords: ['E3', 'A3', 'Bb3', 'D4'], walk: ['C3', 'G2', 'E2', 'G2'], vibraphone: 'G4' },
    { chords: ['E3', 'G3', 'A3', 'C4', 'E4'], walk: ['F2', 'A2', 'C3', 'E3'], vibraphone: 'D5' },
    { chords: ['Fs3', 'C4', 'E4', 'A4'], walk: ['D3', 'C3', 'A2', 'Fs3'], vibraphone: 'C5' },
  ],
  [
    { chords: ['D3', 'F3', 'A3', 'C4'], walk: ['Bb2', 'D3', 'F3', 'G2'], vibraphone: 'C5' },
    { chords: ['G3', 'Db4', 'F4', 'Bb4'], walk: ['Eb3', 'Bb2', 'G2', 'Bb2'], vibraphone: 'Bb4' },
    { chords: ['G3', 'C4', 'E4', 'G4'], walk: ['A2', 'C3', 'E3', 'G3'], vibraphone: 'E5' },
    { chords: ['Fs3', 'C4', 'E4', 'A4'], walk: ['D3', 'A2', 'Fs3', 'Ab2'.replace('Ab2', 'A2')], vibraphone: 'A4' },
  ],
];

class FocusSoundscapeEngine {
  private ctx: AudioContext | null = null;
  private masterBus: GainNode | null = null;
  private compressor: DynamicsCompressorNode | null = null;
  private masterOutput: GainNode | null = null;
  private noiseCache = new Map<NoiseFlavor, AudioBuffer>();
  private channels = new Map<SoundscapeId, ChannelRuntime>();
  private masterVolumePercent = 55;
  private suspendTimer: number | null = null;

  private cancelPendingSuspend(): void {
    if (this.suspendTimer !== null && typeof window !== 'undefined') {
      window.clearTimeout(this.suspendTimer);
      this.suspendTimer = null;
    }
  }

  private scheduleSuspendIfIdle(): void {
    if (this.channels.size > 0 || !this.ctx || typeof window === 'undefined') {
      return;
    }
    this.cancelPendingSuspend();
    this.suspendTimer = window.setTimeout(() => {
      this.suspendTimer = null;
      if (this.channels.size === 0 && this.ctx && this.ctx.state === 'running') {
        void this.ctx.suspend().catch(() => {});
      }
    }, 220);
  }

  private ensureAudioGraph(): { ctx: AudioContext; masterBus: GainNode } | null {
    if (typeof window === 'undefined') {
      return null;
    }
    const Ctor =
      window.AudioContext ||
      (window as Window & { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (typeof Ctor !== 'function') {
      return null;
    }

    this.cancelPendingSuspend();
    if (!this.ctx) {
      this.ctx = new Ctor();
    }
    if (this.ctx.state === 'suspended') {
      void this.ctx.resume().catch(() => {});
    }

    if (!this.masterBus || !this.compressor || !this.masterOutput) {
      const ctx = this.ctx;
      const bus = ctx.createGain();
      bus.gain.value = 1.0;

      const comp = ctx.createDynamicsCompressor();
      comp.threshold.value = -12;
      comp.knee.value = 18;
      comp.ratio.value = 4;
      comp.attack.value = 0.008;
      comp.release.value = 0.22;

      const out = ctx.createGain();
      out.gain.value = this.computeMasterGain(this.masterVolumePercent);

      bus.connect(comp);
      comp.connect(out);
      out.connect(ctx.destination);

      this.masterBus = bus;
      this.compressor = comp;
      this.masterOutput = out;
    }

    return { ctx: this.ctx, masterBus: this.masterBus };
  }

  private computeMasterGain(volumePercent: number): number {
    const norm = Math.max(0, Math.min(1, volumePercent / 100));
    // Perceptual curve keeps low/mid slider positions gentle and musical.
    return Math.pow(norm, 1.35) * 0.65;
  }

  private computeChannelGain(id: SoundscapeId, volumePercent: number): number {
    const norm = Math.max(0, Math.min(1, volumePercent / 100));
    const head = id === 'white' ? 0.55 : id === 'brown' ? 0.78 : id === 'cafe' ? 0.75 : 0.85;
    return Math.pow(norm, 1.35) * head;
  }

  private getOrBuildNoiseBuffer(ctx: AudioContext, flavor: NoiseFlavor): AudioBuffer {
    const existing = this.noiseCache.get(flavor);
    if (existing && existing.sampleRate === ctx.sampleRate) {
      return existing;
    }

    const durationSec = 8;
    const length = ctx.sampleRate * durationSec;
    const buffer = ctx.createBuffer(2, length, ctx.sampleRate);
    const seedBase = flavor === 'brown' ? 17 : flavor === 'air' ? 53 : 31;
    buffer.copyToChannel(generateSeamlessNoiseChannelData(ctx.sampleRate, flavor, durationSec, seedBase), 0);
    buffer.copyToChannel(generateSeamlessNoiseChannelData(ctx.sampleRate, flavor, durationSec, seedBase + 101), 1);

    this.noiseCache.set(flavor, buffer);
    return buffer;
  }

  private teardownChannel(runtime: ChannelRuntime, immediate = false): void {
    for (const timerId of runtime.timers) {
      window.clearInterval(timerId);
      window.clearTimeout(timerId);
    }
    runtime.timers.length = 0;

    const cleanupNodes = () => {
      for (const node of runtime.nodes) {
        try {
          if ('stop' in node && typeof (node as AudioScheduledSourceNode).stop === 'function') {
            (node as AudioScheduledSourceNode).stop();
          }
        } catch {
          // Ignore already stopped sources.
        }
        try {
          node.disconnect();
        } catch {
          // Ignore disconnect errors.
        }
      }
      runtime.nodes.length = 0;
      try {
        runtime.gainNode.disconnect();
      } catch {
        // Ignore disconnect errors.
      }
    };

    if (immediate || !this.ctx) {
      cleanupNodes();
      return;
    }

    const now = this.ctx.currentTime;
    try {
      runtime.gainNode.gain.cancelScheduledValues(now);
      runtime.gainNode.gain.setValueAtTime(Math.max(0.0001, runtime.gainNode.gain.value), now);
      runtime.gainNode.gain.linearRampToValueAtTime(0.0001, now + 0.16);
    } catch {
      cleanupNodes();
      return;
    }
    window.setTimeout(cleanupNodes, 200);
  }

  private createLoopedNoise(
    ctx: AudioContext,
    flavor: NoiseFlavor,
    nodes: AudioNode[],
  ): AudioBufferSourceNode {
    const src = ctx.createBufferSource();
    src.buffer = this.getOrBuildNoiseBuffer(ctx, flavor);
    src.loop = true;
    nodes.push(src);
    return src;
  }

  private createStereoEcho(ctx: AudioContext, delaySec: number, feedbackAmt: number, cutoffHz: number, nodes: AudioNode[]): {
    input: GainNode;
    output: GainNode;
  } {
    const input = ctx.createGain();
    const delay = ctx.createDelay(Math.max(1, delaySec + 0.2));
    delay.delayTime.value = delaySec;
    const lp = ctx.createBiquadFilter();
    lp.type = 'lowpass';
    lp.frequency.value = cutoffHz;
    const fb = ctx.createGain();
    fb.gain.value = feedbackAmt;
    const wet = ctx.createGain();
    wet.gain.value = 0.28;

    input.connect(delay);
    delay.connect(lp);
    lp.connect(fb);
    fb.connect(delay);
    lp.connect(wet);
    nodes.push(input, delay, lp, fb, wet);
    return { input, output: wet };
  }

  private buildRainChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[], timers: number[]): void {
    // 1. Main wide rain curtain (warm bandpass-shaped stereo pink noise)
    const curtainSrc = this.createLoopedNoise(ctx, 'pink', nodes);
    const hp = ctx.createBiquadFilter();
    hp.type = 'highpass';
    hp.frequency.value = 180;
    const lp = ctx.createBiquadFilter();
    lp.type = 'lowpass';
    lp.frequency.value = 2150;
    lp.Q.value = 0.5;
    const shelf = ctx.createBiquadFilter();
    shelf.type = 'highshelf';
    shelf.frequency.value = 3100;
    shelf.gain.value = -4.5;

    const curtainGain = ctx.createGain();
    curtainGain.gain.value = 0.86;
    const lfo = ctx.createOscillator();
    lfo.frequency.value = 0.085;
    const lfoGain = ctx.createGain();
    lfoGain.gain.value = 0.11;
    lfo.connect(lfoGain);
    lfoGain.connect(curtainGain.gain);
    lfo.start();

    curtainSrc.connect(hp);
    hp.connect(lp);
    lp.connect(shelf);
    shelf.connect(curtainGain);
    curtainGain.connect(dest);
    curtainSrc.start();

    // 2. Soft low thunder/roof rain bed
    const roofSrc = this.createLoopedNoise(ctx, 'brown', nodes);
    const roofLp = ctx.createBiquadFilter();
    roofLp.type = 'lowpass';
    roofLp.frequency.value = 320;
    roofLp.Q.value = 0.6;
    const roofGain = ctx.createGain();
    roofGain.gain.value = 0.28;
    roofSrc.connect(roofLp);
    roofLp.connect(roofGain);
    roofGain.connect(dest);
    roofSrc.start();

    nodes.push(hp, lp, shelf, curtainGain, lfo, lfoGain, roofLp, roofGain);

    // 3. Delicate stereo raindrop micro-plinks (spaced naturally)
    const scheduleDroplet = () => {
      if (!this.channels.has('rain')) {
        return;
      }
      const now = ctx.currentTime;
      const osc = ctx.createOscillator();
      osc.type = 'sine';
      const baseFreq = 520 + Math.random() * 920;
      osc.frequency.setValueAtTime(baseFreq, now);
      osc.frequency.exponentialRampToValueAtTime(Math.max(220, baseFreq * 0.68), now + 0.032);

      const dGain = ctx.createGain();
      const peak = 0.018 + Math.random() * 0.03;
      dGain.gain.setValueAtTime(0.0001, now);
      dGain.gain.linearRampToValueAtTime(peak, now + 0.003);
      dGain.gain.exponentialRampToValueAtTime(0.0001, now + 0.042);

      const pan = typeof ctx.createStereoPanner === 'function' ? ctx.createStereoPanner() : null;
      osc.connect(dGain);
      if (pan) {
        pan.pan.value = (Math.random() * 2 - 1) * 0.72;
        dGain.connect(pan);
        pan.connect(dest);
      } else {
        dGain.connect(dest);
      }

      osc.start(now);
      osc.stop(now + 0.05);

      const nextMs = 210 + Math.random() * 440;
      const tid = window.setTimeout(scheduleDroplet, nextMs);
      timers.push(tid);
    };
    timers.push(window.setTimeout(scheduleDroplet, 180));
  }

  private buildBrownChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[]): void {
    const src = this.createLoopedNoise(ctx, 'brown', nodes);
    const hp = ctx.createBiquadFilter();
    hp.type = 'highpass';
    hp.frequency.value = 36;
    const lp1 = ctx.createBiquadFilter();
    lp1.type = 'lowpass';
    lp1.frequency.value = 260;
    lp1.Q.value = 0.62;
    const lp2 = ctx.createBiquadFilter();
    lp2.type = 'lowpass';
    lp2.frequency.value = 420;
    lp2.Q.value = 0.5;

    const swellGain = ctx.createGain();
    swellGain.gain.value = 0.92;
    const lfo = ctx.createOscillator();
    lfo.frequency.value = 0.055;
    const lfoDepth = ctx.createGain();
    lfoDepth.gain.value = 0.08;
    lfo.connect(lfoDepth);
    lfoDepth.connect(swellGain.gain);
    lfo.start();

    src.connect(hp);
    hp.connect(lp1);
    lp1.connect(lp2);
    lp2.connect(swellGain);
    swellGain.connect(dest);
    src.start();
    nodes.push(hp, lp1, lp2, swellGain, lfo, lfoDepth);
  }

  private buildWhiteAirChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[]): void {
    const src = this.createLoopedNoise(ctx, 'air', nodes);
    const hp = ctx.createBiquadFilter();
    hp.type = 'highpass';
    hp.frequency.value = 120;
    const lp = ctx.createBiquadFilter();
    lp.type = 'lowpass';
    lp.frequency.value = 2400;
    lp.Q.value = 0.48;
    const shelf = ctx.createBiquadFilter();
    shelf.type = 'highshelf';
    shelf.frequency.value = 2000;
    shelf.gain.value = -5.5;

    src.connect(hp);
    hp.connect(lp);
    lp.connect(shelf);
    shelf.connect(dest);
    src.start();
    nodes.push(hp, lp, shelf);
  }

  private buildCafeChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[], timers: number[]): void {
    // 1. Warm cozy room floor
    const roomSrc = this.createLoopedNoise(ctx, 'brown', nodes);
    const roomLp = ctx.createBiquadFilter();
    roomLp.type = 'lowpass';
    roomLp.frequency.value = 225;
    const roomGain = ctx.createGain();
    roomGain.gain.value = 0.44;
    roomSrc.connect(roomLp);
    roomLp.connect(roomGain);
    roomGain.connect(dest);
    roomSrc.start();

    // 2. Two gentle formant murmur bands so crowd chatter sounds distant and soft
    const murmurSrc = this.createLoopedNoise(ctx, 'pink', nodes);
    const bp1 = ctx.createBiquadFilter();
    bp1.type = 'bandpass';
    bp1.frequency.value = 430;
    bp1.Q.value = 0.95;
    const g1 = ctx.createGain();
    g1.gain.value = 0.42;
    const lfo1 = ctx.createOscillator();
    lfo1.frequency.value = 0.13;
    const d1 = ctx.createGain();
    d1.gain.value = 0.14;
    lfo1.connect(d1);
    d1.connect(g1.gain);
    lfo1.start();

    const bp2 = ctx.createBiquadFilter();
    bp2.type = 'bandpass';
    bp2.frequency.value = 860;
    bp2.Q.value = 1.15;
    const g2 = ctx.createGain();
    g2.gain.value = 0.24;
    const lfo2 = ctx.createOscillator();
    lfo2.frequency.value = 0.19;
    const d2 = ctx.createGain();
    d2.gain.value = 0.09;
    lfo2.connect(d2);
    d2.connect(g2.gain);
    lfo2.start();

    murmurSrc.connect(bp1);
    bp1.connect(g1);
    g1.connect(dest);
    murmurSrc.connect(bp2);
    bp2.connect(g2);
    g2.connect(dest);
    murmurSrc.start();

    nodes.push(roomLp, roomGain, bp1, g1, lfo1, d1, bp2, g2, lfo2, d2);

    // 3. Soft distant ceramic cup clink every ~5-10 seconds
    const scheduleCupChime = () => {
      if (!this.channels.has('cafe')) {
        return;
      }
      const now = ctx.currentTime;
      const osc = ctx.createOscillator();
      osc.type = 'sine';
      osc.frequency.value = 1850 + Math.random() * 820;
      const cGain = ctx.createGain();
      cGain.gain.setValueAtTime(0.0001, now);
      cGain.gain.linearRampToValueAtTime(0.016, now + 0.004);
      cGain.gain.exponentialRampToValueAtTime(0.0001, now + 0.065);
      osc.connect(cGain);
      cGain.connect(dest);
      osc.start(now);
      osc.stop(now + 0.07);

      const tid = window.setTimeout(scheduleCupChime, 4800 + Math.random() * 5200);
      timers.push(tid);
    };
    timers.push(window.setTimeout(scheduleCupChime, 2200));
  }

  private scheduleWarmKeyVoice(
    ctx: AudioContext,
    freq: number,
    startTime: number,
    durationSec: number,
    gainPeak: number,
    cutoffHz: number,
    dryOut: AudioNode,
    echoIn?: AudioNode,
    useTriOverTone = true,
  ): void {
    const osc1 = ctx.createOscillator();
    osc1.type = 'sine';
    osc1.frequency.setValueAtTime(freq, startTime);

    const osc2 = useTriOverTone ? ctx.createOscillator() : null;
    if (osc2) {
      osc2.type = 'triangle';
      osc2.frequency.setValueAtTime(freq * 2, startTime);
    }

    const triGain = useTriOverTone ? ctx.createGain() : null;
    if (triGain) {
      triGain.gain.setValueAtTime(0.14, startTime);
      triGain.gain.exponentialRampToValueAtTime(0.02, startTime + Math.min(0.65, durationSec * 0.4));
    }

    const lp = ctx.createBiquadFilter();
    lp.type = 'lowpass';
    lp.frequency.setValueAtTime(cutoffHz, startTime);

    const env = ctx.createGain();
    env.gain.setValueAtTime(0.0001, startTime);
    env.gain.linearRampToValueAtTime(gainPeak, startTime + 0.022);
    env.gain.exponentialRampToValueAtTime(Math.max(0.0001, gainPeak * 0.35), startTime + durationSec * 0.72);
    env.gain.linearRampToValueAtTime(0.0001, startTime + durationSec);

    osc1.connect(lp);
    if (osc2 && triGain) {
      osc2.connect(triGain);
      triGain.connect(lp);
    }
    lp.connect(env);
    env.connect(dryOut);
    if (echoIn) {
      env.connect(echoIn);
    }

    osc1.start(startTime);
    osc1.stop(startTime + durationSec + 0.03);
    if (osc2) {
      osc2.start(startTime);
      osc2.stop(startTime + durationSec + 0.03);
    }
  }

  private buildLofiChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[], timers: number[]): void {
    const echo = this.createStereoEcho(ctx, 0.29, 0.24, 1150, nodes);
    echo.output.connect(dest);

    const eighthDur = 60 / 72 / 2; // 72 BPM -> 0.4167s per 8th
    let step = 0;
    let bar = 0;
    let nextTime = ctx.currentTime + 0.08;

    const triggerKick = (t: number) => {
      const osc = ctx.createOscillator();
      osc.type = 'sine';
      osc.frequency.setValueAtTime(104, t);
      osc.frequency.exponentialRampToValueAtTime(44, t + 0.14);
      const lp = ctx.createBiquadFilter();
      lp.type = 'lowpass';
      lp.frequency.value = 210;
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(0.28, t + 0.006);
      g.gain.exponentialRampToValueAtTime(0.0001, t + 0.22);
      osc.connect(lp);
      lp.connect(g);
      g.connect(dest);
      osc.start(t);
      osc.stop(t + 0.24);
    };

    const triggerBrushSnare = (t: number) => {
      const src = ctx.createBufferSource();
      src.buffer = this.getOrBuildNoiseBuffer(ctx, 'pink');
      src.loop = true;
      const bp = ctx.createBiquadFilter();
      bp.type = 'bandpass';
      bp.frequency.value = 950;
      bp.Q.value = 0.8;
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(0.075, t + 0.004);
      g.gain.exponentialRampToValueAtTime(0.0001, t + 0.11);
      src.connect(bp);
      bp.connect(g);
      g.connect(dest);
      src.start(t, Math.random() * 2, 0.12);
    };

    const triggerSoftHat = (t: number) => {
      const src = ctx.createBufferSource();
      src.buffer = this.getOrBuildNoiseBuffer(ctx, 'air');
      src.loop = true;
      const bp = ctx.createBiquadFilter();
      bp.type = 'bandpass';
      bp.frequency.value = 3400;
      bp.Q.value = 1.2;
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(0.022, t + 0.002);
      g.gain.exponentialRampToValueAtTime(0.0001, t + 0.036);
      src.connect(bp);
      bp.connect(g);
      g.connect(dest);
      src.start(t, Math.random() * 2, 0.045);
    };

    const schedulerTick = () => {
      if (!this.channels.has('lofi')) {
        return;
      }
      const horizon = ctx.currentTime + 0.42;
      while (nextTime < horizon) {
        const prog = LOFI_PROGRESSIONS[Math.floor(bar / 4) % LOFI_PROGRESSIONS.length]!;
        const barSlot = prog[bar % prog.length]!;
        const swingOffset = step % 2 === 1 ? eighthDur * 0.09 : 0;
        const t = nextTime + swingOffset;

        if (step === 0) {
          // Strummed Rhodes 7th/9th chord + warm sub bass
          barSlot.chord.forEach((note, idx) => {
            this.scheduleWarmKeyVoice(
              ctx,
              hz(note),
              t + idx * 0.02,
              eighthDur * 6.8,
              0.082,
              1320,
              dest,
              echo.input,
            );
          });
          this.scheduleWarmKeyVoice(
            ctx,
            hz(barSlot.bass),
            t,
            eighthDur * 7.2,
            0.19,
            165,
            dest,
            undefined,
            false,
          );
        }

        if (step === 5 && barSlot.melody && bar % 2 === 0) {
          this.scheduleWarmKeyVoice(
            ctx,
            hz(barSlot.melody) * 2,
            t,
            eighthDur * 2.2,
            0.038,
            1500,
            dest,
            echo.input,
          );
        }

        // Kick on 1 and ghost on "3+"
        if (step === 0 || step === 5) {
          triggerKick(t);
        }
        // Soft snare on 2 and 4
        if (step === 2 || step === 6) {
          triggerBrushSnare(t);
        }
        // Soft swung hats
        triggerSoftHat(t);

        nextTime += eighthDur;
        step = (step + 1) % 8;
        if (step === 0) {
          bar += 1;
        }
      }
    };

    schedulerTick();
    timers.push(window.setInterval(schedulerTick, 120));
  }

  private buildRelaxChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[], timers: number[]): void {
    const echo = this.createStereoEcho(ctx, 0.44, 0.34, 1700, nodes);
    echo.output.connect(dest);

    let bar = 0;
    const barDur = (60 / 56) * 4; // Slow 56 BPM 4-beat breathing bar (~4.28s)
    let nextBarTime = ctx.currentTime + 0.08;

    const triggerPadVoice = (freq: number, t: number, duration: number, peak: number) => {
      const oscA = ctx.createOscillator();
      oscA.type = 'sine';
      oscA.frequency.setValueAtTime(freq * 0.997, t);

      const oscB = ctx.createOscillator();
      oscB.type = 'triangle';
      oscB.frequency.setValueAtTime(freq * 1.003, t);

      const triTrim = ctx.createGain();
      triTrim.gain.value = 0.22;

      const lp = ctx.createBiquadFilter();
      lp.type = 'lowpass';
      lp.frequency.setValueAtTime(860, t);

      const env = ctx.createGain();
      env.gain.setValueAtTime(0.0001, t);
      env.gain.linearRampToValueAtTime(peak, t + 1.8);
      env.gain.linearRampToValueAtTime(peak * 0.72, t + duration - 1.4);
      env.gain.linearRampToValueAtTime(0.0001, t + duration + 0.8);

      oscA.connect(lp);
      oscB.connect(triTrim);
      triTrim.connect(lp);
      lp.connect(env);
      env.connect(dest);
      oscA.start(t);
      oscB.start(t);
      oscA.stop(t + duration + 0.9);
      oscB.stop(t + duration + 0.9);
    };

    const schedulerTick = () => {
      if (!this.channels.has('relax')) {
        return;
      }
      const horizon = ctx.currentTime + 1.2;
      while (nextBarTime < horizon) {
        const slot = RELAX_PROGRESSIONS_SAFE(bar);
        slot.pad.forEach((note, idx) => {
          triggerPadVoice(hz(note), nextBarTime + idx * 0.06, barDur, idx === 0 ? 0.13 : 0.055);
        });

        slot.chime.forEach((note, idx) => {
          const chimeTime = nextBarTime + 0.9 + idx * 1.1;
          this.scheduleWarmKeyVoice(
            ctx,
            hz(note),
            chimeTime,
            1.7,
            0.036,
            1900,
            dest,
            echo.input,
            false,
          );
        });

        nextBarTime += barDur;
        bar += 1;
      }
    };

    schedulerTick();
    timers.push(window.setInterval(schedulerTick, 250));
  }

  private buildJazzChannel(ctx: AudioContext, dest: GainNode, nodes: AudioNode[], timers: number[]): void {
    const echo = this.createStereoEcho(ctx, 0.24, 0.2, 1450, nodes);
    echo.output.connect(dest);

    const quarterDur = 60 / 82; // 82 BPM laid-back lounge jazz (~0.73s)
    const eighthDur = quarterDur / 2;
    let step = 0; // 0..7 eighths per bar
    let bar = 0;
    let nextTime = ctx.currentTime + 0.08;

    const triggerBrushRide = (t: number, accent: boolean) => {
      const src = ctx.createBufferSource();
      src.buffer = this.getOrBuildNoiseBuffer(ctx, 'air');
      src.loop = true;
      const bp = ctx.createBiquadFilter();
      bp.type = 'bandpass';
      bp.frequency.value = 3900;
      bp.Q.value = 1.4;
      const g = ctx.createGain();
      g.gain.setValueAtTime(0.0001, t);
      g.gain.linearRampToValueAtTime(accent ? 0.025 : 0.015, t + 0.003);
      g.gain.exponentialRampToValueAtTime(0.0001, t + 0.065);
      src.connect(bp);
      bp.connect(g);
      g.connect(dest);
      src.start(t, Math.random() * 2, 0.07);
    };

    const schedulerTick = () => {
      if (!this.channels.has('jazz')) {
        return;
      }
      const horizon = ctx.currentTime + 0.42;
      while (nextTime < horizon) {
        const prog = JAZZ_PROGRESSIONS[Math.floor(bar / 4) % JAZZ_PROGRESSIONS.length]!;
        const barSlot = prog[bar % prog.length]!;
        const swingOffset = step % 2 === 1 ? eighthDur * 0.16 : 0;
        const t = nextTime + swingOffset;

        // Walking upright bass on every quarter beat (steps 0, 2, 4, 6)
        if (step % 2 === 0) {
          const beatIdx = step / 2;
          const bassNote = barSlot.walk[beatIdx] ?? barSlot.walk[0]!;
          this.scheduleWarmKeyVoice(
            ctx,
            hz(bassNote),
            t,
            quarterDur * 0.88,
            0.18,
            260,
            dest,
            undefined,
            true,
          );
        }

        // Comping Rhodes chords on beat 1 and swung beat 2+ ("skip" feel)
        if (step === 0 || step === 3) {
          const dur = step === 0 ? eighthDur * 2.6 : eighthDur * 4.2;
          const peak = step === 0 ? 0.072 : 0.056;
          barSlot.chords.forEach((note, idx) => {
            this.scheduleWarmKeyVoice(
              ctx,
              hz(note),
              t + idx * 0.016,
              dur,
              peak,
              1550,
              dest,
              echo.input,
              true,
            );
          });
        }

        // Gentle vibraphone melody note on beat 3 on alternating bars
        if (step === 4 && barSlot.vibraphone && bar % 2 === 1) {
          this.scheduleWarmKeyVoice(
            ctx,
            hz(barSlot.vibraphone),
            t,
            quarterDur * 1.8,
            0.042,
            2000,
            dest,
            echo.input,
            false,
          );
        }

        // Brushed swing ride pattern: quarter beats + swung 2-and & 4-and
        if (step % 2 === 0 || step === 3 || step === 7) {
          triggerBrushRide(t, step === 2 || step === 6);
        }

        nextTime += eighthDur;
        step = (step + 1) % 8;
        if (step === 0) {
          bar += 1;
        }
      }
    };

    schedulerTick();
    timers.push(window.setInterval(schedulerTick, 120));
  }

  private startChannel(id: SoundscapeId, volumePercent: number): void {
    const graph = this.ensureAudioGraph();
    if (!graph) {
      return;
    }

    const { ctx, masterBus } = graph;
    const gainNode = ctx.createGain();
    const targetGain = this.computeChannelGain(id, volumePercent);
    const now = ctx.currentTime;
    gainNode.gain.setValueAtTime(0.0001, now);
    gainNode.gain.linearRampToValueAtTime(Math.max(0.0001, targetGain), now + 0.3);
    gainNode.connect(masterBus);

    const nodes: AudioNode[] = [];
    const timers: number[] = [];
    const runtime: ChannelRuntime = {
      id,
      gainNode,
      volumePercent,
      nodes,
      timers,
    };
    this.channels.set(id, runtime);

    switch (id) {
      case 'rain':
        this.buildRainChannel(ctx, gainNode, nodes, timers);
        break;
      case 'brown':
        this.buildBrownChannel(ctx, gainNode, nodes);
        break;
      case 'white':
        this.buildWhiteAirChannel(ctx, gainNode, nodes);
        break;
      case 'cafe':
        this.buildCafeChannel(ctx, gainNode, nodes, timers);
        break;
      case 'lofi':
        this.buildLofiChannel(ctx, gainNode, nodes, timers);
        break;
      case 'relax':
        this.buildRelaxChannel(ctx, gainNode, nodes, timers);
        break;
      case 'jazz':
        this.buildJazzChannel(ctx, gainNode, nodes, timers);
        break;
    }
  }

  public syncMix(
    activeChannels: readonly SoundscapeId[],
    channelVolumes: Record<SoundscapeId, number>,
    masterVolumePercent: number,
  ): void {
    this.setVolume(masterVolumePercent);

    const desired = new Set<SoundscapeId>(activeChannels);
    for (const [id, runtime] of this.channels.entries()) {
      if (!desired.has(id)) {
        this.channels.delete(id);
        this.teardownChannel(runtime);
      }
    }

    for (const id of desired) {
      const chVol = channelVolumes[id] ?? DEFAULT_CHANNEL_VOLUMES[id] ?? 60;
      if (this.channels.has(id)) {
        this.setChannelVolume(id, chVol);
      } else {
        this.startChannel(id, chVol);
      }
    }

    if (this.channels.size === 0) {
      this.scheduleSuspendIfIdle();
    }
  }

  public setChannelVolume(id: SoundscapeId, volumePercent: number): void {
    const runtime = this.channels.get(id);
    if (!runtime || !this.ctx) {
      return;
    }
    runtime.volumePercent = volumePercent;
    const gain = Math.max(0.0001, this.computeChannelGain(id, volumePercent));
    runtime.gainNode.gain.setTargetAtTime(gain, this.ctx.currentTime, 0.05);
  }

  public setVolume(volumePercent: number): void {
    this.masterVolumePercent = Math.max(0, Math.min(100, volumePercent));
    if (!this.ctx || !this.masterOutput) {
      return;
    }
    const target = Math.max(0.0001, this.computeMasterGain(this.masterVolumePercent));
    this.masterOutput.gain.setTargetAtTime(target, this.ctx.currentTime, 0.05);
  }

  public start(preset: SoundscapeId, masterVolumePercent: number): void {
    const defaultVols = { ...DEFAULT_CHANNEL_VOLUMES };
    this.syncMix([preset], defaultVols, masterVolumePercent);
  }

  public getActiveChannels(): SoundscapeId[] {
    return Array.from(this.channels.keys());
  }

  public stop(): void {
    for (const runtime of this.channels.values()) {
      this.teardownChannel(runtime);
    }
    this.channels.clear();
    this.scheduleSuspendIfIdle();
  }

  public dispose(): void {
    this.cancelPendingSuspend();
    for (const runtime of this.channels.values()) {
      this.teardownChannel(runtime, true);
    }
    this.channels.clear();
    this.noiseCache.clear();
    if (this.masterBus) {
      try {
        this.masterBus.disconnect();
      } catch {
        // Ignore disconnect error.
      }
      this.masterBus = null;
    }
    if (this.compressor) {
      try {
        this.compressor.disconnect();
      } catch {
        // Ignore disconnect error.
      }
      this.compressor = null;
    }
    if (this.masterOutput) {
      try {
        this.masterOutput.disconnect();
      } catch {
        // Ignore disconnect error.
      }
      this.masterOutput = null;
    }
    if (this.ctx) {
      void this.ctx.close().catch(() => {});
      this.ctx = null;
    }
  }
}

function RELAX_PROGRESSIONS_SAFE(bar: number) {
  return RELAX_PROGRESSION[bar % RELAX_PROGRESSION.length]!;
}

export const soundscapeEngine = new FocusSoundscapeEngine();
