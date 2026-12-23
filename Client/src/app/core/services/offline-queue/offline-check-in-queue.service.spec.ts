import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { TodayService } from '../today/today.service';
import { OfflineCheckInQueueService } from './offline-check-in-queue.service';

describe('OfflineCheckInQueueService', () => {
  let service: OfflineCheckInQueueService;
  let mockTodayService: {
    syncOfflineBatch: ReturnType<typeof vi.fn>;
    requestRefresh: ReturnType<typeof vi.fn>;
  };

  beforeEach(() => {
    mockTodayService = {
      syncOfflineBatch: vi.fn(),
      requestRefresh: vi.fn(),
    };

    TestBed.configureTestingModule({
      providers: [
        OfflineCheckInQueueService,
        { provide: TodayService, useValue: mockTodayService },
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => true,
            backendRecovered$: new Subject<boolean>(),
          },
        },
      ],
    });

    service = TestBed.inject(OfflineCheckInQueueService);
  });

  it('enqueues offline habit and daily check-in mutations and flushes succeeded items', async () => {
    const id1 = await service.enqueueHabitLog('h-1', { status: 'Full' });
    const id2 = await service.enqueueDailyCheckIn({ morningIntention: 'Stay calm' });
    expect(service.pendingCount()).toBe(2);

    mockTodayService.syncOfflineBatch.mockReturnValue(
      of({
        results: [
          { clientMutationId: id1, succeeded: true, wasDuplicate: false, error: null },
          { clientMutationId: id2, succeeded: true, wasDuplicate: false, error: null },
        ],
      }),
    );

    const synced = await service.flushPending();
    expect(synced).toBe(2);
    expect(service.pendingCount()).toBe(0);
    expect(mockTodayService.requestRefresh).toHaveBeenCalledTimes(1);
  });

  it('retains queued items when network sync fails', async () => {
    await service.enqueueHabitLog('h-1', { status: 'MinimumViable' });
    mockTodayService.syncOfflineBatch.mockReturnValue(throwError(() => new Error('Offline')));

    const synced = await service.flushPending();
    expect(synced).toBe(0);
    expect(service.pendingCount()).toBe(1);
    expect(service.lastSyncError()).toContain('offline');
  });
});
