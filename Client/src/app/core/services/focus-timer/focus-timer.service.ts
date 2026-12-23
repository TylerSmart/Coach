import { DestroyRef, Service, computed, inject, signal } from '@angular/core';
import {
  createCompletionChimeWavDataUri,
  createSilentWavDataUri,
  playWebAudioCompletionChime,
} from './focus-timer-sound';

export type FocusTimerMode = 'Countdown' | 'Stopwatch' | 'Pomodoro';
export type FocusTimerState = 'idle' | 'running' | 'paused' | 'completed';

const SOUND_STORAGE_KEY = 'coach_focus_timer_sound_enabled';
const TICK_INTERVAL_MS = 100;

export interface ActiveFocusTimerSession {
  habitId: string | null;
  habitTitle: string;
  mode: FocusTimerMode;
  state: FocusTimerState;
  targetSeconds: number;
  elapsedSeconds: number;
  elapsedMs?: number;
  pomodoroPhase: 'Focus' | 'Break';
  pomodoroFocusMinutes: number;
  pomodoroBreakMinutes: number;
  wakeLockActive: boolean;
}

@Service()
export class FocusTimerService {
  private readonly destroyRef = inject(DestroyRef);

  private intervalId: ReturnType<typeof setInterval> | null = null;
  private wakeLockSentinel: { release: () => Promise<void> } | null = null;
  private accumulatedMs = 0;
  private runStartedAtMs: number | null = null;

  private audioCtx: AudioContext | null = null;
  private chimeAudio: HTMLAudioElement | null = null;
  private chimeAudioUnlocked = false;
  private chimeAudioPriming = false;
  private chimePlaybackRequested = false;
  private silentWavUri: string | null = null;
  private chimeWavUri: string | null = null;

  readonly session = signal<ActiveFocusTimerSession | null>(null);
  readonly soundEnabled = signal<boolean>(this.loadSoundPreference());

  readonly isActive = computed(() => {
    const s = this.session();
    return s !== null && s.state !== 'idle';
  });

  readonly remainingSeconds = computed(() => {
    const s = this.session();
    if (!s || s.mode === 'Stopwatch') {
      return s?.elapsedSeconds ?? 0;
    }
    return Math.max(0, s.targetSeconds - s.elapsedSeconds);
  });

  readonly formattedClock = computed(() => {
    const secs = this.remainingSeconds();
    const mins = Math.floor(secs / 60);
    const rem = secs % 60;
    return `${String(mins).padStart(2, '0')}:${String(rem).padStart(2, '0')}`;
  });

  readonly progressPercent = computed(() => {
    const s = this.session();
    if (!s || s.mode === 'Stopwatch' || s.targetSeconds <= 0) {
      return 0;
    }
    const elapsedMs = s.elapsedMs ?? s.elapsedSeconds * 1000;
    return Math.min(100, Math.max(0, (elapsedMs / (s.targetSeconds * 1000)) * 100));
  });

  private readonly visibilityHandler = () => {
    if (
      typeof document !== 'undefined' &&
      document.visibilityState === 'visible' &&
      this.session()?.state === 'running'
    ) {
      this.syncElapsedFromClock();
      void this.acquireWakeLock();
    }
  };

  constructor() {
    if (typeof document !== 'undefined') {
      document.addEventListener('visibilitychange', this.visibilityHandler);
    }

    this.destroyRef.onDestroy(() => {
      this.clearTicker();
      void this.releaseWakeLock();
      this.teardownAudio();
      if (typeof document !== 'undefined') {
        document.removeEventListener('visibilitychange', this.visibilityHandler);
      }
    });
  }

