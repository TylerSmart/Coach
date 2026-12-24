import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { ScheduleService } from './schedule.service';

describe('ScheduleService', () => {
  let service: ScheduleService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), ScheduleService],
    });
    service = TestBed.inject(ScheduleService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches day schedule, proposes slots, confirms, and resolves conflicts', async () => {
    const getPromise = firstValueFrom(service.getSchedule('2026-12-22', 1));
    const getReq = httpMock.expectOne('/api/schedule?days=1&startDate=2026-12-22');
    expect(getReq.request.method).toBe('GET');
    getReq.flush({
      blocks: [],
      externalEvents: [],
      unplacedItems: [],
      conflictCount: 0,
      proposedCount: 0,
    });
    await getPromise;

    const proposePromise = firstValueFrom(service.proposeSchedule({ days: 1 }));
    const proposeReq = httpMock.expectOne('/api/schedule/propose');
    expect(proposeReq.request.method).toBe('POST');
    proposeReq.flush({ proposedCount: 2, blocks: [] });
    await expect(proposePromise).resolves.toMatchObject({ proposedCount: 2 });

    const rescuePromise = firstValueFrom(
      service.resolveConflict('b-1', { action: 'MoveToNextOpenSlot' }),
    );
    const rescueReq = httpMock.expectOne('/api/schedule/conflicts/b-1/resolve');
    expect(rescueReq.request.method).toBe('POST');
    rescueReq.flush({ id: 'b-1', status: 'Confirmed', hasConflict: false });
    await expect(rescuePromise).resolves.toMatchObject({ hasConflict: false });

    const ignorePromise = firstValueFrom(
      service.resolveConflict('b-1', { action: 'IgnoreConflict' }),
    );
    const ignoreReq = httpMock.expectOne('/api/schedule/conflicts/b-1/resolve');
    expect(ignoreReq.request.method).toBe('POST');
    expect(ignoreReq.request.body).toEqual({ action: 'IgnoreConflict' });
    ignoreReq.flush({
      id: 'b-1',
      status: 'Confirmed',
      hasConflict: false,
      hasIgnoredConflicts: true,
    });
    await expect(ignorePromise).resolves.toMatchObject({
      hasConflict: false,
      hasIgnoredConflicts: true,
    });

    const restorePromise = firstValueFrom(service.restoreIgnoredConflicts('b-1'));
    const restoreReq = httpMock.expectOne('/api/schedule/conflicts/b-1/restore');
    expect(restoreReq.request.method).toBe('POST');
    expect(restoreReq.request.body).toEqual({});
    restoreReq.flush({
      id: 'b-1',
      status: 'ConflictDetected',
      hasConflict: true,
      hasIgnoredConflicts: false,
    });
    await expect(restorePromise).resolves.toMatchObject({
      hasConflict: true,
      hasIgnoredConflicts: false,
    });

    const completePromise = firstValueFrom(
      service.completeBlock('b-1', { asMinimumViable: false }),
    );
    const completeReq = httpMock.expectOne('/api/schedule/blocks/b-1/complete');
    expect(completeReq.request.method).toBe('POST');
    completeReq.flush({ id: 'b-1', status: 'Completed' });
    await expect(completePromise).resolves.toMatchObject({ status: 'Completed' });

    const reschedulePromise = firstValueFrom(
      service.rescheduleBlock('b-1', { scope: 'LaterThisWeek' }),
    );
    const rescheduleReq = httpMock.expectOne('/api/schedule/blocks/b-1/reschedule');
    expect(rescheduleReq.request.method).toBe('POST');
    expect(rescheduleReq.request.body).toEqual({ scope: 'LaterThisWeek' });
    rescheduleReq.flush({ id: 'b-1', status: 'Synced' });
    await expect(reschedulePromise).resolves.toMatchObject({ status: 'Synced' });
  });
});
