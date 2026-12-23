import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { FocusTimerService } from '../../../core/services/focus-timer/focus-timer.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { TodayService } from '../../../core/services/today/today.service';
import { FocusTimerDialogComponent } from './focus-timer-dialog.component';

describe('FocusTimerDialogComponent', () => {
  let fixture: ComponentFixture<FocusTimerDialogComponent>;
  let component: FocusTimerDialogComponent;
  let mockTimerService: {
    session: ReturnType<typeof signal>;
    isActive: ReturnType<typeof signal>;
    formattedClock: ReturnType<typeof signal>;
    progressPercent: ReturnType<typeof signal>;
    startSession: ReturnType<typeof vi.fn>;
    pause: ReturnType<typeof vi.fn>;
    resume: ReturnType<typeof vi.fn>;
    stopAndClear: ReturnType<typeof vi.fn>;
  };
  let mockHabitsService: {
    recordLog: ReturnType<typeof vi.fn>;
    notifyHabitsChanged: ReturnType<typeof vi.fn>;
  };
  let mockTodayService: { requestRefresh: ReturnType<typeof vi.fn> };
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockTimerService = {
      session: signal({
        habitId: 'h-1',
        habitTitle: 'Deep Work',
        mode: 'Countdown',
        state: 'running',
        targetSeconds: 1200,
        elapsedSeconds: 300,
        pomodoroPhase: 'Focus',
        pomodoroFocusMinutes: 25,
        pomodoroBreakMinutes: 5,
        wakeLockActive: false,
      }),
      isActive: signal(true),
      formattedClock: signal('15:00'),
      progressPercent: signal(25),
      startSession: vi.fn(),
      pause: vi.fn(),
      resume: vi.fn(),
      stopAndClear: vi.fn(),
    };
    mockHabitsService = {
      recordLog: vi.fn().mockReturnValue(of({ id: 'log-1' })),
      notifyHabitsChanged: vi.fn(),
    };
    mockTodayService = { requestRefresh: vi.fn() };
    mockDialogRef = { close: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [FocusTimerDialogComponent],
      providers: [
        { provide: FocusTimerService, useValue: mockTimerService },
        { provide: HabitsService, useValue: mockHabitsService },
        { provide: TodayService, useValue: mockTodayService },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        { provide: MatDialogRef, useValue: mockDialogRef },
        {
          provide: MAT_DIALOG_DATA,
          useValue: {
            title: 'Deep Work',
            defaultMinutes: 20,
            habit: { id: 'h-1', title: 'Deep Work', kind: 'Build' },
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(FocusTimerDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('starts focus sessions and logs duration when finished', () => {
    component['startOrSwitch']();
    expect(mockTimerService.startSession).toHaveBeenCalled();

    component['finishAndLog']('Full');
    expect(mockHabitsService.recordLog).toHaveBeenCalledWith('h-1', {
      status: 'Full',
      durationSeconds: 300,
      loggedValue: null,
    });
    expect(mockTimerService.stopAndClear).toHaveBeenCalled();
    expect(mockDialogRef.close).toHaveBeenCalledWith(true);
  });
});
