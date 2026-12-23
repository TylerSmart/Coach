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
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import { forkJoin, startWith } from 'rxjs';
import { GoalDto, HabitDto } from '../../../core/models/coach.models';
import { AccountService } from '../../../core/services/account/account.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { ThemeService } from '../../../core/services/theme/theme.service';

export interface SearchResultItem {
  readonly id: string;
  readonly type: 'action' | 'habit' | 'goal';
  readonly title: string;
  readonly subtitle: string;
  readonly icon: string;
  readonly actionId?:
    | 'new-habit'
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
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
  host: {
    '(keydown.arrowdown)': 'onArrowDown($event)',
    '(keydown.arrowup)': 'onArrowUp($event)',
    '(keydown.enter)': 'onEnter($event)',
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
      id: 'action-today',
      type: 'action',
      actionId: 'today',
      title: 'Today Hub',
      subtitle: 'View daily check-ins, rituals, and routines',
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

  protected readonly matchedActions = computed<readonly SearchResultItem[]>(() => {
    const query = this.searchQuery().trim().toLowerCase();
    if (!query) {
      return this.quickActions.slice(0, 6);
    }
    return this.quickActions.filter(
      (action) =>
        action.title.toLowerCase().includes(query) || action.subtitle.toLowerCase().includes(query),
    );
  });

  protected readonly matchedItems = computed<readonly SearchResultItem[]>(() => {
    const query = this.searchQuery().trim().toLowerCase();
    const habitHits = (
      !query
        ? this.habits().slice(0, 5)
        : this.habits().filter(
            (h) =>
              h.title.toLowerCase().includes(query) ||
              (h.cueText?.toLowerCase().includes(query) ?? false) ||
              (h.goalTitle?.toLowerCase().includes(query) ?? false),
          )
    ).map((habit) => ({
      id: `habit-${habit.id}`,
      type: 'habit' as const,
      title: habit.title,
      subtitle: `${habit.kind} · ${Math.round(habit.adherence.rolling30DayConsistency)}% (30d)`,
      icon: 'track_changes',
      habit,
    }));

    const goalHits = (
      !query
        ? this.goals().slice(0, 3)
        : this.goals().filter(
            (g) =>
              g.title.toLowerCase().includes(query) ||
              (g.description?.toLowerCase().includes(query) ?? false),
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

  selectResult(item: SearchResultItem): void {
    this.dialogRef.close();

    if (item.type === 'action') {
      switch (item.actionId) {
        case 'new-habit':
          void this.openCreateHabitDialog();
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
      void this.openEditHabitDialog(item.habit);
      return;
    }

    if (item.goal) {
      void this.router.navigate(['/goals']);
    }
  }

  private async openSosDialog(): Promise<void> {
    const { SosRescueDialogComponent } =
      await import('../../today/sos-rescue-dialog/sos-rescue-dialog.component');
    this.dialog.open(SosRescueDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: { habits: this.habits() },
    });
  }

  private async openFocusTimerDialog(): Promise<void> {
    const { FocusTimerDialogComponent } =
      await import('../../today/focus-timer-dialog/focus-timer-dialog.component');
    this.dialog.open(FocusTimerDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
    });
  }

  private async openEditHabitDialog(habit: HabitDto): Promise<void> {
    const { HabitDialogComponent } =
      await import('../../goals/habit-dialog/habit-dialog.component');
    const ref = this.dialog.open(HabitDialogComponent, {
      width: '660px',
      maxWidth: '95vw',
      data: { habit, goals: this.goals(), otherHabits: this.habits() },
    });
    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.habitsService.updateHabit(habit.id, result).subscribe({
        next: (updated) => {
          this.habitsService.notifyHabitsChanged();
          this.snackBar.open(`Habit "${updated.title}" updated`, 'Close', { duration: 3000 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to update habit', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  private async openCreateHabitDialog(): Promise<void> {
    const { HabitDialogComponent } =
      await import('../../goals/habit-dialog/habit-dialog.component');
    const createRef = this.dialog.open(HabitDialogComponent, {
      width: '660px',
      maxWidth: '95vw',
      data: { goals: this.goals(), otherHabits: this.habits() },
    });

    createRef.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }
      this.habitsService.createHabit(result).subscribe({
        next: (created) => {
          this.habitsService.notifyHabitsChanged();
          this.snackBar.open(`Habit "${created.title}" created`, 'Close', { duration: 3000 });
          void this.router.navigate(['/today']);
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to create habit', 'Close', {
            duration: 4000,
          });
        },
      });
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
        '.result-item.active',
      ) as HTMLElement | null;
      if (typeof el?.scrollIntoView === 'function') {
        el.scrollIntoView({ block: 'nearest' });
      }
    }, 0);
  }
}
