import { ComponentFixture, TestBed } from '@angular/core/testing';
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
});
