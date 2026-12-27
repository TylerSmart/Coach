import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { ShareItemDialogComponent } from './share-item-dialog.component';

describe('ShareItemDialogComponent', () => {
  let fixture: ComponentFixture<ShareItemDialogComponent>;
  let mockSharingService: {
    getGoalMembers: ReturnType<typeof vi.fn>;
    getHabitMembers: ReturnType<typeof vi.fn>;
    getCollaboratorSuggestions: ReturnType<typeof vi.fn>;
    inviteToGoal: ReturnType<typeof vi.fn>;
    inviteToHabit: ReturnType<typeof vi.fn>;
    updateGoalMemberRole: ReturnType<typeof vi.fn>;
    removeGoalMember: ReturnType<typeof vi.fn>;
    leaveGoal: ReturnType<typeof vi.fn>;
    updateHabitSharingMode: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    mockSharingService = {
      getGoalMembers: vi.fn().mockReturnValue(
        of({
          itemType: 'Goal',
          itemId: 'g-1',
          itemTitle: 'Read 12 Books',
          ownerUserId: 'u-owner',
          ownerUsername: 'alice',
          ownerEmail: 'alice@example.com',
          currentUserRole: 'Owner',
          habitSharingMode: null,
          members: [],
        }),
      ),
      getHabitMembers: vi.fn(),
      getCollaboratorSuggestions: vi
        .fn()
        .mockReturnValue(of([{ userId: 'u-bob', username: 'bob', email: 'bob@example.com' }])),
      inviteToGoal: vi.fn().mockReturnValue(
        of({
          shareId: 's-1',
          userId: 'u-bob',
          username: 'bob',
          email: 'bob@example.com',
          role: 'Collaborator',
          status: 'Pending',
          invitedAt: '2026-12-27T00:00:00Z',
          respondedAtUtc: null,
        }),
      ),
      inviteToHabit: vi.fn(),
      updateGoalMemberRole: vi.fn(),
      removeGoalMember: vi.fn().mockReturnValue(of(undefined)),
      leaveGoal: vi.fn().mockReturnValue(of(undefined)),
      updateHabitSharingMode: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [ShareItemDialogComponent],
      providers: [
        { provide: SharingService, useValue: mockSharingService },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        {
          provide: MAT_DIALOG_DATA,
          useValue: {
            itemType: 'Goal',
            itemId: 'g-1',
            itemTitle: 'Read 12 Books',
            hasLinkedHabits: true,
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ShareItemDialogComponent);
    fixture.detectChanges();
  });

  it('loads suggestions, applies chip, and sends invite with linked habits option', () => {
    const chip = fixture.nativeElement.querySelector(
      '[data-testid="collaborator-suggestion-chip"]',
    ) as HTMLButtonElement | null;
    expect(chip?.textContent).toContain('bob');
    chip!.click();
    fixture.detectChanges();

    const submitBtn = fixture.nativeElement.querySelector(
      '[data-testid="share-invite-submit-btn"]',
    ) as HTMLButtonElement;
    submitBtn.click();

    expect(mockSharingService.inviteToGoal).toHaveBeenCalledWith('g-1', {
      identifier: 'bob',
      role: 'Collaborator',
      includeLinkedHabits: false,
    });
  });
});
