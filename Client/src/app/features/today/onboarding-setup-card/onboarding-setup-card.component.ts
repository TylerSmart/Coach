import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromLocalTime, toDateOnly, toLocalTime } from '../../../core/api/iso-date';
import {
  UpdateCoachPreferencesRequest,
  UpsertHabitRequest,
  UserCoachPreferencesDto,
} from '../../../core/models/coach.models';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { HabitsService } from '../../../core/services/habits/habits.service';

interface StarterHabitTemplate {
  id: string;
  selected: boolean;
  title: string;
  summary: string;
  request: UpsertHabitRequest;
}

@Component({
  selector: 'app-onboarding-setup-card',
  imports: [
    FormsModule,
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatTimepickerModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './onboarding-setup-card.component.html',
  styleUrl: './onboarding-setup-card.component.scss',
})
export class OnboardingSetupCardComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly preferencesService = inject(CoachPreferencesService);
  private readonly habitsService = inject(HabitsService);
  private readonly snackBar = inject(MatSnackBar);

  readonly preferences = input<UserCoachPreferencesDto | null>(null);
  readonly started = output<void>();
  readonly completed = output<void>();
  readonly dismissed = output<void>();
  readonly habitsCreated = output<void>();

  protected readonly step = signal<1 | 2 | 3>(1);
  protected readonly isSaving = signal<boolean>(false);

  protected readonly prefsForm = this.fb.nonNullable.group({
    timeZoneId: ['UTC', [Validators.required]],
    activeDayStartLocal: [fromLocalTime('07:00') as Date | null, [Validators.required]],
    activeDayEndLocal: [fromLocalTime('22:00') as Date | null, [Validators.required]],
    quietHoursStartLocal: [fromLocalTime('22:30') as Date | null],
    quietHoursEndLocal: [fromLocalTime('06:30') as Date | null],
  });

  protected readonly starterTemplates: StarterHabitTemplate[] = [
    {
      id: 'walk',
      selected: true,
      title: 'Morning Walk',
      summary: '20 min · Min viable: 5-min walk around the block',
      request: {
        title: 'Morning Walk',
        kind: 'Build',
        cadenceType: 'Daily',
        weekdaysMask: 127,
        minimumViableTitle: '5-min walk around the block',
        cueText: 'Right after morning coffee',
        ifThenPlan: 'If the weather is rough, do 5 minutes of indoor stretching instead.',
        estimatedMinutes: 20,
        autoScheduleEnabled: true,
      },
    },
    {
      id: 'water',
      selected: false,
      title: 'Drink 64 oz Water',
      summary: 'Quantitative · Min viable: 32 oz before dinner',
      request: {
        title: 'Drink 64 oz Water',
        kind: 'Quantitative',
        cadenceType: 'Daily',
        weekdaysMask: 127,
        targetValue: 64,
        targetUnit: 'oz',
        minimumViableTitle: '32 oz water',
        minimumViableTarget: 32,
        cueText: 'Keep bottle beside workspace',
        estimatedMinutes: 5,
      },
    },
    {
      id: 'focus',
      selected: false,
      title: 'Daily Deep Focus',
      summary: '25 min · Mon–Fri · Min viable: 10-min focused sprint',
      request: {
        title: 'Daily Deep Focus',
        kind: 'Build',
        cadenceType: 'SpecificWeekdays',
        weekdaysMask: 31,
        minimumViableTitle: '10-min focused sprint',
        ifThenPlan: 'If calendar fills up, protect one 10-min sprint before lunch.',
        estimatedMinutes: 25,
        autoScheduleEnabled: true,
      },
    },
    {
      id: 'doomscroll',
      selected: false,
      title: 'Zero Doomscrolling After 10 PM',
      summary: 'Quit / Avoid guardrail',
      request: {
        title: 'Zero Doomscrolling After 10 PM',
        kind: 'QuitAvoid',
        cadenceType: 'Daily',
        weekdaysMask: 127,
        whyStatement: 'Protect deeper sleep and calm mornings',
        ifThenPlan: 'If tempted to scroll in bed, plug phone across the room.',
        estimatedMinutes: 10,
      },
    },
  ];

  ngOnInit(): void {
    const p = this.preferences();
    const detectedTz = this.resolveBrowserTimeZone();
    const effectiveTz =
      p?.timeZoneId && p.timeZoneId !== 'UTC' && p.timeZoneId !== 'Etc/UTC'
        ? p.timeZoneId
        : (detectedTz ?? p?.timeZoneId ?? 'UTC');

    this.prefsForm.patchValue({
      timeZoneId: effectiveTz,
      activeDayStartLocal: fromLocalTime(p?.activeDayStartLocal ?? '07:00'),
      activeDayEndLocal: fromLocalTime(p?.activeDayEndLocal ?? '22:00'),
      quietHoursStartLocal: fromLocalTime(p?.quietHoursStartLocal ?? '22:30'),
      quietHoursEndLocal: fromLocalTime(p?.quietHoursEndLocal ?? '06:30'),
    });
  }

  protected useBrowserTimeZone(): void {
    const tz = this.resolveBrowserTimeZone();
    if (tz) {
      this.prefsForm.controls.timeZoneId.setValue(tz);
    }
  }

  protected saveStep1AndNext(): void {
    if (this.prefsForm.invalid || this.isSaving()) {
      this.prefsForm.markAllAsTouched();
      return;
    }

    this.started.emit();
    this.isSaving.set(true);
    const req = this.buildPreferencesUpdate(false);
    this.preferencesService.updatePreferences(req).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.step.set(2);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not save preferences.', 'Close', {
          duration: 3000,
        });
      },
    });
  }

  protected createSelectedTemplatesAndNext(): void {
    const chosen = this.starterTemplates.filter((t) => t.selected);
    if (chosen.length === 0) {
      this.step.set(3);
      return;
    }

    if (this.isSaving()) {
      return;
    }

    this.started.emit();
    this.isSaving.set(true);
    const startDate = toDateOnly(new Date());
    forkJoin(
      chosen.map((t) => this.habitsService.createHabit({ ...t.request, startDate })),
    ).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.habitsCreated.emit();
        this.snackBar.open(`Added ${chosen.length} starter habit(s).`, 'Close', {
          duration: 2500,
        });
        this.step.set(3);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.snackBar.open(err?.error?.detail || 'Could not create starter habits.', 'Close', {
          duration: 3000,
        });
      },
    });
  }

  protected finishSetup(): void {
    if (this.isSaving()) {
      return;
    }
    this.isSaving.set(true);
    const req = this.buildPreferencesUpdate(true);
    this.preferencesService.updatePreferences(req).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.completed.emit();
      },
      error: () => {
        this.isSaving.set(false);
        this.completed.emit();
      },
    });
  }

  protected skipSetup(): void {
    if (this.isSaving()) {
      return;
    }
    this.isSaving.set(true);
    const req = this.buildPreferencesUpdate(true);
    this.preferencesService.updatePreferences(req).subscribe({
      next: () => {
        this.isSaving.set(false);
        this.dismissed.emit();
      },
      error: () => {
        this.isSaving.set(false);
        this.dismissed.emit();
      },
    });
  }

  private buildPreferencesUpdate(hasCompletedOnboarding: boolean): UpdateCoachPreferencesRequest {
    const existing = this.preferences();
    const v = this.prefsForm.getRawValue();
    return {
      timeZoneId: v.timeZoneId.trim() || 'UTC',
      activeDayStartLocal:
        toLocalTime(v.activeDayStartLocal) ?? existing?.activeDayStartLocal ?? '07:00',
      activeDayEndLocal: toLocalTime(v.activeDayEndLocal) ?? existing?.activeDayEndLocal ?? '22:00',
      quietHoursStartLocal: toLocalTime(v.quietHoursStartLocal),
      quietHoursEndLocal: toLocalTime(v.quietHoursEndLocal),
      energyPeakWindow: existing?.energyPeakWindow ?? 'Morning',
      aiEnabled: existing?.aiEnabled ?? true,
      personaPreset: existing?.personaPreset ?? 'SupportivePragmatic',
      personalContextNote: existing?.personalContextNote ?? null,
      enableAtRiskNudgePush: existing?.enableAtRiskNudgePush ?? true,
      enableCalendarConflictPush: existing?.enableCalendarConflictPush ?? true,
      enableWeeklyBriefPush: existing?.enableWeeklyBriefPush ?? true,
      defaultBufferMinutes: existing?.defaultBufferMinutes ?? 5,
      autoProposeScheduleEnabled: existing?.autoProposeScheduleEnabled ?? true,
      autoProposeHorizonDays: existing?.autoProposeHorizonDays ?? 7,
      autoProposeTimeLocal: existing?.autoProposeTimeLocal ?? '07:00',
      enableAutoProposePush: existing?.enableAutoProposePush ?? true,
      enableOverdueBlockReminders: existing?.enableOverdueBlockReminders ?? true,
      overdueBlockGraceMinutes: existing?.overdueBlockGraceMinutes ?? 30,
      autoWeeklyBriefEnabled: existing?.autoWeeklyBriefEnabled ?? true,
      hasCompletedOnboarding,
      enableMorningMotivationPush: existing?.enableMorningMotivationPush ?? true,
      morningMotivationTimeLocal: existing?.morningMotivationTimeLocal ?? '07:00',
    };
  }

  private resolveBrowserTimeZone(): string | null {
    try {
      return Intl?.DateTimeFormat?.().resolvedOptions().timeZone ?? null;
    } catch {
      return null;
    }
  }
}
