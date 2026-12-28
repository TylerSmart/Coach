import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { HabitDto } from '../../../core/models/coach.models';
import { FocusTimerService } from '../../../core/services/focus-timer/focus-timer.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { TodayService } from '../../../core/services/today/today.service';
import { RoutineRunnerDialogComponent } from './routine-runner-dialog.component';

describe('RoutineRunnerDialogComponent', () => {
  let fixture: ComponentFixture<RoutineRunnerDialogComponent>;
  let component: RoutineRunnerDialogComponent;
  let mockHabitsService: {
    recordLog: ReturnType<typeof vi.fn>;
    notifyHabitsChanged: ReturnType<typeof vi.fn>;
  };

  const stepHabit: HabitDto = {
    id: 'h-1',
    goalId: null,
    goalTitle: null,
    lifeAreaId: null,
    lifeAreaName: null,
    lifeAreaIcon: null,
    lifeAreaColorToken: null,
    routineStackId: 'r-1',
    routineStackName: 'Morning Startup',
    routineOrder: 1,
    title: 'Hydrate 16oz',
    description: null,
    kind: 'Build',
    cadenceType: 'Daily',
    weekdaysMask: 127,
    timesPerWeekTarget: null,
    everyNDaysInterval: null,
    startDate: '2026-12-01',
    targetValue: null,
    targetUnit: null,
    minimumViableTitle: 'One sip',
    minimumViableTarget: null,
    maxAllowedValue: null,
    autoCleanMode: false,
    cueText: 'Counter',
    stackedAfterHabitId: null,
    stackedAfterHabitTitle: null,
    ifThenPlan: null,
    whyStatement: null,
    preferredWindowStartLocal: null,
    preferredWindowEndLocal: null,
    estimatedMinutes: 2,
    bufferMinutes: 0,
    autoScheduleEnabled: false,
    rampEnabled: false,
    rampStepDelta: null,
    rampIntervalWeeks: null,
    rampMaxTarget: null,
    isMutedForPush: false,
    isArchived: false,
    adherence: {
      rolling30DayConsistency: 90,
      rolling90DayConsistency: 85,
      habitStrength: 80,
      currentStreak: 5,
      bestStreak: 10,
      isNeverMissTwiceActive: false,
      lastRecordedStatus: null,
      lastCompletedDate: null,
      weeklyCompletedCount: 4,
      weeklyTargetCount: 7,
      isScheduledToday: true,
      isOnVacationToday: false,
      totalFullCount: 20,
      totalMinimumViableCount: 1,
      totalPlannedSkipCount: 0,
      totalSlipCount: 0,
      todayLog: null,
    },
    createdAt: '2026-12-01T00:00:00Z',
    modifiedAt: '2026-12-01T00:00:00Z',
  };

  beforeEach(async () => {
    mockHabitsService = {
      recordLog: vi.fn().mockReturnValue(of({ id: 'log-1' })),
      notifyHabitsChanged: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [RoutineRunnerDialogComponent],
      providers: [
        { provide: HabitsService, useValue: mockHabitsService },
        { provide: TodayService, useValue: { requestRefresh: vi.fn() } },
        {
          provide: FocusTimerService,
          useValue: {
            session: signal(null),
            isActive: signal(false),
            startSession: vi.fn(),
            stopAndClear: vi.fn(),
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        {
          provide: MAT_DIALOG_DATA,
          useValue: { routineName: 'Morning Startup', habits: [stepHabit] },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(RoutineRunnerDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('displays the current routine step and advances to finished state on completion', () => {
    expect(fixture.nativeElement.textContent).toContain('Hydrate 16oz');
    component['completeStep']('Full');

    expect(mockHabitsService.recordLog).toHaveBeenCalledWith(
      'h-1',
      expect.objectContaining({
        status: 'Full',
        durationSeconds: null,
      }),
    );
    expect(component['finished']()).toBe(true);
  });
});
