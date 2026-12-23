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
import { LifeAreaDto, UpsertLifeAreaRequest } from '../../../core/models/coach.models';

export interface LifeAreaDialogData {
  area?: LifeAreaDto;
}

@Component({
  selector: 'app-life-area-dialog',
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
  templateUrl: './life-area-dialog.component.html',
  styleUrl: './life-area-dialog.component.scss',
})
export class LifeAreaDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<LifeAreaDialogComponent>);
  protected readonly data = inject<LifeAreaDialogData | null>(MAT_DIALOG_DATA, { optional: true });

  protected readonly isEdit = Boolean(this.data?.area);
  protected readonly iconChoices = [
    'directions_run',
    'work',
    'menu_book',
    'self_improvement',
    'home',
    'savings',
    'favorite',
    'brush',
    'code',
    'category',
  ];

  protected readonly form = this.fb.nonNullable.group({
    name: [this.data?.area?.name ?? '', [Validators.required, Validators.maxLength(80)]],
    iconName: [this.data?.area?.iconName ?? 'category'],
    colorToken: [this.data?.area?.colorToken ?? 'primary'],
  });

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    this.dialogRef.close({
      name: v.name.trim(),
      iconName: v.iconName,
      colorToken: v.colorToken,
      sortOrder: this.data?.area?.sortOrder ?? 10,
      isArchived: this.data?.area?.isArchived ?? false,
    } satisfies UpsertLifeAreaRequest);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
