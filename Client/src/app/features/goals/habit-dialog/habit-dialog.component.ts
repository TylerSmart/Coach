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
import {
  FormArray,
  FormBuilder,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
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
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import { MatTimepickerModule } from '@angular/material/timepicker';
import { catchError, of, startWith } from 'rxjs';
import { apiErrorMessage } from '../../../core/api/api-error';
import { provideCoachDateAdapter } from '../../../core/api/coach-date-adapter';
import {
  fromDateOnly,
  fromLocalTime,
  toDateOnly,
  toDateOnlyOrNull,
  toLocalTime,
} from '../../../core/api/iso-date';
import {
  AvailableCalendarSourceDto,
  CALENDAR_REMINDER_PRESETS,
  CalendarConnectionDto,
  CalendarReminderMode,
  GoalCalendarScopeMode,
  GoalDto,
  GoogleCalendarListItemDto,
  HabitCadenceType,
  HabitDto,
  HabitKind,
  HabitPreferredWindowDto,
  HabitSharingMode,
  LifeAreaDto,
  RecurrenceMonthlyDayType,
  RecurrenceMonthlyOrdinal,
  RecurrenceMonthlyPattern,
  RoutineStackDto,
  SharedMemberDto,
  UpsertHabitRequest,
} from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import {
  formatHabitCadence,
  getNextHabitOccurrenceDate,
} from '../../../core/utils/habit-recurrence';
import { HabitRecurrenceValue } from '../../../core/utils/recurrence-presets';
import { RecurrencePickerComponent } from '../../../shared/components/recurrence-picker/recurrence-picker.component';

export interface HabitFieldHelpItem {
  readonly title: string;
  readonly body: string;
  readonly example?: string;
}

export const HABIT_FIELD_HELP = {
  title: {
    title: 'Habit title',
    body: 'Use a clear, concrete action name so it reads easily on Today check-in cards and calendar blocks.',
    example: 'Morning 20-min walk · Read 15 pages · No soda after lunch',
  },
  kind: {
    title: 'Habit type',
    body: 'Build tracks a yes/no positive action. Quantitative / Timed tracks a numeric goal (pages, minutes, oz). Quit / Avoid / Cap helps you abstain or stay under a daily limit.',
    example: 'Build: Stretch · Quantitative: 8 glasses of water · Quit/Avoid: Max 2 coffees',
  },
  targets: {
    title: 'Daily target or cap',
    body: 'For Quantitative habits, set the number and unit that count as a full rep. For Quit / Avoid habits, leave the cap blank for strict zero or enter a max allowed amount. Auto-clean mode automatically marks past days clean unless you log a slip.',
    example: '8 glasses · 30 min · Cap 2 cups (auto-clean on)',
  },
  organization: {
    title: 'Goal, Life Area & Routine Stack',
    body: 'All three are optional. Life Areas help filter Analytics, linking to a Goal ties daily reps to bigger milestones, and Routine Stacks group habits you do back-to-back.',
    example: 'Life Area: Health · Routine Stack: Morning Startup',
  },
  cadence: {
    title: 'Repeat & cadence',
    body: 'Choose Google Calendar-style schedules anchored to your start date: Does not repeat (anytime daily checkbox on Today with no missed-day penalty), Daily, Weekly on a day, Monthly on the Nth/last weekday or day of month, Every weekday (Mon - Fri), X times per week (flexible), or Custom (repeat every # days/weeks/months/years).',
    example:
      'Take vitamins: Does not repeat · Laundry: Custom every 2 weeks · Pay rent: Monthly on the 1st · Review budget: Monthly on the second Friday',
  },
  startDate: {
    title: 'Start date',
    body: 'Consistency percentages and Never Miss Twice tracking begin on this date. Pick an earlier date if you are migrating an existing habit, or a future date to plan ahead.',
  },
  minimumViable: {
    title: 'Minimum Viable fallback',
    body: 'A tiny backup version for low-energy, travel, or busy days. Logging Min Viable protects your Habit Strength and keeps you from dropping into an all-or-nothing break.',
    example: 'Full: 30-min run · Min Viable: 5-min walk outside',
  },
  cues: {
    title: 'Routine cue & Habit Stacking',
    body: 'Attach the habit to an existing trigger or anchor habit ("After X, I will do Y") so starting takes less willpower.',
    example: 'Right after brewing morning coffee, before opening email',
  },
  ifThen: {
    title: 'If-Then obstacle plan',
    body: 'Decide ahead of time how you will respond when the usual obstacle hits. Coach surfaces this plan during friction and SOS Rescue.',
    example: 'If work runs past 6pm, do a 10-min bodyweight circuit at home.',
  },
  why: {
    title: 'Personal "Why"',
    body: 'A short reminder of why this habit matters to you. It appears right inside SOS Rescue Mode when urges or resistance spike.',
    example: 'Keep my afternoons steady without a caffeine crash.',
  },
  duration: {
    title: 'Estimated duration & buffer',
    body: 'Used as the default Focus Timer length and the block size (plus breathing room before/after) in the Schedule planner.',
    example: '25 min habit + 5 min buffer',
  },
  window: {
    title: 'Preferred time windows',
    body: 'Add one or more preferred windows in priority order. When auto-scheduling, Coach checks Window 1 first, then tries your backup windows before falling back to your Energy Peak window.',
    example:
      'Window 1: 6:30 AM – 8:00 AM (after waking up) · Window 2: 9:00 PM – 10:30 PM (before bed)',
  },
  autoSchedule: {
    title: 'Propose & Confirm calendar planner',
    body: 'When enabled, clicking Propose Schedule on the Schedule tab suggests open slots for this habit around busy events. Nothing is written to your dedicated "Coach" Google Calendar until you confirm.',
  },
  rampUp: {
    title: 'Progressive ramp-up proposals',
    body: 'When enabled on a numeric habit, Coach checks your sustained consistency in Analytics and proposes small step increases. Changes are never applied silently—you always confirm first.',
    example: '+2 pages every 2 weeks up to 30 pages',
  },
  notifications: {
    title: 'Push reminders & archiving',
    body: 'Mute push nudges just for this habit without turning off notifications globally. When editing, Archiving hides it from Today while keeping past Analytics history.',
  },
  targetCalendar: {
    title: 'Google Calendar destination',
    body: 'Choose which secondary Google Calendar receives confirmed schedule blocks for this habit. Leave on Inherit when linked to a goal, or pick/create a custom or shared Google Calendar for standalone or shared habits. Your choice stays private to your Google account.',
    example: 'Shared With Partner · Coach — Evening Walk',
  },
  calendars: {
    title: 'Calendar conflict scoping',
    body: 'Leave on Inherit to follow the linked goal (or your default calendars for standalone habits), or override this habit to add extra calendars (like a partner calendar) or check a custom calendar subset.',
    example: 'Default calendars + Spouse calendar for a shared evening habit',
  },
  calendarReminder: {
    title: 'Google Calendar reminder',
    body: 'Set a popup notification lead time for this habit when synced to your dedicated "Coach" Google Calendar. Leave on Inherit to follow the linked goal (or your Google Calendar default if standalone), or override with a custom lead time (0 = at start) or no reminder.',
    example: '15 minutes before start · 0 minutes (at start) · No reminder',
  },
} as const satisfies Record<string, HabitFieldHelpItem>;

export type HabitHelpKey = keyof typeof HABIT_FIELD_HELP;

const ALL_HELP_KEYS = Object.keys(HABIT_FIELD_HELP) as HabitHelpKey[];

export interface HabitDialogData {
  habit?: HabitDto;
  goals?: GoalDto[];
  lifeAreas?: LifeAreaDto[];
  routines?: RoutineStackDto[];
  otherHabits?: HabitDto[];
  defaultGoalId?: string | null;
  defaultLifeAreaId?: string | null;
  calendarSources?: AvailableCalendarSourceDto[];
  calendarStatus?: CalendarConnectionDto | null;
}

@Component({
  selector: 'app-habit-dialog',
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
    MatSlideToggleModule,
    MatIconModule,
    MatStepperModule,
    MatTimepickerModule,
    RecurrencePickerComponent,
  ],
  providers: [provideCoachDateAdapter()],
  templateUrl: './habit-dialog.component.html',
  styleUrl: './habit-dialog.component.scss',
})
export class HabitDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly habitsService = inject(HabitsService);
  private readonly calendarService = inject(CalendarService, { optional: true });
  private readonly dialogRef = inject(MatDialogRef<HabitDialogComponent, HabitDto | undefined>);
  protected readonly data = inject<HabitDialogData>(MAT_DIALOG_DATA);

  protected readonly stepper = viewChild<MatStepper>('habitStepper');
  protected readonly dialogContent = viewChild<ElementRef<HTMLElement>>('dialogContent');

  protected readonly isEdit = Boolean(this.data.habit);
  protected readonly isOwner =
    !this.data.habit || (this.data.habit.accessRole ?? 'Owner') === 'Owner';
  protected readonly activeStepIndex = signal<number>(0);
  protected readonly totalSteps = 4;

  protected readonly helpContent = HABIT_FIELD_HELP;
  protected readonly reminderPresets = CALENDAR_REMINDER_PRESETS;
  protected readonly showAllHelp = signal<boolean>(false);
  protected readonly expandedHelpKeys = signal<ReadonlySet<HabitHelpKey>>(new Set());
  protected readonly maxPreferredWindows = 6;
  protected readonly windowError = signal<string | null>(null);
  protected readonly isSaving = signal<boolean>(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly calendarSources = signal<AvailableCalendarSourceDto[]>(
    this.data.calendarSources ?? [],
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

  protected readonly form = this.fb.nonNullable.group({
    title: [this.data.habit?.title ?? '', [Validators.required, Validators.maxLength(200)]],
    kind: [this.data.habit?.kind ?? ('Build' as HabitKind)],
    goalId: [this.data.habit?.goalId ?? this.data.defaultGoalId ?? (null as string | null)],
    lifeAreaId: [
      this.data.habit?.lifeAreaId ?? this.data.defaultLifeAreaId ?? (null as string | null),
    ],
    routineStackId: [this.data.habit?.routineStackId ?? (null as string | null)],
    cadenceType: [this.data.habit?.cadenceType ?? ('Daily' as HabitCadenceType)],
    weekdaysMask: [this.data.habit?.weekdaysMask ?? (127 as number | null)],
    timesPerWeekTarget: [
      this.data.habit?.timesPerWeekTarget ?? (null as number | null),
      [Validators.min(1), Validators.max(7)],
    ],
    everyNDaysInterval: [
      this.data.habit?.everyNDaysInterval ?? (null as number | null),
      [Validators.min(2), Validators.max(365)],
    ],
    recurrenceInterval: [
      this.data.habit?.recurrenceInterval ?? (null as number | null),
      [Validators.min(1), Validators.max(52)],
    ],
    recurrenceDayOfMonth: [
      this.data.habit?.recurrenceDayOfMonth ?? (null as number | null),
      [Validators.min(1), Validators.max(31)],
    ],
    recurrenceMonthOfYear: [
      this.data.habit?.recurrenceMonthOfYear ?? (null as number | null),
      [Validators.min(1), Validators.max(12)],
    ],
    recurrenceMonthlyPattern: [
      this.data.habit?.recurrenceMonthlyPattern ?? (null as RecurrenceMonthlyPattern | null),
    ],
    recurrenceMonthlyOrdinal: [
      this.data.habit?.recurrenceMonthlyOrdinal ?? (null as RecurrenceMonthlyOrdinal | null),
    ],
    recurrenceMonthlyDayType: [
      this.data.habit?.recurrenceMonthlyDayType ?? (null as RecurrenceMonthlyDayType | null),
    ],
    startDate: [fromDateOnly(this.data.habit?.startDate) ?? (new Date() as Date | null)],
    targetValue: [this.data.habit?.targetValue ?? (null as number | null), [Validators.min(0)]],
    targetUnit: [this.data.habit?.targetUnit ?? ''],
    minimumViableTitle: [this.data.habit?.minimumViableTitle ?? ''],
    minimumViableTarget: [
      this.data.habit?.minimumViableTarget ?? (null as number | null),
      [Validators.min(0)],
    ],
    maxAllowedValue: [
      this.data.habit?.maxAllowedValue ?? (null as number | null),
      [Validators.min(0)],
    ],
    autoCleanMode: [this.data.habit?.autoCleanMode ?? false],
    cueText: [this.data.habit?.cueText ?? ''],
    stackedAfterHabitId: [this.data.habit?.stackedAfterHabitId ?? (null as string | null)],
    ifThenPlan: [this.data.habit?.ifThenPlan ?? ''],
    whyStatement: [this.data.habit?.whyStatement ?? ''],
    preferredWindows: this.fb.array<
      FormGroup<{ startLocal: FormControl<Date | null>; endLocal: FormControl<Date | null> }>
    >(this.buildInitialWindowControls()),
    estimatedMinutes: [
      this.data.habit?.estimatedMinutes ?? 20,
      [Validators.min(5), Validators.max(480)],
    ],
    bufferMinutes: [this.data.habit?.bufferMinutes ?? 5, [Validators.min(0), Validators.max(60)]],
    autoScheduleEnabled: [this.data.habit?.autoScheduleEnabled ?? false],
    rampEnabled: [this.data.habit?.rampEnabled ?? false],
    rampStepDelta: [
      this.data.habit?.rampStepDelta ?? (null as number | null),
      [Validators.min(0.01)],
    ],
    rampIntervalWeeks: [
      this.data.habit?.rampIntervalWeeks ?? 2,
      [Validators.min(1), Validators.max(26)],
    ],
    rampMaxTarget: [
      this.data.habit?.rampMaxTarget ?? (null as number | null),
      [Validators.min(0.01)],
    ],
    isMutedForPush: [this.data.habit?.isMutedForPush ?? false],
    isArchived: [this.data.habit?.isArchived ?? false],
    calendarConflictMode: [
      this.data.habit?.calendarConflictMode ?? (null as GoalCalendarScopeMode | null),
    ],
    conflictCalendarIds: [
      this.data.habit?.conflictCalendarIds
        ? [...this.data.habit.conflictCalendarIds]
        : ([] as string[]),
    ],
    calendarReminderMode: [
      this.data.habit?.calendarReminderMode ?? ('Inherit' as 'Inherit' | CalendarReminderMode),
    ],
    calendarReminderMinutes: [this.data.habit?.calendarReminderMinutes ?? (null as number | null)],
    targetCalendarId: [this.data.habit?.targetCalendarId ?? (null as string | null)],
    sharingMode: [this.data.habit?.sharingMode ?? ('Independent' as HabitSharingMode)],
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
  protected readonly defaultCoachCalendarId = computed(
    () => this.calendarStatus()?.coachCalendarId || null,
  );
  protected readonly sharedMemberSuggestions = computed<SharedMemberDto[]>(() => {
    const members = this.data.habit?.sharedMembers ?? [];
    return members.filter((m) => m.status === 'Accepted' && Boolean(m.email));
  });
  protected readonly targetCalendarIdValue = toSignal(
    this.form.controls.targetCalendarId.valueChanges,
    { initialValue: this.form.controls.targetCalendarId.value },
  );
  protected readonly selectableTargetCalendars = computed<GoogleCalendarListItemDto[]>(() => {
    const list = [...this.writableCalendars()];
    const selectedId = this.targetCalendarIdValue();
    const coachId = this.defaultCoachCalendarId();
    if (
      selectedId &&
      selectedId !== coachId &&
      !list.some((c) => c.id === selectedId) &&
      this.data.habit?.targetCalendarId === selectedId
    ) {
      list.unshift({
        id: selectedId,
        summary: this.data.habit.targetCalendarName || selectedId,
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
  protected readonly startDateAnchor = toSignal(
    this.form.controls.startDate.valueChanges.pipe(startWith(this.form.controls.startDate.value)),
    { initialValue: this.form.controls.startDate.value },
  );
  private readonly formValueSignal = toSignal(
    this.form.valueChanges.pipe(startWith(this.form.getRawValue())),
    { initialValue: this.form.getRawValue() },
  );

  protected readonly recurrenceValue = computed<HabitRecurrenceValue>(() => {
    this.formValueSignal();
    const v = this.form.getRawValue();
    return {
      cadenceType: v.cadenceType,
      weekdaysMask: v.weekdaysMask,
      timesPerWeekTarget: v.timesPerWeekTarget,
      everyNDaysInterval: v.everyNDaysInterval,
      recurrenceInterval: v.recurrenceInterval,
      recurrenceDayOfMonth: v.recurrenceDayOfMonth,
      recurrenceMonthOfYear: v.recurrenceMonthOfYear,
      recurrenceMonthlyPattern: v.recurrenceMonthlyPattern,
      recurrenceMonthlyOrdinal: v.recurrenceMonthlyOrdinal,
      recurrenceMonthlyDayType: v.recurrenceMonthlyDayType,
    };
  });

  protected readonly cadencePreviewText = computed(() => {
    this.formValueSignal();
    const v = this.form.getRawValue();
    if (v.cadenceType === 'Unscheduled') {
      return 'Anytime / optional daily checkbox — check off on Today whenever you do it, with no missed-day penalty.';
    }

    const spec = {
      cadenceType: v.cadenceType,
      weekdaysMask: v.weekdaysMask,
      timesPerWeekTarget: v.timesPerWeekTarget,
      everyNDaysInterval: v.everyNDaysInterval,
      startDate: v.startDate,
      recurrenceInterval: v.recurrenceInterval,
      recurrenceDayOfMonth: v.recurrenceDayOfMonth,
      recurrenceMonthOfYear: v.recurrenceMonthOfYear,
      recurrenceMonthlyPattern: v.recurrenceMonthlyPattern,
      recurrenceMonthlyOrdinal: v.recurrenceMonthlyOrdinal,
      recurrenceMonthlyDayType: v.recurrenceMonthlyDayType,
    };

    const label = formatHabitCadence(spec);
    const nextDate = getNextHabitOccurrenceDate(spec, new Date());
    if (!nextDate) {
      return label;
    }
    return `${label} · Next: ${toDateOnly(nextDate)}`;
  });

  constructor() {
    this.syncReminderMinutesValidators(this.form.controls.calendarReminderMode.value, false);
    this.form.controls.calendarReminderMode.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((mode) => this.syncReminderMinutesValidators(mode, true));

    this.form.controls.cadenceType.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((cadence) => {
        if (cadence === 'Unscheduled') {
          this.form.controls.autoScheduleEnabled.setValue(false);
        }
      });
  }

  protected onRecurrenceChange(next: HabitRecurrenceValue): void {
    this.form.patchValue({
      cadenceType: next.cadenceType,
      weekdaysMask: next.weekdaysMask,
      timesPerWeekTarget: next.timesPerWeekTarget,
      everyNDaysInterval: next.everyNDaysInterval,
      recurrenceInterval: next.recurrenceInterval,
      recurrenceDayOfMonth: next.recurrenceDayOfMonth,
      recurrenceMonthOfYear: next.recurrenceMonthOfYear,
      recurrenceMonthlyPattern: next.recurrenceMonthlyPattern,
      recurrenceMonthlyOrdinal: next.recurrenceMonthlyOrdinal,
      recurrenceMonthlyDayType: next.recurrenceMonthlyDayType,
    });
  }

  protected selectReminderPreset(minutes: number): void {
    this.form.controls.calendarReminderMinutes.setValue(minutes);
    this.form.controls.calendarReminderMinutes.markAsDirty();
    this.form.controls.calendarReminderMinutes.markAsTouched();
  }

  protected formatGoalReminderSummary(goal: GoalDto): string {
    if (goal.calendarReminderMode === 'Custom') {
      const mins = goal.calendarReminderMinutes;
      if (mins === 0) {
        return 'at start';
      }
      if (mins !== null && mins !== undefined) {
        return `${mins} min before`;
      }
    }
    if (goal.calendarReminderMode === 'None') {
      return 'no reminder';
    }
    return 'calendar default';
  }

  private syncReminderMinutesValidators(
    mode: 'Inherit' | CalendarReminderMode,
    setDefault: boolean,
  ): void {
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
  private readonly conflictCalendarIdsValue = toSignal(
    this.form.controls.conflictCalendarIds.valueChanges,
    { initialValue: this.form.controls.conflictCalendarIds.value },
  );
  protected readonly selectedGoalIdValue = toSignal(this.form.controls.goalId.valueChanges, {
    initialValue: this.form.controls.goalId.value,
  });

  protected readonly linkedGoal = computed(() => {
    const goalId = this.selectedGoalIdValue();
    return goalId ? (this.data.goals?.find((g) => g.id === goalId) ?? null) : null;
  });

  protected readonly additionalSelectableSources = computed<AvailableCalendarSourceDto[]>(() => {
    const selectedKeys = new Set(this.conflictCalendarIdsValue());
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
    for (const key of this.conflictCalendarIdsValue()) {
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

  protected readonly availableAnchorHabits = computed(() =>
    (this.data.otherHabits ?? []).filter((h) => h.id !== this.data.habit?.id),
  );

  ngOnInit(): void {
    if (this.data.calendarSources === undefined && this.calendarService?.getConflictSources) {
      this.calendarService
        .getConflictSources()
        .pipe(
          catchError(() => of([] as AvailableCalendarSourceDto[])),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe((sources) => this.calendarSources.set(sources));
    }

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
            const currMode = this.form.controls.calendarConflictMode.value;
            if (!currMode || currMode === 'Default') {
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

  protected isCalendarSelected(key: string): boolean {
    return this.conflictCalendarIdsValue().includes(key);
  }

  protected toggleCalendarSelection(key: string, checked: boolean): void {
    const current = this.form.controls.conflictCalendarIds.value;
    const next = checked
      ? Array.from(new Set([...current, key]))
      : current.filter((id) => id !== key);
    this.form.controls.conflictCalendarIds.setValue(next);
  }

  protected isHelpVisible(key: HabitHelpKey): boolean {
    return this.showAllHelp() || this.expandedHelpKeys().has(key);
  }

  protected toggleHelp(key: HabitHelpKey): void {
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

  protected get preferredWindowsArray(): FormArray<
    FormGroup<{ startLocal: FormControl<Date | null>; endLocal: FormControl<Date | null> }>
  > {
    return this.form.controls.preferredWindows;
  }

  protected addPreferredWindow(): void {
    if (this.preferredWindowsArray.length >= this.maxPreferredWindows) {
      return;
    }
    this.windowError.set(null);
    this.preferredWindowsArray.push(this.createWindowGroup(null, null));
  }

  protected removePreferredWindow(index: number): void {
    this.windowError.set(null);
    if (this.preferredWindowsArray.length > 1) {
      this.preferredWindowsArray.removeAt(index);
    } else {
      this.preferredWindowsArray.at(0).patchValue({ startLocal: null, endLocal: null });
    }
  }

  protected hasWindowValue(index: number): boolean {
    const val = this.preferredWindowsArray.at(index)?.getRawValue();
    return Boolean(val?.startLocal || val?.endLocal);
  }

  protected submit(): void {
    this.windowError.set(null);
    this.saveError.set(null);
    if (this.isSaving()) {
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      const stepIndex = this.firstInvalidStepIndex();
      const s = this.stepper();
      if (s) {
        s.selectedIndex = stepIndex;
      }
      this.activeStepIndex.set(stepIndex);
      return;
    }

    const v = this.form.getRawValue();
    const preferredWindows: HabitPreferredWindowDto[] = [];
    for (const row of v.preferredWindows) {
      const startLocal = toLocalTime(row.startLocal);
      const endLocal = toLocalTime(row.endLocal);
      if (!startLocal && !endLocal) {
        continue;
      }
      if (!startLocal) {
        this.windowError.set('Enter a start time for each preferred window.');
        const s = this.stepper();
        if (s) {
          s.selectedIndex = 3;
        }
        this.activeStepIndex.set(3);
        return;
      }
      if (endLocal && endLocal <= startLocal) {
        this.windowError.set('End time must be after start time.');
        const s = this.stepper();
        if (s) {
          s.selectedIndex = 3;
        }
        this.activeStepIndex.set(3);
        return;
      }
      preferredWindows.push({ startLocal, endLocal });
    }

    const payload: UpsertHabitRequest = {
      title: v.title.trim(),
      kind: v.kind,
      goalId: v.goalId || null,
      lifeAreaId: v.lifeAreaId || null,
      routineStackId: v.routineStackId || null,
      cadenceType: v.cadenceType,
      weekdaysMask:
        v.cadenceType === 'SpecificWeekdays'
          ? (v.weekdaysMask ?? 127)
          : v.cadenceType === 'EveryNWeeks'
            ? (v.weekdaysMask ?? 0) > 0
              ? v.weekdaysMask
              : null
            : 127,
      timesPerWeekTarget: v.cadenceType === 'TimesPerWeek' ? (v.timesPerWeekTarget ?? 3) : null,
      everyNDaysInterval: v.cadenceType === 'EveryNDays' ? (v.everyNDaysInterval ?? 2) : null,
      recurrenceInterval:
        v.cadenceType === 'EveryNWeeks' || v.cadenceType === 'Monthly' || v.cadenceType === 'Yearly'
          ? (v.recurrenceInterval ?? (v.cadenceType === 'EveryNWeeks' ? 2 : 1))
          : null,
      recurrenceDayOfMonth:
        (v.cadenceType === 'Monthly' || v.cadenceType === 'Yearly') &&
        (v.recurrenceMonthlyPattern ?? 'DayOfMonth') === 'DayOfMonth'
          ? v.recurrenceDayOfMonth
          : null,
      recurrenceMonthOfYear: v.cadenceType === 'Yearly' ? v.recurrenceMonthOfYear : null,
      recurrenceMonthlyPattern:
        v.cadenceType === 'Monthly' || v.cadenceType === 'Yearly'
          ? (v.recurrenceMonthlyPattern ?? 'DayOfMonth')
          : null,
      recurrenceMonthlyOrdinal:
        (v.cadenceType === 'Monthly' || v.cadenceType === 'Yearly') &&
        v.recurrenceMonthlyPattern === 'OrdinalWeekday'
          ? v.recurrenceMonthlyOrdinal
          : null,
      recurrenceMonthlyDayType:
        (v.cadenceType === 'Monthly' || v.cadenceType === 'Yearly') &&
        v.recurrenceMonthlyPattern === 'OrdinalWeekday'
          ? v.recurrenceMonthlyDayType
          : null,
      startDate: toDateOnlyOrNull(v.startDate),
      targetValue: v.targetValue,
      targetUnit: v.targetUnit.trim() || null,
      minimumViableTitle: v.minimumViableTitle.trim() || null,
      minimumViableTarget: v.minimumViableTarget,
      maxAllowedValue: v.kind === 'QuitAvoid' ? v.maxAllowedValue : null,
      autoCleanMode: v.kind === 'QuitAvoid' ? v.autoCleanMode : false,
      cueText: v.cueText.trim() || null,
      stackedAfterHabitId: v.stackedAfterHabitId || null,
      ifThenPlan: v.ifThenPlan.trim() || null,
      whyStatement: v.whyStatement.trim() || null,
      preferredWindowStartLocal: preferredWindows[0]?.startLocal ?? null,
      preferredWindowEndLocal: preferredWindows[0]?.endLocal ?? null,
      preferredWindows,
      estimatedMinutes: v.estimatedMinutes ?? null,
      bufferMinutes: v.bufferMinutes ?? 0,
      autoScheduleEnabled: v.cadenceType !== 'Unscheduled' && v.autoScheduleEnabled,
      rampEnabled: v.rampEnabled,
      rampStepDelta: v.rampEnabled ? v.rampStepDelta : null,
      rampIntervalWeeks: v.rampEnabled ? (v.rampIntervalWeeks ?? 2) : null,
      rampMaxTarget: v.rampEnabled ? v.rampMaxTarget : null,
      isMutedForPush: v.isMutedForPush,
      isArchived: v.isArchived,
      calendarConflictMode: v.calendarConflictMode,
      conflictCalendarIds:
        v.calendarConflictMode === 'DefaultPlusAdditional' ||
        v.calendarConflictMode === 'CustomOnly'
          ? [...v.conflictCalendarIds]
          : [],
      calendarReminderMode: v.calendarReminderMode === 'Inherit' ? null : v.calendarReminderMode,
      calendarReminderMinutes:
        v.calendarReminderMode === 'Custom' &&
        v.calendarReminderMinutes !== null &&
        v.calendarReminderMinutes !== undefined
          ? Number(v.calendarReminderMinutes)
          : null,
      targetCalendarId: v.targetCalendarId || null,
      sharingMode: this.isOwner ? v.sharingMode : undefined,
    };

    this.isSaving.set(true);
    this.dialogRef.disableClose = true;

    const req$ = this.data.habit
      ? this.habitsService.updateHabit(this.data.habit.id, payload)
      : this.habitsService.createHabit(payload);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.isSaving.set(false);
        this.dialogRef.disableClose = false;
        this.habitsService.notifyHabitsChanged();
        this.dialogRef.close(saved);
      },
      error: (err) => {
        this.isSaving.set(false);
        this.dialogRef.disableClose = false;
        this.saveError.set(
          apiErrorMessage(err, 'Could not save habit. Please review your entries and try again.'),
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

  private firstInvalidStepIndex(): number {
    const controls = this.form.controls;
    if (
      controls.title.invalid ||
      controls.targetValue.invalid ||
      controls.maxAllowedValue.invalid
    ) {
      return 0;
    }
    if (
      controls.timesPerWeekTarget.invalid ||
      controls.everyNDaysInterval.invalid ||
      controls.recurrenceInterval.invalid ||
      controls.recurrenceDayOfMonth.invalid ||
      controls.recurrenceMonthOfYear.invalid
    ) {
      return 1;
    }
    if (controls.minimumViableTarget.invalid) {
      return 2;
    }
    if (
      controls.estimatedMinutes.invalid ||
      controls.bufferMinutes.invalid ||
      controls.rampStepDelta.invalid ||
      controls.rampIntervalWeeks.invalid ||
      controls.rampMaxTarget.invalid ||
      controls.calendarReminderMinutes.invalid
    ) {
      return 3;
    }
    return 0;
  }

  private buildInitialWindowControls(): FormGroup<{
    startLocal: FormControl<Date | null>;
    endLocal: FormControl<Date | null>;
  }>[] {
    const existing = this.data.habit?.preferredWindows;
    if (existing && existing.length > 0) {
      return existing.map((w) =>
        this.createWindowGroup(fromLocalTime(w.startLocal), fromLocalTime(w.endLocal)),
      );
    }

    if (this.data.habit?.preferredWindowStartLocal) {
      return [
        this.createWindowGroup(
          fromLocalTime(this.data.habit.preferredWindowStartLocal),
          fromLocalTime(this.data.habit.preferredWindowEndLocal),
        ),
      ];
    }

    return [this.createWindowGroup(null, null)];
  }

  private createWindowGroup(
    start: Date | null,
    end: Date | null,
  ): FormGroup<{ startLocal: FormControl<Date | null>; endLocal: FormControl<Date | null> }> {
    return this.fb.group({
      startLocal: this.fb.control<Date | null>(start),
      endLocal: this.fb.control<Date | null>(end),
    });
  }
}
