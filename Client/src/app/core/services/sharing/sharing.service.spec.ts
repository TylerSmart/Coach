import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SharingService } from './sharing.service';

describe('SharingService', () => {
  let service: SharingService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [SharingService, provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(SharingService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads pending invitations and updates count signal', () => {
    service.getPendingInvitations().subscribe((items) => {
      expect(items).toHaveLength(1);
    });

    const req = httpMock.expectOne('/api/sharing/invitations');
    expect(req.request.method).toBe('GET');
    req.flush([
      {
        shareId: 's-1',
        itemType: 'Goal',
        itemId: 'g-1',
        itemTitle: 'Read 12 Books',
        ownerUserId: 'u-1',
        ownerUsername: 'alice',
        role: 'Collaborator',
        habitSharingMode: null,
        invitedAt: '2026-12-27T00:00:00Z',
      },
    ]);

    expect(service.pendingCount()).toBe(1);

    service.respondToInvitation('s-1', 'Goal', true).subscribe();
    const respondReq = httpMock.expectOne('/api/sharing/invitations/s-1/respond');
    expect(respondReq.request.method).toBe('POST');
    expect(respondReq.request.body).toEqual({ itemType: 'Goal', accept: true });
    respondReq.flush(null);

    expect(service.pendingCount()).toBe(0);
  });

  it('invites members and updates habit sharing mode', () => {
    service
      .inviteToGoal('g-1', {
        identifier: 'bob',
        role: 'Collaborator',
        includeLinkedHabits: true,
      })
      .subscribe();
    const inviteReq = httpMock.expectOne('/api/sharing/goals/g-1/invite');
    expect(inviteReq.request.method).toBe('POST');
    inviteReq.flush({
      shareId: 's-2',
      userId: 'u-2',
      username: 'bob',
      email: 'bob@example.com',
      role: 'Collaborator',
      status: 'Pending',
      invitedAt: '2026-12-27T00:00:00Z',
      respondedAtUtc: null,
    });

    service.updateHabitSharingMode('h-1', 'SharedCompletion').subscribe();
    const modeReq = httpMock.expectOne('/api/sharing/habits/h-1/mode');
    expect(modeReq.request.method).toBe('PUT');
    expect(modeReq.request.body).toEqual({ sharingMode: 'SharedCompletion' });
    modeReq.flush({
      itemType: 'Habit',
      itemId: 'h-1',
      itemTitle: 'Walk',
      ownerUserId: 'u-1',
      ownerUsername: 'alice',
      ownerEmail: 'alice@example.com',
      currentUserRole: 'Owner',
      habitSharingMode: 'SharedCompletion',
      members: [],
    });
  });
});
