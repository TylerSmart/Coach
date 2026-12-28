import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  CoachImportResultDto,
  ConsistencyHeatmapDto,
  HabitAnalyticsOverviewDto,
  RampUpEvaluationResultDto,
} from '../../models/coach.models';

export interface ParsedAnalyticsScope {
  habitId: string | null;
  goalId: string | null;
}

export function parseAnalyticsScope(scope: string): ParsedAnalyticsScope {
  if (scope.startsWith('habit:')) {
    return { habitId: scope.slice('habit:'.length), goalId: null };
  }
  if (scope.startsWith('goal:')) {
    return { habitId: null, goalId: scope.slice('goal:'.length) };
  }
  return { habitId: null, goalId: null };
}

@Service()
export class AnalyticsService {
  private readonly http = inject(HttpClient);

  getOverview(
    days = 90,
    habitId?: string | null,
    goalId?: string | null,
    heatmapYear?: number | null,
  ): Observable<HabitAnalyticsOverviewDto> {
    const params = this.buildScopeParams(days, habitId, goalId, 'heatmapYear', heatmapYear);
    return this.http.get<HabitAnalyticsOverviewDto>(apiUrl('/analytics/overview'), { params });
  }

  getHeatmap(
    days = 365,
    habitId?: string | null,
    goalId?: string | null,
    year?: number | null,
  ): Observable<ConsistencyHeatmapDto> {
    const params = this.buildScopeParams(days, habitId, goalId, 'year', year);
    return this.http.get<ConsistencyHeatmapDto>(apiUrl('/analytics/heatmap'), { params });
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

  importJson(archiveJson: string): Observable<CoachImportResultDto> {
    return this.http.post<CoachImportResultDto>(apiUrl('/export/import'), { archiveJson });
  }

  private buildScopeParams(
    days: number,
    habitId: string | null | undefined,
    goalId: string | null | undefined,
    yearParamName: string,
    year: number | null | undefined,
  ): HttpParams {
    let params = new HttpParams().set('days', String(days));
    if (habitId) {
      params = params.set('habitId', habitId);
    }
    if (goalId) {
      params = params.set('goalId', goalId);
    }
    if (year !== null && year !== undefined) {
      params = params.set(yearParamName, String(year));
    }
    return params;
  }
}
