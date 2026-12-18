export type SoundscapeId = 'rain' | 'brown' | 'white' | 'cafe';

class FocusSoundscapeEngine {
  private ctx: AudioContext | null = null;
  private masterGain: GainNode | null = null;
  private nodes: AudioNode[] = [];
  private activeId: SoundscapeId | null = null;

  private ensureContext(): AudioContext | null {
    if (typeof window === 'undefined') {
      return null;
    }
    const Ctor =
      window.AudioContext ||
      (window as Window & { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (typeof Ctor !== 'function') {
      return null;
    }
    if (!this.ctx) {
      this.ctx = new Ctor();
    }
    if (this.ctx.state === 'suspended') {
      void this.ctx.resume().catch(() => {});
    }
    return this.ctx;
  }

  private clearNodes(): void {
    for (const node of this.nodes) {
      try {
        if ('stop' in node && typeof (node as AudioScheduledSourceNode).stop === 'function') {
          (node as AudioScheduledSourceNode).stop();
        }
      } catch {
        // Ignore already-stopped source nodes.
      }
      try {
        node.disconnect();
      } catch {
        // Ignore disconnect errors.
      }
    }
    this.nodes = [];
    if (this.masterGain) {
      try {
        this.masterGain.disconnect();
      } catch {
        // Ignore disconnect errors.
      }
      this.masterGain = null;
    }
  }

  private createNoiseBuffer(ctx: AudioContext, flavor: 'white' | 'pink' | 'brown'): AudioBuffer {
    const length = ctx.sampleRate * 3;
    const buffer = ctx.createBuffer(1, length, ctx.sampleRate);
    const data = buffer.getChannelData(0);

    if (flavor === 'white') {
      for (let i = 0; i < length; i += 1) {
        data[i] = (Math.random() * 2 - 1) * 0.25;
      }
      return buffer;
    }

    if (flavor === 'brown') {
      let lastOut = 0;
      for (let i = 0; i < length; i += 1) {
        const white = Math.random() * 2 - 1;
        lastOut = (lastOut + 0.02 * white) / 1.02;
        data[i] = lastOut * 2.4;
      }
      return buffer;
    }

    // Pink noise (Paul Kellet's refined filter) for Rain & Soft Cafe warmth.
    let b0 = 0;
    let b1 = 0;
    let b2 = 0;
    let b3 = 0;
    let b4 = 0;
    let b5 = 0;
    let b6 = 0;
    for (let i = 0; i < length; i += 1) {
      const white = Math.random() * 2 - 1;
      b0 = 0.99886 * b0 + white * 0.0555179;
      b1 = 0.99332 * b1 + white * 0.0750759;
      b2 = 0.96900 * b2 + white * 0.1538520;
      b3 = 0.86650 * b3 + white * 0.3104856;
      b4 = 0.55000 * b4 + white * 0.5329522;
      b5 = -0.7616 * b5 - white * 0.0168980;
      const pink = b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362;
      b6 = white * 0.115926;
      data[i] = pink * 0.065;
    }
    return buffer;
  }

  public start(preset: SoundscapeId, volumePercent: number): void {
    const ctx = this.ensureContext();
    if (!ctx) {
      this.activeId = preset;
      return;
    }

    this.clearNodes();
    this.activeId = preset;

    const gain = ctx.createGain();
    const targetVol = Math.max(0, Math.min(1, volumePercent / 100)) * 0.45;
    const now = ctx.currentTime;
    gain.gain.setValueAtTime(0.0001, now);
    gain.gain.linearRampToValueAtTime(Math.max(0.0001, targetVol), now + 0.35);
    gain.connect(ctx.destination);
    this.masterGain = gain;

    const flavor = preset === 'white' ? 'white' : preset === 'brown' ? 'brown' : 'pink';
    const src = ctx.createBufferSource();
    src.buffer = this.createNoiseBuffer(ctx, flavor);
    src.loop = true;

    const filter = ctx.createBiquadFilter();
    if (preset === 'rain') {
      filter.type = 'bandpass';
      filter.frequency.value = 1150;
      filter.Q.value = 0.55;
    } else if (preset === 'brown') {
      filter.type = 'lowpass';
      filter.frequency.value = 380;
      filter.Q.value = 0.7;
    } else if (preset === 'cafe') {
      filter.type = 'bandpass';
      filter.frequency.value = 640;
      filter.Q.value = 0.85;
    } else {
      filter.type = 'lowpass';
      filter.frequency.value = 4200;
      filter.Q.value = 0.5;
    }

    src.connect(filter);
    filter.connect(gain);
    src.start();
    this.nodes.push(src, filter);

    if (preset === 'cafe') {
      // Subtle low warm room hum layered underneath chatter murmur.
      const subSrc = ctx.createBufferSource();
      subSrc.buffer = this.createNoiseBuffer(ctx, 'brown');
      subSrc.loop = true;
      const subFilter = ctx.createBiquadFilter();
      subFilter.type = 'lowpass';
      subFilter.frequency.value = 210;
      const subGain = ctx.createGain();
      subGain.gain.value = 0.55;
      subSrc.connect(subFilter);
      subFilter.connect(subGain);
      subGain.connect(gain);
      subSrc.start();
      this.nodes.push(subSrc, subFilter, subGain);
    }
  }

  public setVolume(volumePercent: number): void {
    if (!this.ctx || !this.masterGain || !this.activeId) {
      return;
    }
    const targetVol = Math.max(0.0001, Math.min(1, volumePercent / 100) * 0.45);
    this.masterGain.gain.setTargetAtTime(targetVol, this.ctx.currentTime, 0.06);
  }

  public stop(): void {
    this.activeId = null;
    this.clearNodes();
  }

  public dispose(): void {
    this.stop();
    if (this.ctx) {
      void this.ctx.close().catch(() => {});
      this.ctx = null;
    }
  }
}

export const soundscapeEngine = new FocusSoundscapeEngine();
