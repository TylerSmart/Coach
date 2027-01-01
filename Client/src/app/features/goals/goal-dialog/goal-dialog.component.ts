import { CdkTextareaAutosize } from '@angular/cdk/text-field';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDatepickerModule } from '@angular/material/datepicker';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import { catchError, of } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import { fromDateOnly, toDateOnlyOrNull } from '../../../core/api/iso-date';
import {
  AvailableCalendarSourceDto,
  CALENDAR_REMINDER_PRESETS,
  CalendarConnectionDto,
  CalendarReminderMode,
  GoalCalendarScopeMode,
  GoalDto,
  GoalStatus,
  GoogleCalendarListItemDto,
  LifeAreaDto,
  SharedMemberDto,
  UpsertGoalRequest,
} from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { GoalsService } from '../../../core/services/goals/goals.service';

export interface GoalFieldHelpItem {
  readonly title: string;
  readonly body: string;
  readonly example?: string;
}

export const GOAL_FIELD_HELP = {
  title: {
    title: 'Goal title',
    body: 'Name the outcome you want to reach clearly enough that it motivates daily action.',
    example: 'Run a 10K without burning out · Read 12 nonfiction books',
  },
  organization: {
    title: 'Life Area & status',
    body: 'Life Areas help group and filter your goals across Analytics. Pausing a goal keeps all milestones and history safe while taking the pressure off.',
    example: 'Life Area: Health · Status: Active',
  },
  targetDate: {
    title: 'Target date',
    body: 'Optional deadline shown on Goal & Milestone Timelines in Analytics. Leave blank for an ongoing or open-ended goal.',
    example: '6 months from today, or leave blank',
  },
  metrics: {
    title: 'Numeric progress tracking',
    body: 'Optional target and starting value for countable goals. Leave blank if you prefer tracking progress through milestone checkpoints and linked habits instead.',
    example: 'Target: 100 · Current: 15 · Unit: miles',
  },
  why: {
    title: 'Why this matters',
    body: 'A short reminder of the deeper motivation behind this goal. Shown on goal cards and surfaced during SOS Rescue Mode for habits linked to this goal.',
    example: 'Stay energized for long days and weekends with family.',
  },
  description: {
    title: 'Description & scope',
    body: 'Optional context, boundaries, or what "done" looks like. Also gives Coach AI clearer context when generating advice or weekly briefs.',
    example: 'Finish a local 10K comfortably while running 3 days a week.',
  },
  targetCalendar: {
    title: 'Google Calendar destination',
    body: 'Choose which secondary Google Calendar receives confirmed schedule blocks for this goal (its milestones, linked habits, and single-goal routine stacks). You can pick an existing shared/secondary calendar or create a new one and optionally share it with a collaborator. Your choice stays private to your Google account.',
    example: 'Shared Coach Calendar (Alex & Sam)',
  },
  calendars: {
    title: 'Calendar conflict scoping',
    body: 'Choose whether habits and milestones under this goal check only your default calendars, add extra goal-specific calendars (like a partner calendar), or use a custom calendar subset.',
    example: 'Default calendars + Spouse calendar for Rock Climbing',
  },
  calendarReminder: {
    title: 'Google Calendar reminder',
    body: 'Set a popup notification lead time for milestones and inheriting habits synced to your dedicated "Coach" Google Calendar. Choose Calendar default to use your Google Calendar settings, Custom for a specific number of minutes before start (0 = at start), or No reminder.',
    example: '15 minutes before start · 0 minutes (at start) · No reminder',
  },
} as const satisfies Record<string, GoalFieldHelpItem>;

export type GoalHelpKey = keyof typeof GOAL_FIELD_HELP;

const ALL_HELP_KEYS = Object.keys(GOAL_FIELD_HELP) as GoalHelpKey[];

export interface GoalDialogData {
  goal?: GoalDto;
  lifeAreas: LifeAreaDto[];
  calendarSources?: AvailableCalendarSourceDto[];
  calendarStatus?: CalendarConnectionDto | null;
}

