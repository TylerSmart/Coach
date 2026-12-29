import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  ElementRef,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Router } from '@angular/router';
import { forkJoin, startWith } from 'rxjs';
import { toDateOnly } from '../../../core/api/iso-date';
import { GoalDto, HabitDto, HabitLogStatus } from '../../../core/models/coach.models';
import { AccountService } from '../../../core/services/account/account.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { TodayService } from '../../../core/services/today/today.service';

export type PaletteCommandVerb = 'done' | 'min' | 'skip' | 'timer' | 'sos';

export interface SearchResultItem {
  readonly id: string;
  readonly type: 'action' | 'habit' | 'goal';
  readonly title: string;
  readonly subtitle: string;
  readonly icon: string;
  readonly actionId?:
    | 'new-habit'
    | 'new-goal'
    | 'propose-schedule'
    | 'coach-settings'
    | 'today'
    | 'schedule'
    | 'goals'
    | 'coach'
    | 'analytics'
    | 'sos'
    | 'timer'
    | 'theme'
    | 'account';
  readonly habit?: HabitDto;
  readonly goal?: GoalDto;
}

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatButtonModule,
    MatDividerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatListModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
  host: {
    '(keydown.arrowdown)': 'onArrowDown($event)',
    '(keydown.arrowup)': 'onArrowUp($event)',
    '(keydown.enter)': 'onEnter($event)',
    '(keydown.shift.enter)': 'onShiftEnter($event)',
    '(keydown.alt.e)': 'onAltEdit($event)',
  },
})
export class GlobalSearchDialogComponent implements OnInit {
  protected readonly dialogRef = inject(MatDialogRef<GlobalSearchDialogComponent>);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly habitsService = inject(HabitsService);
  private readonly goalsService = inject(GoalsService);
  private readonly scheduleService = inject(ScheduleService);
  private readonly todayService = inject(TodayService);
  private readonly themeService = inject(ThemeService);
  private readonly accountService = inject(AccountService);

  private readonly searchInputRef = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected readonly searchControl = new FormControl<string>('', { nonNullable: true });
  protected readonly searchQuery = toSignal(
    this.searchControl.valueChanges.pipe(startWith(this.searchControl.value)),
    { initialValue: '' },
  );

  protected readonly isLoading = signal<boolean>(true);
  protected readonly activeIndex = signal<number>(0);
  protected readonly habits = signal<HabitDto[]>([]);
  protected readonly goals = signal<GoalDto[]>([]);

  protected readonly quickActions: readonly SearchResultItem[] = [
    {
      id: 'action-new-habit',
      type: 'action',
      actionId: 'new-habit',
      title: 'New Habit',
      subtitle: 'Create a recurring habit or quit/avoid guardrail',
      icon: 'add_circle',
    },
    {
      id: 'action-new-goal',
      type: 'action',
      actionId: 'new-goal',
      title: 'New Goal',
      subtitle: 'Create a long-term goal with milestones & life area',
      icon: 'flag',
    },
    {
      id: 'action-propose-schedule',
      type: 'action',
      actionId: 'propose-schedule',
      title: "Propose Today's Schedule",
      subtitle: 'Auto-place due habits & routines into today’s open slots',
      icon: 'auto_awesome',
    },
    {
      id: 'action-coach-settings',
      type: 'action',
      actionId: 'coach-settings',
      title: 'Coach Preferences',
      subtitle: 'Configure timezone, active hours, quiet hours, and reminders',
      icon: 'tune',
    },
    {
      id: 'action-today',
      type: 'action',
      actionId: 'today',
      title: 'Today Hub',
      subtitle: 'View daily habits, goals, and routines',
      icon: 'today',
    },
    {
      id: 'action-sos',
      type: 'action',
      actionId: 'sos',
      title: 'SOS Rescue Mode',
      subtitle: 'Pause timer, your Why, and Minimum Viable fallback',
      icon: 'shield',
    },
    {
      id: 'action-timer',
      type: 'action',
      actionId: 'timer',
      title: 'Focus Timer',
      subtitle: 'Start a wake-locked countdown, stopwatch, or Pomodoro',
      icon: 'timer',
    },
    {
      id: 'action-goals',
      type: 'action',
      actionId: 'goals',
      title: 'Goals & Routines',
      subtitle: 'Manage goals, milestones, habits, and vacation passes',
      icon: 'flag',
    },
    {
      id: 'action-schedule',
      type: 'action',
      actionId: 'schedule',
      title: 'Schedule & Calendar',
      subtitle: 'Plan Coach blocks around Google Calendar',
      icon: 'calendar_month',
    },
    {
      id: 'action-coach',
      type: 'action',
      actionId: 'coach',
      title: 'Coach AI',
      subtitle: 'Chat, weekly briefs, and Goal Architect',
      icon: 'psychology',
    },
    {
      id: 'action-analytics',
      type: 'action',
      actionId: 'analytics',
      title: 'Analytics',
      subtitle: 'Heatmaps, habit strength, and exports',
      icon: 'insights',
    },
    {
      id: 'action-theme',
      type: 'action',
      actionId: 'theme',
      title: 'Customize Theme...',
      subtitle: 'Switch palette, color scheme, and font',
      icon: 'palette',
    },
    {
      id: 'action-account',
      type: 'action',
      actionId: 'account',
      title: 'Account Settings',
      subtitle: 'Manage profile, tokens, notifications, and users',
      icon: 'manage_accounts',
    },
  ];

