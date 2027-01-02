export type CoachPersonaPreset =
  'SupportivePragmatic' | 'DirectToughLove' | 'AnalyticalDataDriven' | 'WarmAccountability';

export type EnergyPeakWindow = 'Morning' | 'Midday' | 'Afternoon' | 'Evening';

export type GoalStatus = 'Active' | 'Paused' | 'Completed' | 'Archived';

export type GoalCalendarScopeMode = 'Default' | 'DefaultPlusAdditional' | 'CustomOnly';

export type CalendarReminderMode = 'Default' | 'Custom' | 'None';

export const CALENDAR_REMINDER_PRESETS: readonly { minutes: number; label: string }[] = [
  { minutes: 0, label: 'At start' },
  { minutes: 5, label: '5m' },
  { minutes: 10, label: '10m' },
  { minutes: 15, label: '15m' },
  { minutes: 30, label: '30m' },
  { minutes: 60, label: '1h' },
];

export type HabitKind = 'Build' | 'QuitAvoid' | 'Quantitative';

export type HabitCadenceType =
  | 'Daily'
  | 'SpecificWeekdays'
  | 'TimesPerWeek'
  | 'EveryNDays'
  | 'Unscheduled'
  | 'EveryNWeeks'
  | 'Monthly'
  | 'Yearly';

export type RecurrenceMonthlyPattern = 'DayOfMonth' | 'OrdinalWeekday' | 'LastDayOfMonth';

export type RecurrenceMonthlyOrdinal = 'First' | 'Second' | 'Third' | 'Fourth' | 'Last';

export type RecurrenceMonthlyDayType =
  | 'Sunday'
  | 'Monday'
  | 'Tuesday'
  | 'Wednesday'
  | 'Thursday'
  | 'Friday'
  | 'Saturday'
  | 'Weekday'
  | 'WeekendDay';

export type HabitLogStatus =
  'Full' | 'MinimumViable' | 'PlannedSkip' | 'Slipped' | 'Missed' | 'InProgress';

export type ShareRole = 'Viewer' | 'Collaborator';

export type ShareStatus = 'Pending' | 'Accepted' | 'Declined';

export type ShareAccessRole = 'Owner' | 'Collaborator' | 'Viewer';

export type HabitSharingMode = 'Independent' | 'SharedCompletion';

export type SharedItemType = 'Goal' | 'Habit';

export interface SharedMemberDto {
  shareId: string;
  userId: string;
  username: string;
  email: string;
  role: ShareRole;
  status: ShareStatus;
  invitedAt: string;
  respondedAtUtc: string | null;
}

export interface HabitParticipantStatusDto {
  userId: string;
  username: string;
  accessRole: ShareAccessRole;
  todayStatus: HabitLogStatus | null;
  todayLoggedValue: number | null;
  currentStreak: number;
  rolling30DayConsistency: number;
  isOnVacationToday: boolean;
}

export interface ShareInvitationDto {
  shareId: string;
  itemType: SharedItemType;
  itemId: string;
  itemTitle: string;
  ownerUserId: string;
  ownerUsername: string;
  role: ShareRole;
  habitSharingMode: HabitSharingMode | null;
  invitedAt: string;
}

export interface CollaboratorSuggestionDto {
  userId: string;
  username: string;
  email: string;
}

export interface SharedItemMembersDto {
  itemType: SharedItemType;
  itemId: string;
  itemTitle: string;
  ownerUserId: string;
  ownerUsername: string;
  ownerEmail: string;
  currentUserRole: ShareAccessRole;
  habitSharingMode: HabitSharingMode | null;
  members: SharedMemberDto[];
}

export interface InviteShareMemberRequest {
  identifier: string;
  role: ShareRole;
  includeLinkedHabits?: boolean;
}

export interface UpdateShareMemberRoleRequest {
  role: ShareRole;
}

export interface RespondToShareInvitationRequest {
  itemType: SharedItemType;
  accept: boolean;
}

export interface UpdateHabitSharingModeRequest {
  sharingMode: HabitSharingMode;
}

export const BUILT_IN_SLIP_REASON_TAGS: readonly { value: string; label: string }[] = [
  { value: 'TooTired', label: 'Too tired' },
  { value: 'CalendarConflict', label: 'Calendar conflict' },
  { value: 'Forgot', label: 'Forgot' },
  { value: 'LowMotivation', label: 'Low motivation' },
  { value: 'Travel', label: 'Travel' },
  { value: 'Sick', label: 'Sick / recovering' },
  { value: 'Overcommitted', label: 'Overcommitted' },
];

