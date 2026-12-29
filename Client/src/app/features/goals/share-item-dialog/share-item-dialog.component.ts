import { Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { catchError, of } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import { UserDirectoryEntryDto } from '../../../core/models/account.models';
import {
  CollaboratorSuggestionDto,
  HabitSharingMode,
  ShareRole,
  SharedItemMembersDto,
  SharedItemType,
  SharedMemberDto,
} from '../../../core/models/coach.models';
import { SharingService } from '../../../core/services/sharing/sharing.service';
import { UserSearchFieldComponent } from '../../../shared/components/user-search-field/user-search-field.component';

export interface ShareItemDialogData {
  itemType: SharedItemType;
  itemId: string;
  itemTitle: string;
  hasLinkedHabits?: boolean;
}

@Component({
  selector: 'app-share-item-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatCardModule,
    MatCheckboxModule,
    MatChipsModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    UserSearchFieldComponent,
  ],
  templateUrl: './share-item-dialog.component.html',
  styleUrl: './share-item-dialog.component.scss',
})
export class ShareItemDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly sharingService = inject(SharingService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<ShareItemDialogComponent, boolean>);
  protected readonly data = inject<ShareItemDialogData>(MAT_DIALOG_DATA);
  private readonly inviteFormDir = viewChild<FormGroupDirective>('inviteFormDir');

  protected readonly isLoading = signal<boolean>(true);
  protected readonly isSubmitting = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly membersInfo = signal<SharedItemMembersDto | null>(null);
  protected readonly suggestions = signal<CollaboratorSuggestionDto[]>([]);
  protected readonly didChange = signal<boolean>(false);

  protected readonly isOwner = computed(() => this.membersInfo()?.currentUserRole === 'Owner');
  protected readonly isHabit = computed(() => this.data.itemType === 'Habit');

  protected readonly availableSuggestions = computed(() => {
    const info = this.membersInfo();
    const existingIds = new Set<string>();
    if (info) {
      existingIds.add(info.ownerUserId);
      for (const m of info.members) {
        if (m.status !== 'Declined') {
          existingIds.add(m.userId);
        }
      }
    }
    return this.suggestions().filter((s) => !existingIds.has(s.userId));
  });

  protected readonly excludedUserIds = computed<readonly string[]>(() => {
    const info = this.membersInfo();
    if (!info) {
      return [];
    }
    const ids = [info.ownerUserId];
    for (const m of info.members) {
      if (m.status !== 'Declined') {
        ids.push(m.userId);
      }
    }
    return ids;
  });

  protected readonly priorityCollaborators = computed<readonly UserDirectoryEntryDto[]>(() =>
    this.availableSuggestions().map((s) => ({
      id: s.userId,
      username: s.username,
      email: s.email,
    })),
  );

  protected readonly inviteForm = this.fb.nonNullable.group({
    identifier: ['', [Validators.required, Validators.maxLength(256)]],
    role: ['Collaborator' as ShareRole],
    includeLinkedHabits: [false],
  });

  ngOnInit(): void {
    this.loadMembers();
  }

  protected loadMembers(showSpinner = true): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }
    this.errorMessage.set(null);

    const req$ =
      this.data.itemType === 'Goal'
        ? this.sharingService.getGoalMembers(this.data.itemId)
        : this.sharingService.getHabitMembers(this.data.itemId);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (info) => {
        this.membersInfo.set(info);
        this.isLoading.set(false);
        if (info.currentUserRole === 'Owner') {
          this.loadSuggestions();
        }
      },
      error: (err) => {
        this.isLoading.set(false);
        this.errorMessage.set(apiErrorMessage(err, 'Could not load sharing details.'));
      },
    });
  }

  private loadSuggestions(): void {
    this.sharingService
      .getCollaboratorSuggestions()
      .pipe(
        catchError(() => of([] as CollaboratorSuggestionDto[])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((list) => this.suggestions.set(list));
  }

  protected applySuggestion(suggestion: CollaboratorSuggestionDto): void {
    this.inviteForm.controls.identifier.setValue(suggestion.username);
    this.inviteForm.controls.identifier.markAsDirty();
  }

  protected sendInvite(): void {
    this.errorMessage.set(null);
    if (this.inviteForm.invalid || this.isSubmitting()) {
      this.inviteForm.controls.identifier.markAsTouched();
      return;
    }

    const v = this.inviteForm.getRawValue();
    const request = {
      identifier: v.identifier.trim(),
      role: v.role,
      includeLinkedHabits: this.data.itemType === 'Goal' ? v.includeLinkedHabits : false,
    };

    this.isSubmitting.set(true);
    const req$ =
      this.data.itemType === 'Goal'
        ? this.sharingService.inviteToGoal(this.data.itemId, request)
        : this.sharingService.inviteToHabit(this.data.itemId, request);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (member) => {
        this.isSubmitting.set(false);
        this.didChange.set(true);
        const resetValues = {
          identifier: '',
          role: v.role,
          includeLinkedHabits: false,
        };
        const formDir = this.inviteFormDir();
        if (formDir) {
          formDir.resetForm(resetValues);
        } else {
          this.inviteForm.reset(resetValues);
        }
        this.snackBar.open(`Invitation sent to ${member.username}.`, 'Close', { duration: 2500 });
        this.loadMembers(false);
      },
      error: (err) => {
        this.isSubmitting.set(false);
        this.errorMessage.set(apiErrorMessage(err, 'Could not send invitation.'));
      },
    });
  }

  protected updateMemberRole(member: SharedMemberDto, role: ShareRole): void {
    if (member.role === role) {
      return;
    }
    this.errorMessage.set(null);
    const req$ =
      this.data.itemType === 'Goal'
        ? this.sharingService.updateGoalMemberRole(this.data.itemId, member.userId, role)
        : this.sharingService.updateHabitMemberRole(this.data.itemId, member.userId, role);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.didChange.set(true);
        this.snackBar.open(`Updated ${member.username} to ${role}.`, 'Close', { duration: 2200 });
        this.loadMembers(false);
      },
      error: (err) => {
        this.errorMessage.set(apiErrorMessage(err, 'Could not update member role.'));
      },
    });
  }

  protected removeMember(member: SharedMemberDto): void {
    this.errorMessage.set(null);
    const req$ =
      this.data.itemType === 'Goal'
        ? this.sharingService.removeGoalMember(this.data.itemId, member.userId)
        : this.sharingService.removeHabitMember(this.data.itemId, member.userId);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.didChange.set(true);
        this.snackBar.open(`Removed ${member.username}.`, 'Close', { duration: 2200 });
        this.loadMembers(false);
      },
      error: (err) => {
        this.errorMessage.set(apiErrorMessage(err, 'Could not remove member.'));
      },
    });
  }

  protected updateSharingMode(mode: HabitSharingMode): void {
    if (!this.isHabit() || !this.isOwner() || this.membersInfo()?.habitSharingMode === mode) {
      return;
    }
    this.errorMessage.set(null);
    this.sharingService
      .updateHabitSharingMode(this.data.itemId, mode)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          this.membersInfo.set(updated);
          this.didChange.set(true);
          this.snackBar.open(
            mode === 'SharedCompletion'
              ? 'Switched to shared daily completion.'
              : 'Switched to independent check-ins.',
            'Close',
            { duration: 2500 },
          );
        },
        error: (err) => {
          this.errorMessage.set(apiErrorMessage(err, 'Could not update sharing mode.'));
        },
      });
  }

  protected leaveSharedItem(): void {
    this.errorMessage.set(null);
    this.isSubmitting.set(true);
    const req$ =
      this.data.itemType === 'Goal'
        ? this.sharingService.leaveGoal(this.data.itemId)
        : this.sharingService.leaveHabit(this.data.itemId);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        this.snackBar.open(`Left "${this.data.itemTitle}".`, 'Close', { duration: 2500 });
        this.dialogRef.close(true);
      },
      error: (err) => {
        this.isSubmitting.set(false);
        this.errorMessage.set(apiErrorMessage(err, 'Could not leave this shared item.'));
      },
    });
  }

  protected close(): void {
    this.dialogRef.close(this.didChange());
  }
}
