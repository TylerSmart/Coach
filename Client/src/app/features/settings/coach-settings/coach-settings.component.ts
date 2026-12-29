import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { ActivatedRoute } from '@angular/router';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromLocalTime, toLocalTime } from '../../../core/api/iso-date';
import {
  CoachPersonaPreset,
  EnergyPeakWindow,
  UpdateCoachPreferencesRequest,
} from '../../../core/models/coach.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { AdminLlmPanelComponent } from '../admin-llm-panel/admin-llm-panel.component';
import { CalendarSettingsPanelComponent } from '../calendar-settings-panel/calendar-settings-panel.component';

@Component({
  selector: 'app-coach-settings',
  imports: [
    ReactiveFormsModule,
    CdkTextareaAutosize,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatRadioModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatTabsModule,
    MatTimepickerModule,
    CalendarSettingsPanelComponent,
    AdminLlmPanelComponent,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './coach-settings.component.html',
  styleUrl: './coach-settings.component.scss',
})
export class CoachSettingsComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly preferencesService = inject(CoachPreferencesService);
  private readonly coachAiService = inject(CoachAiService);
  private readonly authService = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly selectedTab = signal<number>(0);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isSaving = signal<boolean>(false);
  protected readonly isTestingMorningMotivation = signal<boolean>(false);
  protected readonly browserTimeZone = this.resolveBrowserTimeZone();
  protected readonly timeZoneOptions = signal<string[]>(this.buildTimeZoneOptions());
  protected readonly lastAutoProposedLocalDate = signal<string | null>(null);
  protected readonly lastAutoProposedAtUtc = signal<string | null>(null);
  private hasCompletedOnboarding = false;

  protected readonly personas: readonly {
    value: CoachPersonaPreset;
    label: string;
    desc: string;
    icon: string;
  }[] = [
    {
      value: 'SupportivePragmatic',
      label: 'Supportive & Pragmatic',
      desc: 'Calm, practical, zero guilt-tripping with concrete next steps.',
      icon: 'handshake',
    },
    {
      value: 'DirectToughLove',
      label: 'Direct & Tough-Love',
      desc: 'Candid, concise accountability that calls out excuses kindly.',
      icon: 'bolt',
    },
    {
      value: 'AnalyticalDataDriven',
      label: 'Analytical & Data-Driven',
      desc: 'Focuses on consistency patterns, timing windows, and friction metrics.',
      icon: 'analytics',
    },
    {
      value: 'WarmAccountability',
      label: 'Warm Accountability Partner',
      desc: 'Encouraging check-in style that celebrates small wins and consistency.',
      icon: 'favorite',
    },
  ];

  protected readonly form = this.fb.nonNullable.group({
    timeZoneId: ['UTC', [Validators.required]],
    activeDayStartLocal: [fromLocalTime('07:00') as Date | null, [Validators.required]],
    activeDayEndLocal: [fromLocalTime('22:00') as Date | null, [Validators.required]],
    quietHoursStartLocal: [fromLocalTime('22:30') as Date | null],
    quietHoursEndLocal: [fromLocalTime('06:30') as Date | null],
    energyPeakWindow: ['Morning' as EnergyPeakWindow],
    aiEnabled: [true],
    personaPreset: ['SupportivePragmatic' as CoachPersonaPreset],
    personalContextNote: [''],
    enableAtRiskNudgePush: [true],
    enableCalendarConflictPush: [true],
    enableWeeklyBriefPush: [true],
    defaultBufferMinutes: [5],
    autoProposeScheduleEnabled: [true],
    autoProposeHorizonDays: [7, [Validators.required, Validators.min(1), Validators.max(7)]],
    autoProposeTimeLocal: [fromLocalTime('07:00') as Date | null, [Validators.required]],
    enableAutoProposePush: [true],
    enableOverdueBlockReminders: [true],
    overdueBlockGraceMinutes: [30, [Validators.required, Validators.min(5), Validators.max(240)]],
    autoWeeklyBriefEnabled: [true],
    enableMorningMotivationPush: [true],
    morningMotivationTimeLocal: [fromLocalTime('07:00') as Date | null, [Validators.required]],
  });

  ngOnInit(): void {
    const tab = this.route.snapshot.queryParamMap.get('tab');
    if (tab === 'calendar') {
      this.selectedTab.set(1);
    } else if (tab === 'llm' && this.isAdmin()) {
      this.selectedTab.set(2);
    }

    this.preferencesService.getPreferences().subscribe({
      next: (prefs) => {
        if (prefs.timeZoneId) {
          this.ensureTimeZoneOption(prefs.timeZoneId);
        }
        this.form.patchValue({
          timeZoneId: prefs.timeZoneId,
          activeDayStartLocal: fromLocalTime(prefs.activeDayStartLocal),
          activeDayEndLocal: fromLocalTime(prefs.activeDayEndLocal),
          quietHoursStartLocal: fromLocalTime(prefs.quietHoursStartLocal),
          quietHoursEndLocal: fromLocalTime(prefs.quietHoursEndLocal),
          energyPeakWindow: prefs.energyPeakWindow,
          aiEnabled: prefs.aiEnabled,
          personaPreset: prefs.personaPreset,
          personalContextNote: prefs.personalContextNote ?? '',
          enableAtRiskNudgePush: prefs.enableAtRiskNudgePush,
          enableCalendarConflictPush: prefs.enableCalendarConflictPush,
          enableWeeklyBriefPush: prefs.enableWeeklyBriefPush,
          defaultBufferMinutes: prefs.defaultBufferMinutes,
          autoProposeScheduleEnabled: prefs.autoProposeScheduleEnabled,
          autoProposeHorizonDays: prefs.autoProposeHorizonDays,
          autoProposeTimeLocal: fromLocalTime(prefs.autoProposeTimeLocal),
          enableAutoProposePush: prefs.enableAutoProposePush,
          enableOverdueBlockReminders: prefs.enableOverdueBlockReminders ?? true,
          overdueBlockGraceMinutes: prefs.overdueBlockGraceMinutes ?? 30,
          autoWeeklyBriefEnabled: prefs.autoWeeklyBriefEnabled ?? true,
          enableMorningMotivationPush: prefs.enableMorningMotivationPush ?? true,
          morningMotivationTimeLocal: fromLocalTime(prefs.morningMotivationTimeLocal ?? '07:00'),
        });
        this.hasCompletedOnboarding = prefs.hasCompletedOnboarding ?? false;
        this.lastAutoProposedLocalDate.set(prefs.lastAutoProposedLocalDate);
        this.lastAutoProposedAtUtc.set(prefs.lastAutoProposedAtUtc);
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
  }

  protected detectBrowserTimeZone(): void {
    const tz = this.resolveBrowserTimeZone();
    if (tz) {
      this.ensureTimeZoneOption(tz);
      this.form.controls.timeZoneId.setValue(tz);
    }
  }

  protected showUtcMismatchHint(): boolean {
    const current = this.form.controls.timeZoneId.value?.trim();
    const browser = this.browserTimeZone;
    return (
      Boolean(browser) &&
      browser !== 'UTC' &&
      browser !== 'Etc/UTC' &&
      (current === 'UTC' || current === 'Etc/UTC')
    );
  }

  protected formatDateTime(iso: string): string {
    const dt = new Date(iso);
    return Number.isNaN(dt.getTime()) ? iso : dt.toLocaleString();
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
    return Array.from(
      new Set(['UTC', ...(this.browserTimeZone ? [this.browserTimeZone] : []), ...base]),
    );
  }

  private ensureTimeZoneOption(tz: string): void {
    if (tz && !this.timeZoneOptions().includes(tz)) {
      this.timeZoneOptions.update((list) => [tz, ...list]);
    }
  }

  protected save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSaving.set(true);
    const v = this.form.getRawValue();
    const req: UpdateCoachPreferencesRequest = {
      timeZoneId: v.timeZoneId.trim(),
      activeDayStartLocal: toLocalTime(v.activeDayStartLocal) ?? '07:00',
      activeDayEndLocal: toLocalTime(v.activeDayEndLocal) ?? '22:00',
      quietHoursStartLocal: toLocalTime(v.quietHoursStartLocal),
      quietHoursEndLocal: toLocalTime(v.quietHoursEndLocal),
      energyPeakWindow: v.energyPeakWindow,
      aiEnabled: v.aiEnabled,
      personaPreset: v.personaPreset,
      personalContextNote: v.personalContextNote.trim() || null,
      enableAtRiskNudgePush: v.enableAtRiskNudgePush,
      enableCalendarConflictPush: v.enableCalendarConflictPush,
      enableWeeklyBriefPush: v.enableWeeklyBriefPush,
      defaultBufferMinutes: v.defaultBufferMinutes,
      autoProposeScheduleEnabled: v.autoProposeScheduleEnabled,
      autoProposeHorizonDays: Number(v.autoProposeHorizonDays),
      autoProposeTimeLocal: toLocalTime(v.autoProposeTimeLocal) ?? '07:00',
      enableAutoProposePush: v.enableAutoProposePush,
      enableOverdueBlockReminders: v.enableOverdueBlockReminders,
      overdueBlockGraceMinutes: Number(v.overdueBlockGraceMinutes),
      autoWeeklyBriefEnabled: v.autoWeeklyBriefEnabled,
      hasCompletedOnboarding: this.hasCompletedOnboarding,
      enableMorningMotivationPush: v.enableMorningMotivationPush,
      morningMotivationTimeLocal: toLocalTime(v.morningMotivationTimeLocal) ?? '07:00',
    };

    this.preferencesService.updatePreferences(req).subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.lastAutoProposedLocalDate.set(saved.lastAutoProposedLocalDate);
        this.lastAutoProposedAtUtc.set(saved.lastAutoProposedAtUtc);
        this.snackBar.open('Coach preferences saved.', 'Close', { duration: 2500 });
      },
      error: (err) => {
        this.isSaving.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to save preferences.', 'Close', {
          duration: 3500,
        });
      },
    });
  }

  protected testMorningMotivation(): void {
    if (this.isTestingMorningMotivation()) {
      return;
    }
    this.isTestingMorningMotivation.set(true);
    this.coachAiService.sendTestMorningMotivation().subscribe({
      next: (res) => {
        this.isTestingMorningMotivation.set(false);
        if (res.sent) {
          this.snackBar.open(
            `Morning check-in sent: "${res.title ?? 'Good morning from Coach'}"`,
            'Close',
            { duration: 4000 },
          );
        } else {
          this.snackBar.open(res.skippedReason || 'Morning check-in skipped.', 'Close', {
            duration: 4500,
          });
        }
      },
      error: (err) => {
        this.isTestingMorningMotivation.set(false);
        this.snackBar.open(
          err?.error?.detail || 'Could not send test morning notification.',
          'Close',
          { duration: 3500 },
        );
      },
    });
  }
}