export const COACH_WEEKDAY_OPTIONS: readonly { bit: number; short: string; label: string }[] = [
  { bit: 1 << 0, short: 'Mon', label: 'Monday' },
  { bit: 1 << 1, short: 'Tue', label: 'Tuesday' },
  { bit: 1 << 2, short: 'Wed', label: 'Wednesday' },
  { bit: 1 << 3, short: 'Thu', label: 'Thursday' },
  { bit: 1 << 4, short: 'Fri', label: 'Friday' },
  { bit: 1 << 5, short: 'Sat', label: 'Saturday' },
  { bit: 1 << 6, short: 'Sun', label: 'Sunday' },
];

export interface UserCoachPreferencesDto {
  timeZoneId: string;
  activeDayStartLocal: string;
  activeDayEndLocal: string;
  quietHoursStartLocal: string | null;
  quietHoursEndLocal: string | null;
  energyPeakWindow: EnergyPeakWindow;
  aiEnabled: boolean;
  personaPreset: CoachPersonaPreset;
  personalContextNote: string | null;
  enableAtRiskNudgePush: boolean;
  enableCalendarConflictPush: boolean;
  enableWeeklyBriefPush: boolean;
  defaultBufferMinutes: number;
  modifiedAt: string;
  autoProposeScheduleEnabled: boolean;
  autoProposeHorizonDays: number;
  autoProposeTimeLocal: string;
  enableAutoProposePush: boolean;
  lastAutoProposedLocalDate: string | null;
  lastAutoProposedAtUtc: string | null;
  enableOverdueBlockReminders?: boolean;
  overdueBlockGraceMinutes?: number;
  autoWeeklyBriefEnabled?: boolean;
  lastAutoWeeklyBriefLocalDate?: string | null;
  hasCompletedOnboarding?: boolean;
  enableMorningMotivationPush?: boolean;
  morningMotivationTimeLocal?: string;
  lastMorningMotivationLocalDate?: string | null;
}

export interface UpdateCoachPreferencesRequest {
  timeZoneId: string;
  activeDayStartLocal: string;
  activeDayEndLocal: string;
  quietHoursStartLocal: string | null;
  quietHoursEndLocal: string | null;
  energyPeakWindow: EnergyPeakWindow;
  aiEnabled: boolean;
  personaPreset: CoachPersonaPreset;
  personalContextNote: string | null;
  enableAtRiskNudgePush: boolean;
  enableCalendarConflictPush: boolean;
  enableWeeklyBriefPush: boolean;
  defaultBufferMinutes: number;
  autoProposeScheduleEnabled: boolean;
  autoProposeHorizonDays: number;
  autoProposeTimeLocal: string;
  enableAutoProposePush: boolean;
  enableOverdueBlockReminders?: boolean;
  overdueBlockGraceMinutes?: number;
  autoWeeklyBriefEnabled?: boolean;
  hasCompletedOnboarding?: boolean;
  enableMorningMotivationPush?: boolean;
  morningMotivationTimeLocal?: string;
}

export interface LifeAreaDto {
  id: string;
  name: string;
  iconName: string;
  colorToken: string;
  sortOrder: number;
  isArchived: boolean;
  activeGoalCount: number;
  activeHabitCount: number;
  createdAt: string;
  modifiedAt: string;
}

export interface UpsertLifeAreaRequest {
  name: string;
  iconName: string;
  colorToken: string;
  sortOrder: number;
  isArchived: boolean;
}

export interface GoalMilestoneDto {
  id: string;
  goalId: string;
  title: string;
  notes: string | null;
  dueDate: string | null;
  estimatedMinutes: number | null;
  sortOrder: number;
  isCompleted: boolean;
  completedAtUtc: string | null;
  createdAt: string;
  modifiedAt: string;
}

export interface UpsertGoalMilestoneRequest {
  title: string;
  notes?: string | null;
  dueDate?: string | null;
  estimatedMinutes?: number | null;
  sortOrder?: number;
  isCompleted?: boolean;
}

export interface GoalLinkedHabitSummaryDto {
  id: string;
  title: string;
  kind: HabitKind;
  consistency30Day: number;
  habitStrength: number;
  currentStreak: number;
}

export interface GoalDto {
  id: string;
  lifeAreaId: string | null;
  lifeAreaName: string | null;
  lifeAreaIcon: string | null;
  lifeAreaColorToken: string | null;
  title: string;
  description: string | null;
  whyStatement: string | null;
  status: GoalStatus;
  targetDate: string | null;
  targetValue: number | null;
  targetUnit: string | null;
  currentValue: number | null;
  sortOrder: number;
  totalMilestoneCount: number;
  completedMilestoneCount: number;
  progressPercent: number;
  milestones: GoalMilestoneDto[];
  linkedHabits: GoalLinkedHabitSummaryDto[];
  createdAt: string;
  modifiedAt: string;
  calendarConflictMode?: GoalCalendarScopeMode;
  conflictCalendarIds?: string[];
  calendarReminderMode?: CalendarReminderMode;
  calendarReminderMinutes?: number | null;
  accessRole?: ShareAccessRole;
  ownerUsername?: string | null;
  isShared?: boolean;
  sharedMemberCount?: number;
  sharedMembers?: SharedMemberDto[];
  targetCalendarId?: string | null;
  targetCalendarName?: string | null;
}

