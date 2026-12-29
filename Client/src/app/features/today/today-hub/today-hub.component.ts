import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { toDateOnly } from '../../../core/api/iso-date';
import {
  ConflictResolutionAction,
  ConsistencyHeatmapDto,
  DayScheduleDto,
  ExternalCalendarEventDto,
  GoalDto,
  GoalMilestoneDto,
  HabitDto,
  HabitLogDto,
  HabitLogStatus,
  LifeAreaDto,
  RoutineStackDto,
  ScheduledBlockDto,
  ShareInvitationDto,
  TodayMilestoneItemDto,
  TodayPlanDto,
  TodayRoutineGroupDto,
  UserCoachPreferencesDto,
} from '../../../core/models/coach.models';
import {
  AnalyticsService,
  parseAnalyticsScope,
} from '../../../core/services/analytics/analytics.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { OfflineCheckInQueueService } from '../../../core/services/offline-queue/offline-check-in-queue.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { TodayService } from '../../../core/services/today/today.service';
import { ConsistencyHeatmapComponent } from '../../analytics/consistency-heatmap/consistency-heatmap.component';
import { GoalDialogComponent, GoalDialogData } from '../../goals/goal-dialog/goal-dialog.component';
import {
  HabitDialogComponent,
  HabitDialogData,
} from '../../goals/habit-dialog/habit-dialog.component';
import {
  ShareItemDialogComponent,
  ShareItemDialogData,
} from '../../goals/share-item-dialog/share-item-dialog.component';
import { AnytimeHabitRowComponent } from '../anytime-habit-row/anytime-habit-row.component';
import { FocusTimerDialogComponent } from '../focus-timer-dialog/focus-timer-dialog.component';
import { HabitCheckInCardComponent } from '../habit-check-in-card/habit-check-in-card.component';
import { OnboardingSetupCardComponent } from '../onboarding-setup-card/onboarding-setup-card.component';
import { RoutineRunnerDialogComponent } from '../routine-runner-dialog/routine-runner-dialog.component';
import {
  SlipLogDialogComponent,
  SlipLogDialogResult,
} from '../slip-log-dialog/slip-log-dialog.component';
import { SosRescueDialogComponent } from '../sos-rescue-dialog/sos-rescue-dialog.component';
import { TodayGoalsCardComponent } from '../today-goals-card/today-goals-card.component';

export type TodayTimelineEntry =
  | {
      key: string;
      kind: 'block';
      sortMs: number;
      isAllDay: boolean;
      isNow: boolean;
      block: ScheduledBlockDto;
    }
  | {
      key: string;
      kind: 'external';
      sortMs: number;
      isAllDay: boolean;
      isNow: boolean;
      event: ExternalCalendarEventDto;
    };

@Component({
  selector: 'app-today-hub',
  imports: [
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
    ConsistencyHeatmapComponent,
    HabitCheckInCardComponent,
    AnytimeHabitRowComponent,
    OnboardingSetupCardComponent,
    TodayGoalsCardComponent,
  ],
  templateUrl: './today-hub.component.html',
  styleUrl: './today-hub.component.scss',
})
export class TodayHubComponent implements OnInit {
  private readonly todayService = inject(TodayService);
  private readonly analyticsService = inject(AnalyticsService);
  private readonly preferencesService = inject(CoachPreferencesService);
  private readonly habitsService = inject(HabitsService);
  private readonly goalsService = inject(GoalsService);
  private readonly lifeAreasService = inject(LifeAreasService);
  private readonly routinesService = inject(RoutinesService);
  private readonly scheduleService = inject(ScheduleService);
  private readonly realtimeService = inject(CoachRealtimeService);
  private readonly sharingService = inject(SharingService, { optional: true });
  private readonly route = inject(ActivatedRoute);
  protected readonly offlineQueue = inject(OfflineCheckInQueueService);
  protected readonly pendingInvitations = this.sharingService?.pendingInvitations ?? signal([]);
  protected readonly respondingShareId = signal<string | null>(null);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly plan = signal<TodayPlanDto | null>(null);
  protected readonly actualTodayIso = signal<string | null>(null);
  protected readonly userPreferences = signal<UserCoachPreferencesDto | null>(null);
  protected readonly onboardingDismissed = signal<boolean>(false);
  protected readonly onboardingInProgress = signal<boolean>(false);
  protected readonly todaySchedule = signal<DayScheduleDto | null>(null);
  protected readonly selectedDate = signal<string | undefined>(undefined);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly busyHabitIds = signal<Set<string>>(new Set());
  protected readonly busyGoalIds = signal<Set<string>>(new Set());
  protected readonly completingBlockIds = signal<Set<string>>(new Set());
  protected readonly showUnscheduled = signal<boolean>(false);
  protected readonly heatmapCollapsed = signal<boolean>(false);
  protected readonly nowMs = signal<number>(Date.now());

