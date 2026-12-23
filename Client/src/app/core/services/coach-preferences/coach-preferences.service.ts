import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { UpdateCoachPreferencesRequest, UserCoachPreferencesDto } from '../../models/coach.models';

@Service()
export class CoachPreferencesService {
  private readonly http = inject(HttpClient);

  getPreferences(): Observable<UserCoachPreferencesDto> {
    return this.http.get<UserCoachPreferencesDto>(apiUrl('/preferences'));
  }

  updatePreferences(request: UpdateCoachPreferencesRequest): Observable<UserCoachPreferencesDto> {
    return this.http.put<UserCoachPreferencesDto>(apiUrl('/preferences'), request);
  }
}
