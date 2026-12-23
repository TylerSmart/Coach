import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import type { LlmSettingsOverviewDto } from '../../../core/models/coach.models';
import { AdminLlmService } from '../../../core/services/coach/admin-llm.service';
import { AdminLlmPanelComponent } from './admin-llm-panel.component';

describe('AdminLlmPanelComponent', () => {
  let fixture: ComponentFixture<AdminLlmPanelComponent>;
  let component: AdminLlmPanelComponent;
  let mockAdminLlmService: {
    getOverview: ReturnType<typeof vi.fn>;
    updateWorkflows: ReturnType<typeof vi.fn>;
    deleteProfile: ReturnType<typeof vi.fn>;
  };

  const sampleOverview: LlmSettingsOverviewDto = {
    connections: [
      {
        id: 'conn-1',
        name: 'Local Ollama',
        provider: 'Ollama',
        baseUrl: 'http://127.0.0.1:11434',
        hasApiKey: false,
        apiKeyMasked: null,
        isEnabled: true,
        ollamaKeepAlive: '5m',
        ollamaCpuOnly: false,
        maxConcurrentRequests: 1,
        requestsPerMinute: null,
        dailyRequestQuota: null,
        enableRateLimitSafeguards: true,
        dailyQuotaResetTimezone: 'UTC',
        dailyQuotaResetTime: '00:00',
        lastTestStatus: 'OK',
        lastTestedAt: '2026-12-01T00:00:00Z',
        modelConfigurationCount: 1,
        createdAt: '2026-12-01T00:00:00Z',
        modifiedAt: '2026-12-01T00:00:00Z',
      },
    ],
    models: [
      {
        id: 'model-1',
        llmConnectionId: 'conn-1',
        connectionName: 'Local Ollama',
        provider: 'Ollama',
        modelName: 'qwen2.5:14b',
        displayName: 'Qwen 14B',
        isEnabled: true,
        maxConcurrentRequests: null,
        requestsPerMinute: null,
        dailyRequestQuota: null,
        ollamaGpuLayers: 24,
        dailyQuotaResetTimezone: null,
        dailyQuotaResetTime: null,
        defaultProfileId: 'prof-default',
        profileCount: 2,
        assignedWorkflows: ['Fast'],
        modifiedAt: '2026-12-01T00:00:00Z',
      },
    ],
    profiles: [
      {
        id: 'prof-default',
        modelConfigurationId: 'model-1',
        connectionId: 'conn-1',
        provider: 'Ollama',
        modelName: 'qwen2.5:14b',
        model: 'qwen2.5:14b',
        connectionName: 'Local Ollama',
        name: 'Defaults',
        summary: 'Auto-created default profile',
        notes: [],
        isDefault: true,
        enableThinking: false,
        temperature: 0.2,
        topP: null,
        topK: null,
        contextWindowTokens: 8192,
        requestTimeoutSeconds: 120,
        assignedWorkflows: ['Fast'],
        modifiedAt: '2026-12-01T00:00:00Z',
      },
      {
        id: 'prof-deep',
        modelConfigurationId: 'model-1',
        connectionId: 'conn-1',
        provider: 'Ollama',
        modelName: 'qwen2.5:14b',
        model: 'qwen2.5:14b',
        connectionName: 'Local Ollama',
        name: 'Deep Planning',
        summary: 'Extended thinking preset',
        notes: [],
        isDefault: false,
        enableThinking: true,
        temperature: 0.4,
        topP: null,
        topK: null,
        contextWindowTokens: 16384,
        requestTimeoutSeconds: 300,
        assignedWorkflows: [],
        modifiedAt: '2026-12-01T00:00:00Z',
      },
    ],
    workflows: { fastProfileId: 'prof-default', reasoningProfileId: null },
  };

  beforeEach(async () => {
    mockAdminLlmService = {
      getOverview: vi.fn().mockReturnValue(of(sampleOverview)),
      updateWorkflows: vi
        .fn()
        .mockReturnValue(of({ fastProfileId: 'prof-default', reasoningProfileId: 'prof-deep' })),
      deleteProfile: vi.fn().mockReturnValue(of(undefined)),
    };

    await TestBed.configureTestingModule({
      imports: [AdminLlmPanelComponent],
      providers: [
        { provide: AdminLlmService, useValue: mockAdminLlmService },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AdminLlmPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders Workflows, Connections, Models, and Profiles tabs and saves workflow assignments', () => {
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Workflows');
    expect(text).toContain('Connections');
    expect(text).toContain('Models');
    expect(text).toContain('Profiles');

    component.workflowForm.controls.reasoningProfileId.setValue('prof-deep');
    component.saveWorkflows();

    expect(mockAdminLlmService.updateWorkflows).toHaveBeenCalledWith({
      fastProfileId: 'prof-default',
      reasoningProfileId: 'prof-deep',
    });
  });

  it('keeps Defaults profile undeletable and confirms deletion when profile is assigned', () => {
    const dialog = TestBed.inject(MatDialog);
    const openSpy = vi.spyOn(dialog, 'open').mockReturnValue({
      afterClosed: () => of(true),
    } as never);

    component.deleteProfile(sampleOverview.profiles[0]);
    expect(mockAdminLlmService.deleteProfile).not.toHaveBeenCalled();

    component.deleteProfile(sampleOverview.profiles[1]);
    expect(openSpy).not.toHaveBeenCalled();
    expect(mockAdminLlmService.deleteProfile).toHaveBeenCalledWith('prof-deep');

    component.deleteProfile({ ...sampleOverview.profiles[1], assignedWorkflows: ['Reasoning'] });
    expect(openSpy).toHaveBeenCalled();
    expect(mockAdminLlmService.deleteProfile).toHaveBeenCalledTimes(2);
  });
});
