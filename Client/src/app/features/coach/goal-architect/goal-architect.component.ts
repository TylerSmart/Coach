import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { forkJoin, of, switchMap } from 'rxjs';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromDateOnly, toDateOnly, toDateOnlyOrNull } from '../../../core/api/iso-date';
import { GoalArchitectDraftDto, HabitKind, LifeAreaDto } from '../../../core/models/coach.models';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { HabitRecurrenceValue } from '../../../core/utils/recurrence-presets';
import { RecurrencePickerComponent } from '../../../shared/components/recurrence-picker/recurrence-picker.component';

interface EditableMilestone {
  included: boolean;
  title: string;
  targetOffsetDays: number;
}

interface EditableHabit {
  included: boolean;
  title: string;
  kind: HabitKind;
  recurrence: HabitRecurrenceValue;
  minimumViableTitle: string;
  cueText: string;
  ifThenPlan: string;
  whyStatement: string;
  estimatedMinutes: number;
  autoScheduleEnabled: boolean;
}

@Component({
  selector: 'app-goal-architect',
  imports: [
    FormsModule,
    RouterLink,
    CdkTextareaAutosize,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatDatepickerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
    RecurrencePickerComponent,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './goal-architect.component.html',
  styleUrl: './goal-architect.component.scss',
})
export class GoalArchitectComponent implements OnInit {
  private readonly coachAiService = inject(CoachAiService);
  private readonly goalsService = inject(GoalsService);
  private readonly habitsService = inject(HabitsService);
  private readonly lifeAreasService = inject(LifeAreasService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly lifeAreas = signal<LifeAreaDto[]>([]);
  protected readonly isDesigning = signal<boolean>(false);
  protected readonly isSaving = signal<boolean>(false);
  protected readonly savedGoalId = signal<string | null>(null);
  protected readonly waitingMessage = signal<string | null>(null);
  protected readonly draftNotice = signal<string | null>(null);
  protected readonly hasDraft = signal<boolean>(false);

  protected promptText = '';
  protected selectedLifeAreaId: string | null = null;
  protected readonly todayAnchor = new Date();

  // Editable review-before-save draft state
  protected draftGoalTitle = '';
  protected draftDescription = '';
  protected draftWhyStatement = '';
  protected draftTargetDate: Date | null = null;
  protected draftMilestones: EditableMilestone[] = [];
  protected draftHabits: EditableHabit[] = [];

  ngOnInit(): void {
    this.lifeAreasService.getAll().subscribe({
      next: (areas) => this.lifeAreas.set(areas),
      error: () => undefined,
    });
  }

  protected designPlan(): void {
    const prompt = this.promptText.trim();
    if (!prompt || this.isDesigning()) {
      return;
    }

    this.isDesigning.set(true);
    this.savedGoalId.set(null);
    this.waitingMessage.set(null);

    this.coachAiService
      .enqueueGoalArchitect({ prompt, lifeAreaId: this.selectedLifeAreaId })
      .subscribe({
        next: (job) => {
          this.isDesigning.set(false);
          if (job.status === 'WaitingForLlmHost') {
            this.waitingMessage.set(
              'Local LLM host is offline — your Goal Architect request is queued cleanly in the database and will run automatically when connected.',
            );
            return;
          }

          if (job.status === 'Succeeded' && job.resultJson) {
            try {
              const draft = JSON.parse(job.resultJson) as GoalArchitectDraftDto;
              this.populateEditableDraft(draft);
            } catch {
              this.snackBar.open('Could not parse Goal Architect draft.', 'Close', {
                duration: 3500,
              });
            }
          }
        },
        error: (err) => {
          this.isDesigning.set(false);
          this.snackBar.open(err?.error?.detail || 'Goal Architect failed.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected addEmptyMilestone(): void {
    this.draftMilestones.push({ included: true, title: '', targetOffsetDays: 30 });
  }

  protected savePlanToGoals(): void {
    if (!this.draftGoalTitle.trim() || this.isSaving()) {
      return;
    }

    this.isSaving.set(true);
    const baseDate = new Date();
    const targetDate = toDateOnlyOrNull(this.draftTargetDate);

    this.goalsService
      .createGoal({
        title: this.draftGoalTitle.trim(),
        lifeAreaId: this.selectedLifeAreaId,
        description: this.draftDescription.trim() || null,
        whyStatement: this.draftWhyStatement.trim() || null,
        status: 'Active',
        targetDate,
      })
      .pipe(
        switchMap((createdGoal) => {
          const milestoneCalls = this.draftMilestones
            .filter((m) => m.included && m.title.trim())
            .map((m, idx) => {
              const due = new Date(
                baseDate.getFullYear(),
                baseDate.getMonth(),
                baseDate.getDate() + Math.max(1, Number(m.targetOffsetDays) || 14),
              );
              return this.goalsService.createMilestone(createdGoal.id, {
                title: m.title.trim(),
                dueDate: toDateOnly(due),
                sortOrder: idx,
              });
            });

          const habitCalls = this.draftHabits
            .filter((h) => h.included && h.title.trim())
            .map((h) =>
              this.habitsService.createHabit({
                title: h.title.trim(),
                goalId: createdGoal.id,
                lifeAreaId: this.selectedLifeAreaId,
                kind: h.kind,
                cadenceType: h.recurrence.cadenceType,
                weekdaysMask: h.recurrence.weekdaysMask,
                timesPerWeekTarget: h.recurrence.timesPerWeekTarget,
                everyNDaysInterval: h.recurrence.everyNDaysInterval,
                recurrenceInterval: h.recurrence.recurrenceInterval,
                recurrenceDayOfMonth: h.recurrence.recurrenceDayOfMonth,
                recurrenceMonthOfYear: h.recurrence.recurrenceMonthOfYear,
                recurrenceMonthlyPattern: h.recurrence.recurrenceMonthlyPattern,
                recurrenceMonthlyOrdinal: h.recurrence.recurrenceMonthlyOrdinal,
                recurrenceMonthlyDayType: h.recurrence.recurrenceMonthlyDayType,
                startDate: toDateOnly(new Date()),
                minimumViableTitle: h.minimumViableTitle.trim() || null,
                cueText: h.cueText.trim() || null,
                ifThenPlan: h.ifThenPlan.trim() || null,
                whyStatement: h.whyStatement.trim() || null,
                estimatedMinutes: h.estimatedMinutes || 20,
                autoScheduleEnabled: h.autoScheduleEnabled,
              }),
            );

          const allOps = [...milestoneCalls, ...habitCalls];
          return allOps.length > 0
            ? forkJoin(allOps).pipe(switchMap(() => of(createdGoal)))
            : of(createdGoal);
        }),
      )
      .subscribe({
        next: (createdGoal) => {
          this.isSaving.set(false);
          this.savedGoalId.set(createdGoal.id);
          this.goalsService.notifyGoalsChanged();
          this.habitsService.notifyHabitsChanged();
          this.snackBar.open('Saved Goal, Milestones, and Habits cleanly.', 'Close', {
            duration: 3000,
          });
        },
        error: (err) => {
          this.isSaving.set(false);
          this.snackBar.open(err?.error?.detail || 'Failed while saving plan.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  private populateEditableDraft(draft: GoalArchitectDraftDto): void {
    this.draftGoalTitle = draft.goalTitle;
    this.draftDescription = draft.description;
    this.draftWhyStatement = draft.whyStatement;
    this.draftTargetDate = fromDateOnly(draft.suggestedTargetDate);
    this.draftNotice.set(draft.notice);
    this.draftMilestones = draft.milestones.map((m) => ({
      included: true,
      title: m.title,
      targetOffsetDays: m.targetOffsetDays,
    }));
    this.draftHabits = draft.habits.map((h) => ({
      included: true,
      title: h.title,
      kind: h.kind,
      recurrence: {
        cadenceType: h.cadenceType,
        weekdaysMask: h.weekdaysMask ?? (h.cadenceType === 'SpecificWeekdays' ? 31 : 127),
        timesPerWeekTarget: h.timesPerWeekTarget,
        everyNDaysInterval: h.everyNDaysInterval ?? null,
        recurrenceInterval: h.recurrenceInterval ?? null,
        recurrenceDayOfMonth: h.recurrenceDayOfMonth ?? null,
        recurrenceMonthOfYear: h.recurrenceMonthOfYear ?? null,
        recurrenceMonthlyPattern: h.recurrenceMonthlyPattern ?? null,
        recurrenceMonthlyOrdinal: h.recurrenceMonthlyOrdinal ?? null,
        recurrenceMonthlyDayType: h.recurrenceMonthlyDayType ?? null,
      },
      minimumViableTitle: h.minimumViableTitle ?? '',
      cueText: h.cueText ?? '',
      ifThenPlan: h.ifThenPlan ?? '',
      whyStatement: h.whyStatement ?? '',
      estimatedMinutes: h.estimatedMinutes || 20,
      autoScheduleEnabled: h.autoScheduleEnabled ?? false,
    }));
    this.hasDraft.set(true);
  }
}
