import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { ActivatedRoute } from '@angular/router';
import {
  CoachPersonaPreset,
  EnergyPeakWindow,
  UpdateCoachPreferencesRequest,
} from '../../../core/models/coach.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { AdminLlmPanelComponent } from '../admin-llm-panel/admin-llm-panel.component';
import { CalendarSettingsPanelComponent } from '../calendar-settings-panel/calendar-settings-panel.component';

@Component({
  selector: 'app-coach-settings',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatTabsModule,
    CalendarSettingsPanelComponent,
    AdminLlmPanelComponent,
  ],
  templateUrl: './coach-settings.component.html',
  styleUrl: './coach-settings.component.scss',
})
export class CoachSettingsComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly preferencesService = inject(CoachPreferencesService);
  private readonly authService = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly selectedTab = signal<number>(0);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isSaving = signal<boolean>(false);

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
    activeDayStartLocal: ['07:00', [Validators.required]],
    activeDayEndLocal: ['22:00', [Validators.required]],
    quietHoursStartLocal: ['22:30'],
    quietHoursEndLocal: ['06:30'],
    energyPeakWindow: ['Morning' as EnergyPeakWindow],
    aiEnabled: [true],
    personaPreset: ['SupportivePragmatic' as CoachPersonaPreset],
    personalContextNote: [''],
    morningRitualTimeLocal: ['07:30', [Validators.required]],
    eveningRitualTimeLocal: ['20:30', [Validators.required]],
    enableMorningPush: [true],
    enableEveningPush: [true],
    enableAtRiskNudgePush: [true],
    enableCalendarConflictPush: [true],
    enableWeeklyBriefPush: [true],
    defaultBufferMinutes: [5],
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
        this.form.patchValue({
          timeZoneId: prefs.timeZoneId,
          activeDayStartLocal: prefs.activeDayStartLocal,
          activeDayEndLocal: prefs.activeDayEndLocal,
          quietHoursStartLocal: prefs.quietHoursStartLocal ?? '',
          quietHoursEndLocal: prefs.quietHoursEndLocal ?? '',
          energyPeakWindow: prefs.energyPeakWindow,
          aiEnabled: prefs.aiEnabled,
          personaPreset: prefs.personaPreset,
          personalContextNote: prefs.personalContextNote ?? '',
          morningRitualTimeLocal: prefs.morningRitualTimeLocal,
          eveningRitualTimeLocal: prefs.eveningRitualTimeLocal,
          enableMorningPush: prefs.enableMorningPush,
          enableEveningPush: prefs.enableEveningPush,
          enableAtRiskNudgePush: prefs.enableAtRiskNudgePush,
          enableCalendarConflictPush: prefs.enableCalendarConflictPush,
          enableWeeklyBriefPush: prefs.enableWeeklyBriefPush,
          defaultBufferMinutes: prefs.defaultBufferMinutes,
        });
        this.isLoading.set(false);
      },
      error: () => this.isLoading.set(false),
    });
  }

  protected detectBrowserTimeZone(): void {
    const tz = Intl?.DateTimeFormat?.().resolvedOptions().timeZone;
    if (tz) {
      this.form.controls.timeZoneId.setValue(tz);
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
      activeDayStartLocal: v.activeDayStartLocal,
      activeDayEndLocal: v.activeDayEndLocal,
      quietHoursStartLocal: v.quietHoursStartLocal.trim() || null,
      quietHoursEndLocal: v.quietHoursEndLocal.trim() || null,
      energyPeakWindow: v.energyPeakWindow,
      aiEnabled: v.aiEnabled,
      personaPreset: v.personaPreset,
      personalContextNote: v.personalContextNote.trim() || null,
      morningRitualTimeLocal: v.morningRitualTimeLocal,
      eveningRitualTimeLocal: v.eveningRitualTimeLocal,
      enableMorningPush: v.enableMorningPush,
      enableEveningPush: v.enableEveningPush,
      enableAtRiskNudgePush: v.enableAtRiskNudgePush,
      enableCalendarConflictPush: v.enableCalendarConflictPush,
      enableWeeklyBriefPush: v.enableWeeklyBriefPush,
      defaultBufferMinutes: v.defaultBufferMinutes,
    };

    this.preferencesService.updatePreferences(req).subscribe({
      next: () => {
        this.isSaving.set(false);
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
}
