import { DecimalPipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { toDateOnly } from '../../../core/api/iso-date';
import {
  ConflictResolutionAction,
  ConsistencyHeatmapDto,
  DayScheduleDto,
  GoalDto,
  HabitDto,
  HabitLogStatus,
  LifeAreaDto,
  RoutineStackDto,
  ScheduledBlockDto,
  ShareInvitationDto,
  TodayMilestoneItemDto,
  TodayPlanDto,
  TodayRoutineGroupDto,
} from '../../../core/models/coach.models';
import {
  AnalyticsService,
  parseAnalyticsScope,
} from '../../../core/services/analytics/analytics.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { OfflineCheckInQueueService } from '../../../core/services/offline-queue/offline-check-in-queue.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { TodayService } from '../../../core/services/today/today.service';
import { ConsistencyHeatmapComponent } from '../../analytics/consistency-heatmap/consistency-heatmap.component';
import {
  HabitDialogComponent,
  HabitDialogData,
} from '../../goals/habit-dialog/habit-dialog.component';
import {
  ShareItemDialogComponent,
  ShareItemDialogData,
} from '../../goals/share-item-dialog/share-item-dialog.component';
import { FocusTimerDialogComponent } from '../focus-timer-dialog/focus-timer-dialog.component';
import { HabitCheckInCardComponent } from '../habit-check-in-card/habit-check-in-card.component';
import { RoutineRunnerDialogComponent } from '../routine-runner-dialog/routine-runner-dialog.component';
import {
  SlipLogDialogComponent,
  SlipLogDialogResult,
} from '../slip-log-dialog/slip-log-dialog.component';
import { SosRescueDialogComponent } from '../sos-rescue-dialog/sos-rescue-dialog.component';

@Component({
  selector: 'app-today-hub',
  imports: [
    DecimalPipe,
    FormsModule,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    ConsistencyHeatmapComponent,
    HabitCheckInCardComponent,
  ],
  templateUrl: './today-hub.component.html',
  styleUrl: './today-hub.component.scss',
})
export class TodayHubComponent implements OnInit {
  private readonly todayService = inject(TodayService);
  private readonly analyticsService = inject(AnalyticsService);
  private readonly habitsService = inject(HabitsService);
  private readonly goalsService = inject(GoalsService);
  private readonly lifeAreasService = inject(LifeAreasService);
  private readonly routinesService = inject(RoutinesService);
  private readonly scheduleService = inject(ScheduleService);
  private readonly coachAiService = inject(CoachAiService);
  private readonly realtimeService = inject(CoachRealtimeService);
  private readonly sharingService = inject(SharingService, { optional: true });
  protected readonly offlineQueue = inject(OfflineCheckInQueueService);
  protected readonly pendingInvitations = this.sharingService?.pendingInvitations ?? signal([]);
  protected readonly respondingShareId = signal<string | null>(null);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly plan = signal<TodayPlanDto | null>(null);
  protected readonly todaySchedule = signal<DayScheduleDto | null>(null);
  protected readonly selectedDate = signal<string | undefined>(undefined);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly busyHabitIds = signal<Set<string>>(new Set());
  protected readonly showUnscheduled = signal<boolean>(false);

  protected readonly goals = signal<GoalDto[]>([]);
  protected readonly habitsForHeatmap = signal<HabitDto[]>([]);
  protected readonly todayHeatmap = signal<ConsistencyHeatmapDto | null>(null);
  protected readonly isLoadingHeatmap = signal<boolean>(true);
  protected readonly todayHeatmapScope = signal<string>('all');
  protected readonly todayHeatmapYear = signal<'rolling' | number>('rolling');

  protected morningIntention = '';
  protected morningEnergyPulse = signal<number | null>(null);
  protected morningMoodPulse = signal<number | null>(null);
  protected eveningReflection = '';
  protected eveningEnergyPulse = signal<number | null>(null);
  protected eveningMoodPulse = signal<number | null>(null);
  protected readonly isSavingRitual = signal<boolean>(false);
  protected readonly isLoadingBriefing = signal<'Morning' | 'Evening' | null>(null);

  private lifeAreasCache: LifeAreaDto[] = [];
  private routinesCache: RoutineStackDto[] = [];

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
    list.push(...p.standaloneHabits, ...p.unscheduledActiveHabits);
    return list;
  });

  ngOnInit(): void {
    this.loadToday(true, false);
    this.loadPickerCaches();
    this.loadTodayHeatmap(true);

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

    this.realtimeService.events$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.loadToday(false);
      this.loadPickerCaches();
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

    this.todayService.getTodayPlan(this.selectedDate()).subscribe({
      next: (dto) => {
        this.plan.set(dto);
        this.morningIntention = dto.checkIn.morningIntention ?? '';
        this.morningEnergyPulse.set(dto.checkIn.morningEnergyPulse);
        this.morningMoodPulse.set(dto.checkIn.morningMoodPulse);
        this.eveningReflection = dto.checkIn.eveningReflection ?? '';
        this.eveningEnergyPulse.set(dto.checkIn.eveningEnergyPulse);
        this.eveningMoodPulse.set(dto.checkIn.eveningMoodPulse);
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

  protected onLogStatus(event: { habit: HabitDto; status: HabitLogStatus }): void {
    const targetDate = this.plan()?.localDate;
    this.setHabitBusy(event.habit.id, true);
    const mutationId = `mut_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`;

    this.habitsService
      .recordLog(event.habit.id, {
        localDate: targetDate,
        status: event.status,
        clientMutationId: mutationId,
      })
      .subscribe({
        next: () => {
          this.setHabitBusy(event.habit.id, false);
          this.loadToday(false);
        },
        error: async (err) => {
          this.setHabitBusy(event.habit.id, false);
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
            this.snackBar.open(err?.error?.detail || 'Failed to log habit.', 'Close', {
              duration: 3000,
            });
          }
        },
      });
  }

  protected onIncrementValue(event: { habit: HabitDto; delta: number }): void {
    const targetDate = this.plan()?.localDate;
    this.setHabitBusy(event.habit.id, true);
    this.habitsService
      .recordLog(event.habit.id, {
        localDate: targetDate,
        incrementBy: event.delta,
      })
      .subscribe({
        next: () => {
          this.setHabitBusy(event.habit.id, false);
          this.loadToday(false);
        },
        error: () => {
          this.setHabitBusy(event.habit.id, false);
          this.snackBar.open('Could not update value.', 'Close', { duration: 3000 });
        },
      });
  }

  protected onClearLog(habit: HabitDto): void {
    const targetDate = this.plan()?.localDate;
    if (!targetDate) {
      return;
    }
    this.habitsService.deleteLog(habit.id, targetDate).subscribe({
      next: () => this.loadToday(false),
      error: () => this.snackBar.open('Could not clear log.', 'Close', { duration: 3000 }),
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

  protected openFocusTimer(habit?: HabitDto): void {
    this.dialog.open(FocusTimerDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: habit ? { habit } : null,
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
      data: { routineName: routine.name, habits: routine.habits },
    });
    ref.afterClosed().subscribe(() => this.loadToday(false));
  }

  protected openEditHabit(habit: HabitDto): void {
    this.openHabitDialog(habit);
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

  protected generateRitualBriefing(period: 'Morning' | 'Evening'): void {
    const targetDate = this.plan()?.localDate;
    this.isLoadingBriefing.set(period);
    this.coachAiService.getRitualBriefing(period, targetDate).subscribe({
      next: () => {
        this.isLoadingBriefing.set(null);
        this.loadToday(false);
        this.snackBar.open(`${period} Coach briefing ready.`, 'Close', { duration: 2500 });
      },
      error: () => {
        this.isLoadingBriefing.set(null);
      },
    });
  }

  protected saveMorningRitual(): void {
    const targetDate = this.plan()?.localDate;
    this.isSavingRitual.set(true);
    const mutationId = `chk_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`;

    this.todayService
      .upsertCheckIn({
        localDate: targetDate,
        morningIntention: this.morningIntention,
        morningEnergyPulse: this.morningEnergyPulse(),
        morningMoodPulse: this.morningMoodPulse(),
        clientMutationId: mutationId,
      })
      .subscribe({
        next: () => {
          this.isSavingRitual.set(false);
          this.snackBar.open('Morning plan saved.', 'Close', { duration: 2500 });
          this.loadToday(false);
        },
        error: async (err) => {
          this.isSavingRitual.set(false);
          if (
            err?.status === 0 ||
            (typeof navigator !== 'undefined' && navigator.onLine === false)
          ) {
            await this.offlineQueue.enqueueDailyCheckIn({
              localDate: targetDate,
              morningIntention: this.morningIntention,
              morningEnergyPulse: this.morningEnergyPulse(),
              morningMoodPulse: this.morningMoodPulse(),
              clientMutationId: mutationId,
            });
            this.snackBar.open('Morning check-in queued offline.', 'Close', { duration: 3000 });
          } else {
            this.snackBar.open('Failed to save morning plan.', 'Close', { duration: 3000 });
          }
        },
      });
  }

  protected saveEveningRitual(): void {
    const targetDate = this.plan()?.localDate;
    this.isSavingRitual.set(true);
    const mutationId = `chk_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`;

    this.todayService
      .upsertCheckIn({
        localDate: targetDate,
        eveningReflection: this.eveningReflection,
        eveningEnergyPulse: this.eveningEnergyPulse(),
        eveningMoodPulse: this.eveningMoodPulse(),
        clientMutationId: mutationId,
      })
      .subscribe({
        next: () => {
          this.isSavingRitual.set(false);
          this.snackBar.open('Evening reflection saved.', 'Close', { duration: 2500 });
          this.loadToday(false);
        },
        error: async (err) => {
          this.isSavingRitual.set(false);
          if (
            err?.status === 0 ||
            (typeof navigator !== 'undefined' && navigator.onLine === false)
          ) {
            await this.offlineQueue.enqueueDailyCheckIn({
              localDate: targetDate,
              eveningReflection: this.eveningReflection,
              eveningEnergyPulse: this.eveningEnergyPulse(),
              eveningMoodPulse: this.eveningMoodPulse(),
              clientMutationId: mutationId,
            });
            this.snackBar.open('Evening reflection queued offline.', 'Close', { duration: 3000 });
          } else {
            this.snackBar.open('Failed to save reflection.', 'Close', { duration: 3000 });
          }
        },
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
}
