import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { GoalArchitectComponent } from './goal-architect.component';

describe('GoalArchitectComponent', () => {
  let fixture: ComponentFixture<GoalArchitectComponent>;
  let component: GoalArchitectComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [GoalArchitectComponent],
      providers: [
        provideRouter([]),
        { provide: CoachAiService, useValue: { enqueueGoalArchitect: vi.fn() } },
        {
          provide: GoalsService,
          useValue: { createGoal: vi.fn(), createMilestone: vi.fn(), notifyGoalsChanged: vi.fn() },
        },
        {
          provide: HabitsService,
          useValue: { createHabit: vi.fn(), notifyHabitsChanged: vi.fn() },
        },
        { provide: LifeAreasService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GoalArchitectComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('creates goal architect review workspace', () => {
    expect(component).toBeTruthy();
  });
});
