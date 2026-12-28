import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { GoalsWorkspaceComponent } from './goals-workspace.component';

describe('GoalsWorkspaceComponent', () => {
  let fixture: ComponentFixture<GoalsWorkspaceComponent>;
  let component: GoalsWorkspaceComponent;
  let mockScheduleService: { notifyScheduleChanged: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockScheduleService = { notifyScheduleChanged: vi.fn() };

    await TestBed.configureTestingModule({
      imports: [GoalsWorkspaceComponent],
      providers: [
        provideRouter([]),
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
            createVacationPass: vi.fn().mockReturnValue(of({ removedScheduledBlocksCount: 2 })),
            notifyHabitsChanged: vi.fn(),
          },
        },
        { provide: LifeAreasService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        { provide: RoutinesService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        {
          provide: CalendarService,
          useValue: { getConflictSources: vi.fn().mockReturnValue(of([])) },
        },
        { provide: ScheduleService, useValue: mockScheduleService },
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

  it('hides filter bar on Areas & Rest Passes tab', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="goals-filter-bar"]')).not.toBeNull();

    component['selectedTab'].set(3);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="goals-filter-bar"]')).toBeNull();
  });

  it('toggles collapsible filter drawer, tracks activeFilterCount across tabs, and clears filters', () => {
    expect(component['mobileFiltersExpanded']()).toBe(false);
    expect(component['activeFilterCount']()).toBe(0);

    const toggleBtn = fixture.nativeElement.querySelector(
      '[data-testid="goals-filters-toggle-btn"]',
    ) as HTMLButtonElement;
    expect(toggleBtn).toBeTruthy();
    toggleBtn.click();
    fixture.detectChanges();

    expect(component['mobileFiltersExpanded']()).toBe(true);
    expect(
      fixture.nativeElement
        .querySelector('[data-testid="goals-filter-chips-drawer"]')
        ?.classList.contains('is-expanded'),
    ).toBe(true);

    component['selectedScopeFilter'].set('shared');
    component['selectedAreaId'].set('area-1');
    component['selectedTab'].set(1);
    component['selectedKindFilter'].set('Build');
    fixture.detectChanges();

    expect(component['activeFilterCount']()).toBe(3);

    component['clearFilters']();
    fixture.detectChanges();
    expect(component['activeFilterCount']()).toBe(0);
    expect(component['selectedScopeFilter']()).toBe('all');
    expect(component['selectedAreaId']()).toBeNull();
    expect(component['selectedKindFilter']()).toBeNull();
  });

  it('notifies ScheduleService when a vacation pass is created', () => {
    const dialog = TestBed.inject(MatDialog) as unknown as { open: ReturnType<typeof vi.fn> };
    dialog.open.mockReturnValue({
      afterClosed: () =>
        of({
          title: 'Break',
          startDate: '2026-12-28',
          endDate: '2026-12-30',
          appliesToAllHabits: true,
        }),
    });

    component['openVacationPassDialog']();
    expect(mockScheduleService.notifyScheduleChanged).toHaveBeenCalled();
  });
});