@Component({
  selector: 'app-goal-dialog',
  imports: [
    ReactiveFormsModule,
    CdkTextareaAutosize,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatCheckboxModule,
    MatChipsModule,
    MatDatepickerModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatIconModule,
    MatStepperModule,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './goal-dialog.component.html',
  styleUrl: './goal-dialog.component.scss',
})
export class GoalDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly goalsService = inject(GoalsService);
  private readonly calendarService = inject(CalendarService, { optional: true });
  private readonly dialogRef = inject(MatDialogRef<GoalDialogComponent, GoalDto | undefined>);
  protected readonly data = inject<GoalDialogData>(MAT_DIALOG_DATA);

  protected readonly stepper = viewChild<MatStepper>('goalStepper');
  protected readonly dialogContent = viewChild<ElementRef<HTMLElement>>('dialogContent');

  protected readonly isEdit = Boolean(this.data.goal);
  protected readonly isOwner =
    !this.data.goal || (this.data.goal.accessRole ?? 'Owner') === 'Owner';
  protected readonly statuses: readonly GoalStatus[] = [
    'Active',
    'Paused',
    'Completed',
    'Archived',
  ];
  protected readonly activeStepIndex = signal<number>(0);
  protected readonly totalSteps = 4;

  protected readonly calendarSources = signal<AvailableCalendarSourceDto[]>(
    this.data.calendarSources ? [...this.data.calendarSources] : [],
  );
  protected readonly calendarStatus = signal<CalendarConnectionDto | null>(
    this.data.calendarStatus ?? null,
  );
  protected readonly writableCalendars = signal<GoogleCalendarListItemDto[]>([]);
  protected readonly isRefreshingCalendars = signal<boolean>(false);
  protected readonly showCreateCalendarPanel = signal<boolean>(false);
  protected readonly isCreatingCalendar = signal<boolean>(false);
  protected readonly createCalendarError = signal<string | null>(null);
  protected readonly calendarShareWarning = signal<string | null>(null);
  protected readonly reminderPresets = CALENDAR_REMINDER_PRESETS;
  protected readonly helpContent = GOAL_FIELD_HELP;
  protected readonly showAllHelp = signal<boolean>(false);
  protected readonly expandedHelpKeys = signal<ReadonlySet<GoalHelpKey>>(new Set());
  protected readonly isSaving = signal<boolean>(false);
  protected readonly saveError = signal<string | null>(null);

  protected readonly form = this.fb.nonNullable.group({
    title: [this.data.goal?.title ?? '', [Validators.required, Validators.maxLength(200)]],
    lifeAreaId: [this.data.goal?.lifeAreaId ?? (null as string | null)],
    status: [this.data.goal?.status ?? ('Active' as GoalStatus)],
    targetDate: [fromDateOnly(this.data.goal?.targetDate) as Date | null],
    targetValue: [this.data.goal?.targetValue ?? (null as number | null), [Validators.min(0)]],
    targetUnit: [this.data.goal?.targetUnit ?? ''],
    currentValue: [this.data.goal?.currentValue ?? (null as number | null), [Validators.min(0)]],
    whyStatement: [this.data.goal?.whyStatement ?? ''],
    description: [this.data.goal?.description ?? ''],
    targetCalendarId: [this.data.goal?.targetCalendarId ?? (null as string | null)],
    calendarConflictMode: [
      this.data.goal?.calendarConflictMode ?? ('Default' as GoalCalendarScopeMode),
    ],
    conflictCalendarIds: [
      this.data.goal?.conflictCalendarIds
        ? [...this.data.goal.conflictCalendarIds]
        : ([] as string[]),
    ],
    calendarReminderMode: [
      this.data.goal?.calendarReminderMode ?? ('Default' as CalendarReminderMode),
    ],
    calendarReminderMinutes: [this.data.goal?.calendarReminderMinutes ?? (null as number | null)],
  });

  protected readonly createCalendarForm = this.fb.nonNullable.group({
    summary: ['', [Validators.required, Validators.maxLength(120)]],
    shareWithEmail: ['', [Validators.maxLength(256)]],
    shareRole: ['writer' as 'writer' | 'reader'],
    includeInGoalOnlyConflicts: [true],
  });

  protected readonly isGoogleConnected = computed(() =>
    Boolean(this.calendarStatus()?.isConnected),
  );
  protected readonly defaultCoachCalendarName = computed(
    () => this.calendarStatus()?.coachCalendarName || 'Coach',
  );
  protected readonly sharedMemberSuggestions = computed<SharedMemberDto[]>(() => {
    const members = this.data.goal?.sharedMembers ?? [];
    return members.filter((m) => m.status === 'Accepted' && Boolean(m.email));
  });
  protected readonly targetCalendarIdValue = toSignal(
    this.form.controls.targetCalendarId.valueChanges,
    { initialValue: this.form.controls.targetCalendarId.value },
  );
  protected readonly selectableTargetCalendars = computed<GoogleCalendarListItemDto[]>(() => {
    const list = [...this.writableCalendars()];
    const selectedId = this.targetCalendarIdValue();
    if (
      selectedId &&
      !list.some((c) => c.id === selectedId) &&
      this.data.goal?.targetCalendarId === selectedId
    ) {
      list.unshift({
        id: selectedId,
        summary: this.data.goal.targetCalendarName || selectedId,
        backgroundColor: null,
        isPrimary: false,
        isCoachCalendar: false,
        accessRole: 'writer',
      });
    }
    return list;
  });

  protected readonly calendarConflictModeValue = toSignal(
    this.form.controls.calendarConflictMode.valueChanges,
    { initialValue: this.form.controls.calendarConflictMode.value },
  );
  protected readonly calendarReminderModeValue = toSignal(
    this.form.controls.calendarReminderMode.valueChanges,
    { initialValue: this.form.controls.calendarReminderMode.value },
  );
  protected readonly calendarReminderMinutesValue = toSignal(
    this.form.controls.calendarReminderMinutes.valueChanges,
    { initialValue: this.form.controls.calendarReminderMinutes.value },
  );

  constructor() {
    this.syncReminderMinutesValidators(this.form.controls.calendarReminderMode.value, false);
    this.form.controls.calendarReminderMode.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((mode) => this.syncReminderMinutesValidators(mode, true));
  }

  ngOnInit(): void {
    const initialStatus = this.data.calendarStatus;
    if (initialStatus) {
      this.applyCalendarStatus(initialStatus);
    } else if (this.calendarService?.getStatus) {
      this.calendarService
        .getStatus()
        .pipe(
          catchError(() => of(null)),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe((status) => {
          if (status) {
            this.applyCalendarStatus(status);
          }
        });
    }
  }

  private applyCalendarStatus(status: CalendarConnectionDto): void {
    this.calendarStatus.set(status);
    if (!status.isConnected) {
      this.writableCalendars.set([]);
      return;
    }
    const emailLower = status.accountEmail?.trim().toLowerCase() ?? null;
    const writable = (status.availableCalendars ?? [])
      .filter((c) => {
        if (c.isPrimary || c.isCoachCalendar) {
          return false;
        }
        const idLower = c.id.trim().toLowerCase();
        if (idLower === 'primary' || (emailLower && idLower === emailLower)) {
          return false;
        }
        const role = c.accessRole?.trim().toLowerCase();
        return role === 'owner' || role === 'writer';
      })
      .sort((a, b) => a.summary.localeCompare(b.summary));
    this.writableCalendars.set(writable);
  }

  protected refreshWritableCalendars(): void {
    if (!this.calendarService?.getWritableGoogleCalendars || this.isRefreshingCalendars()) {
      return;
    }
    this.isRefreshingCalendars.set(true);
    this.calendarService
      .getWritableGoogleCalendars(true)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (calendars) => {
          this.writableCalendars.set(calendars);
          this.isRefreshingCalendars.set(false);
        },
        error: () => {
          this.isRefreshingCalendars.set(false);
        },
      });
  }

  protected toggleCreateCalendarPanel(): void {
    const next = !this.showCreateCalendarPanel();
    this.showCreateCalendarPanel.set(next);
    this.createCalendarError.set(null);
    if (next && !this.createCalendarForm.controls.summary.value.trim()) {
      const title = this.form.controls.title.value.trim();
      if (title) {
        this.createCalendarForm.controls.summary.setValue(`Coach — ${title}`.slice(0, 120));
      }
    }
  }

  protected selectShareMemberEmail(email: string): void {
    this.createCalendarForm.controls.shareWithEmail.setValue(email);
    this.createCalendarForm.controls.shareWithEmail.markAsDirty();
  }

  protected createAndSelectCalendar(): void {
    this.createCalendarError.set(null);
    this.calendarShareWarning.set(null);
    if (this.isCreatingCalendar() || !this.calendarService?.createCustomGoogleCalendar) {
      return;
    }

    if (this.createCalendarForm.invalid) {
      this.createCalendarForm.markAllAsTouched();
      return;
    }

    const v = this.createCalendarForm.getRawValue();
    const summary = v.summary.trim();
    if (!summary) {
      this.createCalendarError.set('Calendar name is required.');
      return;
    }

    const includeConflicts = this.isOwner && v.includeInGoalOnlyConflicts;
    this.isCreatingCalendar.set(true);
    this.calendarService
      .createCustomGoogleCalendar({
        summary,
        shareWithEmail: v.shareWithEmail.trim() || null,
        shareRole: v.shareRole,
        includeInGoalOnlyConflicts: includeConflicts,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (created) => {
          this.isCreatingCalendar.set(false);
          this.writableCalendars.update((list) =>
            list.some((c) => c.id === created.calendar.id)
              ? list
              : [...list, created.calendar].sort((a, b) => a.summary.localeCompare(b.summary)),
          );
          this.form.controls.targetCalendarId.setValue(created.calendar.id);

          if (includeConflicts) {
            const sourceKey = `google:${created.calendar.id}`;
            this.calendarSources.update((sources) =>
              sources.some((s) => s.key === sourceKey)
                ? sources
                : [
                    ...sources,
                    {
                      key: sourceKey,
                      label: created.calendar.summary,
                      sourceType: 'Google',
                      isDefaultConflictSource: false,
                      isPrimary: false,
                    },
                  ],
            );
            this.toggleCalendarSelection(sourceKey, true);
            if (this.form.controls.calendarConflictMode.value === 'Default') {
              this.form.controls.calendarConflictMode.setValue('DefaultPlusAdditional');
            }
          }

          if (created.shareWarning) {
            this.calendarShareWarning.set(created.shareWarning);
          }

          this.createCalendarForm.reset({
            summary: '',
            shareWithEmail: '',
            shareRole: 'writer',
            includeInGoalOnlyConflicts: true,
          });
          this.showCreateCalendarPanel.set(false);
        },
        error: (err) => {
          this.isCreatingCalendar.set(false);
          this.createCalendarError.set(
            apiErrorMessage(err, 'Could not create Google Calendar. Please try again.'),
          );
        },
      });
  }

  protected selectReminderPreset(minutes: number): void {
    this.form.controls.calendarReminderMinutes.setValue(minutes);
    this.form.controls.calendarReminderMinutes.markAsDirty();
    this.form.controls.calendarReminderMinutes.markAsTouched();
  }

  private syncReminderMinutesValidators(mode: CalendarReminderMode, setDefault: boolean): void {
    const ctrl = this.form.controls.calendarReminderMinutes;
    if (mode === 'Custom') {
      ctrl.setValidators([
        Validators.required,
        Validators.min(0),
        Validators.max(40320),
        Validators.pattern(/^\d+$/),
      ]);
      if (setDefault && (ctrl.value === null || ctrl.value === undefined)) {
        ctrl.setValue(10);
      }
    } else {
      ctrl.clearValidators();
    }
    ctrl.updateValueAndValidity({ emitEvent: false });
  }

  protected readonly additionalSelectableSources = computed<AvailableCalendarSourceDto[]>(() => {
    const selectedKeys = new Set(this.form.controls.conflictCalendarIds.value);
    const items = this.calendarSources().filter(
      (s) => !s.isDefaultConflictSource || selectedKeys.has(s.key),
    );
    const knownKeys = new Set(items.map((s) => s.key));
    for (const key of selectedKeys) {
      if (!knownKeys.has(key)) {
        items.push({
          key,
          label: key,
          sourceType: key.startsWith('ics:') ? 'Ics' : 'Google',
          isDefaultConflictSource: false,
          isPrimary: false,
        });
      }
    }
    return items;
  });

  protected readonly allSelectableSources = computed<AvailableCalendarSourceDto[]>(() => {
    const items = [...this.calendarSources()];
    const knownKeys = new Set(items.map((s) => s.key));
    for (const key of this.form.controls.conflictCalendarIds.value) {
      if (!knownKeys.has(key)) {
        items.push({
          key,
          label: key,
          sourceType: key.startsWith('ics:') ? 'Ics' : 'Google',
          isDefaultConflictSource: false,
          isPrimary: false,
        });
      }
    }
    return items;
  });

  protected isCalendarSelected(key: string): boolean {
    return this.form.controls.conflictCalendarIds.value.includes(key);
  }

  protected toggleCalendarSelection(key: string, checked: boolean): void {
    const current = this.form.controls.conflictCalendarIds.value;
    const next = checked
      ? Array.from(new Set([...current, key]))
      : current.filter((id) => id !== key);
    this.form.controls.conflictCalendarIds.setValue(next);
  }

  protected isHelpVisible(key: GoalHelpKey): boolean {
    return this.showAllHelp() || this.expandedHelpKeys().has(key);
  }

  protected toggleHelp(key: GoalHelpKey): void {
    if (this.showAllHelp()) {
      this.showAllHelp.set(false);
      this.expandedHelpKeys.set(new Set(ALL_HELP_KEYS.filter((k) => k !== key)));
      return;
    }

    const next = new Set(this.expandedHelpKeys());
    if (next.has(key)) {
      next.delete(key);
    } else {
      next.add(key);
    }
    this.expandedHelpKeys.set(next);
  }

  protected toggleAllHelp(): void {
    if (this.showAllHelp()) {
      this.showAllHelp.set(false);
      this.expandedHelpKeys.set(new Set());
    } else {
      this.showAllHelp.set(true);
    }
  }

  protected onStepChange(index: number): void {
    this.activeStepIndex.set(index);
    const el = this.dialogContent()?.nativeElement;
    if (el) {
      el.scrollTop = 0;
    }
  }

  protected previousStep(): void {
    this.stepper()?.previous();
  }

  protected nextStep(): void {
    if (this.activeStepIndex() === 0 && this.form.controls.title.invalid) {
      this.form.controls.title.markAsTouched();
      return;
    }
    this.stepper()?.next();
  }

  protected submit(): void {
    this.saveError.set(null);
    if (this.isSaving()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      const stepIndex = this.form.controls.title.invalid
        ? 0
        : this.form.controls.targetValue.invalid || this.form.controls.currentValue.invalid
          ? 1
          : this.form.controls.calendarReminderMinutes.invalid
            ? 3
            : 0;
      const s = this.stepper();
      if (s) {
        s.selectedIndex = stepIndex;
      }
      this.activeStepIndex.set(stepIndex);
      return;
    }

    const v = this.form.getRawValue();
    const payload: UpsertGoalRequest = {
      title: v.title.trim(),
      lifeAreaId: v.lifeAreaId || null,
      status: v.status,
      targetDate: toDateOnlyOrNull(v.targetDate),
      targetValue: v.targetValue,
      targetUnit: v.targetUnit.trim() || null,
      currentValue: v.currentValue,
      whyStatement: v.whyStatement.trim() || null,
      description: v.description.trim() || null,
      calendarConflictMode: v.calendarConflictMode,
      conflictCalendarIds: v.calendarConflictMode === 'Default' ? [] : [...v.conflictCalendarIds],
      calendarReminderMode: v.calendarReminderMode,
      calendarReminderMinutes:
        v.calendarReminderMode === 'Custom' &&
        v.calendarReminderMinutes !== null &&
        v.calendarReminderMinutes !== undefined
          ? Number(v.calendarReminderMinutes)
          : null,
      targetCalendarId: v.targetCalendarId || null,
    };

    this.isSaving.set(true);
    this.dialogRef.disableClose = true;

    const req$ = this.data.goal
      ? this.goalsService.updateGoal(this.data.goal.id, payload)
      : this.goalsService.createGoal(payload);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.dialogRef.disableClose = false;
        this.goalsService.notifyGoalsChanged();
        this.dialogRef.close(saved);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.dialogRef.disableClose = false;
        this.saveError.set(
          apiErrorMessage(err, 'Could not save goal. Please review your entries and try again.'),
        );
      },
    });
  }

  protected close(): void {
    if (this.isSaving()) {
      return;
    }
    this.dialogRef.close();
  }
}
