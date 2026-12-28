import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import { GoalDto, HabitDto } from '../../../core/models/coach.models';
import { AccountService } from '../../../core/services/account/account.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { TodayService } from '../../../core/services/today/today.service';
import { GlobalSearchDialogComponent } from './global-search-dialog.component';

describe('GlobalSearchDialogComponent', () => {
  let component: GlobalSearchDialogComponent;
  let fixture: ComponentFixture<GlobalSearchDialogComponent>;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };
  let mockDialog: { open: ReturnType<typeof vi.fn> };
  let mockHabitsService: {
    getHabits: ReturnType<typeof vi.fn>;
    createHabit: ReturnType<typeof vi.fn>;
    recordLog: ReturnType<typeof vi.fn>;
    notifyHabitsChanged: ReturnType<typeof vi.fn>;
  };
  let mockGoalsService: {
    getGoals: ReturnType<typeof vi.fn>;
    notifyGoalsChanged: ReturnType<typeof vi.fn>;
  };
  let mockScheduleService: {
    proposeSchedule: ReturnType<typeof vi.fn>;
    notifyScheduleChanged: ReturnType<typeof vi.fn>;
  };
  let mockTodayService: {
    requestRefresh: ReturnType<typeof vi.fn>;
  };
  let mockThemeService: { openThemeSettingsDialog: ReturnType<typeof vi.fn> };
  let mockAccountService: { openAccountSettingsDialog: ReturnType<typeof vi.fn> };

  const sampleHabits: HabitDto[] = [
    {
      id: 'h-1',
      goalId: 'g-1',
      goalTitle: 'Run Half Marathon',
      lifeAreaId: null,
      lifeAreaName: 'Health & Energy',
      lifeAreaIcon: 'directions_run',
      lifeAreaColorToken: 'primary',
      routineStackId: null,
      routineStackName: null,
      routineOrder: null,
      title: 'Morning Mobility Warmup',
      description: 'Ten minutes of hip and ankle mobility',
      kind: 'Build',
      cadenceType: 'Daily',
      weekdaysMask: null,
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      startDate: '2026-12-01',
      targetValue: null,
      targetUnit: null,
      minimumViableTitle: '2 minutes of stretching',
      minimumViableTarget: null,
      maxAllowedValue: null,
      autoCleanMode: false,
      cueText: 'Right after brewing coffee',
      stackedAfterHabitId: null,
      stackedAfterHabitTitle: null,
      ifThenPlan: 'If sore, do gentle foam rolling.',
      whyStatement: 'Keep joints resilient',
      preferredWindowStartLocal: '07:00',
      preferredWindowEndLocal: '08:00',
      estimatedMinutes: 10,
      bufferMinutes: 5,
      autoScheduleEnabled: false,
      rampEnabled: false,
      rampStepDelta: null,
      rampIntervalWeeks: null,
      rampMaxTarget: null,
      isMutedForPush: false,
      isArchived: false,
      adherence: {
        rolling30DayConsistency: 85,
        rolling90DayConsistency: 80,
        habitStrength: 76,
        currentStreak: 4,
        bestStreak: 9,
        isNeverMissTwiceActive: false,
        lastRecordedStatus: 'Full',
        lastCompletedDate: '2026-12-21',
        weeklyCompletedCount: 4,
        weeklyTargetCount: 7,
        isScheduledToday: true,
        isOnVacationToday: false,
        totalFullCount: 20,
        totalMinimumViableCount: 2,
        totalPlannedSkipCount: 1,
        totalSlipCount: 0,
        todayLog: null,
      },
      createdAt: '2026-12-01T00:00:00Z',
      modifiedAt: '2026-12-01T00:00:00Z',
    },
  ];

  const sampleGoals: GoalDto[] = [
    {
      id: 'g-1',
      lifeAreaId: null,
      lifeAreaName: 'Health & Energy',
      lifeAreaIcon: 'directions_run',
      lifeAreaColorToken: 'primary',
      title: 'Run Half Marathon',
      description: 'Finish sub-2hr half marathon comfortably',
      whyStatement: 'Build lasting aerobic fitness',
      status: 'Active',
      targetDate: '2027-04-15',
      targetValue: 200,
      targetUnit: 'miles',
      currentValue: 42,
      sortOrder: 0,
      totalMilestoneCount: 0,
      completedMilestoneCount: 0,
      progressPercent: 21,
      milestones: [],
      linkedHabits: [],
      createdAt: '2026-12-01T00:00:00Z',
      modifiedAt: '2026-12-01T00:00:00Z',
    },
  ];

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    mockDialog = {
      open: vi.fn().mockReturnValue({ afterClosed: () => of(undefined) }),
    };
    mockHabitsService = {
      getHabits: vi.fn().mockReturnValue(of(sampleHabits)),
      createHabit: vi.fn(),
      recordLog: vi.fn().mockReturnValue(of({ id: 'log-1', status: 'Full' })),
      notifyHabitsChanged: vi.fn(),
    };
    mockGoalsService = {
      getGoals: vi.fn().mockReturnValue(of(sampleGoals)),
      notifyGoalsChanged: vi.fn(),
    };
    mockScheduleService = {
      proposeSchedule: vi.fn().mockReturnValue(of({ blocks: [] })),
      notifyScheduleChanged: vi.fn(),
    };
    mockTodayService = {
      requestRefresh: vi.fn(),
    };
    mockThemeService = { openThemeSettingsDialog: vi.fn() };
    mockAccountService = { openAccountSettingsDialog: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [GlobalSearchDialogComponent],
      providers: [
        provideRouter([]),
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MatDialog, useValue: mockDialog },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        { provide: HabitsService, useValue: mockHabitsService },
        { provide: GoalsService, useValue: mockGoalsService },
        { provide: ScheduleService, useValue: mockScheduleService },
        { provide: TodayService, useValue: mockTodayService },
        { provide: ThemeService, useValue: mockThemeService },
        { provide: AccountService, useValue: mockAccountService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GlobalSearchDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads habits and goals and displays quick actions and results', () => {
    expect(component).toBeTruthy();
    expect(mockHabitsService.getHabits).toHaveBeenCalled();
    expect(mockGoalsService.getGoals).toHaveBeenCalled();

    const text = fixture.nativeElement.textContent;
    expect(text).toContain('New Habit');
    expect(text).toContain('Morning Mobility Warmup');
    expect(text).toContain('Run Half Marathon');
  });

  it('filters quick actions, habits, and goals by query and shows empty state when unmatched', () => {
    component['searchControl'].setValue('Mobility');
    fixture.detectChanges();

    const hits = fixture.nativeElement.querySelectorAll('[data-testid="global-search-hit"]');
    expect(hits.length).toBe(1);
    expect(hits[0].textContent).toContain('Morning Mobility Warmup');
    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="global-search-quick-action"]').length,
    ).toBe(0);

    component['searchControl'].setValue('NonexistentTokenXYZ');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.empty-state')?.textContent).toContain(
      'NonexistentTokenXYZ',
    );
  });

  it('supports keyboard arrow navigation and activating Today Hub quick action', () => {
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component['searchControl'].setValue('Today Hub');
    fixture.detectChanges();

    component.onEnter(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(mockDialogRef.close).toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(['/today']);
  });

  it('supports done command prefix, inline quick-log, and goal highlight navigation', () => {
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component['searchControl'].setValue('done Mobility');
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelectorAll('[data-testid="global-search-quick-action"]').length,
    ).toBe(0);
    const doneBtn = fixture.nativeElement.querySelector(
      '[data-testid="palette-log-done"]',
    ) as HTMLButtonElement | null;
    expect(doneBtn).toBeTruthy();
    doneBtn!.click();

    expect(mockHabitsService.recordLog).toHaveBeenCalledWith(
      'h-1',
      expect.objectContaining({ status: 'Full' }),
    );
    expect(mockHabitsService.notifyHabitsChanged).toHaveBeenCalled();
    expect(mockTodayService.requestRefresh).toHaveBeenCalled();

    component['searchControl'].setValue('Half Marathon');
    fixture.detectChanges();
    const goalHit = component['matchedItems']().find((i) => i.type === 'goal');
    expect(goalHit).toBeTruthy();
    component.selectResult(goalHit!);
    expect(router.navigate).toHaveBeenCalledWith(['/goals'], {
      queryParams: { highlight: 'g-1' },
    });
  });
});
