import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { HabitDto, HabitLogStatus } from '../../../core/models/coach.models';
import { FocusTimerService } from '../../../core/services/focus-timer/focus-timer.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { TodayService } from '../../../core/services/today/today.service';

export interface RoutineRunnerDialogData {
  routineName: string;
  habits: HabitDto[];
  localDate?: string | null;
}

@Component({
  selector: 'app-routine-runner-dialog',
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressBarModule,
    MatSlideToggleModule,
  ],
  templateUrl: './routine-runner-dialog.component.html',
  styleUrl: './routine-runner-dialog.component.scss',
})
export class RoutineRunnerDialogComponent implements OnInit {
  private readonly habitsService = inject(HabitsService);
  private readonly todayService = inject(TodayService);
  protected readonly timerService = inject(FocusTimerService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<RoutineRunnerDialogComponent>);
  protected readonly data = inject<RoutineRunnerDialogData>(MAT_DIALOG_DATA);

  protected readonly currentIndex = signal<number>(0);
  protected readonly isSubmitting = signal<boolean>(false);
  protected readonly finished = signal<boolean>(false);
  protected readonly allPreviouslyCompleted = signal<boolean>(false);
  protected autoStartTimer = false;

  ngOnInit(): void {
    const firstPendingIdx = this.data.habits.findIndex((h) => {
      const st = h.adherence.todayLog?.status;
      return st !== 'Full' && st !== 'MinimumViable' && st !== 'PlannedSkip';
    });

    if (firstPendingIdx >= 0) {
      this.currentIndex.set(firstPendingIdx);
    } else if (this.data.habits.length > 0) {
      this.currentIndex.set(0);
      this.allPreviouslyCompleted.set(true);
    }
  }

  protected readonly currentHabit = computed<HabitDto | null>(() => {
    const idx = this.currentIndex();
    return idx >= 0 && idx < this.data.habits.length ? this.data.habits[idx] : null;
  });

  protected readonly progressPercent = computed(() => {
    if (this.data.habits.length === 0) {
      return 100;
    }
    if (this.finished()) {
      return 100;
    }
    return Math.round((this.currentIndex() / this.data.habits.length) * 100);
  });

  protected startStepTimer(): void {
    const habit = this.currentHabit();
    if (!habit) {
      return;
    }
    this.timerService.startSession({
      habitId: habit.id,
      habitTitle: habit.title,
      mode: 'Countdown',
      durationMinutes: habit.estimatedMinutes ?? 10,
    });
  }

  protected completeStep(status: HabitLogStatus): void {
    const habit = this.currentHabit();
    if (!habit) {
      return;
    }

    const timerSession = this.timerService.session();
    const durationSeconds =
      timerSession?.habitId === habit.id && timerSession.elapsedSeconds > 0
        ? timerSession.elapsedSeconds
        : null;

    this.isSubmitting.set(true);
    this.habitsService
      .recordLog(habit.id, {
        localDate: this.data.localDate ?? undefined,
        status,
        durationSeconds,
      })
      .subscribe({
        next: () => {
          this.isSubmitting.set(false);
          if (timerSession?.habitId === habit.id) {
            this.timerService.stopAndClear();
          }
          this.habitsService.notifyHabitsChanged();
          this.todayService.requestRefresh();
          this.advance();
        },
        error: () => {
          this.isSubmitting.set(false);
          this.snackBar.open('Could not record step.', 'Close', { duration: 3000 });
        },
      });
  }

  protected advance(): void {
    if (this.currentIndex() + 1 >= this.data.habits.length) {
      this.finished.set(true);
    } else {
      this.currentIndex.update((i) => i + 1);
      if (this.autoStartTimer) {
        this.startStepTimer();
      }
    }
  }

  protected prev(): void {
    this.finished.set(false);
    this.currentIndex.update((i) => Math.max(0, i - 1));
  }

  protected close(): void {
    this.dialogRef.close(this.finished());
  }
}