export interface UpsertGoalRequest {
  title: string;
  lifeAreaId?: string | null;
  description?: string | null;
  whyStatement?: string | null;
  status?: GoalStatus;
  targetDate?: string | null;
  targetValue?: number | null;
  targetUnit?: string | null;
  currentValue?: number | null;
  sortOrder?: number;
  calendarConflictMode?: GoalCalendarScopeMode;
  conflictCalendarIds?: string[] | null;
  calendarReminderMode?: CalendarReminderMode;
  calendarReminderMinutes?: number | null;
  targetCalendarId?: string | null;
}

export interface RoutineStackHabitItemDto {
  habitId: string;
  title: string;
  kind: HabitKind;
  routineOrder: number;
  estimatedMinutes: number;
  minimumViableTitle: string | null;
  cueText: string | null;
}

export interface RoutineStackDto {
  id: string;
  name: string;
  description: string | null;
  preferredWindowStartLocal: string | null;
  preferredWindowEndLocal: string | null;
  scheduleAsSingleBlock: boolean;
  isArchived: boolean;
  sortOrder: number;
  totalEstimatedMinutes: number;
  habits: RoutineStackHabitItemDto[];
  createdAt: string;
  modifiedAt: string;
}

export interface UpsertRoutineStackRequest {
  name: string;
  description?: string | null;
  preferredWindowStartLocal?: string | null;
  preferredWindowEndLocal?: string | null;
  scheduleAsSingleBlock?: boolean;
  isArchived?: boolean;
  sortOrder?: number;
  orderedHabitIds?: string[] | null;
}

export interface HabitLogDto {
  id: string;
  habitId: string;
  localDate: string;
  status: HabitLogStatus;
  loggedValue: number | null;
  durationSeconds: number | null;
  slipReasonTags: string[];
  note: string | null;
  completedAtUtc: string | null;
  clientMutationId: string | null;
  modifiedAt: string;
  loggedByUserId?: string | null;
  loggedByUsername?: string | null;
}

export interface HabitAdherenceSnapshotDto {
  rolling30DayConsistency: number;
  rolling90DayConsistency: number;
  habitStrength: number;
  currentStreak: number;
  bestStreak: number;
  isNeverMissTwiceActive: boolean;
  lastRecordedStatus: HabitLogStatus | null;
  lastCompletedDate: string | null;
  weeklyCompletedCount: number;
  weeklyTargetCount: number;
  isScheduledToday: boolean;
  isOnVacationToday: boolean;
  totalFullCount: number;
  totalMinimumViableCount: number;
  totalPlannedSkipCount: number;
  totalSlipCount: number;
  todayLog: HabitLogDto | null;
}

export interface HabitPreferredWindowDto {
  startLocal: string;
  endLocal: string | null;
}

export interface HabitDto {
  id: string;
  goalId: string | null;
  goalTitle: string | null;
  lifeAreaId: string | null;
  lifeAreaName: string | null;
  lifeAreaIcon: string | null;
  lifeAreaColorToken: string | null;
  routineStackId: string | null;
  routineStackName: string | null;
  routineOrder: number | null;
  title: string;
  description: string | null;
  kind: HabitKind;
  cadenceType: HabitCadenceType;
  weekdaysMask: number | null;
  timesPerWeekTarget: number | null;
  everyNDaysInterval: number | null;
  startDate: string;
  targetValue: number | null;
  targetUnit: string | null;
  minimumViableTitle: string | null;
  minimumViableTarget: number | null;
  maxAllowedValue: number | null;
  autoCleanMode: boolean;
  cueText: string | null;
  stackedAfterHabitId: string | null;
  stackedAfterHabitTitle: string | null;
  ifThenPlan: string | null;
  whyStatement: string | null;
  preferredWindowStartLocal: string | null;
  preferredWindowEndLocal: string | null;
  preferredWindows?: HabitPreferredWindowDto[];
  estimatedMinutes: number | null;
  bufferMinutes: number;
  autoScheduleEnabled: boolean;
  rampEnabled: boolean;
  rampStepDelta: number | null;
  rampIntervalWeeks: number | null;
  rampMaxTarget: number | null;
  isMutedForPush: boolean;
  isArchived: boolean;
  adherence: HabitAdherenceSnapshotDto;
  createdAt: string;
  modifiedAt: string;
  calendarConflictMode?: GoalCalendarScopeMode | null;
  conflictCalendarIds?: string[] | null;
  calendarReminderMode?: CalendarReminderMode | null;
  calendarReminderMinutes?: number | null;
  sharingMode?: HabitSharingMode;
  accessRole?: ShareAccessRole;
  ownerUsername?: string | null;
  isShared?: boolean;
  sharedMemberCount?: number;
  sharedMembers?: SharedMemberDto[];
  participantStatuses?: HabitParticipantStatusDto[];
  recurrenceInterval?: number | null;
  recurrenceDayOfMonth?: number | null;
  recurrenceMonthOfYear?: number | null;
  recurrenceMonthlyPattern?: RecurrenceMonthlyPattern | null;
  recurrenceMonthlyOrdinal?: RecurrenceMonthlyOrdinal | null;
  recurrenceMonthlyDayType?: RecurrenceMonthlyDayType | null;
  targetCalendarId?: string | null;
  targetCalendarName?: string | null;
}

