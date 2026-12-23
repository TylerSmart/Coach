import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  CoachAiJobDto,
  CoachAiStatusDto,
  CoachConversationDto,
  CoachMessageDto,
  CoachProposalDto,
  CoachProposalStatus,
  GoalArchitectRequest,
  RespondToProposalResultDto,
  RitualBriefingResponseDto,
  ScheduleAdviceResponseDto,
  SendCoachMessageResponseDto,
  SosPepTalkResponseDto,
  WeeklyCoachingBriefDto,
} from '../../models/coach.models';

@Service()
export class CoachAiService {
  private readonly http = inject(HttpClient);
  private readonly changedSubject = new Subject<void>();
  readonly coachAiChanged$ = this.changedSubject.asObservable();

  notifyChanged(): void {
    this.changedSubject.next();
  }

  getStatus(): Observable<CoachAiStatusDto> {
    return this.http.get<CoachAiStatusDto>(apiUrl('/coach/status'));
  }

  enqueueGoalArchitect(request: GoalArchitectRequest): Observable<CoachAiJobDto> {
    return this.http.post<CoachAiJobDto>(apiUrl('/coach/architect'), request);
  }

  listJobs(limit = 20): Observable<CoachAiJobDto[]> {
    const params = new HttpParams().set('limit', String(limit));
    return this.http.get<CoachAiJobDto[]>(apiUrl('/coach/jobs'), { params });
  }

  getJob(jobId: string): Observable<CoachAiJobDto> {
    return this.http.get<CoachAiJobDto>(apiUrl(`/coach/jobs/${jobId}`));
  }

  getWeeklyBriefs(limit = 12): Observable<WeeklyCoachingBriefDto[]> {
    const params = new HttpParams().set('limit', String(limit));
    return this.http.get<WeeklyCoachingBriefDto[]>(apiUrl('/coach/briefs'), { params });
  }

  generateWeeklyBrief(): Observable<CoachAiJobDto> {
    return this.http.post<CoachAiJobDto>(apiUrl('/coach/briefs/generate'), {});
  }

  listProposals(status?: CoachProposalStatus): Observable<CoachProposalDto[]> {
    let params = new HttpParams();
    if (status) {
      params = params.set('status', status);
    }
    return this.http.get<CoachProposalDto[]>(apiUrl('/coach/proposals'), { params });
  }

  respondToProposal(proposalId: string, accept: boolean): Observable<RespondToProposalResultDto> {
    return this.http.post<RespondToProposalResultDto>(
      apiUrl(`/coach/proposals/${proposalId}/respond`),
      { accept },
    );
  }

  getConversations(): Observable<CoachConversationDto[]> {
    return this.http.get<CoachConversationDto[]>(apiUrl('/coach/conversations'));
  }

  createConversation(title?: string): Observable<CoachConversationDto> {
    return this.http.post<CoachConversationDto>(apiUrl('/coach/conversations'), { title });
  }

  getMessages(conversationId: string): Observable<CoachMessageDto[]> {
    return this.http.get<CoachMessageDto[]>(
      apiUrl(`/coach/conversations/${conversationId}/messages`),
    );
  }

  sendMessage(conversationId: string, content: string): Observable<SendCoachMessageResponseDto> {
    return this.http.post<SendCoachMessageResponseDto>(
      apiUrl(`/coach/conversations/${conversationId}/messages`),
      { content },
    );
  }

  deleteConversation(conversationId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/coach/conversations/${conversationId}`));
  }

  getScheduleAdvice(startDate?: string, days = 1): Observable<ScheduleAdviceResponseDto> {
    return this.http.post<ScheduleAdviceResponseDto>(apiUrl('/coach/schedule-advice'), {
      startDate: startDate ?? null,
      days,
    });
  }

  getSosPepTalk(
    habitId?: string | null,
    currentUrgeNote?: string | null,
  ): Observable<SosPepTalkResponseDto> {
    return this.http.post<SosPepTalkResponseDto>(apiUrl('/coach/sos-pep-talk'), {
      habitId: habitId ?? null,
      currentUrgeNote: currentUrgeNote ?? null,
    });
  }

  getRitualBriefing(
    period: 'Morning' | 'Evening',
    localDate?: string | null,
  ): Observable<RitualBriefingResponseDto> {
    return this.http.post<RitualBriefingResponseDto>(apiUrl('/coach/ritual-briefing'), {
      period,
      localDate: localDate ?? null,
    });
  }
}
