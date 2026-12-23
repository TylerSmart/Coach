import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  HabitDto,
  HabitKind,
  HabitLogDto,
  RecordHabitLogRequest,
  UpsertHabitRequest,
  UpsertVacationPassRequest,
  VacationPassDto,
} from '../../models/coach.models';

@Service()
export class HabitsService {
  private readonly http = inject(HttpClient);
  private readonly changedSubject = new Subject<void>();
  readonly habitsChanged$ = this.changedSubject.asObservable();

  notifyHabitsChanged(): void {
    this.changedSubject.next();
  }

  getHabits(options?: {
    includeArchived?: boolean;
    lifeAreaId?: string;
    goalId?: string;
    kind?: HabitKind;
    referenceDate?: string;
  }): Observable<HabitDto[]> {
    let params = new HttpParams();
    if (options?.includeArchived) {
      params = params.set('includeArchived', 'true');
    }
    if (options?.lifeAreaId) {
      params = params.set('lifeAreaId', options.lifeAreaId);
    }
    if (options?.goalId) {
      params = params.set('goalId', options.goalId);
    }
    if (options?.kind) {
      params = params.set('kind', options.kind);
    }
    if (options?.referenceDate) {
      params = params.set('referenceDate', options.referenceDate);
    }
    return this.http.get<HabitDto[]>(apiUrl('/habits'), { params });
  }

  getHabitById(id: string, referenceDate?: string): Observable<HabitDto> {
    let params = new HttpParams();
    if (referenceDate) {
      params = params.set('referenceDate', referenceDate);
    }
    return this.http.get<HabitDto>(apiUrl(`/habits/${id}`), { params });
  }

  createHabit(request: UpsertHabitRequest): Observable<HabitDto> {
    return this.http.post<HabitDto>(apiUrl('/habits'), request);
  }

  updateHabit(id: string, request: UpsertHabitRequest): Observable<HabitDto> {
    return this.http.put<HabitDto>(apiUrl(`/habits/${id}`), request);
  }

  deleteHabit(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/habits/${id}`));
  }

  recordLog(habitId: string, request: RecordHabitLogRequest): Observable<HabitLogDto> {
    return this.http.post<HabitLogDto>(apiUrl(`/habits/${habitId}/logs`), request);
  }

  deleteLog(habitId: string, localDate: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/habits/${habitId}/logs/${localDate}`));
  }

  getLogs(habitId: string, fromDate?: string, toDate?: string): Observable<HabitLogDto[]> {
    let params = new HttpParams();
    if (fromDate) {
      params = params.set('fromDate', fromDate);
    }
    if (toDate) {
      params = params.set('toDate', toDate);
    }
    return this.http.get<HabitLogDto[]>(apiUrl(`/habits/${habitId}/logs`), { params });
  }

  getVacationPasses(): Observable<VacationPassDto[]> {
    return this.http.get<VacationPassDto[]>(apiUrl('/habits/vacation-passes'));
  }

  createVacationPass(request: UpsertVacationPassRequest): Observable<VacationPassDto> {
    return this.http.post<VacationPassDto>(apiUrl('/habits/vacation-passes'), request);
  }

  deleteVacationPass(passId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/habits/vacation-passes/${passId}`));
  }
}
