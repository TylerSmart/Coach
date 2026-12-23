import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { RoutineStackDto, UpsertRoutineStackRequest } from '../../models/coach.models';

@Service()
export class RoutinesService {
  private readonly http = inject(HttpClient);

  getAll(includeArchived = false): Observable<RoutineStackDto[]> {
    const params = new HttpParams().set('includeArchived', String(includeArchived));
    return this.http.get<RoutineStackDto[]>(apiUrl('/routines'), { params });
  }

  getById(id: string): Observable<RoutineStackDto> {
    return this.http.get<RoutineStackDto>(apiUrl(`/routines/${id}`));
  }

  create(request: UpsertRoutineStackRequest): Observable<RoutineStackDto> {
    return this.http.post<RoutineStackDto>(apiUrl('/routines'), request);
  }

  update(id: string, request: UpsertRoutineStackRequest): Observable<RoutineStackDto> {
    return this.http.put<RoutineStackDto>(apiUrl(`/routines/${id}`), request);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/routines/${id}`));
  }
}