export interface UpsertHabitRequest {
  title: string;
  kind?: HabitKind;
  goalId?: string | null;
  lifeAreaId?: string | null;
  routineStackId?: string | null;
  routineOrder?: number | null;
  description?: string | null;
  cadenceType?: HabitCadenceType;
  weekdaysMask?: number | null;
  timesPerWeekTarget?: number | null;
  everyNDaysInterval?: number | null;
  startDate?: string | null;
  targetValue?: number | null;
  targetUnit?: string | null;
  minimumViableTitle?: string | null;
  minimumViableTarget?: number | null;
  maxAllowedValue?: number | null;
  autoCleanMode?: boolean;
  cueText?: string | null;
  stackedAfterHabitId?: string | null;
  ifThenPlan?: string | null;
  whyStatement?: string | null;
  preferredWindowStartLocal?: string | null;
  preferredWindowEndLocal?: string | null;
  preferredWindows?: HabitPreferredWindowDto[];
  estimatedMinutes?: number | null;
  bufferMinutes?: number;
  autoScheduleEnabled?: boolean;
  rampEnabled?: boolean;
  rampStepDelta?: number | null;
  rampIntervalWeeks?: number | null;
  rampMaxTarget?: number | null;
  isMutedForPush?: boolean;
  isArchived?: boolean;
  calendarConflictMode?: GoalCalendarScopeMode | null;
  conflictCalendarIds?: string[] | null;
  calendarReminderMode?: CalendarReminderMode | null;
  calendarReminderMinutes?: number | null;
  sharingMode?: HabitSharingMode | null;
  recurrenceInterval?: number | null;
  recurrenceDayOfMonth?: number | null;
  recurrenceMonthOfYear?: number | null;
  recurrenceMonthlyPattern?: RecurrenceMonthlyPattern | null;
  recurrenceMonthlyOrdinal?: RecurrenceMonthlyOrdinal | null;
  recurrenceMonthlyDayType?: RecurrenceMonthlyDayType | null;
  targetCalendarId?: string | null;
}

export interface RecordHabitLogRequest {
  localDate?: string | null;
  status?: HabitLogStatus | null;
  loggedValue?: number | null;
  incrementBy?: number | null;
  durationSeconds?: number | null;
  slipReasonTags?: string[] | null;
  note?: string | null;
  clientMutationId?: string | null;
}

export interface VacationPassDto {
  id: string;
  title: string;
  startDate: string;
  endDate: string;
  appliesToAllHabits: boolean;
  habitIds: string[];
  createdAt: string;
  modifiedAt: string;
  removedScheduledBlocksCount?: number;
}

export interface UpsertVacationPassRequest {
  title: string;
  startDate: string;
  endDate: string;
  appliesToAllHabits: boolean;
  habitIds?: string[] | null;
}

export interface TodayMilestoneItemDto {
  milestoneId: string;
  goalId: string;
  goalTitle: string;
  title: string;
  dueDate: string | null;
  estimatedMinutes: number | null;
  isCompleted: boolean;
  isOverdue: boolean;
}

export interface TodayRoutineGroupDto {
  routineStackId: string;
  name: string;
  description: string | null;
  preferredWindowStartLocal: string | null;
  preferredWindowEndLocal: string | null;
  scheduleAsSingleBlock: boolean;
  totalEstimatedMinutes: number;
  completedCount: number;
  totalCount: number;
  habits: HabitDto[];
}

export interface TodaySummaryCountsDto {
  totalScheduledToday: number;
  completedFullToday: number;
  completedMinimumViableToday: number;
  plannedSkipsToday: number;
  slippedToday: number;
  remainingToday: number;
  neverMissTwiceCount: number;
  averageConsistency30Day: number;
  totalAnytimeHabits?: number;
  completedAnytimeToday?: number;
}