  protected readonly goals = signal<GoalDto[]>([]);
  protected readonly habitsForHeatmap = signal<HabitDto[]>([]);
  protected readonly todayHeatmap = signal<ConsistencyHeatmapDto | null>(null);
  protected readonly isLoadingHeatmap = signal<boolean>(true);
  protected readonly todayHeatmapScope = signal<string>('all');
  protected readonly todayHeatmapYear = signal<'rolling' | number>('rolling');

  private lifeAreasCache: LifeAreaDto[] = [];
  private routinesCache: RoutineStackDto[] = [];
  private readonly recentMutationIds = new Map<string, number>();
  private readonly pendingIncrements = new Map<
    string,
    {
      habit: HabitDto;
      delta: number;
      localDate?: string;
      snapshot: TodayPlanDto | null;
      timer: ReturnType<typeof setTimeout>;
    }
  >();

  protected readonly isViewingDifferentDate = computed<boolean>(() => {
    const p = this.plan();
    const actual = this.actualTodayIso();
    return !!p && !!actual && p.localDate !== actual;
  });

  protected readonly isViewingPastDate = computed<boolean>(() => {
    const p = this.plan();
    const actual = this.actualTodayIso();
    return !!p && !!actual && p.localDate < actual;
  });

  protected readonly showOnboarding = computed<boolean>(() => {
    const prefs = this.userPreferences();
    const p = this.plan();
    if (!prefs || !p || prefs.hasCompletedOnboarding || this.onboardingDismissed()) {
      return false;
    }
    if (this.isViewingDifferentDate()) {
      return false;
    }
    const totalHabits =
      p.routines.reduce((sum, r) => sum + r.habits.length, 0) +
      p.standaloneHabits.length +
      (p.anytimeHabits?.length ?? 0) +
      p.unscheduledActiveHabits.length;
    return this.onboardingInProgress() || (totalHabits === 0 && (p.activeGoals?.length ?? 0) === 0);
  });

  protected readonly todayTimelineEntries = computed<TodayTimelineEntry[]>(() => {
    const sched = this.todaySchedule();
    if (!sched) {
      return [];
    }
    const now = this.nowMs();
    const entries: TodayTimelineEntry[] = [];

    for (const block of sched.blocks) {
      const startMs = Date.parse(block.startUtc);
      const endMs = Date.parse(block.endUtc);
      const isNow =
        block.status !== 'Completed' && block.status !== 'Skipped' && now >= startMs && now < endMs;
      entries.push({
        key: `block-${block.id}`,
        kind: 'block',
        sortMs: startMs,
        isAllDay: false,
        isNow,
        block,
      });
    }

    for (const ev of sched.externalEvents) {
      if (ev.isCoachOwned) {
        continue;
      }
      const startMs = Date.parse(ev.startUtc);
      const endMs = Date.parse(ev.endUtc);
      const isNow = !ev.isAllDay && now >= startMs && now < endMs;
      entries.push({
        key: `ext-${ev.id}`,
        kind: 'external',
        sortMs: ev.isAllDay ? 0 : startMs,
        isAllDay: ev.isAllDay,
        isNow,
        event: ev,
      });
    }

    entries.sort((a, b) => {
      if (a.isAllDay !== b.isAllDay) {
        return a.isAllDay ? -1 : 1;
      }
      return a.sortMs - b.sortMs;
    });
    return entries;
  });

  protected readonly todayHeatmapScopeLabel = computed<string>(() => {
    const scope = this.todayHeatmapScope();
    if (scope.startsWith('goal:')) {
      const id = scope.slice('goal:'.length);
      const goal = this.goals().find((g) => g.id === id);
      return goal ? `Goal: ${goal.title}` : 'Goal focus';
    }
    if (scope.startsWith('habit:')) {
      const id = scope.slice('habit:'.length);
      const habit =
        this.habitsForHeatmap().find((h) => h.id === id) ??
        this.allTodayHabits().find((h) => h.id === id);
      return habit ? `Habit: ${habit.title}` : 'Habit focus';
    }
    return 'All habits & goals';
  });

  protected readonly allTodayHabits = computed<HabitDto[]>(() => {
    const p = this.plan();
    if (!p) {
      return [];
    }
    const list: HabitDto[] = [];
    for (const r of p.routines) {
      list.push(...r.habits);
    }
    list.push(...p.standaloneHabits, ...(p.anytimeHabits ?? []), ...p.unscheduledActiveHabits);
    return list;
  });

