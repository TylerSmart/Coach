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
import {
  GoalDto,
  GoalStatus,
  LifeAreaDto,
  UpsertGoalRequest,
} from '../../../core/models/coach.models';

export interface GoalDialogData {
  goal?: GoalDto;
  lifeAreas: LifeAreaDto[];
}

@Component({
  selector: 'app-goal-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatIconModule,
  ],
  templateUrl: './goal-dialog.component.html',
  styleUrl: './goal-dialog.component.scss',
})
export class GoalDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<GoalDialogComponent>);
  protected readonly data = inject<GoalDialogData>(MAT_DIALOG_DATA);

  protected readonly isEdit = Boolean(this.data.goal);
  protected readonly statuses: readonly GoalStatus[] = [
    'Active',
    'Paused',
    'Completed',
    'Archived',
  ];

  protected readonly form = this.fb.nonNullable.group({
    title: [this.data.goal?.title ?? '', [Validators.required, Validators.maxLength(200)]],
    lifeAreaId: [this.data.goal?.lifeAreaId ?? (null as string | null)],
    status: [this.data.goal?.status ?? ('Active' as GoalStatus)],
    targetDate: [this.data.goal?.targetDate ?? ''],
    targetValue: [this.data.goal?.targetValue ?? (null as number | null)],
    targetUnit: [this.data.goal?.targetUnit ?? ''],
    currentValue: [this.data.goal?.currentValue ?? (null as number | null)],
    whyStatement: [this.data.goal?.whyStatement ?? ''],
    description: [this.data.goal?.description ?? ''],
  });

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    const payload: UpsertGoalRequest = {
      title: v.title.trim(),
      lifeAreaId: v.lifeAreaId || null,
      status: v.status,
      targetDate: v.targetDate.trim() || null,
      targetValue: v.targetValue,
      targetUnit: v.targetUnit.trim() || null,
      currentValue: v.currentValue,
      whyStatement: v.whyStatement.trim() || null,
      description: v.description.trim() || null,
    };

    this.dialogRef.close(payload);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
