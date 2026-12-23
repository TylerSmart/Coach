import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  GoalDto,
  GoalMilestoneDto,
  GoalStatus,
  UpsertGoalMilestoneRequest,
  UpsertGoalRequest,
} from '../../models/coach.models';

@Service()
export class GoalsService {
  private readonly http = inject(HttpClient);
  private readonly changedSubject = new Subject<void>();
  readonly goalsChanged$ = this.changedSubject.asObservable();

  notifyGoalsChanged(): void {
    this.changedSubject.next();
  }

  getGoals(options?: {
    status?: GoalStatus;
    lifeAreaId?: string;
    includeArchived?: boolean;
  }): Observable<GoalDto[]> {
    let params = new HttpParams();
    if (options?.status) {
      params = params.set('status', options.status);
    }
    if (options?.lifeAreaId) {
      params = params.set('lifeAreaId', options.lifeAreaId);
    }
    if (options?.includeArchived) {
      params = params.set('includeArchived', 'true');
    }
    return this.http.get<GoalDto[]>(apiUrl('/goals'), { params });
  }

  getGoalById(id: string): Observable<GoalDto> {
    return this.http.get<GoalDto>(apiUrl(`/goals/${id}`));
  }

  createGoal(request: UpsertGoalRequest): Observable<GoalDto> {
    return this.http.post<GoalDto>(apiUrl('/goals'), request);
  }

  updateGoal(id: string, request: UpsertGoalRequest): Observable<GoalDto> {
    return this.http.put<GoalDto>(apiUrl(`/goals/${id}`), request);
  }

  deleteGoal(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/goals/${id}`));
  }

  createMilestone(
    goalId: string,
    request: UpsertGoalMilestoneRequest,
  ): Observable<GoalMilestoneDto> {
    return this.http.post<GoalMilestoneDto>(apiUrl(`/goals/${goalId}/milestones`), request);
  }

  updateMilestone(
    goalId: string,
    milestoneId: string,
    request: UpsertGoalMilestoneRequest,
  ): Observable<GoalMilestoneDto> {
    return this.http.put<GoalMilestoneDto>(
      apiUrl(`/goals/${goalId}/milestones/${milestoneId}`),
      request,
    );
  }

  toggleMilestone(milestoneId: string, isCompleted?: boolean): Observable<GoalMilestoneDto> {
    let params = new HttpParams();
    if (isCompleted !== undefined) {
      params = params.set('isCompleted', String(isCompleted));
    }
    return this.http.post<GoalMilestoneDto>(
      apiUrl(`/goals/milestones/${milestoneId}/toggle`),
      {},
      {
        params,
      },
    );
  }

  deleteMilestone(goalId: string, milestoneId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/goals/${goalId}/milestones/${milestoneId}`));
  }
}
