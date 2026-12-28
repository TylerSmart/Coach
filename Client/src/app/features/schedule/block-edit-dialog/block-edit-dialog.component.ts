import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDatepickerModule } from '@angular/material/datepicker';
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
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import {
  fromDateOnly,
  fromLocalTime,
  toDateOnlyOrNull,
  toLocalTime,
} from '../../../core/api/iso-date';
import {
  CreateOrUpdateBlockRequest,
  HabitDto,
  RoutineStackDto,
  ScheduledBlockDto,
} from '../../../core/models/coach.models';

export interface BlockEditDialogData {
  block?: ScheduledBlockDto;
  defaultDate?: string;
  defaultStartTimeLocal?: string;
  defaultTitle?: string;
  defaultDurationMinutes?: number;
  defaultHabitId?: string | null;
  defaultRoutineStackId?: string | null;
  defaultGoalMilestoneId?: string | null;
  habits?: HabitDto[];
  routines?: RoutineStackDto[];
}

@Component({
  selector: 'app-block-edit-dialog',
  imports: [
    ReactiveFormsModule,
    CdkTextareaAutosize,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatDatepickerModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatIconModule,
    MatTimepickerModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './block-edit-dialog.component.html',
  styleUrl: './block-edit-dialog.component.scss',
})
export class BlockEditDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<BlockEditDialogComponent>);
  protected readonly data = inject<BlockEditDialogData | null>(MAT_DIALOG_DATA, {
    optional: true,
  });

  protected readonly isEdit = Boolean(this.data?.block);
  protected readonly timeRangeError = signal<string | null>(null);

  private readonly initialStart = this.resolveInitialStartTime();
  private readonly initialEnd = this.resolveInitialEndTime(this.initialStart);

  protected readonly form = this.fb.nonNullable.group({
    title: [
      this.data?.block?.title ?? this.data?.defaultTitle ?? '',
      [Validators.required, Validators.maxLength(200)],
    ],
    localDate: [
      (fromDateOnly(this.data?.block?.localDate ?? this.data?.defaultDate) ??
        new Date()) as Date | null,
      [Validators.required],
    ],
    startTime: [fromLocalTime(this.initialStart) as Date | null, [Validators.required]],
    endTime: [fromLocalTime(this.initialEnd) as Date | null, [Validators.required]],
    bufferMinutes: [this.data?.block?.bufferMinutes ?? 5],
    habitId: [this.data?.block?.habitId ?? this.data?.defaultHabitId ?? (null as string | null)],
    routineStackId: [
      this.data?.block?.routineStackId ??
        this.data?.defaultRoutineStackId ??
        (null as string | null),
    ],
    isMinimumViable: [this.data?.block?.isMinimumViable ?? false],
    notes: [this.data?.block?.notes ?? ''],
  });

  protected submit(): void {
    this.timeRangeError.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    const startUtc = this.combineLocalDateTimeToIso(v.localDate, v.startTime);
    const endUtc = this.combineLocalDateTimeToIso(v.localDate, v.endTime);

    if (!startUtc || !endUtc || new Date(endUtc) <= new Date(startUtc)) {
      this.timeRangeError.set('End time must be after start time.');
      return;
    }

    const payload: CreateOrUpdateBlockRequest = {
      title: v.title.trim(),
      startUtc,
      endUtc,
      habitId: v.habitId || null,
      routineStackId: v.routineStackId || null,
      goalMilestoneId:
        this.data?.block?.goalMilestoneId ?? this.data?.defaultGoalMilestoneId ?? null,
      bufferMinutes: Math.max(0, Math.min(60, Number(v.bufferMinutes) || 0)),
      notes: v.notes.trim() || null,
      isMinimumViable: v.isMinimumViable,
    };

    this.dialogRef.close(payload);
  }

  protected close(): void {
    this.dialogRef.close();
  }

  private resolveInitialStartTime(): string {
    if (this.data?.block?.startUtc) {
      return this.formatLocalTime(new Date(this.data.block.startUtc));
    }
    if (this.data?.defaultStartTimeLocal) {
      return this.data.defaultStartTimeLocal;
    }
    return '09:00';
  }

  private resolveInitialEndTime(startTime: string): string {
    if (this.data?.block?.endUtc) {
      return this.formatLocalTime(new Date(this.data.block.endUtc));
    }
    const mins = this.data?.defaultDurationMinutes ?? 30;
    const [h, m] = startTime.split(':').map(Number);
    const total = (h || 9) * 60 + (m || 0) + mins;
    const eh = Math.min(23, Math.floor(total / 60));
    const em = total >= 24 * 60 ? 59 : total % 60;
    return `${String(eh).padStart(2, '0')}:${String(em).padStart(2, '0')}`;
  }

  private formatLocalTime(dt: Date): string {
    return `${String(dt.getHours()).padStart(2, '0')}:${String(dt.getMinutes()).padStart(2, '0')}`;
  }

  private combineLocalDateTimeToIso(
    dateVal: Date | string | null,
    timeVal: Date | string | null,
  ): string | null {
    const dateStr = toDateOnlyOrNull(dateVal);
    const timeStr = toLocalTime(timeVal);
    if (!dateStr || !timeStr) {
      return null;
    }
    const [y, mo, d] = dateStr.split('-').map(Number);
    const [h, mi] = timeStr.split(':').map(Number);
    if (!y || !mo || !d || Number.isNaN(h) || Number.isNaN(mi)) {
      return null;
    }
    return new Date(y, mo - 1, d, h, mi, 0, 0).toISOString();
  }
}
