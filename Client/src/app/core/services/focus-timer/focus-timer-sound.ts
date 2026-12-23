interface ChimeNote {
  freq: number;
  start: number;
  duration: number;
  gain: number;
}

const CHIME_NOTES: readonly ChimeNote[] = [
  { freq: 523.25, start: 0.0, duration: 0.42, gain: 0.55 }, // C5
  { freq: 659.25, start: 0.14, duration: 0.46, gain: 0.6 }, // E5
  { freq: 783.99, start: 0.28, duration: 0.58, gain: 0.68 }, // G5
  { freq: 523.25, start: 0.86, duration: 0.42, gain: 0.55 }, // C5
  { freq: 659.25, start: 1.0, duration: 0.48, gain: 0.62 }, // E5
  { freq: 1046.5, start: 1.14, duration: 0.6, gain: 0.75 }, // C6
];

const CHIME_SAMPLE_RATE = 22050;
const CHIME_DURATION_SECONDS = 1.78;

function writeAscii(view: DataView, offset: number, text: string): void {
  for (let i = 0; i < text.length; i++) {
    view.setUint8(offset + i, text.charCodeAt(i));
  }
}

export function encodeMonoPcm16WavDataUri(samples: Float32Array, sampleRate: number): string {
  const dataLength = samples.length * 2;
  const buffer = new ArrayBuffer(44 + dataLength);
  const view = new DataView(buffer);

  writeAscii(view, 0, 'RIFF');
  view.setUint32(4, 36 + dataLength, true);
  writeAscii(view, 8, 'WAVE');
  writeAscii(view, 12, 'fmt ');
  view.setUint32(16, 16, true); // PCM subchunk size
  view.setUint16(20, 1, true); // PCM format
  view.setUint16(22, 1, true); // Mono
  view.setUint32(24, sampleRate, true);
  view.setUint32(28, sampleRate * 2, true); // Byte rate
  view.setUint16(32, 2, true); // Block align
  view.setUint16(34, 16, true); // Bits per sample
  writeAscii(view, 36, 'data');
  view.setUint32(40, dataLength, true);

  let byteOffset = 44;
  for (const sample of samples) {
    const clamped = Math.max(-1, Math.min(1, sample));
    const pcm = clamped < 0 ? Math.round(clamped * 32768) : Math.round(clamped * 32767);
    view.setInt16(byteOffset, pcm, true);
    byteOffset += 2;
  }

  const bytes = new Uint8Array(buffer);
  const chunkSize = 0x2000;
  let binary = '';
  for (let i = 0; i < bytes.length; i += chunkSize) {
    const slice = bytes.subarray(i, Math.min(i + chunkSize, bytes.length));
    binary += String.fromCharCode(...slice);
  }

  return `data:audio/wav;base64,${btoa(binary)}`;
}

export function createSilentWavDataUri(): string {
  // 10ms zero-amplitude mono WAV at 22050 Hz used to unlock iOS <audio> during user tap
  return encodeMonoPcm16WavDataUri(new Float32Array(220), CHIME_SAMPLE_RATE);
}

export function createCompletionChimeWavDataUri(): string {
  const totalSamples = Math.ceil(CHIME_DURATION_SECONDS * CHIME_SAMPLE_RATE);
  const samples = new Float32Array(totalSamples);

  for (const note of CHIME_NOTES) {
    const startIdx = Math.floor(note.start * CHIME_SAMPLE_RATE);
    const noteSamples = Math.floor(note.duration * CHIME_SAMPLE_RATE);

    for (let i = 0; i < noteSamples; i++) {
      const idx = startIdx + i;
      if (idx >= totalSamples) {
        break;
      }

      const t = i / CHIME_SAMPLE_RATE;
      const attack = Math.min(1, t / 0.01);
      const decay = Math.exp(-t * 5.2);
      const fundamental = Math.sin(2 * Math.PI * note.freq * t);
      const harmonic = 0.18 * Math.sin(4 * Math.PI * note.freq * t);
      samples[idx] += (fundamental + harmonic) * attack * decay * note.gain * 0.65;
    }
  }

  let peak = 0;
  for (let i = 0; i < totalSamples; i++) {
    const abs = Math.abs(samples[i]);
    if (abs > peak) {
      peak = abs;
    }
  }
  if (peak > 0.78) {
    const scale = 0.78 / peak;
    for (let i = 0; i < totalSamples; i++) {
      samples[i] *= scale;
    }
  }

  return encodeMonoPcm16WavDataUri(samples, CHIME_SAMPLE_RATE);
}

export function playWebAudioCompletionChime(ctx: AudioContext): void {
  const baseTime = ctx.currentTime;

  for (const note of CHIME_NOTES) {
    const osc = ctx.createOscillator();
    const harmonicOsc = ctx.createOscillator();
    const gain = ctx.createGain();
    const harmonicGain = ctx.createGain();

    osc.type = 'sine';
    osc.frequency.setValueAtTime(note.freq, baseTime + note.start);

    harmonicOsc.type = 'sine';
    harmonicOsc.frequency.setValueAtTime(note.freq * 2, baseTime + note.start);

    const startTime = baseTime + note.start;
    const endTime = startTime + note.duration;
    const peakGain = 0.32 * (note.gain / 0.75);

    gain.gain.setValueAtTime(0.0001, startTime);
    gain.gain.linearRampToValueAtTime(peakGain, startTime + 0.01);
    gain.gain.exponentialRampToValueAtTime(0.0008, endTime);

    harmonicGain.gain.setValueAtTime(0.18, startTime);

    osc.connect(gain);
    harmonicOsc.connect(harmonicGain);
    harmonicGain.connect(gain);
    gain.connect(ctx.destination);

    osc.start(startTime);
    harmonicOsc.start(startTime);
    osc.stop(endTime + 0.02);
    harmonicOsc.stop(endTime + 0.02);
  }
}
