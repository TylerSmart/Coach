import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import { Component, inject } from '@angular/core';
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
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromDateOnly, toDateOnlyOrNull } from '../../../core/api/iso-date';
import { GoalMilestoneDto, UpsertGoalMilestoneRequest } from '../../../core/models/coach.models';

export interface MilestoneDialogData {
  goalTitle: string;
  milestone?: GoalMilestoneDto;
}

@Component({
  selector: 'app-milestone-dialog',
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
    MatIconModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './milestone-dialog.component.html',
  styleUrl: './milestone-dialog.component.scss',
})
export class MilestoneDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<MilestoneDialogComponent>);
  protected readonly data = inject<MilestoneDialogData>(MAT_DIALOG_DATA);

  protected readonly isEdit = Boolean(this.data.milestone);

  protected readonly form = this.fb.nonNullable.group({
    title: [this.data.milestone?.title ?? '', [Validators.required, Validators.maxLength(200)]],
    dueDate: [fromDateOnly(this.data.milestone?.dueDate) as Date | null],
    estimatedMinutes: [this.data.milestone?.estimatedMinutes ?? (null as number | null)],
    notes: [this.data.milestone?.notes ?? ''],
  });

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    const payload: UpsertGoalMilestoneRequest = {
      title: v.title.trim(),
      dueDate: toDateOnlyOrNull(v.dueDate),
      estimatedMinutes: v.estimatedMinutes,
      notes: v.notes.trim() || null,
      sortOrder: this.data.milestone?.sortOrder ?? 0,
      isCompleted: this.data.milestone?.isCompleted ?? false,
    };

    this.dialogRef.close(payload);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
