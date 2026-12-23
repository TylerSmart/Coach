import { TestBed } from '@angular/core/testing';
import { FocusTimerService } from './focus-timer.service';

describe('FocusTimerService', () => {
  let service: FocusTimerService;

  beforeEach(() => {
    vi.useFakeTimers();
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
});
