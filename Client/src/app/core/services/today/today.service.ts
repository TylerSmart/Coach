import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  DailyCheckInDto,
  OfflineSyncBatchRequest,
  OfflineSyncBatchResponse,
  SosRescueContextDto,
  TodayPlanDto,
  UpsertDailyCheckInRequest,
} from '../../models/coach.models';

@Service()
export class TodayService {
  private readonly http = inject(HttpClient);
  private readonly refreshSubject = new Subject<void>();
  readonly todayRefresh$ = this.refreshSubject.asObservable();

  requestRefresh(): void {
    this.refreshSubject.next();
  }

  getTodayPlan(date?: string): Observable<TodayPlanDto> {
    let params = new HttpParams();
    if (date) {
      params = params.set('date', date);
    }
    return this.http.get<TodayPlanDto>(apiUrl('/today'), { params });
  }

  upsertCheckIn(request: UpsertDailyCheckInRequest): Observable<DailyCheckInDto> {
    return this.http.put<DailyCheckInDto>(apiUrl('/today/check-in'), request);
  }

  getSosContext(habitId?: string): Observable<SosRescueContextDto> {
    let params = new HttpParams();
    if (habitId) {
      params = params.set('habitId', habitId);
    }
    return this.http.get<SosRescueContextDto>(apiUrl('/today/sos'), { params });
  }

  syncOfflineBatch(request: OfflineSyncBatchRequest): Observable<OfflineSyncBatchResponse> {
    return this.http.post<OfflineSyncBatchResponse>(apiUrl('/today/offline-sync'), request);
  }
}