export interface TodayPlanDto {
  localDate: string;
  timeZoneId: string;
  summary: TodaySummaryCountsDto;
  neverMissTwiceHabits: HabitDto[];
  routines: TodayRoutineGroupDto[];
  standaloneHabits: HabitDto[];
  anytimeHabits: HabitDto[];
  unscheduledActiveHabits: HabitDto[];
  dueMilestones: TodayMilestoneItemDto[];
  activeGoals: GoalDto[];
  followingHabits?: HabitDto[];
}

export interface SosRescueContextDto {
  habitId: string | null;
  habitTitle: string;
  habitKind: HabitKind | null;
  goalTitle: string | null;
  whyStatement: string | null;
  ifThenPlan: string | null;
  minimumViableTitle: string | null;
  minimumViableTarget: number | null;
  targetUnit: string | null;
  recommendedPauseSeconds: number;
  currentStreak: number;
  consistency30Day: number;
  isNeverMissTwiceActive: boolean;
  deterministicGuidance: string;
}

export interface OfflineCheckInMutationRequest {
  clientMutationId: string;
  mutationType: 'HabitLog';
  habitId?: string | null;
  habitLog?: RecordHabitLogRequest | null;
}

export interface OfflineSyncBatchRequest {
  mutations: OfflineCheckInMutationRequest[];
}

export interface OfflineSyncResultItemDto {
  clientMutationId: string;
  succeeded: boolean;
  wasDuplicate: boolean;
  error: string | null;
}

export interface OfflineSyncBatchResponse {
  results: OfflineSyncResultItemDto[];
}

export type CalendarProvider = 'Google';

export type ExternalEventBusyState = 'Busy' | 'Free' | 'Tentative';

export type ScheduledBlockStatus =
  'Proposed' | 'Confirmed' | 'Synced' | 'Completed' | 'Skipped' | 'ConflictDetected';

export type ConflictResolutionAction =
  'MoveToNextOpenSlot' | 'SwitchToMinimumViable' | 'MarkPlannedSkip' | 'IgnoreConflict';

export type RescheduleBlockScope = 'Auto' | 'LaterToday' | 'LaterThisWeek';

export interface GoogleCalendarListItemDto {
  id: string;
  summary: string;
  backgroundColor: string | null;
  isPrimary: boolean;
  isCoachCalendar: boolean;
  accessRole: string | null;
}

export interface AvailableCalendarSourceDto {
  key: string;
  label: string;
  sourceType: 'Google' | 'Ics' | string;
  isDefaultConflictSource: boolean;
  isPrimary: boolean;
}

export interface CalendarConnectionDto {
  id: string | null;
  provider: CalendarProvider;
  isConfiguredOnServer: boolean;
  isConnected: boolean;
  accountEmail: string | null;
  coachCalendarId: string | null;
  coachCalendarName: string | null;
  selectedReadCalendarIds: string[];
  availableCalendars: GoogleCalendarListItemDto[];
  lastSyncedAtUtc: string | null;
  lastError: string | null;
  goalOnlyCalendarIds?: string[];
}

export interface GoogleOAuthStartResponse {
  isConfigured: boolean;
  authorizationUrl: string | null;
  message: string | null;
}

export interface UpdateSelectedCalendarsRequest {
  selectedReadCalendarIds: string[];
  goalOnlyCalendarIds?: string[];
}

export interface CreateCustomGoogleCalendarRequest {
  summary: string;
  description?: string | null;
  shareWithEmail?: string | null;
  shareRole?: 'writer' | 'reader';
  includeInGoalOnlyConflicts?: boolean;
}

export interface CreatedGoogleCalendarDto {
  calendar: GoogleCalendarListItemDto;
  wasShared: boolean;
  sharedWithEmail: string | null;
  shareWarning: string | null;
}

export interface IcsSubscriptionDto {
  id: string;
  name: string;
  maskedUrl: string;
  colorToken: string;
  isEnabled: boolean;
  lastSyncedAtUtc: string | null;
  lastError: string | null;
  eventCount: number;
  createdAt: string;
  modifiedAt: string;
  includeInDefaultConflicts?: boolean;
}

export interface CreateIcsSubscriptionRequest {
  name: string;
  url: string;
  colorToken?: string;
  includeInDefaultConflicts?: boolean;
}

export interface UpdateIcsSubscriptionRequest {
  name: string;
  url?: string | null;
  colorToken?: string;
  isEnabled: boolean;
  includeInDefaultConflicts?: boolean;
}

export interface ExternalCalendarEventDto {
  id: string;
  sourceType: 'Google' | 'Ics' | string;
  sourceLabel: string;
  externalCalendarId: string;
  title: string;
  startUtc: string;
  endUtc: string;
  isAllDay: boolean;
  busyState: ExternalEventBusyState;
  isCoachOwned: boolean;
  calendarSourceKey?: string | null;
  isGoalOnlySource?: boolean;
}

