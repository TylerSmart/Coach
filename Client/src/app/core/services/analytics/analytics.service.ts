import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { HabitAnalyticsOverviewDto, RampUpEvaluationResultDto } from '../../models/coach.models';

@Service()
export class AnalyticsService {
  private readonly http = inject(HttpClient);

  getOverview(
    days = 90,
    habitId?: string | null,
    heatmapYear?: number | null,
  ): Observable<HabitAnalyticsOverviewDto> {
    let params = new HttpParams().set('days', String(days));
    if (habitId) {
      params = params.set('habitId', habitId);
    }
    if (heatmapYear !== null && heatmapYear !== undefined) {
      params = params.set('heatmapYear', String(heatmapYear));
    }
    return this.http.get<HabitAnalyticsOverviewDto>(apiUrl('/analytics/overview'), { params });
  }

  evaluateRampUps(): Observable<RampUpEvaluationResultDto> {
    return this.http.post<RampUpEvaluationResultDto>(apiUrl('/analytics/ramp-up/evaluate'), {});
  }

  exportJson(): Observable<Blob> {
    return this.http.get(apiUrl('/export/json'), { responseType: 'blob' });
  }

  exportCsv(): Observable<Blob> {
    return this.http.get(apiUrl('/export/csv'), { responseType: 'blob' });
  }
}
