import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, Subject } from 'rxjs';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { GoalsWorkspaceComponent } from './goals-workspace.component';

describe('GoalsWorkspaceComponent', () => {
  let fixture: ComponentFixture<GoalsWorkspaceComponent>;
  let component: GoalsWorkspaceComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [GoalsWorkspaceComponent],
      providers: [
        {
          provide: GoalsService,
          useValue: {
            goalsChanged$: new Subject<void>(),
            getGoals: vi.fn().mockReturnValue(of([])),
            notifyGoalsChanged: vi.fn(),
          },
        },
        {
          provide: HabitsService,
          useValue: {
            habitsChanged$: new Subject<void>(),
            getHabits: vi.fn().mockReturnValue(of([])),
            getVacationPasses: vi.fn().mockReturnValue(of([])),
            notifyHabitsChanged: vi.fn(),
          },
        },
        { provide: LifeAreasService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        { provide: RoutinesService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        {
          provide: CalendarService,
          useValue: { getConflictSources: vi.fn().mockReturnValue(of([])) },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(null) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GoalsWorkspaceComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads Goals & Habits workspace sections', () => {
    expect(component).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Goals');
  });

  it('formats calendar reminder badges cleanly', () => {
    expect(component['formatCalendarReminderBadge']('Custom', 0)).toBe('Cal: at start');
    expect(component['formatCalendarReminderBadge']('Custom', 15)).toBe('Cal: 15m before');
    expect(component['formatCalendarReminderBadge']('Custom', 60)).toBe('Cal: 1h before');
    expect(component['formatCalendarReminderBadge']('Custom', 1440)).toBe('Cal: 1d before');
    expect(component['formatCalendarReminderBadge']('None', null)).toBe('No cal reminder');
    expect(component['formatCalendarReminderBadge']('Default', null)).toBeNull();
    expect(component['formatCalendarReminderBadge'](null, null)).toBeNull();
  });
});
