import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HabitDto } from '../../../core/models/coach.models';
import { AnytimeHabitRowComponent } from './anytime-habit-row.component';

describe('AnytimeHabitRowComponent', () => {
  let fixture: ComponentFixture<AnytimeHabitRowComponent>;
  let component: AnytimeHabitRowComponent;

  const baseHabit: HabitDto = {
    id: 'ah-1',
    goalId: null,
    goalTitle: null,
    lifeAreaId: null,
    lifeAreaName: 'Health',
    lifeAreaIcon: 'medication',
    lifeAreaColorToken: 'primary',
    routineStackId: null,
    routineStackName: null,
    routineOrder: null,
    title: 'Take Vitamins',
    description: null,
    kind: 'Build',
    cadenceType: 'Unscheduled',
    weekdaysMask: null,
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
    estimatedMinutes: 5,
    bufferMinutes: 0,
    autoScheduleEnabled: false,
    rampEnabled: false,
    rampStepDelta: null,
    rampIntervalWeeks: null,
    rampMaxTarget: null,
    isMutedForPush: false,
    isArchived: false,
    adherence: {
      rolling30DayConsistency: 0,
      rolling90DayConsistency: 0,
      habitStrength: 0,
      currentStreak: 0,
      bestStreak: 0,
      isNeverMissTwiceActive: false,
      lastRecordedStatus: null,
      lastCompletedDate: null,
      weeklyCompletedCount: 3,
      weeklyTargetCount: 0,
      isScheduledToday: false,
      isOnVacationToday: false,
      totalFullCount: 9,
      totalMinimumViableCount: 1,
      totalPlannedSkipCount: 0,
      totalSlipCount: 0,
      todayLog: null,
    },
    createdAt: '2026-12-01T00:00:00Z',
    modifiedAt: '2026-12-01T00:00:00Z',
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AnytimeHabitRowComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(AnytimeHabitRowComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('habit', baseHabit);
    fixture.detectChanges();
  });

  it('renders title, weekly/total counts, and emits toggleDone', () => {
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('Take Vitamins');
    expect(text).toContain('3 this wk');
    expect(text).toContain('10 total');

    const emitted: boolean[] = [];
    component.toggleDone.subscribe((e) => emitted.push(e.checked));
    component['onCheckboxChange'](true);
    expect(emitted).toEqual([true]);
  });
});
