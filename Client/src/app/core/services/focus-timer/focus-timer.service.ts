import { DestroyRef, Service, computed, inject, signal } from '@angular/core';

export type FocusTimerMode = 'Countdown' | 'Stopwatch' | 'Pomodoro';
export type FocusTimerState = 'idle' | 'running' | 'paused' | 'completed';

export interface ActiveFocusTimerSession {
  habitId: string | null;
  habitTitle: string;
  mode: FocusTimerMode;
  state: FocusTimerState;
  targetSeconds: number;
  elapsedSeconds: number;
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

  readonly session = signal<ActiveFocusTimerSession | null>(null);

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
    return Math.min(100, Math.round((s.elapsedSeconds / s.targetSeconds) * 100));
  });

  private readonly visibilityHandler = () => {
    if (
      typeof document !== 'undefined' &&
      document.visibilityState === 'visible' &&
      this.session()?.state === 'running'
    ) {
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
      pomodoroPhase: 'Focus',
      pomodoroFocusMinutes: focusMins,
      pomodoroBreakMinutes: breakMins,
      wakeLockActive: false,
    });

    this.startTicker();
    void this.acquireWakeLock();
  }

  pause(): void {
    const s = this.session();
    if (!s || s.state !== 'running') {
      return;
    }
    this.clearTicker();
    this.session.set({ ...s, state: 'paused' });
    void this.releaseWakeLock();
  }

  resume(): void {
    const s = this.session();
    if (!s || s.state !== 'paused') {
      return;
    }
    this.session.set({ ...s, state: 'running' });
    this.startTicker();
    void this.acquireWakeLock();
  }

  reset(): void {
    const s = this.session();
    if (!s) {
      return;
    }
    this.clearTicker();
    this.session.set({
      ...s,
      state: 'paused',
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
    this.session.set({
      ...s,
      targetSeconds: nextTarget,
      state: s.state === 'completed' ? 'running' : s.state,
    });
    if (s.state === 'completed') {
      this.startTicker();
    }
  }

  stopAndClear(): void {
    this.clearTicker();
    this.session.set(null);
    void this.releaseWakeLock();
  }

  private startTicker(): void {
    this.clearTicker();
    this.intervalId = setInterval(() => {
      const current = this.session();
      if (!current || current.state !== 'running') {
        return;
      }

      const nextElapsed = current.elapsedSeconds + 1;
      if (current.mode !== 'Stopwatch' && nextElapsed >= current.targetSeconds) {
        if (current.mode === 'Pomodoro' && current.pomodoroPhase === 'Focus') {
          this.playCompletionChime();
          this.session.set({
            ...current,
            pomodoroPhase: 'Break',
            targetSeconds: current.pomodoroBreakMinutes * 60,
            elapsedSeconds: 0,
          });
          return;
        }

        this.clearTicker();
        this.playCompletionChime();
        this.session.set({
          ...current,
          elapsedSeconds: current.targetSeconds,
          state: 'completed',
        });
        void this.releaseWakeLock();
        return;
      }

      this.session.set({ ...current, elapsedSeconds: nextElapsed });
    }, 1000);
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

  private playCompletionChime(): void {
    if (typeof window === 'undefined') {
      return;
    }
    const AudioCtx =
      window.AudioContext ??
      (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!AudioCtx) {
      return;
    }
    try {
      const ctx = new AudioCtx();
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'sine';
      osc.frequency.setValueAtTime(523.25, ctx.currentTime);
      osc.frequency.exponentialRampToValueAtTime(783.99, ctx.currentTime + 0.18);
      gain.gain.setValueAtTime(0.08, ctx.currentTime);
      gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + 0.55);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start();
      osc.stop(ctx.currentTime + 0.6);
    } catch {
      // Ignore audio failures when blocked by autoplay policy
    }
  }
}