export interface CalendarSyncResultDto {
  syncedGoogleEvents: number;
  syncedIcsEvents: number;
  conflictsDetected: number;
  warnings: string[];
  syncedAtUtc: string;
  blocksUpdatedFromGoogle?: number;
  blocksRemovedFromGoogle?: number;
}

export interface ScheduledBlockDto {
  id: string;
  habitId: string | null;
  habitTitle: string | null;
  routineStackId: string | null;
  routineStackName: string | null;
  goalMilestoneId: string | null;
  goalMilestoneTitle: string | null;
  title: string;
  notes: string | null;
  localDate: string;
  startUtc: string;
  endUtc: string;
  durationMinutes: number;
  bufferMinutes: number;
  status: ScheduledBlockStatus;
  hasConflict: boolean;
  conflictReason: string | null;
  externalGoogleEventId: string | null;
  isMinimumViable: boolean;
  aiRationale: string | null;
  habitCadenceType?: HabitCadenceType | null;
  hasIgnoredConflicts?: boolean;
  externalGoogleCalendarId?: string | null;
  targetCalendarName?: string | null;
}

export interface UnplacedScheduleItemDto {
  itemType: string;
  itemId: string;
  title: string;
  estimatedMinutes: number;
  reason: string;
}

export interface DayScheduleDto {
  startDate: string;
  endDate: string;
  timeZoneId: string;
  externalEvents: ExternalCalendarEventDto[];
  blocks: ScheduledBlockDto[];
  unplacedItems: UnplacedScheduleItemDto[];
  conflictCount: number;
  proposedCount: number;
  emptyProposalHint?: string | null;
}

export interface ProposeScheduleRequest {
  startDate?: string | null;
  days?: number;
  replaceExistingProposals?: boolean;
  includeMilestones?: boolean;
}

export interface CreateOrUpdateBlockRequest {
  title: string;
  startUtc: string;
  endUtc: string;
  habitId?: string | null;
  routineStackId?: string | null;
  goalMilestoneId?: string | null;
  bufferMinutes?: number;
  notes?: string | null;
  isMinimumViable?: boolean;
}

export interface ConfirmScheduleBlocksRequest {
  blockIds?: string[] | null;
  syncToGoogleCalendar?: boolean;
}

export interface ResolveConflictRequest {
  action: ConflictResolutionAction;
  customStartUtc?: string | null;
  customEndUtc?: string | null;
}

export interface CompleteScheduledBlockRequest {
  asMinimumViable?: boolean;
  note?: string | null;
}

export interface RescheduleBlockRequest {
  scope?: RescheduleBlockScope;
  customStartUtc?: string | null;
  customEndUtc?: string | null;
  shrinkToMinimumViable?: boolean;
}

export type LlmProvider = 'Ollama' | 'OpenAiCompatible';

export type CoachLlmWorkflow = 'Fast' | 'Reasoning';

export type CoachAiJobType =
  'GoalArchitect' | 'WeeklyBrief' | 'ScheduleAdvice' | 'SosPepTalk' | 'ChatReply';

export type CoachAiJobStatus =
  'Queued' | 'WaitingForLlmHost' | 'Processing' | 'Succeeded' | 'Failed' | 'Cancelled';

export type CoachProposalType =
  | 'UpdateHabitTarget'
  | 'AdjustHabitWindow'
  | 'SetMinimumViable'
  | 'CreateHabit'
  | 'RescheduleBlock'
  | 'RampTargetUp'
  | 'RampTargetDown';

export type CoachProposalStatus = 'Pending' | 'Accepted' | 'Dismissed';

export interface LlmConnectionDto {
  id: string;
  name: string;
  provider: LlmProvider;
  baseUrl: string;
  hasApiKey: boolean;
  isEnabled: boolean;
  ollamaKeepAlive: string;
  ollamaCpuOnly: boolean;
  maxConcurrentRequests: number;
  requestsPerMinute: number | null;
  dailyRequestQuota: number | null;
  lastTestStatus: string | null;
  lastTestedAt: string | null;
  createdAt: string;
  apiKeyMasked?: string | null;
  enableRateLimitSafeguards?: boolean;
  dailyQuotaResetTimezone?: string;
  dailyQuotaResetTime?: string;
  modelConfigurationCount?: number;
  modifiedAt?: string;
}

export interface UpsertLlmConnectionRequest {
  name: string;
  provider: LlmProvider;
  baseUrl: string;
  apiKey?: string | null;
  clearApiKey?: boolean;
  isEnabled?: boolean;
  ollamaKeepAlive?: string | null;
  ollamaCpuOnly?: boolean;
  maxConcurrentRequests?: number;
  requestsPerMinute?: number | null;
  dailyRequestQuota?: number | null;
  enableRateLimitSafeguards?: boolean;
  dailyQuotaResetTimezone?: string;
  dailyQuotaResetTime?: string;
}

