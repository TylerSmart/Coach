import { DecimalPipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import {
  HabitDto,
  SosPepTalkResponseDto,
  SosRescueContextDto,
} from '../../../core/models/coach.models';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { TodayService } from '../../../core/services/today/today.service';
import {
  SlipLogDialogComponent,
  SlipLogDialogResult,
} from '../slip-log-dialog/slip-log-dialog.component';

export interface SosRescueDialogData {
  habit?: HabitDto | null;
  habits?: HabitDto[];
}

@Component({
  selector: 'app-sos-rescue-dialog',
  imports: [
    DecimalPipe,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatButtonToggleModule,
    MatCardModule,
    MatFormFieldModule,
    MatSelectModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './sos-rescue-dialog.component.html',
  styleUrl: './sos-rescue-dialog.component.scss',
})
export class SosRescueDialogComponent implements OnInit {
  private readonly todayService = inject(TodayService);
  private readonly habitsService = inject(HabitsService);
  private readonly coachAiService = inject(CoachAiService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogRef = inject(MatDialogRef<SosRescueDialogComponent>);
  protected readonly data = inject<SosRescueDialogData | null>(MAT_DIALOG_DATA, { optional: true });

  protected readonly habits = signal<HabitDto[]>(this.data?.habits ?? []);
  protected readonly selectedHabitId = signal<string | null>(this.data?.habit?.id ?? null);
  protected readonly context = signal<SosRescueContextDto | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly pauseDurationSeconds = signal<number>(180);
  protected readonly pauseRemainingSeconds = signal<number>(180);
  protected readonly pauseRunning = signal<boolean>(false);
  protected readonly isSubmitting = signal<boolean>(false);
  protected readonly pepTalk = signal<SosPepTalkResponseDto | null>(null);
  protected readonly isLoadingPepTalk = signal<boolean>(false);

  private timerId: ReturnType<typeof setInterval> | null = null;

  protected readonly formattedPause = computed(() => {
    const secs = this.pauseRemainingSeconds();
    const mins = Math.floor(secs / 60);
    const rem = secs % 60;
    return `${String(mins).padStart(2, '0')}:${String(rem).padStart(2, '0')}`;
  });

  constructor() {
    this.destroyRef.onDestroy(() => {
      if (this.timerId !== null) {
        clearInterval(this.timerId);
      }
    });
  }

  ngOnInit(): void {
    if (this.habits().length === 0) {
      this.habitsService.getHabits().subscribe({
        next: (list) => this.habits.set(list),
        error: () => undefined,
      });
    }
    this.loadContext(this.selectedHabitId() ?? undefined);
  }

  protected onHabitSelectionChange(habitId: string | null): void {
    this.selectedHabitId.set(habitId);
    this.pepTalk.set(null);
    this.loadContext(habitId ?? undefined);
  }

  protected askCoachPepTalk(): void {
    if (this.isLoadingPepTalk()) {
      return;
    }
    this.isLoadingPepTalk.set(true);
    this.coachAiService.getSosPepTalk(this.context()?.habitId ?? this.selectedHabitId()).subscribe({
      next: (res) => {
        this.pepTalk.set(res);
        this.isLoadingPepTalk.set(false);
      },
      error: () => {
        this.isLoadingPepTalk.set(false);
      },
    });
  }

  protected loadContext(habitId?: string): void {
    this.isLoading.set(true);
    this.todayService.getSosContext(habitId).subscribe({
      next: (ctx) => {
        this.context.set(ctx);
        if (ctx.habitId && !this.selectedHabitId()) {
          this.selectedHabitId.set(ctx.habitId);
        }
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  protected setPausePreset(minutes: number): void {
    this.stopPauseTimer();
    const secs = minutes * 60;
    this.pauseDurationSeconds.set(secs);
    this.pauseRemainingSeconds.set(secs);
  }

  protected togglePauseTimer(): void {
    if (this.pauseRunning()) {
      this.stopPauseTimer();
      return;
    }

    if (this.pauseRemainingSeconds() <= 0) {
      this.pauseRemainingSeconds.set(this.pauseDurationSeconds());
    }

    this.pauseRunning.set(true);
    this.timerId = setInterval(() => {
      const next = this.pauseRemainingSeconds() - 1;
      if (next <= 0) {
        this.pauseRemainingSeconds.set(0);
        this.stopPauseTimer();
      } else {
        this.pauseRemainingSeconds.set(next);
      }
    }, 1000);
  }

  protected doMinimumViable(): void {
    const habitId = this.context()?.habitId ?? this.selectedHabitId();
    if (!habitId) {
      this.dialogRef.close();
      return;
    }

    this.isSubmitting.set(true);
    this.habitsService.recordLog(habitId, { status: 'MinimumViable' }).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.habitsService.notifyHabitsChanged();
        this.todayService.requestRefresh();
        this.snackBar.open('Minimum Viable logged — streak protected!', 'Close', {
          duration: 3000,
        });
        this.dialogRef.close(true);
      },
      error: () => {
        this.isSubmitting.set(false);
      },
    });
  }

  protected rodeItOut(): void {
    const ctx = this.context();
    if (ctx?.habitId && ctx.habitKind === 'QuitAvoid') {
      this.isSubmitting.set(true);
      this.habitsService.recordLog(ctx.habitId, { status: 'Full' }).subscribe({
        next: () => {
          this.isSubmitting.set(false);
          this.habitsService.notifyHabitsChanged();
          this.todayService.requestRefresh();
          this.snackBar.open('Clean day recorded — urge surfed!', 'Close', { duration: 3000 });
          this.dialogRef.close(true);
        },
        error: () => {
          this.isSubmitting.set(false);
        },
      });
      return;
    }

    this.snackBar.open('Urge surfed. Keep going!', 'Close', { duration: 2500 });
    this.dialogRef.close();
  }

  protected openSlipHonestly(): void {
    const habitId = this.context()?.habitId ?? this.selectedHabitId();
    const habit = this.habits().find((h) => h.id === habitId) ?? this.data?.habit;
    if (!habit) {
      this.dialogRef.close();
      return;
    }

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
          status: result.status,
          slipReasonTags: result.slipReasonTags,
          loggedValue: result.loggedValue,
          note: result.note,
        })
        .subscribe(() => {
          this.habitsService.notifyHabitsChanged();
          this.todayService.requestRefresh();
          this.dialogRef.close(true);
        });
    });
  }

  protected close(): void {
    this.dialogRef.close();
  }

  private stopPauseTimer(): void {
    this.pauseRunning.set(false);
    if (this.timerId !== null) {
      clearInterval(this.timerId);
      this.timerId = null;
    }
  }
}
