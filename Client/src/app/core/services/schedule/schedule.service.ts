import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  CompleteScheduledBlockRequest,
  ConfirmScheduleBlocksRequest,
  CreateOrUpdateBlockRequest,
  DayScheduleDto,
  ProposeScheduleRequest,
  RescheduleBlockRequest,
  ResolveConflictRequest,
  ScheduledBlockDto,
} from '../../models/coach.models';

@Service()
export class ScheduleService {
  private readonly http = inject(HttpClient);
  private readonly changedSubject = new Subject<void>();
  readonly scheduleChanged$ = this.changedSubject.asObservable();

  notifyScheduleChanged(): void {
    this.changedSubject.next();
  }

  getSchedule(startDate?: string, days = 1): Observable<DayScheduleDto> {
    let params = new HttpParams().set('days', String(days));
    if (startDate) {
      params = params.set('startDate', startDate);
    }
    return this.http.get<DayScheduleDto>(apiUrl('/schedule'), { params });
  }

  proposeSchedule(request: ProposeScheduleRequest): Observable<DayScheduleDto> {
    return this.http.post<DayScheduleDto>(apiUrl('/schedule/propose'), request);
  }

  confirmBlocks(request: ConfirmScheduleBlocksRequest): Observable<DayScheduleDto> {
    return this.http.post<DayScheduleDto>(apiUrl('/schedule/confirm'), request);
  }

  createBlock(request: CreateOrUpdateBlockRequest): Observable<ScheduledBlockDto> {
    return this.http.post<ScheduledBlockDto>(apiUrl('/schedule/blocks'), request);
  }

  updateBlock(id: string, request: CreateOrUpdateBlockRequest): Observable<ScheduledBlockDto> {
    return this.http.put<ScheduledBlockDto>(apiUrl(`/schedule/blocks/${id}`), request);
  }

  deleteBlock(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/schedule/blocks/${id}`));
  }

  listConflicts(): Observable<ScheduledBlockDto[]> {
    return this.http.get<ScheduledBlockDto[]>(apiUrl('/schedule/conflicts'));
  }

  resolveConflict(blockId: string, request: ResolveConflictRequest): Observable<ScheduledBlockDto> {
    return this.http.post<ScheduledBlockDto>(
      apiUrl(`/schedule/conflicts/${blockId}/resolve`),
      request,
    );
  }

  restoreIgnoredConflicts(blockId: string): Observable<ScheduledBlockDto> {
    return this.http.post<ScheduledBlockDto>(apiUrl(`/schedule/conflicts/${blockId}/restore`), {});
  }

  completeBlock(
    blockId: string,
    request: CompleteScheduledBlockRequest = {},
  ): Observable<ScheduledBlockDto> {
    return this.http.post<ScheduledBlockDto>(
      apiUrl(`/schedule/blocks/${blockId}/complete`),
      request,
    );
  }

  rescheduleBlock(blockId: string, request: RescheduleBlockRequest): Observable<ScheduledBlockDto> {
    return this.http.post<ScheduledBlockDto>(
      apiUrl(`/schedule/blocks/${blockId}/reschedule`),
      request,
    );
  }
}