export interface TestLlmConnectionRequest {
  connectionId?: string | null;
  provider?: LlmProvider | null;
  baseUrl?: string | null;
  apiKey?: string | null;
  clearApiKey?: boolean;
  timeoutSeconds?: number | null;
}

export interface LlmModelConfigurationDto {
  id: string;
  llmConnectionId: string;
  connectionName: string;
  modelName: string;
  displayName: string;
  isEnabled: boolean;
  maxConcurrentRequests: number | null;
  requestsPerMinute: number | null;
  dailyRequestQuota: number | null;
  provider?: LlmProvider;
  defaultProfileId?: string;
  profileCount?: number;
  assignedWorkflows?: CoachLlmWorkflow[];
  ollamaGpuLayers?: number | null;
  dailyQuotaResetTimezone?: string | null;
  dailyQuotaResetTime?: string | null;
  modifiedAt?: string;
}

export interface UpsertLlmModelConfigurationRequest {
  llmConnectionId: string;
  modelName: string;
  displayName?: string | null;
  isEnabled?: boolean;
  maxConcurrentRequests?: number | null;
  requestsPerMinute?: number | null;
  dailyRequestQuota?: number | null;
  ollamaGpuLayers?: number | null;
  dailyQuotaResetTimezone?: string | null;
  dailyQuotaResetTime?: string | null;
}

export interface LlmModelProfileDto {
  id: string;
  modelConfigurationId: string;
  modelName: string;
  connectionName: string;
  name: string;
  enableThinking: boolean;
  temperature: number | null;
  topP: number | null;
  topK: number | null;
  contextWindowTokens: number;
  requestTimeoutSeconds: number;
  connectionId?: string;
  provider?: LlmProvider;
  model?: string;
  summary?: string;
  notes?: string[];
  isDefault?: boolean;
  assignedWorkflows?: CoachLlmWorkflow[];
  modifiedAt?: string;
}

export interface UpsertLlmModelProfileRequest {
  modelConfigurationId: string;
  name: string;
  enableThinking?: boolean;
  temperature?: number | null;
  topP?: number | null;
  topK?: number | null;
  contextWindowTokens?: number;
  requestTimeoutSeconds?: number;
  summary?: string | null;
  notes?: string[] | null;
}

export interface LlmWorkflowAssignmentsDto {
  fastProfileId: string | null;
  reasoningProfileId: string | null;
}

export interface UpdateLlmWorkflowAssignmentsRequest {
  fastProfileId: string | null;
  reasoningProfileId: string | null;
}

export interface LlmSettingsOverviewDto {
  connections: LlmConnectionDto[];
  models: LlmModelConfigurationDto[];
  profiles: LlmModelProfileDto[];
  workflows: LlmWorkflowAssignmentsDto;
}

export interface LlmConnectionTestResultDto {
  isReachable: boolean;
  provider: LlmProvider;
  normalizedBaseUrl: string;
  latencyMs: number;
  models: string[];
  errorMessage: string | null;
}

export interface CoachAiStatusDto {
  userAiEnabled: boolean;
  fastWorkflowConfigured: boolean;
  reasoningWorkflowConfigured: boolean;
  personaPreset: CoachPersonaPreset;
  personalContextNote: string | null;
}

export interface GoalArchitectRequest {
  prompt: string;
  lifeAreaId?: string | null;
}

export interface GoalArchitectDraftMilestoneDto {
  title: string;
  targetOffsetDays: number;
}

export interface GoalArchitectDraftHabitDto {
  title: string;
  kind: HabitKind;
  cadenceType: HabitCadenceType;
  timesPerWeekTarget: number | null;
  targetValue: number | null;
  targetUnit: string | null;
  minimumViableTitle: string | null;
  cueText: string | null;
  ifThenPlan: string | null;
  whyStatement: string | null;
  estimatedMinutes: number;
  weekdaysMask?: number | null;
  everyNDaysInterval?: number | null;
  recurrenceInterval?: number | null;
  recurrenceDayOfMonth?: number | null;
  recurrenceMonthOfYear?: number | null;
  recurrenceMonthlyPattern?: RecurrenceMonthlyPattern | null;
  recurrenceMonthlyOrdinal?: RecurrenceMonthlyOrdinal | null;
  recurrenceMonthlyDayType?: RecurrenceMonthlyDayType | null;
  autoScheduleEnabled?: boolean;
}

export interface GoalArchitectDraftDto {
  goalTitle: string;
  description: string;
  whyStatement: string;
  suggestedTargetDate: string | null;
  lifeAreaId: string | null;
  milestones: GoalArchitectDraftMilestoneDto[];
  habits: GoalArchitectDraftHabitDto[];
  usedFallback: boolean;
  notice: string | null;
}

