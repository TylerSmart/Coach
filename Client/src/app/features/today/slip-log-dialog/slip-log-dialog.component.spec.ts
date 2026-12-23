import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { HabitDto } from '../../../core/models/coach.models';
import { SlipLogDialogComponent } from './slip-log-dialog.component';

describe('SlipLogDialogComponent', () => {
  let fixture: ComponentFixture<SlipLogDialogComponent>;
  let component: SlipLogDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  const sampleHabit: HabitDto = {
    id: 'h-1',
    goalId: null,
    goalTitle: null,
    lifeAreaId: null,
    lifeAreaName: null,
    lifeAreaIcon: null,
    lifeAreaColorToken: null,
    routineStackId: null,
    routineStackName: null,
    routineOrder: null,
    title: 'Avoid Late Scrolling',
    description: null,
    kind: 'QuitAvoid',
    cadenceType: 'Daily',
    weekdaysMask: 127,
    timesPerWeekTarget: null,
    everyNDaysInterval: null,
    startDate: '2026-12-01',
    targetValue: null,
    targetUnit: null,
    minimumViableTitle: null,
    minimumViableTarget: null,
    maxAllowedValue: null,
    autoCleanMode: false,
    cueText: null,
    stackedAfterHabitId: null,
    stackedAfterHabitTitle: null,
    ifThenPlan: null,
    whyStatement: null,
    preferredWindowStartLocal: null,
    preferredWindowEndLocal: null,
    estimatedMinutes: null,
    bufferMinutes: 5,
    autoScheduleEnabled: false,
    rampEnabled: false,
    rampStepDelta: null,
    rampIntervalWeeks: null,
    rampMaxTarget: null,
    isMutedForPush: false,
    isArchived: false,
    adherence: {
      rolling30DayConsistency: 70,
      rolling90DayConsistency: 70,
      habitStrength: 65,
      currentStreak: 0,
      bestStreak: 4,
      isNeverMissTwiceActive: false,
      lastRecordedStatus: null,
      lastCompletedDate: null,
      weeklyCompletedCount: 2,
      weeklyTargetCount: 7,
      isScheduledToday: true,
      isOnVacationToday: false,
      totalFullCount: 5,
      totalMinimumViableCount: 0,
      totalPlannedSkipCount: 0,
      totalSlipCount: 2,
      todayLog: null,
    },
    createdAt: '2026-12-01T00:00:00Z',
    modifiedAt: '2026-12-01T00:00:00Z',
  };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [SlipLogDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { habit: sampleHabit, initialStatus: 'Slipped' } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SlipLogDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('toggles built-in friction tags, adds a custom tag, and returns structured slip data', () => {
    component['toggleTag']('TooTired');
    component['form'].controls.customTag.setValue('StressfulMeeting');
    component['addCustomTag']();
    component['form'].controls.note.setValue('Need a wind-down alarm');
    component['save']('Slipped');

    expect(mockDialogRef.close).toHaveBeenCalledWith({
      status: 'Slipped',
      slipReasonTags: ['TooTired', 'StressfulMeeting'],
      loggedValue: null,
      note: 'Need a wind-down alarm',
    });
  });
});
