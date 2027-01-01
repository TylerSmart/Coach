import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { CalendarService } from './calendar.service';

describe('CalendarService', () => {
  let service: CalendarService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), CalendarService],
    });
    service = TestBed.inject(CalendarService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads calendar status, creates ICS feeds, and triggers sync', async () => {
    const statusPromise = firstValueFrom(service.getStatus());
    const statusReq = httpMock.expectOne('/api/calendar/status');
    expect(statusReq.request.method).toBe('GET');
    statusReq.flush({ isConfiguredOnServer: false, isConnected: false });
    await expect(statusPromise).resolves.toMatchObject({ isConnected: false });

    const icsPromise = firstValueFrom(
      service.createIcsSubscription({
        name: 'Work Shifts',
        url: 'https://calendar.example.com/shifts.ics',
        colorToken: 'secondary',
      }),
    );
    const icsReq = httpMock.expectOne('/api/calendar/ics');
    expect(icsReq.request.method).toBe('POST');
    icsReq.flush({ id: 'sub-1', name: 'Work Shifts' });
    await expect(icsPromise).resolves.toMatchObject({ id: 'sub-1' });

    const syncPromise = firstValueFrom(service.syncNow());
    const syncReq = httpMock.expectOne('/api/calendar/sync');
    expect(syncReq.request.method).toBe('POST');
    syncReq.flush({
      syncedGoogleEvents: 0,
      syncedIcsEvents: 3,
      conflictsDetected: 0,
      warnings: [],
    });
    await expect(syncPromise).resolves.toMatchObject({ syncedIcsEvents: 3 });
  });

  it('loads writable Google calendars and creates custom Google calendars', async () => {
    const writablePromise = firstValueFrom(service.getWritableGoogleCalendars(true));
    const writableReq = httpMock.expectOne('/api/calendar/google/writable?refresh=true');
    expect(writableReq.request.method).toBe('GET');
    writableReq.flush([
      {
        id: 'shared-1',
        summary: 'Shared Running',
        backgroundColor: null,
        isPrimary: false,
        isCoachCalendar: false,
        accessRole: 'writer',
      },
    ]);
    await expect(writablePromise).resolves.toHaveLength(1);

    const createPromise = firstValueFrom(
      service.createCustomGoogleCalendar({
        summary: 'Coach — Marathon',
        shareWithEmail: 'partner@example.com',
        shareRole: 'writer',
        includeInGoalOnlyConflicts: true,
      }),
    );
    const createReq = httpMock.expectOne('/api/calendar/google/calendars');
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body).toEqual({
      summary: 'Coach — Marathon',
      shareWithEmail: 'partner@example.com',
      shareRole: 'writer',
      includeInGoalOnlyConflicts: true,
    });
    createReq.flush({
      calendar: {
        id: 'new-cal-1',
        summary: 'Coach — Marathon',
        backgroundColor: null,
        isPrimary: false,
        isCoachCalendar: false,
        accessRole: 'owner',
      },
      wasShared: true,
      sharedWithEmail: 'partner@example.com',
      shareWarning: null,
    });
    await expect(createPromise).resolves.toMatchObject({
      wasShared: true,
      calendar: { id: 'new-cal-1' },
    });
  });
});