export interface CoachProposalDto {
  id: string;
  type: CoachProposalType;
  status: CoachProposalStatus;
  title: string;
  rationale: string;
  payloadJson: string;
  sourceBriefId: string | null;
  sourceMessageId: string | null;
  createdAt: string;
  respondedAt: string | null;
}

export interface RespondToProposalResultDto {
  proposal: CoachProposalDto;
  mutationApplied: boolean;
  summary: string;
}

export interface WeeklyCoachingBriefDto {
  id: string;
  weekStartDate: string;
  weekEndDate: string;
  summaryMarkdown: string;
  highlights: string[];
  frictionInsights: string[];
  usedFallback: boolean;
  createdAt: string;
  proposals: CoachProposalDto[];
}

export interface CoachAiJobDto {
  id: string;
  jobType: CoachAiJobType;
  status: CoachAiJobStatus;
  workflow: CoachLlmWorkflow;
  attemptCount: number;
  nextRetryAt: string | null;
  lastError: string | null;
  resultEntityId: string | null;
  resultJson: string | null;
  createdAt: string;
  completedAt: string | null;
}

export interface CoachConversationDto {
  id: string;
  title: string;
  createdAt: string;
  modifiedAt: string;
  messageCount: number;
}

export interface CoachMessageDto {
  id: string;
  conversationId: string;
  role: 'user' | 'assistant' | string;
  content: string;
  usedFallback: boolean;
  createdAt: string;
  proposals: CoachProposalDto[];
}

export interface SendCoachMessageResponseDto {
  userMessage: CoachMessageDto;
  assistantMessage: CoachMessageDto;
}

export interface ScheduleAdviceResponseDto {
  summary: string;
  suggestions: string[];
  usedFallback: boolean;
  proposals: CoachProposalDto[];
}

export interface SosPepTalkResponseDto {
  message: string;
  actionSteps: string[];
  usedFallback: boolean;
}

export interface MorningMotivationResultDto {
  sent: boolean;
  title: string | null;
  body: string | null;
  skippedReason: string | null;
}

export interface HeatmapCellDto {
  date: string;
  level: 'none' | 'rest' | 'missed' | 'slipped' | 'partial' | 'full' | string;
  fullCount: number;
  minimumViableCount: number;
  plannedSkipCount: number;
  slippedCount: number;
  missedCount: number;
  dueCount: number;
  milestonesCompletedCount?: number;
}

export interface ConsistencyHeatmapDto {
  startDate: string;
  endDate: string;
  year: number | null;
  availableYears: number[];
  includedHabitsCount: number;
  includedGoalsCount: number;
  cells: HeatmapCellDto[];
}

export interface StrengthTrendPointDto {
  date: string;
  rolling30DayRate: number;
  averageHabitStrength: number;
}

export interface FrictionBreakdownItemDto {
  tag: string;
  count: number;
  percentage: number;
}

export interface TimeOfDayBreakdownItemDto {
  window: string;
  dueCount: number;
  completedCount: number;
  completionRate: number;
}

export interface WeekdayBreakdownItemDto {
  dayName: string;
  dueCount: number;
  completedCount: number;
  completionRate: number;
}

export interface GoalTimelineSummaryDto {
  goalId: string;
  title: string;
  status: GoalStatus;
  targetDate: string | null;
  totalMilestones: number;
  completedMilestones: number;
  progressPercent: number;
}

export interface HabitAnalyticsOverviewDto {
  startDate: string;
  endDate: string;
  activeHabitsCount: number;
  overallRolling30DayRate: number;
  overallRolling90DayRate: number;
  averageHabitStrength: number;
  totalCompletions: number;
  totalMinimumViable: number;
  totalSlips: number;
  heatmap: HeatmapCellDto[];
  trend: StrengthTrendPointDto[];
  frictionTags: FrictionBreakdownItemDto[];
  byTimeOfDay: TimeOfDayBreakdownItemDto[];
  byWeekday: WeekdayBreakdownItemDto[];
  goalTimelines: GoalTimelineSummaryDto[];
  heatmapStartDate?: string;
  heatmapEndDate?: string;
  heatmapYear?: number | null;
  availableHeatmapYears?: number[];
}

export interface RampUpEvaluationResultDto {
  proposalsCreated: number;
  proposals: CoachProposalDto[];
}

export interface CoachImportResultDto {
  lifeAreasImported: number;
  goalsImported: number;
  milestonesImported: number;
  routineStacksImported: number;
  habitsImported: number;
  habitLogsImported: number;
  vacationPassesImported: number;
  skippedDuplicates: number;
  warnings: string[];
}
