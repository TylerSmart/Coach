import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { HabitDto, HabitLogStatus } from '../../../core/models/coach.models';
import {
  FocusTimerMode,
  FocusTimerService,
} from '../../../core/services/focus-timer/focus-timer.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { TodayService } from '../../../core/services/today/today.service';

export interface FocusTimerDialogData {
  habit?: HabitDto | null;
  title?: string;
  defaultMinutes?: number;
  localDate?: string | null;
}

@Component({
  selector: 'app-focus-timer-dialog',
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
  ],
  templateUrl: './focus-timer-dialog.component.html',
  styleUrl: './focus-timer-dialog.component.scss',
})
export class FocusTimerDialogComponent {
  protected readonly timerService = inject(FocusTimerService);
  private readonly habitsService = inject(HabitsService);
  private readonly todayService = inject(TodayService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<FocusTimerDialogComponent>);
  protected readonly data = inject<FocusTimerDialogData | null>(MAT_DIALOG_DATA, {
    optional: true,
  });

  protected readonly selectedMode = signal<FocusTimerMode>(
    this.timerService.session()?.mode ?? 'Countdown',
  );
  protected readonly customMinutes = signal<number>(
    this.data?.defaultMinutes ?? this.data?.habit?.estimatedMinutes ?? 20,
  );
  protected readonly isLogging = signal<boolean>(false);
  protected readonly circumference = 2 * Math.PI * 66;

  protected readonly strokeDashoffset = computed(() => {
    const pct = this.timerService.progressPercent();
    return this.circumference - (pct / 100) * this.circumference;
  });

  protected readonly targetHabit = computed(() => this.data?.habit ?? null);

  protected startOrSwitch(): void {
    const title = this.data?.habit?.title ?? this.data?.title ?? 'Deep Focus Session';
    this.timerService.startSession({
      habitId: this.data?.habit?.id ?? null,
      habitTitle: title,
      mode: this.selectedMode(),
      durationMinutes: Math.max(1, this.customMinutes()),
    });
  }

  protected finishAndLog(status: HabitLogStatus = 'Full'): void {
    const session = this.timerService.session();
    const elapsedSeconds = session?.elapsedSeconds ?? 0;
    const habitId = session?.habitId ?? this.data?.habit?.id ?? null;

    if (!habitId) {
      this.timerService.stopAndClear();
      this.dialogRef.close();
      return;
    }

    this.isLogging.set(true);
    const loggedMinutes =
      this.data?.habit?.kind === 'Quantitative'
        ? Math.max(1, Math.round(elapsedSeconds / 60))
        : null;

    this.habitsService
      .recordLog(habitId, {
        localDate: this.data?.localDate ?? undefined,
        status,
        durationSeconds: Math.max(1, elapsedSeconds),
        loggedValue: loggedMinutes,
      })
      .subscribe({
        next: () => {
          this.isLogging.set(false);
          this.timerService.stopAndClear();
          this.habitsService.notifyHabitsChanged();
          this.todayService.requestRefresh();
          this.snackBar.open('Session logged!', 'Close', { duration: 2500 });
          this.dialogRef.close(true);
        },
        error: () => {
          this.isLogging.set(false);
          this.snackBar.open('Could not log session right now.', 'Close', { duration: 3000 });
        },
      });
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
