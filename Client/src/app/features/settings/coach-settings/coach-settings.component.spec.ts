import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../../../core/services/auth/auth.service';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { AdminLlmService } from '../../../core/services/coach/admin-llm.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { CoachSettingsComponent } from './coach-settings.component';

describe('CoachSettingsComponent', () => {
  let fixture: ComponentFixture<CoachSettingsComponent>;
  let component: CoachSettingsComponent;
  let mockPrefsService: {
    getPreferences: ReturnType<typeof vi.fn>;
    updatePreferences: ReturnType<typeof vi.fn>;
  };
  let mockCoachAiService: {
    sendTestMorningMotivation: ReturnType<typeof vi.fn>;
  };

  const samplePrefs = {
    timeZoneId: 'America/Denver',
    activeDayStartLocal: '07:00',
    activeDayEndLocal: '22:00',
    quietHoursStartLocal: '22:30',
    quietHoursEndLocal: '06:30',
    energyPeakWindow: 'Morning',
    aiEnabled: true,
    personaPreset: 'SupportivePragmatic',
    personalContextNote: 'Focus on sustainability',
    enableAtRiskNudgePush: true,
    enableCalendarConflictPush: true,
    enableWeeklyBriefPush: true,
    defaultBufferMinutes: 5,
    modifiedAt: '2026-12-01T00:00:00Z',
    autoProposeScheduleEnabled: true,
    autoProposeHorizonDays: 7,
    autoProposeTimeLocal: '07:00',
    enableAutoProposePush: true,
    lastAutoProposedLocalDate: '2026-12-23',
    lastAutoProposedAtUtc: '2026-12-23T14:05:00Z',
    enableOverdueBlockReminders: true,
    overdueBlockGraceMinutes: 45,
    enableMorningMotivationPush: true,
    morningMotivationTimeLocal: '07:15',
  };

  beforeEach(async () => {
    mockPrefsService = {
      getPreferences: vi.fn().mockReturnValue(of(samplePrefs)),
      updatePreferences: vi.fn().mockReturnValue(of(samplePrefs)),
    };
    mockCoachAiService = {
      sendTestMorningMotivation: vi.fn().mockReturnValue(
        of({
          sent: false,
          title: null,
          body: null,
          skippedReason: 'No local LLM workflow is configured yet.',
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [CoachSettingsComponent],
      providers: [
        provideRouter([]),
        { provide: CoachPreferencesService, useValue: mockPrefsService },
        { provide: CoachAiService, useValue: mockCoachAiService },
        {
          provide: CalendarService,
          useValue: {
            getStatus: vi.fn().mockReturnValue(
              of({
                id: null,
                provider: 'Google',
                isConfiguredOnServer: false,
                isConnected: false,
                accountEmail: null,
                coachCalendarId: null,
                coachCalendarName: 'Coach',
                selectedReadCalendarIds: [],
                availableCalendars: [],
                lastSyncedAtUtc: null,
                lastError: null,
              }),
            ),
            getIcsSubscriptions: vi.fn().mockReturnValue(of([])),
          },
        },
        { provide: AuthService, useValue: { currentUser: () => ({ id: '1', isAdmin: false }) } },
        {
          provide: AdminLlmService,
          useValue: {
            getOverview: vi.fn().mockReturnValue(
              of({
                connections: [],
                models: [],
                profiles: [],
                workflows: { fastProfileId: null, reasoningProfileId: null },
              }),
            ),
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CoachSettingsComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads coach preferences and saves updated persona settings', () => {
    expect(component).toBeTruthy();
    expect(mockPrefsService.getPreferences).toHaveBeenCalled();
    expect(component['form'].controls.timeZoneId.value).toBe('America/Denver');

    component['form'].controls.personaPreset.setValue('AnalyticalDataDriven');
    component['save']();

    expect(mockPrefsService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        personaPreset: 'AnalyticalDataDriven',
        timeZoneId: 'America/Denver',
        activeDayStartLocal: '07:00',
        quietHoursStartLocal: '22:30',
        autoProposeScheduleEnabled: true,
        autoProposeHorizonDays: 7,
        autoProposeTimeLocal: '07:00',
        enableAutoProposePush: true,
      }),
    );
  });

  it('displays last auto-proposed status and saves updated rolling schedule settings', () => {
    const statusEl = fixture.nativeElement.querySelector(
      '[data-testid="last-auto-proposed-status"]',
    ) as HTMLElement | null;
    expect(statusEl?.textContent).toContain('2026-12-23');

    component['form'].controls.autoProposeHorizonDays.setValue(5);
    component['form'].controls.enableAutoProposePush.setValue(false);
    component['save']();

    expect(mockPrefsService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        autoProposeScheduleEnabled: true,
        autoProposeHorizonDays: 5,
        enableAutoProposePush: false,
        enableOverdueBlockReminders: true,
        overdueBlockGraceMinutes: 45,
      }),
    );
  });

  it('toggles overdue block reminder delay selector and saves updated overdue reminder settings', () => {
    const graceSelect = fixture.nativeElement.querySelector(
      '[data-testid="overdue-grace-minutes-select"]',
    );
    expect(graceSelect).toBeTruthy();

    component['form'].controls.enableOverdueBlockReminders.setValue(false);
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="overdue-grace-minutes-select"]'),
    ).toBeNull();

    component['form'].controls.enableOverdueBlockReminders.setValue(true);
    component['form'].controls.overdueBlockGraceMinutes.setValue(60);
    component['save']();

    expect(mockPrefsService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        enableOverdueBlockReminders: true,
        overdueBlockGraceMinutes: 60,
      }),
    );
  });

  it('saves morning motivation preferences and triggers test notification check', () => {
    const toggle = fixture.nativeElement.querySelector(
      '[data-testid="enable-morning-motivation-toggle"]',
    );
    expect(toggle).toBeTruthy();

    const testBtn = fixture.nativeElement.querySelector(
      '[data-testid="test-morning-motivation-btn"]',
    ) as HTMLButtonElement | null;
    expect(testBtn).toBeTruthy();
    testBtn!.click();
    expect(mockCoachAiService.sendTestMorningMotivation).toHaveBeenCalled();

    component['form'].controls.enableMorningMotivationPush.setValue(false);
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="test-morning-motivation-btn"]'),
    ).toBeNull();

    component['form'].controls.enableMorningMotivationPush.setValue(true);
    component['save']();

    expect(mockPrefsService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        enableMorningMotivationPush: true,
        morningMotivationTimeLocal: '07:15',
      }),
    );
  });
});