  startSession(options: {
    habitId?: string | null;
    habitTitle: string;
    mode: FocusTimerMode;
    durationMinutes?: number;
    pomodoroFocusMinutes?: number;
    pomodoroBreakMinutes?: number;
  }): void {
    this.clearTicker();
    this.accumulatedMs = 0;
    this.runStartedAtMs = Date.now();

    const focusMins = options.pomodoroFocusMinutes ?? 25;
    const breakMins = options.pomodoroBreakMinutes ?? 5;
    const durationMins = options.mode === 'Pomodoro' ? focusMins : (options.durationMinutes ?? 20);
    const targetSeconds = options.mode === 'Stopwatch' ? 0 : Math.max(60, durationMins * 60);

    this.session.set({
      habitId: options.habitId ?? null,
      habitTitle: options.habitTitle,
      mode: options.mode,
      state: 'running',
      targetSeconds,
      elapsedSeconds: 0,
      elapsedMs: 0,
      pomodoroPhase: 'Focus',
      pomodoroFocusMinutes: focusMins,
      pomodoroBreakMinutes: breakMins,
      wakeLockActive: false,
    });

    this.unlockAudio();
    this.startTicker();
    void this.acquireWakeLock();
  }

  pause(): void {
    const s = this.session();
    if (!s || s.state !== 'running') {
      return;
    }
    const elapsedMs = this.computeCurrentElapsedMs();
    this.accumulatedMs = elapsedMs;
    this.runStartedAtMs = null;
    this.clearTicker();
    this.session.set({
      ...s,
      elapsedMs,
      elapsedSeconds: Math.floor(elapsedMs / 1000),
      state: 'paused',
    });
    void this.releaseWakeLock();
  }

  resume(): void {
    const s = this.session();
    if (!s || s.state !== 'paused') {
      return;
    }
    this.accumulatedMs = s.elapsedMs ?? s.elapsedSeconds * 1000;
    this.runStartedAtMs = Date.now();
    this.session.set({ ...s, state: 'running' });
    this.unlockAudio();
    this.startTicker();
    void this.acquireWakeLock();
  }

  reset(): void {
    const s = this.session();
    if (!s) {
      return;
    }
    this.clearTicker();
    this.accumulatedMs = 0;
    this.runStartedAtMs = null;
    this.session.set({
      ...s,
      state: 'paused',
      elapsedMs: 0,
      elapsedSeconds: 0,
    });
    void this.releaseWakeLock();
  }

  addMinutes(minutes: number): void {
    const s = this.session();
    if (!s || s.mode === 'Stopwatch') {
      return;
    }
    const nextTarget = Math.max(60, s.targetSeconds + minutes * 60);
    const wasCompleted = s.state === 'completed';

    if (wasCompleted) {
      this.accumulatedMs = s.elapsedMs ?? s.elapsedSeconds * 1000;
      this.runStartedAtMs = Date.now();
    } else if (s.state === 'running') {
      this.syncElapsedFromClock();
    }

    const latest = this.session() ?? s;
    this.session.set({
      ...latest,
      targetSeconds: nextTarget,
      state: wasCompleted ? 'running' : latest.state,
    });
    if (wasCompleted) {
      this.unlockAudio();
      this.startTicker();
      void this.acquireWakeLock();
    }
  }

  stopAndClear(): void {
    this.clearTicker();
    this.accumulatedMs = 0;
    this.runStartedAtMs = null;
    this.session.set(null);
    void this.releaseWakeLock();
  }

  toggleSound(): void {
    const next = !this.soundEnabled();
    this.soundEnabled.set(next);
    this.persistSoundPreference(next);
    if (next) {
      this.unlockAudio();
    }
  }

  testSound(): void {
    this.unlockAudio(false);
    this.playCompletionChime(true);
  }

  private computeCurrentElapsedMs(): number {
    if (this.runStartedAtMs === null) {
      return this.accumulatedMs;
    }
    return this.accumulatedMs + Math.max(0, Date.now() - this.runStartedAtMs);
  }

