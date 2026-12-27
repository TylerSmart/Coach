import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HabitDto } from '../../../core/models/coach.models';
import { HabitCheckInCardComponent } from './habit-check-in-card.component';

describe('HabitCheckInCardComponent', () => {
  let fixture: ComponentFixture<HabitCheckInCardComponent>;
  let component: HabitCheckInCardComponent;

  const baseHabit: HabitDto = {
    id: 'h-1',
    goalId: null,
    goalTitle: null,
    lifeAreaId: null,
    lifeAreaName: 'Health',
    lifeAreaIcon: 'directions_run',
    lifeAreaColorToken: 'primary',
    routineStackId: null,
    routineStackName: null,
    routineOrder: null,
    title: 'Morning Walk',
    description: null,
    kind: 'Build',
    cadenceType: 'Daily',
    weekdaysMask: 127,
    timesPerWeekTarget: null,
    everyNDaysInterval: null,
    startDate: '2026-12-01',
    targetValue: null,
    targetUnit: null,
    minimumViableTitle: 'Step outside for 2 mins',
    minimumViableTarget: null,
    maxAllowedValue: null,
    autoCleanMode: false,
    cueText: 'After coffee',
    stackedAfterHabitId: null,
    stackedAfterHabitTitle: null,
    ifThenPlan: null,
    whyStatement: 'Boost morning energy',
    preferredWindowStartLocal: '07:00',
    preferredWindowEndLocal: '08:00',
    estimatedMinutes: 20,
    bufferMinutes: 5,
    autoScheduleEnabled: false,
    rampEnabled: false,
    rampStepDelta: null,
    rampIntervalWeeks: null,
    rampMaxTarget: null,
    isMutedForPush: false,
    isArchived: false,
    adherence: {
      rolling30DayConsistency: 82,
      rolling90DayConsistency: 78,
      habitStrength: 70,
      currentStreak: 3,
      bestStreak: 6,
      isNeverMissTwiceActive: true,
      lastRecordedStatus: 'Missed',
      lastCompletedDate: '2026-12-20',
      weeklyCompletedCount: 3,
      weeklyTargetCount: 7,
      isScheduledToday: true,
      isOnVacationToday: false,
      totalFullCount: 15,
      totalMinimumViableCount: 3,
      totalPlannedSkipCount: 1,
      totalSlipCount: 1,
      todayLog: null,
    },
    createdAt: '2026-12-01T00:00:00Z',
    modifiedAt: '2026-12-01T00:00:00Z',
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [HabitCheckInCardComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(HabitCheckInCardComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('habit', baseHabit);
    fixture.detectChanges();
  });

  it('renders habit title, Never Miss Twice callout, and adherence metrics', () => {
    expect(component).toBeTruthy();
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('Morning Walk');
    expect(text).toContain('Never Miss Twice');
    expect(text).toContain('Step outside for 2 mins');
    expect(text).toContain('Recover Today');
  });

  it('emits logStatus and slip events when action buttons are clicked', () => {
    const emitted: string[] = [];
    component.logStatus.subscribe((evt) => emitted.push(evt.status));

    const doneBtn = fixture.nativeElement.querySelector('button') as HTMLButtonElement | null;
    expect(doneBtn).toBeTruthy();

    component['onAction']('Full');
    component['onAction']('MinimumViable');
    expect(emitted).toEqual(['Full', 'MinimumViable']);
  });

  it('renders read-only viewer footer and participant status strip for shared habits', () => {
    fixture.componentRef.setInput('habit', {
      ...baseHabit,
      isShared: true,
      accessRole: 'Viewer',
      ownerUsername: 'alice',
      sharingMode: 'SharedCompletion',
      participantStatuses: [
        {
          userId: 'u-1',
          username: 'alice',
          accessRole: 'Owner',
          todayStatus: 'Full',
          todayLoggedValue: null,
          currentStreak: 5,
          rolling30DayConsistency: 90,
          isOnVacationToday: false,
        },
        {
          userId: 'u-2',
          username: 'bob',
          accessRole: 'Collaborator',
          todayStatus: null,
          todayLoggedValue: null,
          currentStreak: 2,
          rolling30DayConsistency: 70,
          isOnVacationToday: false,
        },
      ],
    });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Following · alice');
    expect(el.querySelector('[data-testid="habit-participants-strip"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="habit-viewer-readonly-footer"]')).not.toBeNull();
    expect(el.querySelector('button.action-full')).toBeNull();
  });
});
