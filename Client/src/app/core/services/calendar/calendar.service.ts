import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  AvailableCalendarSourceDto,
  CalendarConnectionDto,
  CalendarSyncResultDto,
  CreateCustomGoogleCalendarRequest,
  CreateIcsSubscriptionRequest,
  CreatedGoogleCalendarDto,
  GoogleCalendarListItemDto,
  GoogleOAuthStartResponse,
  IcsSubscriptionDto,
  UpdateIcsSubscriptionRequest,
  UpdateSelectedCalendarsRequest,
} from '../../models/coach.models';

@Service()
export class CalendarService {
  private readonly http = inject(HttpClient);

  getStatus(): Observable<CalendarConnectionDto> {
    return this.http.get<CalendarConnectionDto>(apiUrl('/calendar/status'));
  }

  getConflictSources(): Observable<AvailableCalendarSourceDto[]> {
    return this.http.get<AvailableCalendarSourceDto[]>(apiUrl('/calendar/sources'));
  }

  startGoogleOAuth(): Observable<GoogleOAuthStartResponse> {
    return this.http.post<GoogleOAuthStartResponse>(apiUrl('/calendar/google/start'), {});
  }

  updateSelectedCalendars(
    request: UpdateSelectedCalendarsRequest,
  ): Observable<CalendarConnectionDto> {
    return this.http.put<CalendarConnectionDto>(apiUrl('/calendar/google/calendars'), request);
  }

  getWritableGoogleCalendars(refresh = false): Observable<GoogleCalendarListItemDto[]> {
    const suffix = refresh ? '?refresh=true' : '';
    return this.http.get<GoogleCalendarListItemDto[]>(apiUrl(`/calendar/google/writable${suffix}`));
  }

  createCustomGoogleCalendar(
    request: CreateCustomGoogleCalendarRequest,
  ): Observable<CreatedGoogleCalendarDto> {
    return this.http.post<CreatedGoogleCalendarDto>(apiUrl('/calendar/google/calendars'), request);
  }

  disconnectGoogle(): Observable<void> {
    return this.http.delete<void>(apiUrl('/calendar/google'));
  }

  getIcsSubscriptions(): Observable<IcsSubscriptionDto[]> {
    return this.http.get<IcsSubscriptionDto[]>(apiUrl('/calendar/ics'));
  }

  createIcsSubscription(request: CreateIcsSubscriptionRequest): Observable<IcsSubscriptionDto> {
    return this.http.post<IcsSubscriptionDto>(apiUrl('/calendar/ics'), request);
  }

  updateIcsSubscription(
    id: string,
    request: UpdateIcsSubscriptionRequest,
  ): Observable<IcsSubscriptionDto> {
    return this.http.put<IcsSubscriptionDto>(apiUrl(`/calendar/ics/${id}`), request);
  }

  deleteIcsSubscription(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/calendar/ics/${id}`));
  }

  syncNow(): Observable<CalendarSyncResultDto> {
    return this.http.post<CalendarSyncResultDto>(apiUrl('/calendar/sync'), {});
  }
}