  private syncElapsedFromClock(): void {
    const current = this.session();
    if (!current || current.state !== 'running') {
      return;
    }

    const totalElapsedMs = this.computeCurrentElapsedMs();
    const targetMs = current.targetSeconds * 1000;

    if (current.mode !== 'Stopwatch' && totalElapsedMs >= targetMs) {
      if (current.mode === 'Pomodoro' && current.pomodoroPhase === 'Focus') {
        this.accumulatedMs = 0;
        this.runStartedAtMs = Date.now();
        this.playCompletionChime();
        this.session.set({
          ...current,
          pomodoroPhase: 'Break',
          targetSeconds: current.pomodoroBreakMinutes * 60,
          elapsedMs: 0,
          elapsedSeconds: 0,
        });
        return;
      }

      this.clearTicker();
      this.accumulatedMs = targetMs;
      this.runStartedAtMs = null;
      this.playCompletionChime();
      this.session.set({
        ...current,
        elapsedMs: targetMs,
        elapsedSeconds: current.targetSeconds,
        state: 'completed',
      });
      void this.releaseWakeLock();
      return;
    }

    this.session.set({
      ...current,
      elapsedMs: totalElapsedMs,
      elapsedSeconds: Math.floor(totalElapsedMs / 1000),
    });
  }

  private startTicker(): void {
    this.clearTicker();
    this.intervalId = setInterval(() => this.syncElapsedFromClock(), TICK_INTERVAL_MS);
  }

  private clearTicker(): void {
    if (this.intervalId !== null) {
      clearInterval(this.intervalId);
      this.intervalId = null;
    }
  }

  private async acquireWakeLock(): Promise<void> {
    if (typeof navigator === 'undefined') {
      return;
    }
    const nav = navigator as Navigator & {
      wakeLock?: { request: (type: 'screen') => Promise<{ release: () => Promise<void> }> };
    };
    if (!nav.wakeLock) {
      return;
    }
    try {
      this.wakeLockSentinel = await nav.wakeLock.request('screen');
      const current = this.session();
      if (current) {
        this.session.set({ ...current, wakeLockActive: true });
      }
    } catch {
      // Wake lock optional in headless or restricted contexts
    }
  }

  private async releaseWakeLock(): Promise<void> {
    const sentinel = this.wakeLockSentinel;
    this.wakeLockSentinel = null;
    if (sentinel) {
      try {
        await sentinel.release();
      } catch {
        // Ignore
      }
    }
    const current = this.session();
    if (current && current.wakeLockActive) {
      this.session.set({ ...current, wakeLockActive: false });
    }
  }

  private unlockAudio(primeAudioElement = true): void {
    if (typeof window === 'undefined') {
      return;
    }

    // 1. Unlock Web Audio API cleanly within user gesture
    const ctx = this.ensureAudioContext();
    if (ctx) {
      try {
        if (ctx.state === 'suspended') {
          void ctx.resume().catch(() => undefined);
        }
        const buffer = ctx.createBuffer?.(1, 1, 22050);
        if (buffer) {
          const source = ctx.createBufferSource();
          source.buffer = buffer;
          source.connect(ctx.destination);
          source.start(0);
        }
      } catch {
        // Ignore Web Audio unlock failures
      }
    }

    // 2. Unlock unmuted HTML5 <audio> via silent 10ms WAV so iOS plays chime even with mute switch on
    if (
      primeAudioElement &&
      !this.chimeAudioUnlocked &&
      !this.chimeAudioPriming &&
      typeof Audio !== 'undefined'
    ) {
      try {
        const audio = this.ensureChimeAudio();
        if (!audio) {
          return;
        }
        this.chimeAudioPriming = true;
        this.chimePlaybackRequested = false;
        audio.preload = 'auto';
        audio.src = this.getSilentWavUri();
        const playResult = audio.play();
        if (playResult && typeof playResult.then === 'function') {
          void playResult
            .then(() => {
              this.chimeAudioPriming = false;
              this.chimeAudioUnlocked = true;
              if (!this.chimePlaybackRequested) {
                audio.pause();
                audio.currentTime = 0;
                audio.src = this.getChimeWavUri();
                audio.load?.();
              }
            })
            .catch(() => {
              this.chimeAudioPriming = false;
            });
        } else {
          this.chimeAudioPriming = false;
          this.chimeAudioUnlocked = true;
          audio.pause?.();
          audio.src = this.getChimeWavUri();
        }
      } catch {
        this.chimeAudioPriming = false;
      }
    }
  }

