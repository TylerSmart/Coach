import { BreakpointObserver } from '@angular/cdk/layout';
import { DecimalPipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  afterRenderEffect,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import {
  AvailableCalendarSourceDto,
  CalendarConnectionDto,
  CalendarReminderMode,
  GoalDto,
  GoalMilestoneDto,
  HabitDto,
  HabitKind,
  LifeAreaDto,
  RoutineStackDto,
  ShareInvitationDto,
  UpsertGoalMilestoneRequest,
  UpsertLifeAreaRequest,
  UpsertRoutineStackRequest,
  UpsertVacationPassRequest,
  VacationPassDto,
} from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { formatHabitCadence } from '../../../core/utils/habit-recurrence';
import {
  ConfirmDialogComponent,
  ConfirmDialogData,
} from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { RoutineRunnerDialogComponent } from '../../today/routine-runner-dialog/routine-runner-dialog.component';
import { GoalDialogComponent } from '../goal-dialog/goal-dialog.component';
import { HabitDialogComponent } from '../habit-dialog/habit-dialog.component';
import { LifeAreaDialogComponent } from '../life-area-dialog/life-area-dialog.component';
import { MilestoneDialogComponent } from '../milestone-dialog/milestone-dialog.component';
import { RoutineStackDialogComponent } from '../routine-stack-dialog/routine-stack-dialog.component';
import {
  ShareItemDialogComponent,
  ShareItemDialogData,
} from '../share-item-dialog/share-item-dialog.component';
import { VacationPassDialogComponent } from '../vacation-pass-dialog/vacation-pass-dialog.component';

@Component({
  selector: 'app-goals-workspace',
  imports: [
    DecimalPipe,
    FormsModule,
    MatBadgeModule,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatChipsModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatListModule,
    MatProgressBarModule,
    MatProgressSpinnerModule,
    MatTabsModule,
  ],
  templateUrl: './goals-workspace.component.html',
  styleUrl: './goals-workspace.component.scss',
})
export class GoalsWorkspaceComponent implements OnInit {
  private readonly goalsService = inject(GoalsService);
  private readonly habitsService = inject(HabitsService);
  private readonly routinesService = inject(RoutinesService);
  private readonly lifeAreasService = inject(LifeAreasService);
  private readonly calendarService = inject(CalendarService);
  private readonly scheduleService = inject(ScheduleService, { optional: true });
  private readonly sharingService = inject(SharingService, { optional: true });
  private readonly realtimeService = inject(CoachRealtimeService, { optional: true });
  private readonly route = inject(ActivatedRoute);
  private readonly hostElement = inject(ElementRef<HTMLElement>);
  private readonly breakpointObserver = inject(BreakpointObserver);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly selectedTab = signal<number>(0);
  protected readonly highlightedGoalId = signal<string | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly searchQuery = signal<string>('');
  protected readonly selectedAreaId = signal<string | null>(null);
  protected readonly selectedKindFilter = signal<HabitKind | null>(null);
  protected readonly selectedScopeFilter = signal<'all' | 'personal' | 'shared'>('all');
  protected readonly mobileFiltersExpanded = signal<boolean>(false);
  protected readonly isMobileFiltersLayout = toSignal(
    this.breakpointObserver.observe('(max-width: 600px)').pipe(map((r) => r.matches)),
    { initialValue: false },
  );
  protected readonly pendingInvitations = this.sharingService?.pendingInvitations ?? signal([]);
  protected readonly respondingShareId = signal<string | null>(null);
  protected readonly formatHabitCadence = formatHabitCadence;

  protected readonly activeFilterCount = computed<number>(() => {
    let count = 0;
    if (this.selectedScopeFilter() !== 'all') {
      count++;
    }
    if (this.selectedAreaId() !== null) {
      count++;
    }
    if (this.selectedTab() === 1 && this.selectedKindFilter() !== null) {
      count++;
    }
    return count;
  });

  protected clearFilters(): void {
    this.selectedScopeFilter.set('all');
    this.selectedAreaId.set(null);
    this.selectedKindFilter.set(null);
  }

  protected readonly lifeAreas = signal<LifeAreaDto[]>([]);
  protected readonly calendarSources = signal<AvailableCalendarSourceDto[]>([]);
  protected readonly calendarStatus = signal<CalendarConnectionDto | null>(null);
  protected readonly goals = signal<GoalDto[]>([]);
  protected readonly habits = signal<HabitDto[]>([]);
  protected readonly routines = signal<RoutineStackDto[]>([]);
  protected readonly vacationPasses = signal<VacationPassDto[]>([]);

  protected readonly filteredGoals = computed(() => {
    const q = this.searchQuery().trim().toLowerCase();
    const areaId = this.selectedAreaId();
    const scope = this.selectedScopeFilter();
    return this.goals().filter((g) => {
      if (scope === 'personal' && g.isShared) {
        return false;
      }
      if (scope === 'shared' && !g.isShared) {
        return false;
      }
      if (areaId && g.lifeAreaId !== areaId) {
        return false;
      }
      if (!q) {
        return true;
      }
      return (
        g.title.toLowerCase().includes(q) ||
        (g.description?.toLowerCase().includes(q) ?? false) ||
        (g.lifeAreaName?.toLowerCase().includes(q) ?? false)
      );
    });
  });

  protected readonly filteredHabits = computed(() => {
    const q = this.searchQuery().trim().toLowerCase();
    const areaId = this.selectedAreaId();
    const kind = this.selectedKindFilter();
    const scope = this.selectedScopeFilter();
    return this.habits().filter((h) => {
      if (scope === 'personal' && h.isShared) {
        return false;
      }
      if (scope === 'shared' && !h.isShared) {
        return false;
      }
      if (areaId && h.lifeAreaId !== areaId) {
        return false;
      }
      if (kind && h.kind !== kind) {
        return false;
      }
      if (!q) {
        return true;
      }
      return (
        h.title.toLowerCase().includes(q) ||
        (h.cueText?.toLowerCase().includes(q) ?? false) ||
        (h.goalTitle?.toLowerCase().includes(q) ?? false)
      );
    });
  });

  constructor() {
    afterRenderEffect(() => {
      const count = this.activeFilterCount();
      this.selectedTab();
      const badgeEl = this.hostElement.nativeElement.querySelector(
        '[data-testid="goals-filters-toggle-btn"] .mat-badge-content',
      );
      if (!badgeEl) {
        return;
      }
      if (count > 0) {
        badgeEl.setAttribute('data-testid', 'goals-active-filter-count');
      } else {
        badgeEl.removeAttribute('data-testid');
      }
    });

    effect((onCleanup) => {
      const targetId = this.highlightedGoalId();
      this.filteredGoals();
      if (!targetId || this.selectedTab() !== 0 || typeof requestAnimationFrame !== 'function') {
        return;
      }
      const rafId = requestAnimationFrame(() => {
        const card = this.hostElement.nativeElement.querySelector(
          `[data-testid="goal-card-${targetId}"]`,
        ) as HTMLElement | null;
        if (card && typeof card.scrollIntoView === 'function') {
          card.scrollIntoView({ behavior: 'smooth', block: 'center' });
        }
      });
      onCleanup(() => {
        if (typeof cancelAnimationFrame === 'function') {
          cancelAnimationFrame(rafId);
        }
      });
    });
  }

  ngOnInit(): void {
    this.applyHighlightParam(this.route.snapshot.queryParamMap.get('highlight'));
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      this.applyHighlightParam(params.get('highlight'));
    });

    this.loadAll();

    this.goalsService.goalsChanged$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadAll());
    this.habitsService.habitsChanged$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadAll());
    this.sharingService?.sharingChanged$
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadAll());
    this.realtimeService?.events$?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((ev) => {
      if (
        ev.eventType === 'share.invite.updated' ||
        ev.eventType === 'goal.changed' ||
        ev.eventType === 'habit.changed'
      ) {
        this.loadAll();
      }
    });
  }

  protected loadAll(): void {
    this.isLoading.set(true);
    this.sharingService?.refreshPendingInvitationsSafe?.();
    this.lifeAreasService.getAll().subscribe((areas) => this.lifeAreas.set(areas));
    this.goalsService.getGoals({ includeArchived: false }).subscribe({
      next: (goals) => {
        this.goals.set(goals);
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
    this.habitsService
      .getHabits({ includeArchived: false })
      .subscribe((habits) => this.habits.set(habits));
    this.routinesService.getAll().subscribe((routines) => this.routines.set(routines));
    this.habitsService.getVacationPasses().subscribe((passes) => this.vacationPasses.set(passes));
    this.calendarService
      .getConflictSources()
      .pipe(catchError(() => of([] as AvailableCalendarSourceDto[])))
      .subscribe((sources) => this.calendarSources.set(sources));
    this.calendarService
      .getStatus?.()
      ?.pipe(catchError(() => of(null)))
      .subscribe((status) => this.calendarStatus.set(status));
  }

  protected respondToInvitation(invite: ShareInvitationDto, accept: boolean): void {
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
        this.loadAll();
      },
      error: () => {
        this.respondingShareId.set(null);
        this.snackBar.open('Could not respond to invitation.', 'Close', { duration: 2500 });
      },
    });
  }

  protected openShareGoalDialog(goal: GoalDto): void {
    const data: ShareItemDialogData = {
      itemType: 'Goal',
      itemId: goal.id,
      itemTitle: goal.title,
      hasLinkedHabits: goal.linkedHabits.length > 0,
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
        this.loadAll();
      }
    });
  }

  protected openShareHabitDialog(habit: HabitDto): void {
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
        this.loadAll();
      }
    });
  }

  protected goalShareBadge(goal: GoalDto): string | null {
    if (!goal.isShared) {
      return null;
    }
    const role = goal.accessRole ?? 'Owner';
    if (role === 'Owner') {
      return `Shared (${goal.sharedMemberCount ?? 0})`;
    }
    if (role === 'Viewer') {
      return `Following · ${goal.ownerUsername ?? 'Owner'}`;
    }
    return `Shared by ${goal.ownerUsername ?? 'Owner'}`;
  }

  protected habitShareBadge(habit: HabitDto): string | null {
    if (!habit.isShared) {
      return null;
    }
    const role = habit.accessRole ?? 'Owner';
    if (role === 'Owner') {
      return `Shared (${habit.sharedMemberCount ?? 0})`;
    }
    if (role === 'Viewer') {
      return `Following · ${habit.ownerUsername ?? 'Owner'}`;
    }
    return `Shared by ${habit.ownerUsername ?? 'Owner'}`;
  }

  protected participantInitial(username: string): string {
    return username.trim().charAt(0).toUpperCase() || '?';
  }

  protected participantStatusLabel(status: string | null): string {
    switch (status) {
      case 'Full':
        return 'Done';
      case 'MinimumViable':
        return 'Min';
      case 'PlannedSkip':
        return 'Skip';
      case 'Slipped':
        return 'Slip';
      default:
        return 'Pending';
    }
  }

  protected openGoalDialog(goal?: GoalDto): void {
    const ref = this.dialog.open<GoalDialogComponent, unknown, GoalDto>(GoalDialogComponent, {
      width: '580px',
      maxWidth: '95vw',
      data: {
        goal,
        lifeAreas: this.lifeAreas(),
        calendarSources: this.calendarSources(),
        calendarStatus: this.calendarStatus(),
      },
    });

    ref.afterClosed().subscribe((saved) => {
      if (!saved) {
        return;
      }
      this.snackBar.open(goal ? 'Goal updated.' : 'Goal created.', 'Close', { duration: 2500 });
      this.loadAll();
    });
  }

  protected deleteGoal(goal: GoalDto): void {
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Goal',
          message: `Delete "${goal.title}" and its milestones? Linked habits will remain standalone.`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.goalsService.deleteGoal(goal.id).subscribe(() => this.loadAll());
    });
  }

  protected openMilestoneDialog(goal: GoalDto, milestone?: GoalMilestoneDto): void {
    const ref = this.dialog.open<MilestoneDialogComponent, unknown, UpsertGoalMilestoneRequest>(
      MilestoneDialogComponent,
      {
        width: '480px',
        maxWidth: '95vw',
        data: { goalTitle: goal.title, milestone },
      },
    );

    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      const req$ = milestone
        ? this.goalsService.updateMilestone(goal.id, milestone.id, result)
        : this.goalsService.createMilestone(goal.id, result);
      req$.subscribe(() => this.loadAll());
    });
  }

  protected toggleMilestone(milestone: GoalMilestoneDto): void {
    this.goalsService
      .toggleMilestone(milestone.id, !milestone.isCompleted)
      .subscribe(() => this.loadAll());
  }

  protected deleteMilestone(goal: GoalDto, milestone: GoalMilestoneDto): void {
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Milestone',
          message: `Delete milestone "${milestone.title}" from "${goal.title}"?`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.goalsService.deleteMilestone(goal.id, milestone.id).subscribe(() => this.loadAll());
    });
  }

  protected openHabitDialog(habit?: HabitDto, defaultGoalId?: string): void {
    const ref = this.dialog.open<HabitDialogComponent, unknown, HabitDto>(HabitDialogComponent, {
      width: '660px',
      maxWidth: '95vw',
      data: {
        habit,
        goals: this.goals(),
        lifeAreas: this.lifeAreas(),
        routines: this.routines(),
        otherHabits: this.habits(),
        defaultGoalId: defaultGoalId ?? null,
        calendarSources: this.calendarSources(),
        calendarStatus: this.calendarStatus(),
      },
    });

    ref.afterClosed().subscribe((saved) => {
      if (!saved) {
        return;
      }
      this.snackBar.open(habit ? 'Habit updated.' : 'Habit created.', 'Close', {
        duration: 2500,
      });
      this.loadAll();
    });
  }

  protected deleteHabit(habit: HabitDto): void {
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Habit',
          message: `Delete "${habit.title}" and its completion logs?`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.habitsService.deleteHabit(habit.id).subscribe(() => {
        this.habitsService.notifyHabitsChanged();
        this.loadAll();
      });
    });
  }

  protected openRoutineDialog(routine?: RoutineStackDto): void {
    const ref = this.dialog.open<RoutineStackDialogComponent, unknown, UpsertRoutineStackRequest>(
      RoutineStackDialogComponent,
      {
        width: '560px',
        maxWidth: '95vw',
        data: { routine, habits: this.habits() },
      },
    );
    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      const req$ = routine
        ? this.routinesService.update(routine.id, result)
        : this.routinesService.create(result);
      req$.subscribe(() => this.loadAll());
    });
  }

  protected runRoutine(routine: RoutineStackDto): void {
    const habitSet = new Set(routine.habits.map((h) => h.habitId));
    const fullHabits = this.habits()
      .filter((h) => habitSet.has(h.id))
      .sort((a, b) => (a.routineOrder ?? 999) - (b.routineOrder ?? 999));

    const ref = this.dialog.open(RoutineRunnerDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: { routineName: routine.name, habits: fullHabits },
    });
    ref.afterClosed().subscribe(() => this.loadAll());
  }

  protected deleteRoutine(routine: RoutineStackDto): void {
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Routine Stack',
          message: `Delete routine "${routine.name}"? Member habits remain intact.`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.routinesService.delete(routine.id).subscribe(() => this.loadAll());
    });
  }

  protected openLifeAreaDialog(area?: LifeAreaDto): void {
    const ref = this.dialog.open<LifeAreaDialogComponent, unknown, UpsertLifeAreaRequest>(
      LifeAreaDialogComponent,
      {
        width: '440px',
        maxWidth: '95vw',
        data: area ? { area } : null,
      },
    );
    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      const req$ = area
        ? this.lifeAreasService.update(area.id, result)
        : this.lifeAreasService.create(result);
      req$.subscribe(() => this.loadAll());
    });
  }

  protected deleteLifeArea(area: LifeAreaDto): void {
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Life Area',
          message: `Delete "${area.name}"? Goals and habits in this area remain intact.`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.lifeAreasService.delete(area.id).subscribe(() => this.loadAll());
    });
  }

  protected openVacationPassDialog(): void {
    const ref = this.dialog.open<VacationPassDialogComponent, unknown, UpsertVacationPassRequest>(
      VacationPassDialogComponent,
      {
        width: '480px',
        maxWidth: '95vw',
        data: { habits: this.habits() },
      },
    );
    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.habitsService.createVacationPass(result).subscribe((created) => {
        this.scheduleService?.notifyScheduleChanged();
        const removed = created.removedScheduledBlocksCount ?? 0;
        const msg =
          removed > 0
            ? `Rest pass created — removed ${removed} scheduled block(s).`
            : 'Rest pass created.';
        this.snackBar.open(msg, 'Close', { duration: 3500 });
        this.loadAll();
      });
    });
  }

  protected deleteVacationPass(pass: VacationPassDto): void {
    const ref = this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(
      ConfirmDialogComponent,
      {
        width: '400px',
        maxWidth: '95vw',
        data: {
          title: 'Delete Rest Pass',
          message: `Delete rest pass "${pass.title}" (${pass.startDate} to ${pass.endDate})?`,
          confirmText: 'Delete',
          isDestructive: true,
        },
      },
    );
    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }
      this.habitsService.deleteVacationPass(pass.id).subscribe(() => this.loadAll());
    });
  }

  protected formatCalendarReminderBadge(
    mode?: CalendarReminderMode | null,
    minutes?: number | null,
  ): string | null {
    if (mode === 'None') {
      return 'No cal reminder';
    }
    if (mode === 'Custom' && minutes !== null && minutes !== undefined) {
      if (minutes === 0) {
        return 'Cal: at start';
      }
      if (minutes % 1440 === 0) {
        return `Cal: ${minutes / 1440}d before`;
      }
      if (minutes % 60 === 0) {
        return `Cal: ${minutes / 60}h before`;
      }
      return `Cal: ${minutes}m before`;
    }
    return null;
  }

  private applyHighlightParam(highlightId: string | null): void {
    const trimmed = highlightId?.trim() || null;
    if (!trimmed) {
      this.highlightedGoalId.set(null);
      return;
    }
    this.highlightedGoalId.set(trimmed);
    this.selectedTab.set(0);
    this.searchQuery.set('');
    this.selectedAreaId.set(null);
    this.selectedScopeFilter.set('all');
  }

  protected formatHabitWindows(habit: HabitDto): string | null {
    const windows =
      habit.preferredWindows && habit.preferredWindows.length > 0
        ? habit.preferredWindows
        : habit.preferredWindowStartLocal
          ? [
              {
                startLocal: habit.preferredWindowStartLocal,
                endLocal: habit.preferredWindowEndLocal,
              },
            ]
          : [];
    if (windows.length === 0) {
      return null;
    }
    return windows
      .map((w) => (w.endLocal ? `${w.startLocal}–${w.endLocal}` : w.startLocal))
      .join(', ');
  }
}
