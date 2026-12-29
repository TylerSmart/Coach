import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { provideNativeDateAdapter } from '@angular/material/core';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { fromLocalTime, toLocalTime } from '../../../../core/api/iso-date';
import type {
  LlmConnectionDto,
  LlmModelConfigurationDto,
  UpsertLlmModelConfigurationRequest,
} from '../../../../core/models/coach.models';
import { AdminLlmService } from '../../../../core/services/coach/admin-llm.service';
import { LLM_TIMEZONE_OPTIONS, filterModels, providerLabel } from '../admin-llm.utils';

export interface LlmModelConfigurationDialogData {
  connections: LlmConnectionDto[];
  existingConfigurations?: LlmModelConfigurationDto[];
  configuration?: LlmModelConfigurationDto | null;
}

@Component({
  selector: 'app-llm-model-configuration-dialog',
  imports: [
    ReactiveFormsModule,
    MatDialogModule,
    MatAutocompleteModule,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTimepickerModule,
  ],
  providers: [provideNativeDateAdapter()],
  templateUrl: './llm-model-configuration-dialog.component.html',
  styleUrl: './llm-model-configuration-dialog.component.scss',
})
export class LlmModelConfigurationDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly adminLlmService = inject(AdminLlmService);
  private readonly dialogRef = inject(MatDialogRef<LlmModelConfigurationDialogComponent>);
  private readonly data = inject<LlmModelConfigurationDialogData>(MAT_DIALOG_DATA);

  readonly providerLabel = providerLabel;
  readonly timezoneOptions = LLM_TIMEZONE_OPTIONS;

  readonly connections = signal<LlmConnectionDto[]>(this.data.connections);
  readonly existingConfigurations = signal<LlmModelConfigurationDto[]>(
    this.data.existingConfigurations ?? [],
  );
  readonly editingConfiguration = signal<LlmModelConfigurationDto | null>(
    this.data.configuration ?? null,
  );
  readonly isSaving = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly discoveredModels = signal<Readonly<Record<string, string[]>>>({});
  readonly loadingModelsFor = signal<string | null>(null);
  readonly modelsError = signal<string | null>(null);

  private readonly sourceConfig = this.data.configuration ?? null;
  private readonly initialConnectionId =
    this.sourceConfig?.llmConnectionId ?? this.data.connections[0]?.id ?? '';

  readonly form = this.fb.nonNullable.group({
    displayName: this.fb.nonNullable.control(this.sourceConfig?.displayName ?? '', [
      Validators.maxLength(200),
    ]),
    llmConnectionId: this.fb.nonNullable.control(this.initialConnectionId, [Validators.required]),
    modelName: this.fb.nonNullable.control(this.sourceConfig?.modelName ?? '', [
      Validators.required,
      Validators.maxLength(200),
    ]),
    ollamaGpuLayers: this.fb.control<number | null>(this.sourceConfig?.ollamaGpuLayers ?? null, [
      Validators.min(0),
      Validators.max(2147483647),
      Validators.pattern(/^\d+$/),
    ]),
    maxConcurrentRequests: this.fb.control<number | null>(
      this.sourceConfig?.maxConcurrentRequests ?? null,
      [Validators.min(1), Validators.max(5), Validators.pattern(/^\d+$/)],
    ),
    requestsPerMinute: this.fb.control<number | null>(
      this.sourceConfig?.requestsPerMinute ?? null,
      [Validators.min(1), Validators.max(1000), Validators.pattern(/^\d+$/)],
    ),
    dailyRequestQuota: this.fb.control<number | null>(
      this.sourceConfig?.dailyRequestQuota ?? null,
      [Validators.min(1), Validators.max(100000), Validators.pattern(/^\d+$/)],
    ),
    dailyQuotaResetTimezone: this.fb.nonNullable.control(
      this.sourceConfig?.dailyQuotaResetTimezone ?? '',
      [Validators.maxLength(64)],
    ),
    dailyQuotaResetTime: this.fb.control<Date | null>(
      fromLocalTime(this.sourceConfig?.dailyQuotaResetTime ?? null),
    ),
  });

  private readonly connectionIdValue = toSignal(this.form.controls.llmConnectionId.valueChanges, {
    initialValue: this.form.controls.llmConnectionId.value,
  });
  private readonly modelQuery = toSignal(this.form.controls.modelName.valueChanges, {
    initialValue: this.form.controls.modelName.value,
  });
  private readonly displayNameValue = toSignal(this.form.controls.displayName.valueChanges, {
    initialValue: this.form.controls.displayName.value,
  });

  readonly selectedConnection = computed(
    () => this.connections().find((c) => c.id === this.connectionIdValue()) ?? null,
  );
  readonly availableModels = computed(
    () => this.discoveredModels()[this.connectionIdValue()] ?? [],
  );
  readonly filteredModels = computed(() => filterModels(this.availableModels(), this.modelQuery()));
  readonly savedModelsOnSelectedConnection = computed(() => {
    const connId = this.connectionIdValue();
    const editingId = this.editingConfiguration()?.id ?? null;
    return new Set(
      this.existingConfigurations()
        .filter((c) => c.llmConnectionId === connId && c.id !== editingId)
        .map((c) => c.modelName.trim().toLowerCase()),
    );
  });
  readonly isDuplicateModelOnConnection = computed(() => {
    const normalizedModel = this.modelQuery().trim().toLowerCase();
    return !!normalizedModel && this.savedModelsOnSelectedConnection().has(normalizedModel);
  });
  readonly defaultName = computed(() => {
    const model = this.modelQuery().trim();
    const connection = this.selectedConnection();
    return model && connection ? `${model} @ ${connection.name}` : '';
  });
  readonly effectiveName = computed(() => this.displayNameValue().trim() || this.defaultName());
  readonly isLoadingModels = computed(
    () => !!this.connectionIdValue() && this.loadingModelsFor() === this.connectionIdValue(),
  );

  constructor() {
    this.form.controls.llmConnectionId.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((id) => {
        this.modelsError.set(null);
        if (id && !this.discoveredModels()[id]) {
          this.refreshModels();
        }
      });
  }

  ngOnInit(): void {
    const connectionId = this.form.controls.llmConnectionId.value;
    if (connectionId && !this.discoveredModels()[connectionId]) {
      this.refreshModels();
    }
  }

  isModelAlreadySaved(model: string): boolean {
    return this.savedModelsOnSelectedConnection().has(model.trim().toLowerCase());
  }

  refreshModels(): void {
    const id = this.form.controls.llmConnectionId.value;
    if (!id || this.loadingModelsFor() === id) {
      return;
    }
    this.loadingModelsFor.set(id);
    this.modelsError.set(null);
    const isCurrent = () => this.form.controls.llmConnectionId.value === id;
    this.adminLlmService
      .probeConnection(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          if (this.loadingModelsFor() === id) {
            this.loadingModelsFor.set(null);
          }
          if (result.isReachable) {
            this.discoveredModels.update((models) => ({ ...models, [id]: result.models }));
          } else if (isCurrent()) {
            this.modelsError.set(result.errorMessage || 'The connection is unreachable.');
          }
        },
        error: (err) => {
          if (this.loadingModelsFor() === id) {
            this.loadingModelsFor.set(null);
          }
          if (isCurrent()) {
            this.modelsError.set(err?.error?.detail || 'Failed to list models.');
          }
        },
      });
  }

  save(): void {
    if (this.form.invalid || this.isDuplicateModelOnConnection() || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }
    this.isSaving.set(true);
    this.errorMessage.set(null);

    const values = this.form.getRawValue();
    const request: UpsertLlmModelConfigurationRequest = {
      displayName: this.effectiveName(),
      llmConnectionId: values.llmConnectionId,
      modelName: values.modelName.trim(),
      isEnabled: this.editingConfiguration()?.isEnabled ?? true,
      ollamaGpuLayers: values.ollamaGpuLayers,
      maxConcurrentRequests: values.maxConcurrentRequests,
      requestsPerMinute: values.requestsPerMinute,
      dailyRequestQuota: values.dailyRequestQuota,
      dailyQuotaResetTimezone: values.dailyQuotaResetTimezone.trim() || null,
      dailyQuotaResetTime: toLocalTime(values.dailyQuotaResetTime),
    };
    const editing = this.editingConfiguration();
    const request$ = editing
      ? this.adminLlmService.updateModel(editing.id, request)
      : this.adminLlmService.createModel(request);

    request$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.dialogRef.close(saved);
      },
      error: (err) => {
        this.errorMessage.set(err?.error?.detail || 'Failed to save the model configuration.');
        this.isSaving.set(false);
      },
    });
  }

  cancel(): void {
    this.dialogRef.close();
  }
}
