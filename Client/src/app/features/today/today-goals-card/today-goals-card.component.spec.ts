import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { GoalDto } from '../../../core/models/coach.models';
import { TodayGoalsCardComponent } from './today-goals-card.component';

describe('TodayGoalsCardComponent', () => {
  let fixture: ComponentFixture<TodayGoalsCardComponent>;
  let component: TodayGoalsCardComponent;

  const sampleGoal: GoalDto = {
    id: 'g-1',
    lifeAreaId: null,
    lifeAreaName: 'Fitness',
    lifeAreaIcon: 'directions_run',
    lifeAreaColorToken: 'primary',
    title: 'Run 100 Miles',
    description: null,
    whyStatement: 'Build lasting stamina',
    status: 'Active',
    targetDate: '2027-03-01',
    targetValue: 100,
    targetUnit: 'miles',
    currentValue: 12,
    sortOrder: 0,
    totalMilestoneCount: 1,
    completedMilestoneCount: 0,
    progressPercent: 12,
    milestones: [
      {
        id: 'm-1',
        goalId: 'g-1',
        title: 'First 5K check',
        notes: null,
        dueDate: '2027-01-15',
        estimatedMinutes: 30,
        sortOrder: 0,
        isCompleted: false,
        completedAtUtc: null,
        createdAt: '2026-12-01T00:00:00Z',
        modifiedAt: '2026-12-01T00:00:00Z',
      },
    ],
    linkedHabits: [],
    createdAt: '2026-12-01T00:00:00Z',
    modifiedAt: '2026-12-01T00:00:00Z',
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TodayGoalsCardComponent],
      providers: [provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(TodayGoalsCardComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('goals', [sampleGoal]);
    fixture.detectChanges();
  });

  it('renders active goal, expands milestones, and emits incrementGoalValue', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Run 100 Miles');
    expect(el.textContent).toContain('Build lasting stamina');
    expect(el.textContent).toContain('12%');

    const incEvents: number[] = [];
    component.incrementGoalValue.subscribe((e) => incEvents.push(e.delta));
    (el.querySelector('[data-testid="today-goal-inc-g-1"]') as HTMLButtonElement).click();
    expect(incEvents).toEqual([1]);

    expect(el.textContent).not.toContain('First 5K check');
    (el.querySelector('[data-testid="today-goal-ms-toggle-g-1"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.textContent).toContain('First 5K check');

    const setValues: number[] = [];
    component.setGoalValue.subscribe((e) => setValues.push(e.value));
    (el.querySelector('[data-testid="today-goal-custom-btn-g-1"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    component['customGoalValue'] = 45;
    (el.querySelector('[data-testid="today-goal-custom-save-g-1"]') as HTMLButtonElement).click();
    expect(setValues).toEqual([45]);
  });
});
