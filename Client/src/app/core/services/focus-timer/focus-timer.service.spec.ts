import { TestBed } from '@angular/core/testing';
import { createCompletionChimeWavDataUri, createSilentWavDataUri } from './focus-timer-sound';
import { FocusTimerService } from './focus-timer.service';

describe('FocusTimerService', () => {
  let service: FocusTimerService;

  beforeEach(() => {
    vi.useFakeTimers();
    try {
      localStorage.removeItem('coach_focus_timer_sound_enabled');
    } catch {
      // Ignore
    }
    TestBed.configureTestingModule({
      providers: [FocusTimerService],
    });
    service = TestBed.inject(FocusTimerService);
  });

  afterEach(() => {
    service.stopAndClear();
    vi.useRealTimers();
  });

  it('starts a countdown session, advances elapsed seconds, pauses, and resets cleanly', () => {
    expect(service.isActive()).toBe(false);

    service.startSession({
      habitId: 'h-1',
      habitTitle: 'Deep Reading',
      mode: 'Countdown',
      durationMinutes: 10,
    });

    expect(service.isActive()).toBe(true);
    expect(service.formattedClock()).toBe('10:00');
    expect(service.progressPercent()).toBe(0);

    vi.advanceTimersByTime(60_000);
    expect(service.session()?.elapsedSeconds).toBe(60);
    expect(service.formattedClock()).toBe('09:00');
    expect(service.progressPercent()).toBe(10);

    service.pause();
    expect(service.session()?.state).toBe('paused');
    vi.advanceTimersByTime(30_000);
    expect(service.session()?.elapsedSeconds).toBe(60);

    service.resume();
    expect(service.session()?.state).toBe('running');
    vi.advanceTimersByTime(30_000);
    expect(service.session()?.elapsedSeconds).toBe(90);

    service.stopAndClear();
    expect(service.isActive()).toBe(false);
    expect(service.session()).toBeNull();
  });

  it('supports Pomodoro transitions between focus and break phases', () => {
    service.startSession({
      habitTitle: 'Write Spec',
      mode: 'Pomodoro',
      pomodoroFocusMinutes: 1,
      pomodoroBreakMinutes: 1,
    });

    expect(service.session()?.pomodoroPhase).toBe('Focus');
    vi.advanceTimersByTime(60_000);
    expect(service.session()?.pomodoroPhase).toBe('Break');
    expect(service.session()?.elapsedSeconds).toBe(0);
  });

  it('updates fractional progressPercent continuously on longer sessions', () => {
    service.startSession({
      habitTitle: '20m Study',
      mode: 'Countdown',
      durationMinutes: 20,
    });

    vi.advanceTimersByTime(1_000);
    expect(service.progressPercent()).toBeCloseTo((1 / 1200) * 100, 3);

    vi.advanceTimersByTime(1_500);
    expect(service.progressPercent()).toBeCloseTo((2.5 / 1200) * 100, 3);
  });

  it('catches up elapsed time from wall clock on visibilitychange', () => {
    service.startSession({
      habitTitle: 'Morning Run',
      mode: 'Countdown',
      durationMinutes: 2,
    });

    vi.setSystemTime(new Date(Date.now() + 30_000));
    document.dispatchEvent(new Event('visibilitychange'));

    expect(service.session()?.elapsedSeconds).toBe(30);
    expect(service.formattedClock()).toBe('01:30');
  });

  it('unlocks audio on start, plays completion chime when finished, and respects mute toggle', async () => {
    const playCalls: string[] = [];
    let currentSrc = '';

    class MockAudio {
      preload = '';
      currentTime = 0;
      get src(): string {
        return currentSrc;
      }
      set src(val: string) {
        currentSrc = val;
      }
      play = vi.fn(() => {
        playCalls.push(currentSrc);
        return Promise.resolve();
      });
      pause = vi.fn();
      load = vi.fn();
    }

    const originalAudio = globalThis.Audio;
    (globalThis as unknown as { Audio: typeof MockAudio }).Audio = MockAudio;

    try {
      const silentUri = createSilentWavDataUri();
      const chimeUri = createCompletionChimeWavDataUri();

      service.startSession({
        habitTitle: 'Meditate',
        mode: 'Countdown',
        durationMinutes: 1,
      });
      await Promise.resolve();

      // Starting unlocks <audio> silently with the 10ms blank WAV
      expect(playCalls).toHaveLength(1);
      expect(playCalls[0]).toBe(silentUri);

      vi.advanceTimersByTime(60_000);
      await Promise.resolve();

      expect(service.session()?.state).toBe('completed');
      expect(playCalls).toHaveLength(2);
      expect(playCalls[1]).toBe(chimeUri);

      // Mute sound -> completion does not play chime
      service.toggleSound();
      expect(service.soundEnabled()).toBe(false);

      service.startSession({
        habitTitle: 'Meditate Again',
        mode: 'Countdown',
        durationMinutes: 1,
      });
      vi.advanceTimersByTime(60_000);
      await Promise.resolve();

      expect(playCalls).toHaveLength(2);

      // Explicit testSound always plays
      service.testSound();
      expect(playCalls).toHaveLength(3);
      expect(playCalls[2]).toBe(chimeUri);
    } finally {
      globalThis.Audio = originalAudio;
    }
  });

  it('generates valid RIFF/WAVE base64 data URIs for silent and chime audio', () => {
    const silent = createSilentWavDataUri();
    const chime = createCompletionChimeWavDataUri();

    expect(silent.startsWith('data:audio/wav;base64,')).toBe(true);
    expect(chime.startsWith('data:audio/wav;base64,')).toBe(true);

    const silentBin = atob(silent.slice('data:audio/wav;base64,'.length));
    const chimeBin = atob(chime.slice('data:audio/wav;base64,'.length));

    expect(silentBin.slice(0, 4)).toBe('RIFF');
    expect(silentBin.slice(8, 12)).toBe('WAVE');
    expect(chimeBin.slice(0, 4)).toBe('RIFF');
    expect(chimeBin.slice(8, 12)).toBe('WAVE');
    expect(chimeBin.length).toBeGreaterThan(silentBin.length);
  });
});
