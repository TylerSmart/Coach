import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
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
import {
  BUILT_IN_SLIP_REASON_TAGS,
  HabitDto,
  HabitLogStatus,
} from '../../../core/models/coach.models';

export interface SlipLogDialogData {
  habit: HabitDto;
  initialStatus?: HabitLogStatus;
}

export interface SlipLogDialogResult {
  status: HabitLogStatus;
  slipReasonTags: string[];
  loggedValue: number | null;
  note: string | null;
}

@Component({
  selector: 'app-slip-log-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatChipsModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
  ],
  templateUrl: './slip-log-dialog.component.html',
  styleUrl: './slip-log-dialog.component.scss',
})
export class SlipLogDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<SlipLogDialogComponent>);
  protected readonly data = inject<SlipLogDialogData>(MAT_DIALOG_DATA);

  protected readonly builtInTags = BUILT_IN_SLIP_REASON_TAGS;
  protected readonly selectedTags = signal<string[]>(
    this.data.habit.adherence.todayLog?.slipReasonTags ?? [],
  );
  protected readonly customTags = signal<string[]>([]);

  protected readonly form = this.fb.nonNullable.group({
    customTag: [''],
    loggedValue: [this.data.habit.adherence.todayLog?.loggedValue ?? (null as number | null)],
    note: [this.data.habit.adherence.todayLog?.note ?? ''],
  });

  protected toggleTag(tag: string): void {
    this.selectedTags.update((curr) =>
      curr.includes(tag) ? curr.filter((t) => t !== tag) : [...curr, tag],
    );
  }

  protected setTagSelected(tag: string, selected: boolean): void {
    this.selectedTags.update((curr) => {
      if (selected) {
        return curr.includes(tag) ? curr : [...curr, tag];
      }
      return curr.filter((t) => t !== tag);
    });
  }

  protected addCustomTag(): void {
    const raw = this.form.controls.customTag.value.trim();
    if (!raw) {
      return;
    }
    if (!this.selectedTags().includes(raw)) {
      this.selectedTags.update((curr) => [...curr, raw]);
    }
    if (!this.builtInTags.some((b) => b.value === raw) && !this.customTags().includes(raw)) {
      this.customTags.update((curr) => [...curr, raw]);
    }
    this.form.controls.customTag.setValue('');
  }

  protected save(status: HabitLogStatus = this.data.initialStatus ?? 'Slipped'): void {
    const val = this.form.getRawValue();
    this.dialogRef.close({
      status,
      slipReasonTags: this.selectedTags(),
      loggedValue: val.loggedValue,
      note: val.note.trim() ? val.note.trim() : null,
    } satisfies SlipLogDialogResult);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
