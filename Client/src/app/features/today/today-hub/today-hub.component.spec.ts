import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { TodayPlanDto } from '../../../core/models/coach.models';
import { AnalyticsService } from '../../../core/services/analytics/analytics.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { OfflineCheckInQueueService } from '../../../core/services/offline-queue/offline-check-in-queue.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { TodayService } from '../../../core/services/today/today.service';
import { TodayHubComponent } from './today-hub.component';

describe('TodayHubComponent', () => {
  let fixture: ComponentFixture<TodayHubComponent>;
  let component: TodayHubComponent;
  let getHeatmapSpy: ReturnType<typeof vi.fn>;
  let mockScheduleService: {
    scheduleChanged$: Subject<void>;
    getSchedule: ReturnType<typeof vi.fn>;
    resolveConflict: ReturnType<typeof vi.fn>;
    restoreIgnoredConflicts: ReturnType<typeof vi.fn>;
    notifyScheduleChanged: ReturnType<typeof vi.fn>;
  };

  const samplePlan: TodayPlanDto = {
    localDate: '2026-12-22',
    timeZoneId: 'America/Denver',
    checkIn: {
      id: 'ci-1',
      localDate: '2026-12-22',
      morningIntention: 'Focus on one deep block',
      morningEnergyPulse: 4,
      morningMoodPulse: 4,
      eveningReflection: null,
      eveningEnergyPulse: null,
      eveningMoodPulse: null,
      aiMorningBriefing: null,
      aiEveningBriefing: null,
      modifiedAt: null,
    },
    summary: {
      totalScheduledToday: 2,
      completedFullToday: 1,
      completedMinimumViableToday: 0,
      plannedSkipsToday: 0,
      slippedToday: 0,
      remainingToday: 1,
      neverMissTwiceCount: 0,
      averageConsistency30Day: 84,
    },
    neverMissTwiceHabits: [],
    routines: [],
    standaloneHabits: [],
    unscheduledActiveHabits: [],
    dueMilestones: [],
  };

  beforeEach(async () => {
    getHeatmapSpy = vi.fn().mockReturnValue(
      of({
        startDate: '2025-12-24',
        endDate: '2026-12-23',
        year: null,
        availableYears: [2026],
        includedHabitsCount: 2,
        includedGoalsCount: 1,
        cells: [
          {
            date: '2026-12-23',
            level: 'full',
            fullCount: 2,
            minimumViableCount: 0,
            plannedSkipCount: 0,
            slippedCount: 0,
            missedCount: 0,
            dueCount: 2,
            milestonesCompletedCount: 0,
          },
        ],
      }),
    );

    mockScheduleService = {
      scheduleChanged$: new Subject<void>(),
      getSchedule: vi.fn().mockReturnValue(
        of({
          startDate: '2026-12-22',
          endDate: '2026-12-22',
          timeZoneId: 'America/Denver',
          externalEvents: [],
          blocks: [],
          unplacedItems: [],
          conflictCount: 0,
          proposedCount: 0,
        }),
      ),
      resolveConflict: vi.fn().mockReturnValue(of({})),
      restoreIgnoredConflicts: vi.fn().mockReturnValue(of({})),
      notifyScheduleChanged: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [TodayHubComponent],
      providers: [
        provideRouter([]),
        {
          provide: TodayService,
          useValue: {
            todayRefresh$: new Subject<void>(),
            getTodayPlan: vi.fn().mockReturnValue(of(samplePlan)),
            upsertCheckIn: vi.fn().mockReturnValue(of(samplePlan.checkIn)),
          },
        },
        {
          provide: AnalyticsService,
          useValue: {
            getHeatmap: getHeatmapSpy,
          },
        },
        {
          provide: HabitsService,
          useValue: {
            habitsChanged$: new Subject<void>(),
            getHabits: vi.fn().mockReturnValue(of([])),
            recordLog: vi.fn(),
            deleteLog: vi.fn(),
            createHabit: vi.fn(),
            updateHabit: vi.fn(),
          },
        },
        {
          provide: GoalsService,
          useValue: {
            goalsChanged$: new Subject<void>(),
            getGoals: vi.fn().mockReturnValue(of([])),
            updateMilestone: vi.fn(),
          },
        },
        { provide: LifeAreasService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        { provide: RoutinesService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        {
          provide: ScheduleService,
          useValue: mockScheduleService,
        },
        {
          provide: CoachAiService,
          useValue: { getRitualBriefing: vi.fn() },
        },
        {
          provide: CoachRealtimeService,
          useValue: { events$: new Subject(), isConnected: signal(false) },
        },
        {
          provide: OfflineCheckInQueueService,
          useValue: {
            pendingCount: signal(0),
            isSyncing: signal(false),
            enqueueHabitLog: vi.fn(),
            enqueueDailyCheckIn: vi.fn(),
            flushPending: vi.fn(),
          },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(null) }) },
        },
        {
          provide: MatSnackBar,
          useValue: { open: vi.fn().mockReturnValue({ onAction: () => new Subject<void>() }) },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(TodayHubComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads Today plan summary and morning intention', () => {
    expect(component).toBeTruthy();
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('Today');
    expect(text).toContain('1 / 2');
    expect(text).toContain('1 remaining');
    expect(text).toContain('84%');
    expect(component['morningIntention']).toBe('Focus on one deep block');
  });

  it('shows date navigation and SOS Rescue without header New Habit or Focus Timer buttons', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-testid="today-date-nav-group"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="today-sos-btn"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="new-habit-btn"]')).toBeNull();
    expect(el.querySelector('[data-testid="today-timer-btn"]')).toBeNull();

    const goalsLink = el.querySelector('.empty-state-card a[href="/goals"]');
    expect(goalsLink).not.toBeNull();
    expect(goalsLink?.textContent).toContain('Go to Goals & Habits');
  });

  it('renders yearly consistency heatmap card with goal/habit scope and year selectors', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('[data-testid="today-heatmap-card"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="today-heatmap-scope-select"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="today-heatmap-year-select"]')).not.toBeNull();
    expect(getHeatmapSpy).toHaveBeenCalledWith(365, null, null, null);

    component['onTodayHeatmapScopeChange']('goal:goal-9');
    expect(getHeatmapSpy).toHaveBeenLastCalledWith(365, null, 'goal-9', null);

    component['onTodayHeatmapScopeChange']('habit:hab-3');
    component['onTodayHeatmapYearChange'](2025);
    expect(getHeatmapSpy).toHaveBeenLastCalledWith(365, 'hab-3', null, 2025);
  });

  it('ignores block conflict from Today timeline and displays Overlap allowed chip', () => {
    component['todaySchedule'].set({
      startDate: '2026-12-22',
      endDate: '2026-12-22',
      timeZoneId: 'America/Denver',
      externalEvents: [],
      blocks: [
        {
          id: 'b-today-1',
          habitId: 'h-1',
          habitTitle: 'Reading',
          routineStackId: null,
          routineStackName: null,
          goalMilestoneId: null,
          goalMilestoneTitle: null,
          title: 'Reading',
          notes: null,
          localDate: '2026-12-22',
          startUtc: '2026-12-22T20:00:00Z',
          endUtc: '2026-12-22T20:30:00Z',
          durationMinutes: 30,
          bufferMinutes: 5,
          status: 'ConflictDetected',
          hasConflict: true,
          conflictReason: 'Overlaps with "Personal Errand"',
          externalGoogleEventId: null,
          isMinimumViable: false,
          aiRationale: null,
          hasIgnoredConflicts: false,
        },
      ],
      unplacedItems: [],
      conflictCount: 1,
      proposedCount: 0,
    });
    fixture.detectChanges();

    const ignoreBtn = fixture.nativeElement.querySelector(
      '[data-testid="today-ignore-conflict-btn"]',
    ) as HTMLButtonElement | null;
    expect(ignoreBtn).toBeTruthy();
    ignoreBtn!.click();

    expect(mockScheduleService.resolveConflict).toHaveBeenCalledWith('b-today-1', {
      action: 'IgnoreConflict',
    });

    component['todaySchedule'].update((curr) =>
      curr
        ? {
            ...curr,
            conflictCount: 0,
            blocks: [
              {
                ...curr.blocks[0],
                status: 'Confirmed',
                hasConflict: false,
                conflictReason: null,
                hasIgnoredConflicts: true,
              },
            ],
          }
        : null,
    );
    fixture.detectChanges();

    const chip = fixture.nativeElement.querySelector(
      '[data-testid="today-overlap-allowed-chip"]',
    ) as HTMLElement | null;
    expect(chip?.textContent).toContain('Overlap allowed');
  });
});
