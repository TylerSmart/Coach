import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, OnInit, inject, input, output, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { RouterLink } from '@angular/router';
import { forkJoin, map } from 'rxjs';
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
    MatSelectModule,
    MatStepperModule,
    MatTimepickerModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './onboarding-setup-card.component.html',
  styleUrl: './onboarding-setup-card.component.scss',
})
export class OnboardingSetupCardComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly breakpointObserver = inject(BreakpointObserver);
  private readonly preferencesService = inject(CoachPreferencesService);
  private readonly habitsService = inject(HabitsService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly stepper = viewChild<MatStepper>('onboardingStepper');

  readonly preferences = input<UserCoachPreferencesDto | null>(null);
  readonly started = output<void>();
  readonly completed = output<void>();
  readonly dismissed = output<void>();
  readonly habitsCreated = output<void>();

  protected readonly step = signal<1 | 2 | 3>(1);
  protected readonly step1Completed = signal<boolean>(false);
  protected readonly step2Completed = signal<boolean>(false);
  protected readonly isSaving = signal<boolean>(false);
  protected readonly isCompactStepper = toSignal(
    this.breakpointObserver.observe('(max-width: 600px)').pipe(map((r) => r.matches)),
    { initialValue: false },
  );
  protected readonly timeZoneOptions = signal<string[]>(this.buildTimeZoneOptions());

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

    this.ensureTimeZoneOption(effectiveTz);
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
      this.ensureTimeZoneOption(tz);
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
        this.step1Completed.set(true);
        const stepper = this.stepper();
        if (stepper?.selected) {
          stepper.selected.completed = true;
        }
        this.step.set(2);
        stepper?.next();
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
      this.step2Completed.set(true);
      const stepper = this.stepper();
      if (stepper?.selected) {
        stepper.selected.completed = true;
      }
      this.step.set(3);
      stepper?.next();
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
        this.step2Completed.set(true);
        const stepper = this.stepper();
        if (stepper?.selected) {
          stepper.selected.completed = true;
        }
        this.step.set(3);
        stepper?.next();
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

  private buildTimeZoneOptions(): string[] {
    let zones: string[] = [];
    try {
      if (typeof Intl !== 'undefined' && typeof Intl.supportedValuesOf === 'function') {
        zones = Intl.supportedValuesOf('timeZone');
      }
    } catch {
      zones = [];
    }
    const detected = this.resolveBrowserTimeZone();
    const base =
      zones.length > 0
        ? zones
        : [
            'UTC',
            'America/New_York',
            'America/Chicago',
            'America/Denver',
            'America/Los_Angeles',
            'Europe/London',
            'Europe/Paris',
            'Asia/Tokyo',
          ];
    return Array.from(new Set(['UTC', ...(detected ? [detected] : []), ...base]));
  }

  private ensureTimeZoneOption(tz: string): void {
    if (tz && !this.timeZoneOptions().includes(tz)) {
      this.timeZoneOptions.update((list) => [tz, ...list]);
    }
  }
}
