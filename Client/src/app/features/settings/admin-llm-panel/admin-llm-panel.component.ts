import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import type {
  LlmConnectionDto,
  LlmModelConfigurationDto,
  LlmModelProfileDto,
} from '../../../core/models/coach.models';
import { AdminLlmService } from '../../../core/services/coach/admin-llm.service';
import {
  ConfirmDialogComponent,
  type ConfirmDialogData,
} from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { buildDeleteProfileConfirmMessage } from './admin-llm.utils';
import { LlmConnectionsPanelComponent } from './llm-connections-panel/llm-connections-panel.component';
import { LlmModelConfigurationsPanelComponent } from './llm-model-configurations-panel/llm-model-configurations-panel.component';
import {
  LlmModelProfileDialogComponent,
  type LlmModelProfileDialogData,
} from './llm-model-profile-dialog/llm-model-profile-dialog.component';

export const ADMIN_LLM_TABS = {
  workflows: 0,
  connections: 1,
  models: 2,
  profiles: 3,
} as const;

export interface ModelProfileGroup {
  configuration: LlmModelConfigurationDto;
  profiles: LlmModelProfileDto[];
}

@Component({
  selector: 'app-admin-llm-panel',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatDividerModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatMenuModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTabsModule,
    MatTooltipModule,
    LlmConnectionsPanelComponent,
    LlmModelConfigurationsPanelComponent,
  ],
  templateUrl: './admin-llm-panel.component.html',
  styleUrl: './admin-llm-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminLlmPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly adminLlmService = inject(AdminLlmService);
  private readonly snackBar = inject(MatSnackBar);

  readonly tabs = ADMIN_LLM_TABS;
  readonly isLoading = signal(true);
  readonly isSaving = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly selectedTabIndex = signal<number>(ADMIN_LLM_TABS.workflows);

  readonly connections = signal<LlmConnectionDto[]>([]);
  readonly configurations = signal<LlmModelConfigurationDto[]>([]);
  readonly profiles = signal<LlmModelProfileDto[]>([]);

  readonly isSavingProfile = signal(false);
  readonly profileCrudError = signal<string | null>(null);

  readonly workflowForm = this.fb.nonNullable.group({
    fastProfileId: this.fb.nonNullable.control(''),
    reasoningProfileId: this.fb.nonNullable.control(''),
  });

  private readonly workflowValues = toSignal(this.workflowForm.valueChanges, {
    initialValue: this.workflowForm.getRawValue(),
  });

  /** Saved models paired with their child profiles (Defaults first), ordered by connection and model name. */
  readonly modelProfileSections = computed<ModelProfileGroup[]>(() => {
    const connectionOrder = new Map(this.connections().map((c, idx) => [c.id, idx]));
    const sortedConfigs = [...this.configurations()].sort((a, b) => {
      const connDiff =
        (connectionOrder.get(a.llmConnectionId) ?? Number.MAX_SAFE_INTEGER) -
        (connectionOrder.get(b.llmConnectionId) ?? Number.MAX_SAFE_INTEGER);
      return connDiff !== 0 ? connDiff : a.displayName.localeCompare(b.displayName);
    });

    const profilesByConfig = new Map<string, LlmModelProfileDto[]>();
    for (const profile of this.profiles()) {
      const list = profilesByConfig.get(profile.modelConfigurationId) ?? [];
      list.push(profile);
      profilesByConfig.set(profile.modelConfigurationId, list);
    }

    return sortedConfigs.map((configuration) => {
      const items = [...(profilesByConfig.get(configuration.id) ?? [])].sort((a, b) => {
        const aDef = a.isDefault === true;
        const bDef = b.isDefault === true;
        if (aDef !== bDef) {
          return aDef ? -1 : 1;
        }
        return a.name.localeCompare(b.name);
      });
      return { configuration, profiles: items };
    });
  });

  /** Non-empty model profile groups used in workflow <mat-optgroup> selects. */
  readonly profileGroups = computed<ModelProfileGroup[]>(() =>
    this.modelProfileSections().filter((group) => group.profiles.length > 0),
  );

  readonly fastProfile = computed(() => this.findProfile(this.workflowValues().fastProfileId));
  readonly reasoningProfile = computed(() =>
    this.findProfile(this.workflowValues().reasoningProfileId),
  );

  readonly reasoningMatchesFast = computed(() => {
    const fast = this.fastProfile();
    const reasoning = this.reasoningProfile();
    return Boolean(fast && reasoning && fast.id === reasoning.id);
  });

  ngOnInit(): void {
    this.loadOverview();
  }

  loadOverview(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.adminLlmService
      .getOverview()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (overview) => {
          this.connections.set(overview.connections);
          this.configurations.set(overview.models);
          this.profiles.set(overview.profiles);
          this.workflowForm.reset({
            fastProfileId: overview.workflows.fastProfileId ?? '',
            reasoningProfileId: overview.workflows.reasoningProfileId ?? '',
          });
          if (overview.connections.length === 0) {
            this.selectedTabIndex.set(ADMIN_LLM_TABS.connections);
          }
          this.isLoading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(err?.error?.detail || 'Failed to load LLM settings.');
          this.isLoading.set(false);
        },
      });
  }

  /** Reloads catalog after a connection, model, or profile changes. */
  reloadCatalog(): void {
    const previousConfigCount = this.configurations().length;
    this.adminLlmService
      .getOverview()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (overview) => {
          this.connections.set(overview.connections);
          this.configurations.set(overview.models);
          this.profiles.set(overview.profiles);
          this.syncWorkflowAssignments(overview.models, overview.profiles, previousConfigCount);
        },
        error: (err) => {
          this.errorMessage.set(err?.error?.detail || 'Failed to reload LLM configuration.');
        },
      });
  }

  saveWorkflows(): void {
    if (this.workflowForm.invalid || this.isSaving()) {
      return;
    }
    this.isSaving.set(true);
    this.errorMessage.set(null);

    const values = this.workflowForm.getRawValue();
    this.adminLlmService
      .updateWorkflows({
        fastProfileId: values.fastProfileId || null,
        reasoningProfileId: values.reasoningProfileId || null,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.isSaving.set(false);
          this.reloadCatalog();
          this.snackBar.open('Workflow profile assignments saved.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.errorMessage.set(err?.error?.detail || 'Failed to save workflow assignments.');
          this.isSaving.set(false);
        },
      });
  }

  startAddProfile(initialModelConfigurationId?: string): void {
    this.openProfileDialog({ initialModelConfigurationId: initialModelConfigurationId ?? null });
  }

  startEditProfile(profile: LlmModelProfileDto): void {
    this.openProfileDialog({ profile });
  }

  duplicateProfile(profile: LlmModelProfileDto): void {
    this.openProfileDialog({ duplicateFrom: profile });
  }

  deleteProfile(profile: LlmModelProfileDto): void {
    if (this.isSavingProfile() || profile.isDefault) {
      return;
    }
    const confirmMessage = buildDeleteProfileConfirmMessage(profile);
    if (confirmMessage) {
      this.dialog
        .open<ConfirmDialogComponent, ConfirmDialogData, boolean | undefined>(
          ConfirmDialogComponent,
          {
            width: '440px',
            maxWidth: '95vw',
            data: {
              title: 'Delete Profile',
              message: confirmMessage,
              confirmText: 'Delete Profile',
              isDestructive: true,
            },
          },
        )
        .afterClosed()
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe((confirmed) => {
          if (confirmed) {
            this.executeDeleteProfile(profile);
          }
        });
      return;
    }
    this.executeDeleteProfile(profile);
  }

  private executeDeleteProfile(profile: LlmModelProfileDto): void {
    this.isSavingProfile.set(true);
    this.profileCrudError.set(null);

    this.adminLlmService
      .deleteProfile(profile.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.isSavingProfile.set(false);
          this.reloadCatalog();
        },
        error: (err) => {
          this.profileCrudError.set(
            err?.error?.detail || err?.message || 'Failed to delete profile.',
          );
          this.isSavingProfile.set(false);
        },
      });
  }

  private openProfileDialog(
    data: Omit<LlmModelProfileDialogData, 'connections' | 'configurations' | 'existingProfiles'>,
  ): void {
    this.profileCrudError.set(null);
    this.dialog
      .open<
        LlmModelProfileDialogComponent,
        LlmModelProfileDialogData,
        LlmModelProfileDto | undefined
      >(LlmModelProfileDialogComponent, {
        width: '620px',
        maxWidth: '95vw',
        autoFocus: false,
        data: {
          ...data,
          connections: this.connections(),
          configurations: this.configurations(),
          existingProfiles: this.profiles(),
        },
      })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((saved) => {
        if (saved) {
          this.reloadCatalog();
        }
      });
  }

  private findProfile(id: string | undefined): LlmModelProfileDto | null {
    return id ? (this.profiles().find((p) => p.id === id) ?? null) : null;
  }

  private syncWorkflowAssignments(
    configurations: LlmModelConfigurationDto[],
    profiles: LlmModelProfileDto[],
    previousConfigCount: number,
  ): void {
    this.dropMissingProfiles(profiles);
    const controls = this.workflowForm.controls;
    if (previousConfigCount === 0 && !controls.fastProfileId.value && configurations.length === 1) {
      const defaultProfileId =
        configurations[0].defaultProfileId ||
        profiles.find((p) => p.modelConfigurationId === configurations[0].id && p.isDefault)?.id;
      if (defaultProfileId && profiles.some((p) => p.id === defaultProfileId)) {
        controls.fastProfileId.setValue(defaultProfileId);
        this.workflowForm.markAsDirty();
      }
    }
  }

  private dropMissingProfiles(profiles: LlmModelProfileDto[]): void {
    const ids = new Set(profiles.map((p) => p.id));
    const controls = this.workflowForm.controls;
    for (const control of [controls.fastProfileId, controls.reasoningProfileId]) {
      if (control.value && !ids.has(control.value)) {
        control.setValue('');
      }
    }
  }
}