  protected readonly parsedQuery = computed<{ verb: PaletteCommandVerb | null; term: string }>(
    () => {
      const raw = this.searchQuery().trim();
      const match = /^(done|min|skip|timer|sos)(?:\s+(.*))?$/i.exec(raw);
      if (!match) {
        return { verb: null, term: raw.toLowerCase() };
      }
      return {
        verb: match[1].toLowerCase() as PaletteCommandVerb,
        term: (match[2] ?? '').trim().toLowerCase(),
      };
    },
  );

  protected readonly matchedActions = computed<readonly SearchResultItem[]>(() => {
    const parsed = this.parsedQuery();
    if (parsed.verb !== null) {
      return [];
    }
    const query = parsed.term;
    if (!query) {
      return this.quickActions.slice(0, 6);
    }
    return this.quickActions.filter(
      (action) =>
        action.title.toLowerCase().includes(query) || action.subtitle.toLowerCase().includes(query),
    );
  });

  protected readonly matchedItems = computed<readonly SearchResultItem[]>(() => {
    const { verb, term } = this.parsedQuery();
    const mutatingVerb = verb === 'done' || verb === 'min' || verb === 'skip';

    const eligibleHabits = this.habits().filter((h) => {
      if ((mutatingVerb || verb === 'timer') && (h.accessRole ?? 'Owner') === 'Viewer') {
        return false;
      }
      if (verb === 'timer' && h.kind === 'QuitAvoid') {
        return false;
      }
      if (!term) {
        return true;
      }
      return (
        h.title.toLowerCase().includes(term) ||
        (h.cueText?.toLowerCase().includes(term) ?? false) ||
        (h.goalTitle?.toLowerCase().includes(term) ?? false)
      );
    });

    const slicedHabits = !term && !verb ? eligibleHabits.slice(0, 5) : eligibleHabits;

    const verbLabelMap: Record<PaletteCommandVerb, string> = {
      done: 'Press Enter to mark Done',
      min: 'Press Enter for Min Viable',
      skip: 'Press Enter to Planned Skip',
      timer: 'Press Enter to start Timer',
      sos: 'Press Enter for SOS Rescue',
    };

    const habitHits = slicedHabits.map((habit) => {
      const todayStatus = habit.adherence.todayLog?.status;
      const statusText =
        todayStatus === 'Full'
          ? 'Done today'
          : todayStatus === 'MinimumViable'
            ? 'Min Viable today'
            : todayStatus === 'InProgress'
              ? `${habit.adherence.todayLog?.loggedValue ?? 0}/${habit.targetValue ?? '?'} in progress`
              : `${habit.kind} · ${Math.round(habit.adherence.rolling30DayConsistency)}% (30d)`;
      return {
        id: `habit-${habit.id}`,
        type: 'habit' as const,
        title: habit.title,
        subtitle: verb ? `${verbLabelMap[verb]} · ${statusText}` : statusText,
        icon: 'track_changes',
        habit,
      };
    });

    if (verb !== null) {
      return habitHits;
    }

    const goalHits = (
      !term
        ? this.goals().slice(0, 3)
        : this.goals().filter(
            (g) =>
              g.title.toLowerCase().includes(term) ||
              (g.description?.toLowerCase().includes(term) ?? false),
          )
    ).map((goal) => ({
      id: `goal-${goal.id}`,
      type: 'goal' as const,
      title: goal.title,
      subtitle: `Goal · ${Math.round(goal.progressPercent)}% complete`,
      icon: 'flag',
      goal,
    }));

    return [...habitHits, ...goalHits];
  });

  protected readonly searchResults = computed<readonly SearchResultItem[]>(() => [
    ...this.matchedActions(),
    ...this.matchedItems(),
  ]);

  constructor() {
    afterNextRender(() => {
      this.searchInputRef()?.nativeElement.focus();
    });
  }