  private playCompletionChime(force = false): void {
    if ((!force && !this.soundEnabled()) || typeof window === 'undefined') {
      return;
    }

    if (typeof navigator !== 'undefined' && typeof navigator.vibrate === 'function') {
      try {
        navigator.vibrate([180, 90, 180, 90, 260]);
      } catch {
        // Ignore vibration failures
      }
    }

    this.chimePlaybackRequested = true;
    const audio = this.ensureChimeAudio();
    if (audio) {
      try {
        audio.pause?.();
        audio.src = this.getChimeWavUri();
        audio.currentTime = 0;
        const playResult = audio.play();
        if (playResult && typeof playResult.then === 'function') {
          void playResult
            .then(() => {
              this.chimeAudioUnlocked = true;
            })
            .catch(() => {
              this.playWebAudioFallback();
            });
          return;
        }
        return;
      } catch {
        // Fall through to Web Audio fallback
      }
    }

    this.playWebAudioFallback();
  }

  private playWebAudioFallback(): void {
    const ctx = this.ensureAudioContext();
    if (!ctx) {
      return;
    }
    try {
      if (ctx.state === 'suspended' && typeof ctx.resume === 'function') {
        void ctx
          .resume()
          .then(() => playWebAudioCompletionChime(ctx))
          .catch(() => undefined);
      } else {
        playWebAudioCompletionChime(ctx);
      }
    } catch {
      // Ignore audio failures when blocked by browser policy
    }
  }

  private ensureAudioContext(): AudioContext | null {
    if (this.audioCtx) {
      return this.audioCtx;
    }
    if (typeof window === 'undefined') {
      return null;
    }
    const AudioCtx =
      window.AudioContext ??
      (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!AudioCtx) {
      return null;
    }
    try {
      this.audioCtx = new AudioCtx();
      return this.audioCtx;
    } catch {
      return null;
    }
  }

  private ensureChimeAudio(): HTMLAudioElement | null {
    if (this.chimeAudio) {
      return this.chimeAudio;
    }
    if (typeof Audio === 'undefined') {
      return null;
    }
    try {
      const audio = new Audio();
      audio.preload = 'auto';
      this.chimeAudio = audio;
      return audio;
    } catch {
      return null;
    }
  }

  private getSilentWavUri(): string {
    this.silentWavUri ??= createSilentWavDataUri();
    return this.silentWavUri;
  }

  private getChimeWavUri(): string {
    this.chimeWavUri ??= createCompletionChimeWavDataUri();
    return this.chimeWavUri;
  }

  private teardownAudio(): void {
    if (this.chimeAudio) {
      try {
        this.chimeAudio.pause?.();
      } catch {
        // Ignore
      }
      this.chimeAudio = null;
    }
    if (this.audioCtx) {
      try {
        void this.audioCtx.close?.();
      } catch {
        // Ignore
      }
      this.audioCtx = null;
    }
  }

  private loadSoundPreference(): boolean {
    try {
      if (typeof localStorage === 'undefined') {
        return true;
      }
      const raw = localStorage.getItem(SOUND_STORAGE_KEY);
      return raw === null ? true : raw !== 'false';
    } catch {
      return true;
    }
  }

  private persistSoundPreference(enabled: boolean): void {
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.setItem(SOUND_STORAGE_KEY, String(enabled));
      }
    } catch {
      // Ignore storage quota or disabled storage errors
    }
  }
}
