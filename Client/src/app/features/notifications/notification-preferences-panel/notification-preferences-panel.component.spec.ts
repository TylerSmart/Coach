import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Observable, of } from 'rxjs';
import { fromLocalTime } from '../../../core/api/iso-date';
import {
  UpdateCoachPreferencesRequest,
  UserCoachPreferencesDto,
} from '../../../core/models/coach.models';
import { UserNotificationPreferenceDto } from '../../../core/models/notification.models';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { NotificationPreferencesPanelComponent } from './notification-preferences-panel.component';

describe('NotificationPreferencesPanelComponent', () => {
  let fixture: ComponentFixture<NotificationPreferencesPanelComponent>;
  let component: NotificationPreferencesPanelComponent;
  const mockNotificationService = {
    getPreferences: vi.fn<() => Observable<UserNotificationPreferenceDto>>(() =>
      of({
        notifyOnGeneral: true,
        notifyOnSystem: true,
        notifyOnTaskActivity: true,
        notifyOnSecurity: true,
        enableWebPush: true,
        quietHoursStartUtc: null,
        quietHoursEndUtc: null,
        timeZoneId: 'America/Denver',
      }),
    ),
    updatePreferences: vi.fn((req) => of(req)),
  };
  const mockCoachPreferencesService = {
    getPreferences: vi.fn<() => Observable<UserCoachPreferencesDto>>(() =>
      of({
        timeZoneId: 'America/Denver',
        activeDayStartLocal: '07:00',
        activeDayEndLocal: '22:00',
        quietHoursStartLocal: '22:30',
        quietHoursEndLocal: '06:30',
        energyPeakWindow: 'Morning',
        aiEnabled: true,
        personaPreset: 'SupportivePragmatic',
        personalContextNote: null,
        enableAtRiskNudgePush: true,
        enableCalendarConflictPush: true,
        enableWeeklyBriefPush: true,
        defaultBufferMinutes: 5,
        autoProposeScheduleEnabled: true,
        autoProposeHorizonDays: 7,
        autoProposeTimeLocal: '07:00',
        enableAutoProposePush: true,
        enableOverdueBlockReminders: true,
        overdueBlockGraceMinutes: 30,
        autoWeeklyBriefEnabled: true,
        lastAutoWeeklyBriefLocalDate: null,
        hasCompletedOnboarding: true,
        modifiedAt: '2026-12-01T00:00:00Z',
        lastAutoProposedLocalDate: null,
        lastAutoProposedAtUtc: null,
      }),
    ),
    updatePreferences: vi.fn((req: UpdateCoachPreferencesRequest) =>
      of({
        ...req,
        enableOverdueBlockReminders: req.enableOverdueBlockReminders ?? true,
        overdueBlockGraceMinutes: req.overdueBlockGraceMinutes ?? 30,
        autoWeeklyBriefEnabled: req.autoWeeklyBriefEnabled ?? true,
        lastAutoWeeklyBriefLocalDate: null,
        hasCompletedOnboarding: req.hasCompletedOnboarding ?? true,
        modifiedAt: '2026-12-01T00:00:00Z',
        lastAutoProposedLocalDate: null,
        lastAutoProposedAtUtc: null,
      }),
    ),
  };
  const mockSnackBar = { open: vi.fn() };

  beforeEach(async () => {
    mockNotificationService.getPreferences.mockClear();
    mockNotificationService.updatePreferences.mockClear();
    mockCoachPreferencesService.getPreferences.mockClear();
    mockCoachPreferencesService.updatePreferences.mockClear();

    await TestBed.configureTestingModule({
      imports: [NotificationPreferencesPanelComponent],
      providers: [
        provideRouter([]),
        { provide: NotificationService, useValue: mockNotificationService },
        { provide: CoachPreferencesService, useValue: mockCoachPreferencesService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(NotificationPreferencesPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads and saves unified local notification and coach quiet hours preferences', () => {
    expect(mockNotificationService.getPreferences).toHaveBeenCalledTimes(1);
    expect(mockCoachPreferencesService.getPreferences).toHaveBeenCalledTimes(1);

    component.form.controls.notifyOnTaskActivity.setValue(false);
    component.form.controls.quietHoursStartLocal.setValue(fromLocalTime('21:45'));
    component.form.controls.quietHoursEndLocal.setValue(fromLocalTime('06:15'));
    component['save']();

    expect(mockNotificationService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        notifyOnTaskActivity: false,
        quietHoursStartUtc: null,
        quietHoursEndUtc: null,
        timeZoneId: 'America/Denver',
      }),
    );
    expect(mockCoachPreferencesService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        quietHoursStartLocal: '21:45',
        quietHoursEndLocal: '06:15',
      }),
    );
  });
});