  ngOnInit(): void {
    this.isLoading.set(true);
    forkJoin({
      habits: this.habitsService.getHabits(),
      goals: this.goalsService.getGoals(),
    }).subscribe({
      next: ({ habits, goals }) => {
        this.habits.set(habits);
        this.goals.set(goals);
        this.isLoading.set(false);
        this.clampActiveIndex();
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  onArrowDown(event: Event): void {
    event.preventDefault();
    const count = this.searchResults().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i + 1) % count);
      this.scrollActiveIntoView();
    }
  }

  onArrowUp(event: Event): void {
    event.preventDefault();
    const count = this.searchResults().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i - 1 + count) % count);
      this.scrollActiveIntoView();
    }
  }

  clearSearch(): void {
    this.searchControl.setValue('');
    this.activeIndex.set(0);
    this.searchInputRef()?.nativeElement.focus();
  }

  onEnter(event: Event): void {
    const kbEvent = event as KeyboardEvent;
    if (kbEvent.shiftKey || kbEvent.altKey || kbEvent.ctrlKey || kbEvent.metaKey) {
      return;
    }
    const target = event.target as HTMLElement | null;
    if (target?.tagName === 'BUTTON') {
      return;
    }
    const results = this.searchResults();
    const index = this.activeIndex();
    if (index >= 0 && index < results.length) {
      event.preventDefault();
      this.selectResult(results[index]);
    }
  }

  onShiftEnter(event: Event): void {
    const results = this.searchResults();
    const index = this.activeIndex();
    if (index < 0 || index >= results.length) {
      return;
    }
    const item = results[index];
    if (item.type === 'habit' && item.habit && (item.habit.accessRole ?? 'Owner') !== 'Viewer') {
      event.preventDefault();
      event.stopPropagation();
      this.quickLogHabit(item.habit, 'MinimumViable');
    }
  }

  onAltEdit(event: Event): void {
    const results = this.searchResults();
    const index = this.activeIndex();
    if (index < 0 || index >= results.length) {
      return;
    }
    const item = results[index];
    if (item.type === 'habit' && item.habit) {
      event.preventDefault();
      event.stopPropagation();
      this.openEditHabitForResult(item.habit);
    }
  }

  selectResult(item: SearchResultItem): void {
    if (item.type === 'action') {
      this.dialogRef.close();
      switch (item.actionId) {
        case 'new-habit':
          void this.openCreateHabitDialog();
          break;
        case 'new-goal':
          void this.openCreateGoalDialog();
          break;
        case 'propose-schedule':
          this.proposeTodaySchedule();
          break;
        case 'coach-settings':
          void this.router.navigate(['/settings']);
          break;
        case 'today':
          void this.router.navigate(['/today']);
          break;
        case 'schedule':
          void this.router.navigate(['/schedule']);
          break;
        case 'goals':
          void this.router.navigate(['/goals']);
          break;
        case 'coach':
          void this.router.navigate(['/coach']);
          break;
        case 'analytics':
          void this.router.navigate(['/analytics']);
          break;
        case 'sos':
          void this.openSosDialog();
          break;
        case 'timer':
          void this.openFocusTimerDialog();
          break;
        case 'theme':
          this.themeService.openThemeSettingsDialog();
          break;
        case 'account':
          this.accountService.openAccountSettingsDialog();
          break;
      }
      return;
    }

    if (item.habit) {
      const verb = this.parsedQuery().verb;
      if (verb === 'done') {
        this.quickLogHabit(item.habit, 'Full');
        return;
      }
      if (verb === 'min') {
        this.quickLogHabit(item.habit, 'MinimumViable');
        return;
      }
      if (verb === 'skip') {
        this.quickLogHabit(item.habit, 'PlannedSkip');
        return;
      }
      if (verb === 'timer') {
        this.openFocusTimerForHabit(item.habit);
        return;
      }
      if (verb === 'sos') {
        this.dialogRef.close();
        void this.openSosDialog(item.habit);
        return;
      }

      const status = item.habit.adherence.todayLog?.status;
      const isViewer = (item.habit.accessRole ?? 'Owner') === 'Viewer';
      if (!isViewer && (!status || status === 'InProgress')) {
        this.quickLogHabit(item.habit, 'Full');
      } else {
        this.openEditHabitForResult(item.habit);
      }
      return;
    }

    if (item.goal) {
      this.dialogRef.close();
      void this.router.navigate(['/goals'], { queryParams: { highlight: item.goal.id } });
    }
  }

  protected quickLogHabit(habit: HabitDto, status: HabitLogStatus): void {
    const mutationId = `mut_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`;
    this.dialogRef.close();
    this.habitsService
      .recordLog(habit.id, {
        status,
        clientMutationId: mutationId,
      })
      .subscribe({
        next: () => {
          this.habitsService.notifyHabitsChanged();
          this.todayService.requestRefresh();
          const label =
            status === 'Full'
              ? 'Logged Done'
              : status === 'MinimumViable'
                ? 'Logged Min Viable'
                : 'Marked Planned Skip';
          this.snackBar.open(`${label} for "${habit.title}".`, 'Close', { duration: 2500 });
        },
        error: () => {
          this.snackBar.open(`Could not update "${habit.title}".`, 'Close', { duration: 3000 });
        },
      });
  }

  protected openFocusTimerForHabit(habit: HabitDto): void {
    this.dialogRef.close();
    void this.openFocusTimerDialog(habit);
  }

  protected openEditHabitForResult(habit: HabitDto): void {
    this.dialogRef.close();
    void this.openEditHabitDialog(habit);
  }

  private proposeTodaySchedule(): void {
    this.scheduleService
      .proposeSchedule({
        startDate: toDateOnly(new Date()),
        days: 1,
        replaceExistingProposals: true,
        includeMilestones: true,
      })
      .subscribe({
        next: (dto) => {
          this.scheduleService.notifyScheduleChanged();
          const count = dto.blocks.filter((b) => b.status === 'Proposed').length;
          const msg =
            count > 0
              ? `Proposed ${count} block(s) for today.`
              : dto.emptyProposalHint || 'No unscheduled items found to propose today.';
          this.snackBar.open(msg, 'Close', { duration: 3500 });
          void this.router.navigate(['/schedule']);
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Could not propose schedule.', 'Close', {
            duration: 3000,
          });
        },
      });
  }

  private async openSosDialog(habit?: HabitDto): Promise<void> {
    const { SosRescueDialogComponent } =
      await import('../../today/sos-rescue-dialog/sos-rescue-dialog.component');
    this.dialog.open(SosRescueDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: { habit: habit ?? null, habits: this.habits() },
    });
  }

  private async openFocusTimerDialog(habit?: HabitDto): Promise<void> {
    const { FocusTimerDialogComponent } =
      await import('../../today/focus-timer-dialog/focus-timer-dialog.component');
    this.dialog.open(FocusTimerDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: habit ? { habit, title: habit.title, defaultMinutes: habit.estimatedMinutes } : null,
    });
  }

  private async openEditHabitDialog(habit: HabitDto): Promise<void> {
    const { HabitDialogComponent } =
      await import('../../goals/habit-dialog/habit-dialog.component');
    const ref = this.dialog.open<InstanceType<typeof HabitDialogComponent>, unknown, HabitDto>(
      HabitDialogComponent,
      {
        width: '660px',
        maxWidth: '95vw',
        data: { habit, goals: this.goals(), otherHabits: this.habits() },
      },
    );
    ref.afterClosed().subscribe((updated) => {
      if (!updated) {
        return;
      }
      this.snackBar.open(`Habit "${updated.title}" updated`, 'Close', { duration: 3000 });
    });
  }

  private async openCreateHabitDialog(): Promise<void> {
    const { HabitDialogComponent } =
      await import('../../goals/habit-dialog/habit-dialog.component');
    const createRef = this.dialog.open<
      InstanceType<typeof HabitDialogComponent>,
      unknown,
      HabitDto
    >(HabitDialogComponent, {
      width: '660px',
      maxWidth: '95vw',
      data: { goals: this.goals(), otherHabits: this.habits() },
    });

    createRef.afterClosed().subscribe((created) => {
      if (!created) {
        return;
      }
      this.snackBar.open(`Habit "${created.title}" created`, 'Close', { duration: 3000 });
      void this.router.navigate(['/today']);
    });
  }

  private async openCreateGoalDialog(): Promise<void> {
    const { GoalDialogComponent } = await import('../../goals/goal-dialog/goal-dialog.component');
    const createRef = this.dialog.open<InstanceType<typeof GoalDialogComponent>, unknown, GoalDto>(
      GoalDialogComponent,
      {
        width: '580px',
        maxWidth: '95vw',
        data: {},
      },
    );

    createRef.afterClosed().subscribe((created) => {
      if (!created) {
        return;
      }
      this.goalsService.notifyGoalsChanged();
      this.snackBar.open(`Goal "${created.title}" created`, 'Close', { duration: 3000 });
      void this.router.navigate(['/goals'], { queryParams: { highlight: created.id } });
    });
  }

  private clampActiveIndex(): void {
    const total = this.searchResults().length;
    if (total === 0) {
      this.activeIndex.set(0);
    } else if (this.activeIndex() >= total) {
      this.activeIndex.set(0);
    }
  }

  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const el = this.hostRef.nativeElement.querySelector(
        '.result-row.active, .result-item.active',
      ) as HTMLElement | null;
      if (typeof el?.scrollIntoView === 'function') {
        el.scrollIntoView({ block: 'nearest' });
      }
    }, 0);
  }
}
