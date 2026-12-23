import { HttpClient } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  LlmConnectionDto,
  LlmConnectionTestResultDto,
  LlmModelConfigurationDto,
  LlmModelProfileDto,
  LlmSettingsOverviewDto,
  LlmWorkflowAssignmentsDto,
  TestLlmConnectionRequest,
  UpdateLlmWorkflowAssignmentsRequest,
  UpsertLlmConnectionRequest,
  UpsertLlmModelConfigurationRequest,
  UpsertLlmModelProfileRequest,
} from '../../models/coach.models';

@Service()
export class AdminLlmService {
  private readonly http = inject(HttpClient);

  getOverview(): Observable<LlmSettingsOverviewDto> {
    return this.http.get<LlmSettingsOverviewDto>(apiUrl('/admin/llm'));
  }

  createConnection(request: UpsertLlmConnectionRequest): Observable<LlmConnectionDto> {
    return this.http.post<LlmConnectionDto>(apiUrl('/admin/llm/connections'), request);
  }

  updateConnection(id: string, request: UpsertLlmConnectionRequest): Observable<LlmConnectionDto> {
    return this.http.put<LlmConnectionDto>(apiUrl(`/admin/llm/connections/${id}`), request);
  }

  deleteConnection(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/admin/llm/connections/${id}`));
  }

  probeConnection(id: string): Observable<LlmConnectionTestResultDto> {
    return this.http.post<LlmConnectionTestResultDto>(
      apiUrl(`/admin/llm/connections/${id}/probe`),
      {},
    );
  }

  probeAdHoc(request: UpsertLlmConnectionRequest): Observable<LlmConnectionTestResultDto> {
    return this.http.post<LlmConnectionTestResultDto>(
      apiUrl('/admin/llm/connections/probe'),
      request,
    );
  }

  testConnection(request: TestLlmConnectionRequest): Observable<LlmConnectionTestResultDto> {
    return this.http.post<LlmConnectionTestResultDto>(
      apiUrl('/admin/llm/connections/test'),
      request,
    );
  }

  createModel(request: UpsertLlmModelConfigurationRequest): Observable<LlmModelConfigurationDto> {
    return this.http.post<LlmModelConfigurationDto>(apiUrl('/admin/llm/models'), request);
  }

  updateModel(
    id: string,
    request: UpsertLlmModelConfigurationRequest,
  ): Observable<LlmModelConfigurationDto> {
    return this.http.put<LlmModelConfigurationDto>(apiUrl(`/admin/llm/models/${id}`), request);
  }

  deleteModel(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/admin/llm/models/${id}`));
  }

  createProfile(request: UpsertLlmModelProfileRequest): Observable<LlmModelProfileDto> {
    return this.http.post<LlmModelProfileDto>(apiUrl('/admin/llm/profiles'), request);
  }

  updateProfile(id: string, request: UpsertLlmModelProfileRequest): Observable<LlmModelProfileDto> {
    return this.http.put<LlmModelProfileDto>(apiUrl(`/admin/llm/profiles/${id}`), request);
  }

  deleteProfile(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/admin/llm/profiles/${id}`));
  }

  updateWorkflows(
    request: UpdateLlmWorkflowAssignmentsRequest,
  ): Observable<LlmWorkflowAssignmentsDto> {
    return this.http.put<LlmWorkflowAssignmentsDto>(apiUrl('/admin/llm/workflows'), request);
  }
}
