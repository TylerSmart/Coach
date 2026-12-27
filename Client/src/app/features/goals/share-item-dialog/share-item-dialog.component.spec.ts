import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { AccountService } from '../../../core/services/account/account.service';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { ShareItemDialogComponent } from './share-item-dialog.component';

describe('ShareItemDialogComponent', () => {
  let fixture: ComponentFixture<ShareItemDialogComponent>;
  let mockAccountService: { searchUsers: ReturnType<typeof vi.fn> };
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

    mockAccountService = {
      searchUsers: vi.fn().mockReturnValue(
        of([
          { id: 'u-bob', username: 'bob', email: 'bob@example.com' },
          { id: 'u-carol', username: 'carol', email: 'carol@example.com' },
        ]),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [ShareItemDialogComponent],
      providers: [
        { provide: AccountService, useValue: mockAccountService },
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

  it('populates directory matches while typing and invites selected user', async () => {
    const input = fixture.nativeElement.querySelector(
      '[data-testid="share-identifier-input"]',
    ) as HTMLInputElement;
    input.value = 'car';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    await new Promise((resolve) => setTimeout(resolve, 250));
    fixture.detectChanges();

    expect(mockAccountService.searchUsers).toHaveBeenCalledWith('car', {
      limit: 11,
      includeSelf: false,
    });

    const carolOpt = document.querySelector(
      '[data-testid="user-search-option-carol"]',
    ) as HTMLElement | null;
    expect(carolOpt).not.toBeNull();
    carolOpt!.click();
    fixture.detectChanges();

    const submitBtn = fixture.nativeElement.querySelector(
      '[data-testid="share-invite-submit-btn"]',
    ) as HTMLButtonElement;
    submitBtn.click();

    expect(mockSharingService.inviteToGoal).toHaveBeenCalledWith('g-1', {
      identifier: 'carol',
      role: 'Collaborator',
      includeLinkedHabits: false,
    });
  });
});
