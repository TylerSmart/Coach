import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import { Component, ElementRef, inject, signal, viewChild } from '@angular/core';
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
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromDateOnly, toDateOnlyOrNull } from '../../../core/api/iso-date';
import {
  GoalDto,
  GoalStatus,
  LifeAreaDto,
  UpsertGoalRequest,
} from '../../../core/models/coach.models';

export interface GoalFieldHelpItem {
  readonly title: string;
  readonly body: string;
  readonly example?: string;
}

export const GOAL_FIELD_HELP = {
  title: {
    title: 'Goal title',
    body: 'Name the outcome you want to reach clearly enough that it motivates daily action.',
    example: 'Run a 10K without burning out · Read 12 nonfiction books',
  },
  organization: {
    title: 'Life Area & status',
    body: 'Life Areas help group and filter your goals across Analytics. Pausing a goal keeps all milestones and history safe while taking the pressure off.',
    example: 'Life Area: Health · Status: Active',
  },
  targetDate: {
    title: 'Target date',
    body: 'Optional deadline shown on Goal & Milestone Timelines in Analytics. Leave blank for an ongoing or open-ended goal.',
    example: '6 months from today, or leave blank',
  },
  metrics: {
    title: 'Numeric progress tracking',
    body: 'Optional target and starting value for countable goals. Leave blank if you prefer tracking progress through milestone checkpoints and linked habits instead.',
    example: 'Target: 100 · Current: 15 · Unit: miles',
  },
  why: {
    title: 'Why this matters',
    body: 'A short reminder of the deeper motivation behind this goal. Shown on goal cards and surfaced during SOS Rescue Mode for habits linked to this goal.',
    example: 'Stay energized for long days and weekends with family.',
  },
  description: {
    title: 'Description & scope',
    body: 'Optional context, boundaries, or what "done" looks like. Also gives Coach AI clearer context when generating advice or weekly briefs.',
    example: 'Finish a local 10K comfortably while running 3 days a week.',
  },
} as const satisfies Record<string, GoalFieldHelpItem>;

export type GoalHelpKey = keyof typeof GOAL_FIELD_HELP;

const ALL_HELP_KEYS = Object.keys(GOAL_FIELD_HELP) as GoalHelpKey[];

export interface GoalDialogData {
  goal?: GoalDto;
  lifeAreas: LifeAreaDto[];
}

@Component({
  selector: 'app-goal-dialog',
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
    MatIconModule,
    MatStepperModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './goal-dialog.component.html',
  styleUrl: './goal-dialog.component.scss',
})
export class GoalDialogComponent {
  private readonly fb = inject(FormBuilder);
  private readonly dialogRef = inject(MatDialogRef<GoalDialogComponent>);
  protected readonly data = inject<GoalDialogData>(MAT_DIALOG_DATA);

  protected readonly stepper = viewChild<MatStepper>('goalStepper');
  protected readonly dialogContent = viewChild<ElementRef<HTMLElement>>('dialogContent');

  protected readonly isEdit = Boolean(this.data.goal);
  protected readonly statuses: readonly GoalStatus[] = [
    'Active',
    'Paused',
    'Completed',
    'Archived',
  ];
  protected readonly activeStepIndex = signal<number>(0);
  protected readonly totalSteps = 3;

  protected readonly helpContent = GOAL_FIELD_HELP;
  protected readonly showAllHelp = signal<boolean>(false);
  protected readonly expandedHelpKeys = signal<ReadonlySet<GoalHelpKey>>(new Set());

  protected readonly form = this.fb.nonNullable.group({
    title: [this.data.goal?.title ?? '', [Validators.required, Validators.maxLength(200)]],
    lifeAreaId: [this.data.goal?.lifeAreaId ?? (null as string | null)],
    status: [this.data.goal?.status ?? ('Active' as GoalStatus)],
    targetDate: [fromDateOnly(this.data.goal?.targetDate) as Date | null],
    targetValue: [this.data.goal?.targetValue ?? (null as number | null)],
    targetUnit: [this.data.goal?.targetUnit ?? ''],
    currentValue: [this.data.goal?.currentValue ?? (null as number | null)],
    whyStatement: [this.data.goal?.whyStatement ?? ''],
    description: [this.data.goal?.description ?? ''],
  });

  protected isHelpVisible(key: GoalHelpKey): boolean {
    return this.showAllHelp() || this.expandedHelpKeys().has(key);
  }

  protected toggleHelp(key: GoalHelpKey): void {
    if (this.showAllHelp()) {
      this.showAllHelp.set(false);
      this.expandedHelpKeys.set(new Set(ALL_HELP_KEYS.filter((k) => k !== key)));
      return;
    }

    const next = new Set(this.expandedHelpKeys());
    if (next.has(key)) {
      next.delete(key);
    } else {
      next.add(key);
    }
    this.expandedHelpKeys.set(next);
  }

  protected toggleAllHelp(): void {
    if (this.showAllHelp()) {
      this.showAllHelp.set(false);
      this.expandedHelpKeys.set(new Set());
    } else {
      this.showAllHelp.set(true);
    }
  }

  protected onStepChange(index: number): void {
    this.activeStepIndex.set(index);
    const el = this.dialogContent()?.nativeElement;
    if (el) {
      el.scrollTop = 0;
    }
  }

  protected previousStep(): void {
    this.stepper()?.previous();
  }

  protected nextStep(): void {
    if (this.activeStepIndex() === 0 && this.form.controls.title.invalid) {
      this.form.controls.title.markAsTouched();
      return;
    }
    this.stepper()?.next();
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      const s = this.stepper();
      if (s) {
        s.selectedIndex = 0;
      }
      this.activeStepIndex.set(0);
      return;
    }

    const v = this.form.getRawValue();
    const payload: UpsertGoalRequest = {
      title: v.title.trim(),
      lifeAreaId: v.lifeAreaId || null,
      status: v.status,
      targetDate: toDateOnlyOrNull(v.targetDate),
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
