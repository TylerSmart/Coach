import { HttpClient } from '@angular/common/http';
import { Service, computed, inject, signal } from '@angular/core';
import { Observable, Subject, catchError, of, tap } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  CollaboratorSuggestionDto,
  HabitSharingMode,
  InviteShareMemberRequest,
  RespondToShareInvitationRequest,
  ShareInvitationDto,
  ShareRole,
  SharedItemMembersDto,
  SharedItemType,
  SharedMemberDto,
} from '../../models/coach.models';

@Service()
export class SharingService {
  private readonly http = inject(HttpClient);
  private readonly changedSubject = new Subject<void>();
  readonly sharingChanged$ = this.changedSubject.asObservable();

  private readonly pendingInvitationsSignal = signal<ShareInvitationDto[]>([]);
  readonly pendingInvitations = this.pendingInvitationsSignal.asReadonly();
  readonly pendingCount = computed(() => this.pendingInvitationsSignal().length);

  notifySharingChanged(): void {
    this.changedSubject.next();
  }

  getPendingInvitations(): Observable<ShareInvitationDto[]> {
    return this.http
      .get<ShareInvitationDto[]>(apiUrl('/sharing/invitations'))
      .pipe(tap((items) => this.pendingInvitationsSignal.set(items)));
  }

  refreshPendingInvitationsSafe(): void {
    this.getPendingInvitations()
      .pipe(catchError(() => of([] as ShareInvitationDto[])))
      .subscribe();
  }

  respondToInvitation(
    shareId: string,
    itemType: SharedItemType,
    accept: boolean,
  ): Observable<void> {
    const body: RespondToShareInvitationRequest = { itemType, accept };
    return this.http.post<void>(apiUrl(`/sharing/invitations/${shareId}/respond`), body).pipe(
      tap(() => {
        this.pendingInvitationsSignal.update((list) =>
          list.filter((item) => item.shareId !== shareId),
        );
        this.notifySharingChanged();
      }),
    );
  }

  getCollaboratorSuggestions(): Observable<CollaboratorSuggestionDto[]> {
    return this.http.get<CollaboratorSuggestionDto[]>(apiUrl('/sharing/collaborators'));
  }

  getGoalMembers(goalId: string): Observable<SharedItemMembersDto> {
    return this.http.get<SharedItemMembersDto>(apiUrl(`/sharing/goals/${goalId}/members`));
  }

  inviteToGoal(goalId: string, request: InviteShareMemberRequest): Observable<SharedMemberDto> {
    return this.http
      .post<SharedMemberDto>(apiUrl(`/sharing/goals/${goalId}/invite`), request)
      .pipe(tap(() => this.notifySharingChanged()));
  }

  updateGoalMemberRole(
    goalId: string,
    memberUserId: string,
    role: ShareRole,
  ): Observable<SharedMemberDto> {
    return this.http
      .put<SharedMemberDto>(apiUrl(`/sharing/goals/${goalId}/members/${memberUserId}`), { role })
      .pipe(tap(() => this.notifySharingChanged()));
  }

  removeGoalMember(goalId: string, memberUserId: string): Observable<void> {
    return this.http
      .delete<void>(apiUrl(`/sharing/goals/${goalId}/members/${memberUserId}`))
      .pipe(tap(() => this.notifySharingChanged()));
  }

  leaveGoal(goalId: string): Observable<void> {
    return this.http
      .post<void>(apiUrl(`/sharing/goals/${goalId}/leave`), {})
      .pipe(tap(() => this.notifySharingChanged()));
  }

  getHabitMembers(habitId: string): Observable<SharedItemMembersDto> {
    return this.http.get<SharedItemMembersDto>(apiUrl(`/sharing/habits/${habitId}/members`));
  }

  inviteToHabit(habitId: string, request: InviteShareMemberRequest): Observable<SharedMemberDto> {
    return this.http
      .post<SharedMemberDto>(apiUrl(`/sharing/habits/${habitId}/invite`), request)
      .pipe(tap(() => this.notifySharingChanged()));
  }

  updateHabitMemberRole(
    habitId: string,
    memberUserId: string,
    role: ShareRole,
  ): Observable<SharedMemberDto> {
    return this.http
      .put<SharedMemberDto>(apiUrl(`/sharing/habits/${habitId}/members/${memberUserId}`), { role })
      .pipe(tap(() => this.notifySharingChanged()));
  }

  removeHabitMember(habitId: string, memberUserId: string): Observable<void> {
    return this.http
      .delete<void>(apiUrl(`/sharing/habits/${habitId}/members/${memberUserId}`))
      .pipe(tap(() => this.notifySharingChanged()));
  }

  leaveHabit(habitId: string): Observable<void> {
    return this.http
      .post<void>(apiUrl(`/sharing/habits/${habitId}/leave`), {})
      .pipe(tap(() => this.notifySharingChanged()));
  }

  updateHabitSharingMode(
    habitId: string,
    sharingMode: HabitSharingMode,
  ): Observable<SharedItemMembersDto> {
    return this.http
      .put<SharedItemMembersDto>(apiUrl(`/sharing/habits/${habitId}/mode`), { sharingMode })
      .pipe(tap(() => this.notifySharingChanged()));
  }
}
