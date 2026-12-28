import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { TodayPlanDto } from '../../../core/models/coach.models';
import { AnalyticsService } from '../../../core/services/analytics/analytics.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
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
    completeBlock: ReturnType<typeof vi.fn>;
    notifyScheduleChanged: ReturnType<typeof vi.fn>;
  };

  const samplePlan: TodayPlanDto = {
    localDate: '2026-12-22',
    timeZoneId: 'America/Denver',
    summary: {
      totalScheduledToday: 2,
      completedFullToday: 1,
      completedMinimumViableToday: 0,
      plannedSkipsToday: 0,
      slippedToday: 0,
      remainingToday: 1,
      neverMissTwiceCount: 0,
      averageConsistency30Day: 84,
      totalAnytimeHabits: 0,
      completedAnytimeToday: 0,
    },
    neverMissTwiceHabits: [],
    routines: [],
    standaloneHabits: [],
    anytimeHabits: [],
    unscheduledActiveHabits: [],
    dueMilestones: [],
    activeGoals: [],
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
      completeBlock: vi
        .fn()
        .mockReturnValue(of({ id: 'b-today-1', title: 'Reading', status: 'Completed' })),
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
          },
        },
        {
          provide: CoachPreferencesService,
          useValue: {
            getPreferences: vi.fn().mockReturnValue(
              of({
                timeZoneId: 'America/Denver',
                activeDayStartLocal: '07:00',
                activeDayEndLocal: '22:00',
                quietHoursStartLocal: '22:30',
                quietHoursEndLocal: '06:30',
                energyPeakWindow: 'Morning',
                aiEnabled: true,
                personaPreset: 'SupportivePragmatic',
                personalContextNote: null,
                enableAtRiskNudgePush: true,
                enableCalendarConflictPush: true,
                enableWeeklyBriefPush: true,
                defaultBufferMinutes: 5,
                autoProposeScheduleEnabled: true,
                autoProposeHorizonDays: 7,
                autoProposeTimeLocal: '07:00',
                enableAutoProposePush: true,
                enableOverdueBlockReminders: true,
                overdueBlockGraceMinutes: 30,
                autoWeeklyBriefEnabled: true,
                lastAutoWeeklyBriefLocalDate: null,
                hasCompletedOnboarding: true,
              }),
            ),
            updatePreferences: vi.fn(),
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
          provide: CoachRealtimeService,
          useValue: { events$: new Subject(), isConnected: signal(false) },
        },
        {
          provide: OfflineCheckInQueueService,
          useValue: {
            pendingCount: signal(0),
            isSyncing: signal(false),
            enqueueHabitLog: vi.fn(),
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

  it('renders Yearly Consistency heatmap at top without top KPI summary cards or morning/evening ritual cards', () => {
    expect(component).toBeTruthy();
    const el: HTMLElement = fixture.nativeElement;
    const text = el.textContent;
    expect(text).toContain('Today');
    expect(el.querySelector('.kpi-strip')).toBeNull();
    expect(text).not.toContain('Scheduled Today');
    expect(text).not.toContain('Full vs. Min Viable');
    expect(text).not.toContain('Morning Plan');
    expect(text).not.toContain('Evening Reflection');
    expect(el.querySelector('[data-testid="today-goals-card"]')).not.toBeNull();

    const heatmapCard = el.querySelector('[data-testid="today-heatmap-card"]');
    const columnsEl = el.querySelector('.today-columns');
    expect(heatmapCard).not.toBeNull();
    expect(columnsEl).not.toBeNull();
    expect(
      heatmapCard!.compareDocumentPosition(columnsEl!) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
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

  it('shows date context banner when viewing a past date and allows collapsing heatmap', () => {
    component['actualTodayIso'].set('2026-12-23');
    component['selectedDate'].set('2026-12-22');
    fixture.detectChanges();

    const banner = fixture.nativeElement.querySelector(
      '[data-testid="today-date-context-banner"]',
    ) as HTMLElement | null;
    expect(banner?.textContent).toContain('Backfilling 2026-12-22');

    const collapseBtn = fixture.nativeElement.querySelector(
      '[data-testid="today-heatmap-collapse-btn"]',
    ) as HTMLButtonElement | null;
    expect(collapseBtn).toBeTruthy();
    collapseBtn!.click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="consistency-heatmap"]')).toBeNull();
  });
});
