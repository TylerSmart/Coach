import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { CalendarSettingsPanelComponent } from './calendar-settings-panel.component';

describe('CalendarSettingsPanelComponent', () => {
  let fixture: ComponentFixture<CalendarSettingsPanelComponent>;
  let component: CalendarSettingsPanelComponent;
  let mockCalendarService: {
    getStatus: ReturnType<typeof vi.fn>;
    getIcsSubscriptions: ReturnType<typeof vi.fn>;
    createIcsSubscription: ReturnType<typeof vi.fn>;
    startGoogleOAuth: ReturnType<typeof vi.fn>;
    syncNow: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    mockCalendarService = {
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
      createIcsSubscription: vi.fn(),
      startGoogleOAuth: vi.fn(),
      syncNow: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [CalendarSettingsPanelComponent],
      providers: [
        provideRouter([]),
        { provide: CalendarService, useValue: mockCalendarService },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(false) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CalendarSettingsPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('displays server OAuth hint and surfaces SSRF error when adding blocked ICS URL', () => {
    expect(component).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('sub-calendar');
    expect(fixture.nativeElement.textContent).toContain('Authentication__Oidc__ClientId');
    expect(fixture.nativeElement.textContent).toContain('GoogleCalendar__ClientId');

    mockCalendarService.createIcsSubscription.mockReturnValue(
      throwError(() => ({ error: { detail: 'Local or private hostnames are not permitted' } })),
    );
    component['icsForm'].setValue({ name: 'Local', url: 'http://localhost/cal.ics' });
    component['addIcsFeed']();

    expect(component['feedError']()).toContain('Local or private hostnames');
  });

  it('submits goalOnlyCalendarIds for selected Google calendars and updates ICS default scope', () => {
    const updateSelectedCalendars = vi.fn().mockReturnValue(
      of({
        id: 'conn-1',
        provider: 'Google',
        isConfiguredOnServer: true,
        isConnected: true,
        accountEmail: 'user@example.com',
        coachCalendarId: 'coach-cal',
        coachCalendarName: 'Coach',
        selectedReadCalendarIds: ['primary', 'wife@example.com'],
        goalOnlyCalendarIds: ['wife@example.com'],
        availableCalendars: [],
        lastSyncedAtUtc: null,
        lastError: null,
      }),
    );
    const updateIcsSubscription = vi.fn().mockReturnValue(
      of({
        id: 'ics-1',
        name: 'Partner ICS',
        maskedUrl: 'https://example.com/...',
        colorToken: 'secondary',
        isEnabled: true,
        includeInDefaultConflicts: false,
        lastSyncedAtUtc: null,
        lastError: null,
        eventCount: 0,
        createdAt: '2026-12-01T00:00:00Z',
        modifiedAt: '2026-12-01T00:00:00Z',
      }),
    );
    Object.assign(mockCalendarService, {
      updateSelectedCalendars,
      updateIcsSubscription,
    });

    component['selectedCalendarIds'].set(['primary', 'wife@example.com']);
    component['toggleGoalOnlyCalendar']('wife@example.com', true);
    component['saveSelectedCalendars']();

    expect(updateSelectedCalendars).toHaveBeenCalledWith({
      selectedReadCalendarIds: ['primary', 'wife@example.com'],
      goalOnlyCalendarIds: ['wife@example.com'],
    });

    component['setIcsDefaultScope'](
      {
        id: 'ics-1',
        name: 'Partner ICS',
        maskedUrl: 'https://example.com/...',
        colorToken: 'secondary',
        isEnabled: true,
        includeInDefaultConflicts: true,
        lastSyncedAtUtc: null,
        lastError: null,
        eventCount: 0,
        createdAt: '2026-12-01T00:00:00Z',
        modifiedAt: '2026-12-01T00:00:00Z',
      },
      false,
    );

    expect(updateIcsSubscription).toHaveBeenCalledWith(
      'ics-1',
      expect.objectContaining({ includeInDefaultConflicts: false }),
    );
  });

  it('requires confirmation before disconnecting Google Calendar or deleting an ICS feed', () => {
    const disconnectGoogle = vi.fn().mockReturnValue(of(void 0));
    const deleteIcsSubscription = vi.fn().mockReturnValue(of(void 0));
    Object.assign(mockCalendarService, { disconnectGoogle, deleteIcsSubscription });

    const dialog = TestBed.inject(MatDialog) as unknown as { open: ReturnType<typeof vi.fn> };
    dialog.open.mockReturnValue({ afterClosed: () => of(false) });

    component['disconnectGoogle']();
    component['deleteIcsFeed']({
      id: 'ics-1',
      name: 'Partner ICS',
      maskedUrl: 'https://example.com/...',
      colorToken: 'secondary',
      isEnabled: true,
      includeInDefaultConflicts: true,
      lastSyncedAtUtc: null,
      lastError: null,
      eventCount: 0,
      createdAt: '2026-12-01T00:00:00Z',
      modifiedAt: '2026-12-01T00:00:00Z',
    });

    expect(disconnectGoogle).not.toHaveBeenCalled();
    expect(deleteIcsSubscription).not.toHaveBeenCalled();

    dialog.open.mockReturnValue({ afterClosed: () => of(true) });
    component['disconnectGoogle']();
    component['deleteIcsFeed']({
      id: 'ics-1',
      name: 'Partner ICS',
      maskedUrl: 'https://example.com/...',
      colorToken: 'secondary',
      isEnabled: true,
      includeInDefaultConflicts: true,
      lastSyncedAtUtc: null,
      lastError: null,
      eventCount: 0,
      createdAt: '2026-12-01T00:00:00Z',
      modifiedAt: '2026-12-01T00:00:00Z',
    });

    expect(disconnectGoogle).toHaveBeenCalledTimes(1);
    expect(deleteIcsSubscription).toHaveBeenCalledWith('ics-1');
  });

  it('shows error state, reconnects Google Calendar in place, and surfaces sync warnings', () => {
    mockCalendarService.getStatus.mockReturnValue(
      of({
        id: 'conn-1',
        provider: 'Google',
        isConfiguredOnServer: true,
        isConnected: true,
        accountEmail: 'user@example.com',
        coachCalendarId: 'coach-cal',
        coachCalendarName: 'Coach',
        selectedReadCalendarIds: ['primary'],
        goalOnlyCalendarIds: [],
        availableCalendars: [],
        lastSyncedAtUtc: '2026-12-30T17:03:42Z',
        lastError: 'Failed to exchange Google OAuth token (HTTP 400): invalid_grant',
      }),
    );
    mockCalendarService.startGoogleOAuth.mockReturnValue(
      of({
        isConfigured: true,
        authorizationUrl: 'https://accounts.google.com/o/oauth2/v2/auth?state=reauth',
        message: null,
      }),
    );
    mockCalendarService.syncNow.mockReturnValue(
      of({
        syncedGoogleEvents: 0,
        syncedIcsEvents: 0,
        conflictsDetected: 0,
        warnings: ['Google Calendar sync warning: invalid_grant'],
        syncedAtUtc: '2027-01-02T01:16:39Z',
      }),
    );

    component['loadData'](false);
    fixture.detectChanges();

    const statusBadge = fixture.nativeElement.querySelector(
      '[data-testid="google-connection-status-badge"]',
    ) as HTMLElement | null;
    expect(statusBadge?.textContent).toContain('Needs attention');

    const errorBanner = fixture.nativeElement.querySelector(
      '[data-testid="google-sync-error"]',
    ) as HTMLElement | null;
    expect(errorBanner?.textContent).toContain('invalid_grant');

    const navSpy = vi
      .spyOn(
        component as unknown as { navigateToExternalUrl: (url: string) => void },
        'navigateToExternalUrl',
      )
      .mockImplementation(() => undefined);

    const reconnectBtn = fixture.nativeElement.querySelector(
      '[data-testid="reconnect-google-calendar-btn"]',
    ) as HTMLButtonElement | null;
    expect(reconnectBtn).toBeTruthy();
    expect(reconnectBtn?.disabled).toBe(false);
    reconnectBtn!.click();

    expect(mockCalendarService.startGoogleOAuth).toHaveBeenCalledTimes(1);
    expect(navSpy).toHaveBeenCalledWith(
      'https://accounts.google.com/o/oauth2/v2/auth?state=reauth',
    );

    const snackBar = TestBed.inject(MatSnackBar) as unknown as { open: ReturnType<typeof vi.fn> };
    component['syncNow']();
    expect(snackBar.open).toHaveBeenCalledWith(
      expect.stringContaining('invalid_grant'),
      'Close',
      expect.objectContaining({ duration: 6000 }),
    );
  });
});
