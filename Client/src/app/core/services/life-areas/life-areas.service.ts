import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { LifeAreaDto, UpsertLifeAreaRequest } from '../../models/coach.models';

@Service()
export class LifeAreasService {
  private readonly http = inject(HttpClient);

  getAll(includeArchived = false): Observable<LifeAreaDto[]> {
    const params = new HttpParams().set('includeArchived', String(includeArchived));
    return this.http.get<LifeAreaDto[]>(apiUrl('/life-areas'), { params });
  }

  create(request: UpsertLifeAreaRequest): Observable<LifeAreaDto> {
    return this.http.post<LifeAreaDto>(apiUrl('/life-areas'), request);
  }

  update(id: string, request: UpsertLifeAreaRequest): Observable<LifeAreaDto> {
    return this.http.put<LifeAreaDto>(apiUrl(`/life-areas/${id}`), request);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/life-areas/${id}`));
  }
}
