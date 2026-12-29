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
});
