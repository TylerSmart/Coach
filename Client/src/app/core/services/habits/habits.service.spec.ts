import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { HabitsService } from './habits.service';

describe('HabitsService', () => {
  let service: HabitsService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), HabitsService],
    });
    service = TestBed.inject(HabitsService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('requests filtered habits and records habit logs', async () => {
    const listPromise = firstValueFrom(service.getHabits({ kind: 'Build', goalId: 'g-1' }));
    const listReq = httpMock.expectOne('/api/habits?goalId=g-1&kind=Build');
    expect(listReq.request.method).toBe('GET');
    listReq.flush([]);
    await expect(listPromise).resolves.toEqual([]);

    const logPromise = firstValueFrom(
      service.recordLog('h-1', { status: 'MinimumViable', note: 'Busy morning' }),
    );
    const logReq = httpMock.expectOne('/api/habits/h-1/logs');
    expect(logReq.request.method).toBe('POST');
    expect(logReq.request.body).toEqual({ status: 'MinimumViable', note: 'Busy morning' });
    logReq.flush({ id: 'log-1', habitId: 'h-1', status: 'MinimumViable' });
    await expect(logPromise).resolves.toMatchObject({ status: 'MinimumViable' });
  });

  it('creates habits and emits change notifications', async () => {
    let notified = false;
    service.habitsChanged$.subscribe(() => {
      notified = true;
    });

    const createPromise = firstValueFrom(service.createHabit({ title: 'Evening stretch' }));
    const req = httpMock.expectOne('/api/habits');
    expect(req.request.method).toBe('POST');
    req.flush({ id: 'h-2', title: 'Evening stretch' });
    await createPromise;

    service.notifyHabitsChanged();
    expect(notified).toBe(true);
  });
});
