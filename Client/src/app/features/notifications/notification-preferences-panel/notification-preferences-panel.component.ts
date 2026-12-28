import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { Router } from '@angular/router';
import { catchError, forkJoin, of } from 'rxjs';
import { APP_NAME } from '../../../app.branding';
import { apiErrorMessage } from '../../../core/api/api-error';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromLocalTime, toLocalTime } from '../../../core/api/iso-date';
import {
  UpdateCoachPreferencesRequest,
  UserCoachPreferencesDto,
} from '../../../core/models/coach.models';
import { UserNotificationPreferenceDto } from '../../../core/models/notification.models';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { NotificationService } from '../../../core/services/notification/notification.service';

@Component({
  selector: 'app-notification-preferences-panel',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatTimepickerModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './notification-preferences-panel.component.html',
  styleUrl: './notification-preferences-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotificationPreferencesPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly notificationService = inject(NotificationService);
  private readonly coachPreferencesService = inject(CoachPreferencesService);
  private readonly router = inject(Router);
  private readonly dialogRef = inject(MatDialogRef<unknown>, { optional: true });
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly appName = APP_NAME;
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  private loadedCoachPrefs: UserCoachPreferencesDto | null = null;
  private readonly detectedTimeZone =
    typeof Intl !== 'undefined' && Intl.DateTimeFormat().resolvedOptions().timeZone
      ? Intl.DateTimeFormat().resolvedOptions().timeZone
      : 'UTC';
  protected readonly timeZoneOptions = signal<string[]>(
    Array.from(
      new Set([
        this.detectedTimeZone,
        'UTC',
        'America/New_York',
        'America/Chicago',
        'America/Denver',
        'America/Los_Angeles',
        'America/Phoenix',
        'Europe/London',
        'Europe/Berlin',
        'Asia/Tokyo',
        'Australia/Sydney',
      ]),
    ),
  );

  readonly form = this.fb.nonNullable.group({
    notifyOnGeneral: [true],
    notifyOnSystem: [true],
    notifyOnTaskActivity: [true],
    notifyOnSecurity: [true],
    enableWebPush: [true],
    quietHoursStartLocal: [null as Date | null],
    quietHoursEndLocal: [null as Date | null],
    timeZoneId: [this.detectedTimeZone as string | null],
  });

  ngOnInit(): void {
    forkJoin({
      notif: this.notificationService.getPreferences(),
      coach: this.coachPreferencesService.getPreferences().pipe(catchError(() => of(null))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ notif, coach }) => {
          this.loadedCoachPrefs = coach;
          this.applyLoadedPreferences(notif, coach);
          this.loading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(apiErrorMessage(err, 'Unable to load notification preferences.'));
          this.loading.set(false);
        },
      });
  }

  protected clearQuietHours(): void {
    this.form.patchValue({
      quietHoursStartLocal: null,
      quietHoursEndLocal: null,
    });
  }

  protected openCoachSettings(): void {
    this.dialogRef?.close();
    void this.router.navigateByUrl('/settings');
  }

  protected save(): void {
    if (this.saving()) {
      return;
    }

    const raw = this.form.getRawValue();
    const startLocal = toLocalTime(raw.quietHoursStartLocal);
    const endLocal = toLocalTime(raw.quietHoursEndLocal);
    if ((startLocal === null) !== (endLocal === null)) {
      this.errorMessage.set('Select both local quiet hours start and end, or clear both.');
      return;
    }

    this.saving.set(true);
    this.errorMessage.set(null);

    const notifRequest = {
      notifyOnGeneral: raw.notifyOnGeneral,
      notifyOnSystem: raw.notifyOnSystem,
      notifyOnTaskActivity: raw.notifyOnTaskActivity,
      notifyOnSecurity: raw.notifyOnSecurity,
      enableWebPush: raw.enableWebPush,
      quietHoursStartUtc: null,
      quietHoursEndUtc: null,
      timeZoneId: raw.timeZoneId || this.detectedTimeZone,
    };

    const existing = this.loadedCoachPrefs;
    const coachRequest: UpdateCoachPreferencesRequest = {
      timeZoneId: raw.timeZoneId || existing?.timeZoneId || this.detectedTimeZone,
      activeDayStartLocal: existing?.activeDayStartLocal ?? '07:00',
      activeDayEndLocal: existing?.activeDayEndLocal ?? '22:00',
      quietHoursStartLocal: startLocal,
      quietHoursEndLocal: endLocal,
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
      hasCompletedOnboarding: existing?.hasCompletedOnboarding,
      enableMorningMotivationPush: existing?.enableMorningMotivationPush ?? true,
      morningMotivationTimeLocal: existing?.morningMotivationTimeLocal ?? '07:00',
    };

    forkJoin({
      notif: this.notificationService.updatePreferences(notifRequest),
      coach: this.coachPreferencesService
        .updatePreferences(coachRequest)
        .pipe(catchError(() => of(null))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ notif, coach }) => {
          if (coach) {
            this.loadedCoachPrefs = coach;
          }
          this.applyLoadedPreferences(notif, coach ?? this.loadedCoachPrefs);
          this.saving.set(false);
          this.snackBar.open('Notification preferences saved.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.errorMessage.set(apiErrorMessage(err, 'Unable to save notification preferences.'));
          this.saving.set(false);
        },
      });
  }

  private applyLoadedPreferences(
    notif: UserNotificationPreferenceDto,
    coach: UserCoachPreferencesDto | null,
  ): void {
    const tz = coach?.timeZoneId || notif.timeZoneId || this.detectedTimeZone;
    if (!this.timeZoneOptions().includes(tz)) {
      this.timeZoneOptions.update((list) => [tz, ...list]);
    }
    this.form.patchValue({
      notifyOnGeneral: notif.notifyOnGeneral,
      notifyOnSystem: notif.notifyOnSystem,
      notifyOnTaskActivity: notif.notifyOnTaskActivity,
      notifyOnSecurity: notif.notifyOnSecurity,
      enableWebPush: notif.enableWebPush,
      quietHoursStartLocal: fromLocalTime(coach?.quietHoursStartLocal ?? null),
      quietHoursEndLocal: fromLocalTime(coach?.quietHoursEndLocal ?? null),
      timeZoneId: tz,
    });
  }
}
