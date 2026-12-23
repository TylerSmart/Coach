import { Component, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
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
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { toDateOnly } from '../../../core/api/iso-date';
import { HabitDto, UpsertVacationPassRequest } from '../../../core/models/coach.models';

export interface VacationPassDialogData {
  habits: HabitDto[];
}

@Component({
  selector: 'app-vacation-pass-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatIconModule,
  ],
  templateUrl: './vacation-pass-dialog.component.html',
  styleUrl: './vacation-pass-dialog.component.scss',
})
export class VacationPassDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<VacationPassDialogComponent>);
  protected readonly data = inject<VacationPassDialogData>(MAT_DIALOG_DATA);

  private readonly todayIso = toDateOnly(new Date());

  protected readonly form = this.fb.nonNullable.group({
    title: ['', [Validators.required, Validators.maxLength(120)]],
    startDate: [this.todayIso, [Validators.required]],
    endDate: [this.todayIso, [Validators.required]],
    appliesToAllHabits: [true],
    habitIds: [[] as string[]],
  });

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    this.dialogRef.close({
      title: v.title.trim(),
      startDate: v.startDate,
      endDate: v.endDate,
      appliesToAllHabits: v.appliesToAllHabits,
      habitIds: v.appliesToAllHabits ? null : v.habitIds,
    } satisfies UpsertVacationPassRequest);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
