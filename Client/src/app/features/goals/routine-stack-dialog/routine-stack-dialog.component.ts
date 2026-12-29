import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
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
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromLocalTime, toLocalTime } from '../../../core/api/iso-date';
import {
  HabitDto,
  RoutineStackDto,
  UpsertRoutineStackRequest,
} from '../../../core/models/coach.models';

export interface RoutineStackDialogData {
  routine?: RoutineStackDto;
  habits: HabitDto[];
}

@Component({
  selector: 'app-routine-stack-dialog',
  imports: [
    ReactiveFormsModule,
    CdkTextareaAutosize,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatCardModule,
    MatChipsModule,
    MatFormFieldModule,
    MatInputModule,
    MatSlideToggleModule,
    MatIconModule,
    MatTimepickerModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './routine-stack-dialog.component.html',
  styleUrl: './routine-stack-dialog.component.scss',
})
export class RoutineStackDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<RoutineStackDialogComponent>);
  protected readonly data = inject<RoutineStackDialogData>(MAT_DIALOG_DATA);

  protected readonly isEdit = Boolean(this.data.routine);
  protected readonly selectedHabitIds = signal<string[]>(
    this.data.routine?.habits.map((h) => h.habitId) ?? [],
  );

  protected readonly form = this.fb.nonNullable.group({
    name: [this.data.routine?.name ?? '', [Validators.required, Validators.maxLength(120)]],
    description: [this.data.routine?.description ?? ''],
    preferredWindowStartLocal: [
      fromLocalTime(this.data.routine?.preferredWindowStartLocal ?? '07:00') as Date | null,
    ],
    preferredWindowEndLocal: [
      fromLocalTime(this.data.routine?.preferredWindowEndLocal ?? '08:30') as Date | null,
    ],
    scheduleAsSingleBlock: [this.data.routine?.scheduleAsSingleBlock ?? true],
  });

  protected toggleHabit(habitId: string): void {
    this.selectedHabitIds.update((curr) =>
      curr.includes(habitId) ? curr.filter((id) => id !== habitId) : [...curr, habitId],
    );
  }

  protected moveUp(habitId: string): void {
    this.selectedHabitIds.update((curr) => {
      const idx = curr.indexOf(habitId);
      if (idx <= 0) {
        return curr;
      }
      const copy = [...curr];
      [copy[idx - 1], copy[idx]] = [copy[idx], copy[idx - 1]];
      return copy;
    });
  }

  protected moveDown(habitId: string): void {
    this.selectedHabitIds.update((curr) => {
      const idx = curr.indexOf(habitId);
      if (idx < 0 || idx >= curr.length - 1) {
        return curr;
      }
      const copy = [...curr];
      [copy[idx], copy[idx + 1]] = [copy[idx + 1], copy[idx]];
      return copy;
    });
  }

  protected habitTitle(habitId: string): string {
    return (
      this.data.habits.find((h) => h.id === habitId)?.title ??
      this.data.routine?.habits.find((h) => h.habitId === habitId)?.title ??
      'Habit'
    );
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    const payload: UpsertRoutineStackRequest = {
      name: v.name.trim(),
      description: v.description.trim() || null,
      preferredWindowStartLocal: toLocalTime(v.preferredWindowStartLocal),
      preferredWindowEndLocal: toLocalTime(v.preferredWindowEndLocal),
      scheduleAsSingleBlock: v.scheduleAsSingleBlock,
      sortOrder: this.data.routine?.sortOrder ?? 0,
      orderedHabitIds: this.selectedHabitIds(),
    };
    this.dialogRef.close(payload);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
