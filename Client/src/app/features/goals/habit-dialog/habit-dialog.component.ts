import { Component, computed, inject, signal } from '@angular/core';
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
import {
  COACH_WEEKDAY_OPTIONS,
  GoalDto,
  HabitCadenceType,
  HabitDto,
  HabitKind,
  LifeAreaDto,
  RoutineStackDto,
  UpsertHabitRequest,
} from '../../../core/models/coach.models';
import { toDateOnly } from '../../../core/api/iso-date';

export interface HabitDialogData {
  habit?: HabitDto;
  goals?: GoalDto[];
  lifeAreas?: LifeAreaDto[];
  routines?: RoutineStackDto[];
  otherHabits?: HabitDto[];
  defaultGoalId?: string | null;
  defaultLifeAreaId?: string | null;
}

@Component({
  selector: 'app-habit-dialog',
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
  templateUrl: './habit-dialog.component.html',
  styleUrl: './habit-dialog.component.scss',
})
export class HabitDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<HabitDialogComponent>);
  protected readonly data = inject<HabitDialogData>(MAT_DIALOG_DATA);

  protected readonly isEdit = Boolean(this.data.habit);
  protected readonly weekdayOptions = COACH_WEEKDAY_OPTIONS;
  protected readonly weekdaysMask = signal<number>(this.data.habit?.weekdaysMask ?? 31);

  protected readonly form = this.fb.nonNullable.group({
    title: [this.data.habit?.title ?? '', [Validators.required, Validators.maxLength(200)]],
    kind: [this.data.habit?.kind ?? ('Build' as HabitKind)],
    goalId: [this.data.habit?.goalId ?? this.data.defaultGoalId ?? (null as string | null)],
    lifeAreaId: [
      this.data.habit?.lifeAreaId ?? this.data.defaultLifeAreaId ?? (null as string | null),
    ],
    routineStackId: [this.data.habit?.routineStackId ?? (null as string | null)],
    cadenceType: [this.data.habit?.cadenceType ?? ('Daily' as HabitCadenceType)],
    timesPerWeekTarget: [this.data.habit?.timesPerWeekTarget ?? 3],
    everyNDaysInterval: [this.data.habit?.everyNDaysInterval ?? 2],
    startDate: [this.data.habit?.startDate ?? toDateOnly(new Date())],
    targetValue: [this.data.habit?.targetValue ?? (null as number | null)],
    targetUnit: [this.data.habit?.targetUnit ?? ''],
    minimumViableTitle: [this.data.habit?.minimumViableTitle ?? ''],
    minimumViableTarget: [this.data.habit?.minimumViableTarget ?? (null as number | null)],
    maxAllowedValue: [this.data.habit?.maxAllowedValue ?? (null as number | null)],
    autoCleanMode: [this.data.habit?.autoCleanMode ?? false],
    cueText: [this.data.habit?.cueText ?? ''],
    stackedAfterHabitId: [this.data.habit?.stackedAfterHabitId ?? (null as string | null)],
    ifThenPlan: [this.data.habit?.ifThenPlan ?? ''],
    whyStatement: [this.data.habit?.whyStatement ?? ''],
    preferredWindowStartLocal: [this.data.habit?.preferredWindowStartLocal ?? ''],
    preferredWindowEndLocal: [this.data.habit?.preferredWindowEndLocal ?? ''],
    estimatedMinutes: [this.data.habit?.estimatedMinutes ?? 20],
    bufferMinutes: [this.data.habit?.bufferMinutes ?? 5],
    autoScheduleEnabled: [this.data.habit?.autoScheduleEnabled ?? false],
    rampEnabled: [this.data.habit?.rampEnabled ?? false],
    rampStepDelta: [this.data.habit?.rampStepDelta ?? (null as number | null)],
    rampIntervalWeeks: [this.data.habit?.rampIntervalWeeks ?? 2],
    rampMaxTarget: [this.data.habit?.rampMaxTarget ?? (null as number | null)],
    isMutedForPush: [this.data.habit?.isMutedForPush ?? false],
    isArchived: [this.data.habit?.isArchived ?? false],
  });

  protected readonly availableAnchorHabits = computed(() =>
    (this.data.otherHabits ?? []).filter((h) => h.id !== this.data.habit?.id),
  );

  protected isWeekdaySelected(bit: number): boolean {
    return (this.weekdaysMask() & bit) !== 0;
  }

  protected toggleWeekday(bit: number): void {
    const next = this.weekdaysMask() ^ bit;
    if (next > 0) {
      this.weekdaysMask.set(next);
    }
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    const payload: UpsertHabitRequest = {
      title: v.title.trim(),
      kind: v.kind,
      goalId: v.goalId || null,
      lifeAreaId: v.lifeAreaId || null,
      routineStackId: v.routineStackId || null,
      cadenceType: v.cadenceType,
      weekdaysMask: v.cadenceType === 'SpecificWeekdays' ? this.weekdaysMask() : 127,
      timesPerWeekTarget: v.cadenceType === 'TimesPerWeek' ? v.timesPerWeekTarget : null,
      everyNDaysInterval: v.cadenceType === 'EveryNDays' ? v.everyNDaysInterval : null,
      startDate: v.startDate || null,
      targetValue: v.targetValue,
      targetUnit: v.targetUnit.trim() || null,
      minimumViableTitle: v.minimumViableTitle.trim() || null,
      minimumViableTarget: v.minimumViableTarget,
      maxAllowedValue: v.kind === 'QuitAvoid' ? v.maxAllowedValue : null,
      autoCleanMode: v.kind === 'QuitAvoid' ? v.autoCleanMode : false,
      cueText: v.cueText.trim() || null,
      stackedAfterHabitId: v.stackedAfterHabitId || null,
      ifThenPlan: v.ifThenPlan.trim() || null,
      whyStatement: v.whyStatement.trim() || null,
      preferredWindowStartLocal: v.preferredWindowStartLocal.trim() || null,
      preferredWindowEndLocal: v.preferredWindowEndLocal.trim() || null,
      estimatedMinutes: v.estimatedMinutes,
      bufferMinutes: v.bufferMinutes,
      autoScheduleEnabled: v.autoScheduleEnabled,
      rampEnabled: v.rampEnabled,
      rampStepDelta: v.rampEnabled ? v.rampStepDelta : null,
      rampIntervalWeeks: v.rampEnabled ? v.rampIntervalWeeks : null,
      rampMaxTarget: v.rampEnabled ? v.rampMaxTarget : null,
      isMutedForPush: v.isMutedForPush,
      isArchived: v.isArchived,
    };

    this.dialogRef.close(payload);
  }

  protected close(): void {
    this.dialogRef.close();
  }
}
