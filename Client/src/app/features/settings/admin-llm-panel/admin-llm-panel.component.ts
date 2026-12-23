import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, FormGroupDirective, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import {
  LlmConnectionDto,
  LlmConnectionTestResultDto,
  LlmProvider,
  LlmSettingsOverviewDto,
} from '../../../core/models/coach.models';
import { AdminLlmService } from '../../../core/services/coach/admin-llm.service';

@Component({
  selector: 'app-admin-llm-panel',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
  ],
  templateUrl: './admin-llm-panel.component.html',
  styleUrl: './admin-llm-panel.component.scss',
})
export class AdminLlmPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly adminLlmService = inject(AdminLlmService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly overview = signal<LlmSettingsOverviewDto | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isWorking = signal<boolean>(false);
  protected readonly probeResult = signal<{
    connectionId: string;
    result: LlmConnectionTestResultDto;
  } | null>(null);

  protected readonly connForm = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(120)]],
    provider: ['Ollama' as LlmProvider],
    baseUrl: ['', [Validators.required, Validators.maxLength(500)]],
    apiKey: [''],
    ollamaKeepAlive: ['5m'],
    ollamaCpuOnly: [false],
    maxConcurrentRequests: [1, [Validators.required, Validators.min(1), Validators.max(5)]],
    requestsPerMinute: [null as number | null],
    dailyRequestQuota: [null as number | null],
  });

  protected readonly modelForm = this.fb.nonNullable.group({
    llmConnectionId: ['', [Validators.required]],
    modelName: ['', [Validators.required, Validators.maxLength(200)]],
    displayName: [''],
  });

  protected readonly profileForm = this.fb.nonNullable.group({
    modelConfigurationId: ['', [Validators.required]],
    name: ['', [Validators.required, Validators.maxLength(120)]],
    enableThinking: [false],
    temperature: [0.3, [Validators.required, Validators.min(0), Validators.max(2)]],
    contextWindowTokens: [8192, [Validators.required, Validators.min(512), Validators.max(131072)]],
    requestTimeoutSeconds: [120, [Validators.required, Validators.min(10), Validators.max(900)]],
  });

  protected readonly workflowForm = this.fb.group({
    fastProfileId: [null as string | null],
    reasoningProfileId: [null as string | null],
  });

  ngOnInit(): void {
    this.loadOverview();
  }

  protected loadOverview(showSpinner = true): void {
    if (showSpinner) {
      this.isLoading.set(true);
    }

    this.adminLlmService.getOverview().subscribe({
      next: (dto) => {
        this.overview.set(dto);
        this.workflowForm.patchValue({
          fastProfileId: dto.workflows.fastProfileId,
          reasoningProfileId: dto.workflows.reasoningProfileId,
        });
        if (!this.modelForm.controls.llmConnectionId.value && dto.connections.length > 0) {
          this.modelForm.controls.llmConnectionId.setValue(dto.connections[0].id);
        }
        if (!this.profileForm.controls.modelConfigurationId.value && dto.models.length > 0) {
          this.profileForm.controls.modelConfigurationId.setValue(dto.models[0].id);
        }
        this.isLoading.set(false);
      },
      error: () => {
        this.isLoading.set(false);
      },
    });
  }

  protected createConnection(formDir?: FormGroupDirective): void {
    if (this.connForm.invalid) {
      this.connForm.markAllAsTouched();
      return;
    }

    const v = this.connForm.getRawValue();
    this.isWorking.set(true);
    this.adminLlmService
      .createConnection({
        name: v.name.trim(),
        provider: v.provider,
        baseUrl: v.baseUrl.trim(),
        apiKey: v.apiKey.trim() || null,
        ollamaKeepAlive: v.ollamaKeepAlive.trim() || '5m',
        ollamaCpuOnly: v.ollamaCpuOnly,
        maxConcurrentRequests: Number(v.maxConcurrentRequests) || 1,
        requestsPerMinute: v.requestsPerMinute ? Number(v.requestsPerMinute) : null,
        dailyRequestQuota: v.dailyRequestQuota ? Number(v.dailyRequestQuota) : null,
      })
      .subscribe({
        next: () => {
          this.isWorking.set(false);
          const resetVals = {
            name: '',
            provider: 'Ollama' as LlmProvider,
            baseUrl: '',
            apiKey: '',
            ollamaKeepAlive: '5m',
            ollamaCpuOnly: false,
            maxConcurrentRequests: 1,
            requestsPerMinute: null,
            dailyRequestQuota: null,
          };
          if (formDir) {
            formDir.resetForm(resetVals);
          } else {
            this.connForm.reset(resetVals);
          }
          this.connForm.markAsPristine();
          this.connForm.markAsUntouched();
          this.loadOverview(false);
          this.snackBar.open('LLM connection created.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.isWorking.set(false);
          this.snackBar.open(err?.error?.detail || 'Failed to add LLM connection.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected probeConnection(conn: LlmConnectionDto): void {
    this.isWorking.set(true);
    this.adminLlmService.probeConnection(conn.id).subscribe({
      next: (res) => {
        this.isWorking.set(false);
        this.probeResult.set({ connectionId: conn.id, result: res });
        this.loadOverview(false);
        this.snackBar.open(
          res.isReachable
            ? `Reachable (${res.models.length} model(s), ${res.latencyMs}ms)`
            : `Unreachable: ${res.errorMessage}`,
          'Close',
          { duration: 3500 },
        );
      },
      error: () => {
        this.isWorking.set(false);
      },
    });
  }

  protected quickAddDiscoveredModel(connectionId: string, modelName: string): void {
    this.adminLlmService
      .createModel({
        llmConnectionId: connectionId,
        modelName,
        displayName: modelName,
      })
      .subscribe({
        next: () => {
          this.loadOverview(false);
          this.snackBar.open(`Added model '${modelName}'.`, 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Could not add model.', 'Close', {
            duration: 3000,
          });
        },
      });
  }

  protected deleteConnection(id: string): void {
    this.adminLlmService.deleteConnection(id).subscribe({
      next: () => {
        this.loadOverview(false);
        this.snackBar.open('Connection deleted.', 'Close', { duration: 2500 });
      },
    });
  }

  protected createModel(formDir?: FormGroupDirective): void {
    if (this.modelForm.invalid) {
      this.modelForm.markAllAsTouched();
      return;
    }

    const v = this.modelForm.getRawValue();
    this.adminLlmService
      .createModel({
        llmConnectionId: v.llmConnectionId,
        modelName: v.modelName.trim(),
        displayName: v.displayName.trim() || null,
      })
      .subscribe({
        next: () => {
          const resetVals = {
            llmConnectionId: v.llmConnectionId,
            modelName: '',
            displayName: '',
          };
          if (formDir) {
            formDir.resetForm(resetVals);
          } else {
            this.modelForm.reset(resetVals);
          }
          this.modelForm.markAsPristine();
          this.modelForm.markAsUntouched();
          this.loadOverview(false);
          this.snackBar.open('Model configuration saved.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to add model.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected deleteModel(id: string): void {
    this.adminLlmService.deleteModel(id).subscribe({
      next: () => this.loadOverview(false),
    });
  }

  protected createProfile(formDir?: FormGroupDirective): void {
    if (this.profileForm.invalid) {
      this.profileForm.markAllAsTouched();
      return;
    }

    const v = this.profileForm.getRawValue();
    this.adminLlmService
      .createProfile({
        modelConfigurationId: v.modelConfigurationId,
        name: v.name.trim(),
        enableThinking: v.enableThinking,
        temperature: Number(v.temperature),
        contextWindowTokens: Number(v.contextWindowTokens) || 8192,
        requestTimeoutSeconds: Number(v.requestTimeoutSeconds) || 120,
      })
      .subscribe({
        next: () => {
          const resetVals = {
            modelConfigurationId: v.modelConfigurationId,
            name: '',
            enableThinking: false,
            temperature: 0.3,
            contextWindowTokens: 8192,
            requestTimeoutSeconds: 120,
          };
          if (formDir) {
            formDir.resetForm(resetVals);
          } else {
            this.profileForm.reset(resetVals);
          }
          this.profileForm.markAsPristine();
          this.profileForm.markAsUntouched();
          this.loadOverview(false);
          this.snackBar.open('Model profile created.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to create profile.', 'Close', {
            duration: 3500,
          });
        },
      });
  }

  protected deleteProfile(id: string): void {
    this.adminLlmService.deleteProfile(id).subscribe({
      next: () => this.loadOverview(false),
    });
  }

  protected saveWorkflows(): void {
    const v = this.workflowForm.getRawValue();
    this.adminLlmService
      .updateWorkflows({
        fastProfileId: v.fastProfileId ?? null,
        reasoningProfileId: v.reasoningProfileId ?? null,
      })
      .subscribe({
        next: () => {
          this.loadOverview(false);
          this.snackBar.open('Workflow profile assignments saved.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to update workflows.', 'Close', {
            duration: 3500,
          });
        },
      });
  }
}