  ngOnInit(): void {
    const initialDate = this.route.snapshot.queryParamMap.get('date');
    if (initialDate && /^\d{4}-\d{2}-\d{2}$/.test(initialDate)) {
      this.selectedDate.set(initialDate);
    }

    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const dateParam = params.get('date');
      if (dateParam && /^\d{4}-\d{2}-\d{2}$/.test(dateParam) && this.selectedDate() !== dateParam) {
        this.selectedDate.set(dateParam);
        this.loadToday(false, false);
      }
    });

    this.loadPreferences();
    this.loadToday(true, false);
    this.loadPickerCaches();
    this.loadTodayHeatmap(true);

    const nowTicker =
      typeof window !== 'undefined'
        ? window.setInterval(() => this.nowMs.set(Date.now()), 60_000)
        : null;

    this.destroyRef.onDestroy(() => {
      if (nowTicker !== null) {
        window.clearInterval(nowTicker);
      }
      for (const pending of this.pendingIncrements.values()) {
        clearTimeout(pending.timer);
      }
      this.pendingIncrements.clear();
    });

    this.todayService.todayRefresh$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadToday(false));

    this.habitsService.habitsChanged$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.loadToday(false);
      this.loadPickerCaches();
    });

    this.goalsService.goalsChanged$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.loadToday(false);
      this.loadPickerCaches();
    });

    this.realtimeService.events$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((ev) => {
      const payload = ev.payload as { clientMutationId?: string | null } | null;
      const mutId = payload?.clientMutationId;
      if (mutId && this.consumeRecentMutationId(mutId)) {
        return;
      }
      this.loadToday(false);
      if (ev.eventType !== 'habit.logged') {
        this.loadPickerCaches();
      }
      this.sharingService?.refreshPendingInvitationsSafe?.();
    });

    this.sharingService?.sharingChanged$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadToday(false));

    this.sharingService?.refreshPendingInvitationsSafe?.();

    this.scheduleService.scheduleChanged$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadTodaySchedule(this.plan()?.localDate));
  }

  protected loadToday(showSpinner = true, refreshHeatmap = !showSpinner): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }
    this.loadError.set(null);

    const requestedDate = this.selectedDate();
    this.todayService.getTodayPlan(requestedDate).subscribe({
      next: (dto) => {
        if (!requestedDate) {
          this.actualTodayIso.set(dto.localDate);
        } else if (!this.actualTodayIso()) {
          this.todayService.getTodayPlan(undefined).subscribe({
            next: (todayDto) => this.actualTodayIso.set(todayDto.localDate),
            error: () => this.actualTodayIso.set(toDateOnly(new Date())),
          });
        }
        this.plan.set(dto);
        this.isLoading.set(false);
        this.loadTodaySchedule(dto.localDate);
        if (refreshHeatmap) {
          this.loadTodayHeatmap(false);
        }
      },
      error: (err) => {
        this.isLoading.set(false);
        this.loadError.set(err?.error?.detail || 'Could not load today’s coaching plan.');
      },
    });
  }

  private loadPreferences(): void {
    this.preferencesService.getPreferences().subscribe({
      next: (prefs) => this.userPreferences.set(prefs),
      error: () => undefined,
    });
  }

  protected onOnboardingCompleted(): void {
    this.onboardingInProgress.set(false);
    this.onboardingDismissed.set(true);
    this.loadPreferences();
    this.loadToday(false);
    this.loadPickerCaches();
    this.loadTodayHeatmap(false);
  }

  protected onOnboardingHabitsCreated(): void {
    this.onboardingInProgress.set(true);
    this.loadToday(false);
    this.loadPickerCaches();
    this.loadTodayHeatmap(false);
  }

  protected onHeatmapDateSelected(localDate: string): void {
    if (!localDate) {
      return;
    }
    this.selectedDate.set(localDate);
    this.loadToday(false, false);
    if (typeof window !== 'undefined' && typeof window.scrollTo === 'function') {
      window.scrollTo({ top: 0, behavior: 'smooth' });
    }
  }

  protected loadTodayHeatmap(showSpinner = false): void {
    if (showSpinner) {
      this.isLoadingHeatmap.set(true);
    }
    const { habitId, goalId } = parseAnalyticsScope(this.todayHeatmapScope());
    const yearValue = this.todayHeatmapYear();
    const year = yearValue === 'rolling' ? null : yearValue;

    this.analyticsService.getHeatmap(365, habitId, goalId, year).subscribe({
      next: (dto) => {
        this.todayHeatmap.set(dto);
        this.isLoadingHeatmap.set(false);
      },
      error: () => {
        this.isLoadingHeatmap.set(false);
      },
    });
  }

  protected onTodayHeatmapScopeChange(scope: string): void {
    const nextScope = scope || 'all';
    if (this.todayHeatmapScope() === nextScope) {
      return;
    }
    this.todayHeatmapScope.set(nextScope);
    this.loadTodayHeatmap(false);
  }

  protected onTodayHeatmapYearChange(year: 'rolling' | number): void {
    if (this.todayHeatmapYear() === year) {
      return;
    }
    this.todayHeatmapYear.set(year);
    this.loadTodayHeatmap(false);
  }

  protected shiftDay(deltaDays: number): void {
    const current = this.plan()?.localDate ?? toDateOnly(new Date());
    const parts = current.split('-').map(Number);
    const dt = new Date(parts[0], parts[1] - 1, parts[2] + deltaDays);
    this.selectedDate.set(toDateOnly(dt));
    this.loadToday();
  }

  protected resetToToday(): void {
    this.selectedDate.set(undefined);
    this.loadToday();
  }

  protected onToggleAnytimeHabit(event: { habit: HabitDto; checked: boolean }): void {
    if (event.checked) {
      this.onLogStatus({ habit: event.habit, status: 'Full' });
    } else {
      this.onClearLog(event.habit);
    }
  }

  protected onLogStatus(event: { habit: HabitDto; status: HabitLogStatus }): void {
    const targetDate = this.plan()?.localDate;
    const snapshot = this.plan();
    const mutationId = this.createMutationId();
    this.applyOptimisticHabitLog(
      event.habit,
      event.status,
      event.status === 'Full' ? (event.habit.targetValue ?? null) : null,
      mutationId,
    );

    this.habitsService
      .recordLog(event.habit.id, {
        localDate: targetDate,
        status: event.status,
        clientMutationId: mutationId,
      })
      .subscribe({
        next: () => {
          this.loadToday(false);
        },
        error: async (err) => {
          if (
            err?.status === 0 ||
            (typeof navigator !== 'undefined' && navigator.onLine === false)
          ) {
            await this.offlineQueue.enqueueHabitLog(event.habit.id, {
              localDate: targetDate,
              status: event.status,
              clientMutationId: mutationId,
            });
            this.snackBar.open('Saved offline — will sync automatically.', 'Close', {
              duration: 3000,
            });
          } else {
            if (snapshot) {
              this.plan.set(snapshot);
            }
            this.snackBar.open(err?.error?.detail || 'Failed to log habit.', 'Close', {
              duration: 3000,
            });
          }
        },
      });
  }

  protected onIncrementValue(event: { habit: HabitDto; delta: number }): void {
    const habit = event.habit;
    const targetDate = this.plan()?.localDate;
    const currentValue = habit.adherence.todayLog?.loggedValue ?? 0;
    const nextValue = Math.max(0, currentValue + event.delta);
    const nextStatus: HabitLogStatus =
      habit.targetValue && habit.targetValue > 0 && nextValue >= habit.targetValue
        ? 'Full'
        : 'InProgress';

    const existing = this.pendingIncrements.get(habit.id);
    const snapshot = existing?.snapshot ?? this.plan();
    if (existing) {
      clearTimeout(existing.timer);
    }

    this.applyOptimisticHabitLog(habit, nextStatus, nextValue, null);

    const accumulatedDelta = (existing?.delta ?? 0) + event.delta;
    const timer = setTimeout(() => {
      const pending = this.pendingIncrements.get(habit.id);
      if (!pending) {
        return;
      }
      this.pendingIncrements.delete(habit.id);
      if (pending.delta === 0) {
        if (pending.snapshot) {
          this.plan.set(pending.snapshot);
        }
        return;
      }
      const mutationId = this.createMutationId();
      this.habitsService
        .recordLog(habit.id, {
          localDate: pending.localDate,
          incrementBy: pending.delta,
          clientMutationId: mutationId,
        })
        .subscribe({
          next: () => {
            this.loadToday(false);
          },
          error: () => {
            if (pending.snapshot) {
              this.plan.set(pending.snapshot);
            }
            this.snackBar.open('Could not update value.', 'Close', { duration: 3000 });
          },
        });
    }, 350);

    this.pendingIncrements.set(habit.id, {
      habit,
      delta: accumulatedDelta,
      localDate: targetDate,
      snapshot,
      timer,
    });
  }

  protected onSetLoggedValue(event: { habit: HabitDto; value: number }): void {
    const targetDate = this.plan()?.localDate;
    const snapshot = this.plan();
    const pending = this.pendingIncrements.get(event.habit.id);
    if (pending) {
      clearTimeout(pending.timer);
      this.pendingIncrements.delete(event.habit.id);
    }

    const clamped = Math.max(0, event.value);
    const nextStatus: HabitLogStatus =
      event.habit.targetValue && event.habit.targetValue > 0 && clamped >= event.habit.targetValue
        ? 'Full'
        : 'InProgress';
    const mutationId = this.createMutationId();
    this.applyOptimisticHabitLog(event.habit, nextStatus, clamped, mutationId);

    this.habitsService
      .recordLog(event.habit.id, {
        localDate: targetDate,
        loggedValue: clamped,
        status: nextStatus,
        clientMutationId: mutationId,
      })
      .subscribe({
        next: () => {
          this.loadToday(false);
        },
        error: () => {
          if (snapshot) {
            this.plan.set(snapshot);
          }
          this.snackBar.open('Could not update value.', 'Close', { duration: 3000 });
        },
      });
  }

  protected onClearLog(habit: HabitDto): void {
    const targetDate = this.plan()?.localDate;
    if (!targetDate) {
      return;
    }
    const pending = this.pendingIncrements.get(habit.id);
    if (pending) {
      clearTimeout(pending.timer);
      this.pendingIncrements.delete(habit.id);
    }
    const snapshot = this.plan();
    this.applyOptimisticHabitClear(habit);

    this.habitsService.deleteLog(habit.id, targetDate).subscribe({
      next: () => {
        this.loadToday(false);
      },
      error: () => {
        if (snapshot) {
          this.plan.set(snapshot);
        }
        this.snackBar.open('Could not clear log.', 'Close', { duration: 3000 });
      },
    });
  }

  protected openSlipDialog(habit: HabitDto): void {
    const ref = this.dialog.open<SlipLogDialogComponent, unknown, SlipLogDialogResult>(
      SlipLogDialogComponent,
      {
        width: '480px',
        maxWidth: '95vw',
        data: { habit, initialStatus: 'Slipped' },
      },
    );

    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.habitsService
        .recordLog(habit.id, {
          localDate: this.plan()?.localDate,
          status: result.status,
          slipReasonTags: result.slipReasonTags,
          loggedValue: result.loggedValue,
          note: result.note,
        })
        .subscribe(() => this.loadToday(false));
    });
  }

  protected openFocusTimer(
    habit?: HabitDto,
    titleOverride?: string,
    defaultMinutes?: number,
  ): void {
    this.dialog.open(FocusTimerDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: {
        habit: habit ?? null,
        title: titleOverride ?? habit?.title,
        defaultMinutes: defaultMinutes ?? habit?.estimatedMinutes,
        localDate: this.plan()?.localDate ?? null,
      },
    });
  }

  protected openTimerForTimelineBlock(block: ScheduledBlockDto): void {
    const matchingHabit = block.habitId
      ? this.allTodayHabits().find((h) => h.id === block.habitId)
      : undefined;
    this.openFocusTimer(matchingHabit, block.title, block.durationMinutes);
  }

  protected completeTimelineBlock(block: ScheduledBlockDto): void {
    if (this.completingBlockIds().has(block.id)) {
      return;
    }
    this.completingBlockIds.update((curr) => new Set(curr).add(block.id));
    this.scheduleService.completeBlock(block.id, {}).subscribe({
      next: () => {
        this.completingBlockIds.update((curr) => {
          const next = new Set(curr);
          next.delete(block.id);
          return next;
        });
        this.loadTodaySchedule(this.plan()?.localDate);
        this.loadToday(false);
        this.scheduleService.notifyScheduleChanged();
        this.snackBar.open(`Completed "${block.title}".`, 'Close', { duration: 2500 });
      },
      error: () => {
        this.completingBlockIds.update((curr) => {
          const next = new Set(curr);
          next.delete(block.id);
          return next;
        });
        this.snackBar.open('Could not complete scheduled block.', 'Close', { duration: 3000 });
      },
    });
  }

  protected openSosRescue(habit?: HabitDto): void {
    this.dialog.open(SosRescueDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: { habit: habit ?? null, habits: this.allTodayHabits() },
    });
  }

  protected openRoutineRunner(routine: TodayRoutineGroupDto): void {
    const ref = this.dialog.open(RoutineRunnerDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: {
        routineName: routine.name,
        habits: routine.habits,
        localDate: this.plan()?.localDate ?? null,
      },
    });
    ref.afterClosed().subscribe(() => this.loadToday(false));
  }

  protected openEditHabit(habit: HabitDto): void {
    this.openHabitDialog(habit);
  }

  protected openGoalDialog(goal?: GoalDto): void {
    const ref = this.dialog.open<GoalDialogComponent, GoalDialogData, GoalDto>(
      GoalDialogComponent,
      {
        width: '580px',
        maxWidth: '95vw',
        data: { goal, lifeAreas: this.lifeAreasCache },
      },
    );

    ref.afterClosed().subscribe((saved) => {
      if (!saved) {
        return;
      }
      this.snackBar.open(goal ? 'Goal updated.' : 'Goal created.', 'Close', { duration: 2500 });
      this.loadToday(false);
    });
  }

  protected onIncrementGoalValue(event: { goal: GoalDto; delta: number }): void {
    const nextValue = Math.max(0, (event.goal.currentValue ?? 0) + event.delta);
    this.persistGoalValue(event.goal, nextValue);
  }

  protected onSetGoalValue(event: { goal: GoalDto; value: number }): void {
    this.persistGoalValue(event.goal, Math.max(0, event.value));
  }

  private persistGoalValue(g: GoalDto, nextValue: number): void {
    this.setGoalBusy(g.id, true);
    this.goalsService
      .updateGoal(g.id, {
        title: g.title,
        lifeAreaId: g.lifeAreaId,
        description: g.description,
        whyStatement: g.whyStatement,
        status: g.status,
        targetDate: g.targetDate,
        targetValue: g.targetValue,
        targetUnit: g.targetUnit,
        currentValue: nextValue,
        sortOrder: g.sortOrder,
        calendarConflictMode: g.calendarConflictMode,
        conflictCalendarIds: g.conflictCalendarIds,
        calendarReminderMode: g.calendarReminderMode,
        calendarReminderMinutes: g.calendarReminderMinutes,
      })
      .subscribe({
        next: () => {
          this.setGoalBusy(g.id, false);
          this.loadToday(false);
        },
        error: () => {
          this.setGoalBusy(g.id, false);
          this.snackBar.open('Could not update goal progress.', 'Close', { duration: 3000 });
        },
      });
  }

  protected onToggleGoalMilestone(milestone: GoalMilestoneDto): void {
    this.goalsService.toggleMilestone(milestone.id, !milestone.isCompleted).subscribe({
      next: () => this.loadToday(false),
      error: () => this.snackBar.open('Could not update milestone.', 'Close', { duration: 3000 }),
    });
  }

  protected openShareHabit(habit: HabitDto): void {
    const data: ShareItemDialogData = {
      itemType: 'Habit',
      itemId: habit.id,
      itemTitle: habit.title,
    };
    const ref = this.dialog.open<ShareItemDialogComponent, ShareItemDialogData, boolean>(
      ShareItemDialogComponent,
      {
        width: '540px',
        maxWidth: '95vw',
        data,
      },
    );
    ref.afterClosed().subscribe((changed) => {
      if (changed) {
        this.loadToday(false);
      }
    });
  }

  protected respondToInvite(invite: ShareInvitationDto, accept: boolean): void {
    if (!this.sharingService || this.respondingShareId()) {
      return;
    }
    this.respondingShareId.set(invite.shareId);
    this.sharingService.respondToInvitation(invite.shareId, invite.itemType, accept).subscribe({
      next: () => {
        this.respondingShareId.set(null);
        this.snackBar.open(
          accept ? `Joined "${invite.itemTitle}".` : `Declined "${invite.itemTitle}".`,
          'Close',
          { duration: 2500 },
        );
        this.loadToday(false);
      },
      error: () => {
        this.respondingShareId.set(null);
        this.snackBar.open('Could not respond to invitation.', 'Close', { duration: 2500 });
      },
    });
  }

  protected toggleMilestone(item: TodayMilestoneItemDto): void {
    this.goalsService.toggleMilestone(item.milestoneId, !item.isCompleted).subscribe({
      next: () => this.loadToday(false),
      error: () => this.snackBar.open('Could not update milestone.', 'Close', { duration: 3000 }),
    });
  }

  private openHabitDialog(habit: HabitDto): void {
    const ref = this.dialog.open<HabitDialogComponent, HabitDialogData, HabitDto>(
      HabitDialogComponent,
      {
        width: '660px',
        maxWidth: '95vw',
        data: {
          habit,
          lifeAreas: this.lifeAreasCache,
          goals: this.goals(),
          routines: this.routinesCache,
          otherHabits: this.allTodayHabits(),
        },
      },
    );

    ref.afterClosed().subscribe((saved) => {
      if (!saved) {
        return;
      }

      this.loadToday(false);
      this.snackBar.open('Habit updated.', 'Close', {
        duration: 2500,
      });
    });
  }

  protected resolveTodayConflict(block: ScheduledBlockDto, action: ConflictResolutionAction): void {
    this.scheduleService.resolveConflict(block.id, { action }).subscribe({
      next: () => {
        this.loadTodaySchedule(this.plan()?.localDate);
        this.scheduleService.notifyScheduleChanged();
        if (action === 'IgnoreConflict') {
          const snackRef = this.snackBar.open('Conflict ignored for this block.', 'Undo', {
            duration: 4500,
          });
          snackRef?.onAction?.().subscribe(() => this.restoreTodayIgnoredConflicts(block));
          return;
        }
        this.snackBar.open('Schedule conflict updated.', 'Close', { duration: 2500 });
      },
      error: () => {
        this.snackBar.open('Could not resolve conflict.', 'Close', { duration: 3000 });
      },
    });
  }

  protected restoreTodayIgnoredConflicts(block: ScheduledBlockDto): void {
    this.scheduleService.restoreIgnoredConflicts(block.id).subscribe({
      next: () => {
        this.loadTodaySchedule(this.plan()?.localDate);
        this.scheduleService.notifyScheduleChanged();
        this.snackBar.open('Conflict checks restored for this block.', 'Close', { duration: 2500 });
      },
      error: () => {
        this.snackBar.open('Could not restore conflict checks.', 'Close', { duration: 3000 });
      },
    });
  }

  protected formatBlockTime(startUtc: string, endUtc: string, isAllDay = false): string {
    if (isAllDay) {
      return 'All day';
    }
    const opts: Intl.DateTimeFormatOptions = { hour: 'numeric', minute: '2-digit' };
    return `${new Date(startUtc).toLocaleTimeString(undefined, opts)} – ${new Date(endUtc).toLocaleTimeString(undefined, opts)}`;
  }

  private loadTodaySchedule(localDate?: string): void {
    this.scheduleService.getSchedule(localDate, 1).subscribe({
      next: (sched) => this.todaySchedule.set(sched),
      error: () => undefined,
    });
  }

  private loadPickerCaches(): void {
    this.lifeAreasService.getAll().subscribe({
      next: (list) => (this.lifeAreasCache = list),
      error: () => undefined,
    });
    this.goalsService.getGoals().subscribe({
      next: (list) => {
        this.goals.set(list);
        const scope = this.todayHeatmapScope();
        if (scope.startsWith('goal:') && !list.some((g) => g.id === scope.slice('goal:'.length))) {
          this.todayHeatmapScope.set('all');
          this.loadTodayHeatmap(false);
        }
      },
      error: () => undefined,
    });
    this.habitsService.getHabits().subscribe({
      next: (list) => {
        this.habitsForHeatmap.set(list);
        const scope = this.todayHeatmapScope();
        if (
          scope.startsWith('habit:') &&
          !list.some((h) => h.id === scope.slice('habit:'.length))
        ) {
          this.todayHeatmapScope.set('all');
          this.loadTodayHeatmap(false);
        }
      },
      error: () => undefined,
    });
    this.routinesService.getAll().subscribe({
      next: (list) => (this.routinesCache = list),
      error: () => undefined,
    });
  }

  private createMutationId(): string {
    const id = `mut_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`;
    const now = Date.now();
    this.recentMutationIds.set(id, now);
    for (const [key, ts] of this.recentMutationIds.entries()) {
      if (now - ts > 15_000) {
        this.recentMutationIds.delete(key);
      }
    }
    return id;
  }

  private consumeRecentMutationId(id: string): boolean {
    if (!this.recentMutationIds.has(id)) {
      return false;
    }
    this.recentMutationIds.delete(id);
    return true;
  }

  private applyOptimisticHabitLog(
    habit: HabitDto,
    nextStatus: HabitLogStatus,
    nextValue: number | null,
    mutationId: string | null,
  ): void {
    const p = this.plan();
    if (!p) {
      return;
    }
    const existing = habit.adherence.todayLog;
    const optimisticLog: HabitLogDto = {
      id: existing?.id ?? `opt-${habit.id}`,
      habitId: habit.id,
      localDate: p.localDate,
      status: nextStatus,
      loggedValue: nextValue,
      durationSeconds: existing?.durationSeconds ?? null,
      slipReasonTags: existing?.slipReasonTags ?? [],
      note: existing?.note ?? null,
      completedAtUtc: nextStatus === 'InProgress' ? null : new Date().toISOString(),
      clientMutationId: mutationId,
      modifiedAt: new Date().toISOString(),
      loggedByUserId: existing?.loggedByUserId ?? null,
      loggedByUsername: existing?.loggedByUsername ?? null,
    };
    this.patchHabitInPlan(habit.id, optimisticLog);
  }

  private applyOptimisticHabitClear(habit: HabitDto): void {
    this.patchHabitInPlan(habit.id, null);
  }

  private patchHabitInPlan(habitId: string, nextLog: HabitLogDto | null): void {
    this.plan.update((curr) => {
      if (!curr) {
        return curr;
      }

      let prevStatus: HabitLogStatus | null = null;
      let isAnytime = false;
      let isScheduled = false;

      const mapHabit = (h: HabitDto): HabitDto => {
        if (h.id !== habitId) {
          return h;
        }
        prevStatus = h.adherence.todayLog?.status ?? null;
        return {
          ...h,
          adherence: {
            ...h.adherence,
            todayLog: nextLog,
          },
        };
      };

      const neverMissTwiceHabits = curr.neverMissTwiceHabits.map((h) => {
        if (h.id === habitId) {
          isScheduled = true;
        }
        return mapHabit(h);
      });
      const routines = curr.routines.map((r) => {
        const habits = r.habits.map((h) => {
          if (h.id === habitId) {
            isScheduled = true;
          }
          return mapHabit(h);
        });
        const completedCount = habits.filter(
          (h) =>
            h.adherence.todayLog?.status === 'Full' ||
            h.adherence.todayLog?.status === 'MinimumViable',
        ).length;
        return { ...r, habits, completedCount };
      });
      const standaloneHabits = curr.standaloneHabits.map((h) => {
        if (h.id === habitId) {
          isScheduled = true;
        }
        return mapHabit(h);
      });
      const anytimeHabits = (curr.anytimeHabits ?? []).map((h) => {
        if (h.id === habitId) {
          isAnytime = true;
        }
        return mapHabit(h);
      });
      const unscheduledActiveHabits = curr.unscheduledActiveHabits.map(mapHabit);

      const nextStatus = nextLog?.status ?? null;
      const s = { ...curr.summary };

      if (isAnytime) {
        const wasDone = prevStatus === 'Full' || prevStatus === 'MinimumViable' ? 1 : 0;
        const isDone = nextStatus === 'Full' || nextStatus === 'MinimumViable' ? 1 : 0;
        s.completedAnytimeToday = Math.max(0, (s.completedAnytimeToday ?? 0) + (isDone - wasDone));
      }

      if (isScheduled) {
        const wasFull = prevStatus === 'Full' ? 1 : 0;
        const isFull = nextStatus === 'Full' ? 1 : 0;
        const wasMv = prevStatus === 'MinimumViable' ? 1 : 0;
        const isMv = nextStatus === 'MinimumViable' ? 1 : 0;
        const wasSkip = prevStatus === 'PlannedSkip' ? 1 : 0;
        const isSkip = nextStatus === 'PlannedSkip' ? 1 : 0;
        const wasSlip = prevStatus === 'Slipped' ? 1 : 0;
        const isSlip = nextStatus === 'Slipped' ? 1 : 0;
        const wasResolved =
          prevStatus === 'Full' ||
          prevStatus === 'MinimumViable' ||
          prevStatus === 'PlannedSkip' ||
          prevStatus === 'Slipped'
            ? 1
            : 0;
        const isResolved =
          nextStatus === 'Full' ||
          nextStatus === 'MinimumViable' ||
          nextStatus === 'PlannedSkip' ||
          nextStatus === 'Slipped'
            ? 1
            : 0;

        s.completedFullToday = Math.max(0, s.completedFullToday + (isFull - wasFull));
        s.completedMinimumViableToday = Math.max(0, s.completedMinimumViableToday + (isMv - wasMv));
        s.plannedSkipsToday = Math.max(0, s.plannedSkipsToday + (isSkip - wasSkip));
        s.slippedToday = Math.max(0, s.slippedToday + (isSlip - wasSlip));
        s.remainingToday = Math.max(0, s.remainingToday - (isResolved - wasResolved));
      }

      return {
        ...curr,
        summary: s,
        neverMissTwiceHabits,
        routines,
        standaloneHabits,
        anytimeHabits,
        unscheduledActiveHabits,
      };
    });
  }

  private setHabitBusy(habitId: string, busy: boolean): void {
    this.busyHabitIds.update((curr) => {
      const next = new Set(curr);
      if (busy) {
        next.add(habitId);
      } else {
        next.delete(habitId);
      }
      return next;
    });
  }

  private setGoalBusy(goalId: string, busy: boolean): void {
    this.busyGoalIds.update((curr) => {
      const next = new Set(curr);
      if (busy) {
        next.add(goalId);
      } else {
        next.delete(goalId);
      }
      return next;
    });
  }
}
