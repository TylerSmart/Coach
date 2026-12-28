import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import { AnalyticsService } from '../../../core/services/analytics/analytics.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { AnalyticsDashboardComponent } from './analytics-dashboard.component';

describe('AnalyticsDashboardComponent', () => {
  let fixture: ComponentFixture<AnalyticsDashboardComponent>;
  let component: AnalyticsDashboardComponent;
  let getOverviewSpy: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    getOverviewSpy = vi.fn().mockReturnValue(
      of({
        startDate: '2026-09-24',
        endDate: '2026-12-22',
        activeHabitsCount: 2,
        overallRolling30DayRate: 88.5,
        overallRolling90DayRate: 82.0,
        averageHabitStrength: 74,
        totalCompletions: 45,
        totalMinimumViable: 5,
        totalSlips: 3,
        heatmap: [],
        trend: [],
        frictionTags: [{ tag: 'TooTired', count: 2, percentage: 66.7 }],
        byTimeOfDay: [],
        byWeekday: [],
        goalTimelines: [],
      }),
    );

    await TestBed.configureTestingModule({
      imports: [AnalyticsDashboardComponent],
      providers: [
        provideRouter([]),
        {
          provide: AnalyticsService,
          useValue: {
            getOverview: getOverviewSpy,
            evaluateRampUps: vi.fn().mockReturnValue(of({ proposalsCreated: 0, proposals: [] })),
            exportJson: vi.fn(),
            exportCsv: vi.fn(),
            importJson: vi.fn().mockReturnValue(of({ habitsImported: 1 })),
          },
        },
        { provide: HabitsService, useValue: { getHabits: vi.fn().mockReturnValue(of([])) } },
        { provide: GoalsService, useValue: { getGoals: vi.fn().mockReturnValue(of([])) } },
        { provide: CoachAiService, useValue: { respondToProposal: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AnalyticsDashboardComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders KPIs, removes duplicate year dropdown, and forwards timeframe + goal/habit scope filters', () => {
    expect(component).toBeTruthy();
    const el: HTMLElement = fixture.nativeElement;
    const text = el.textContent ?? '';
    expect(text).toContain('88.5%');
    expect(text).toContain('TooTired');
    expect(el.querySelector('[data-testid="heatmap-year-select"]')).toBeNull();
    expect(el.querySelector('[data-testid="analytics-scope-select"]')).not.toBeNull();

    component['setDays'](30);
    expect(getOverviewSpy).toHaveBeenLastCalledWith(30, null, null, null);

    component['onScopeChange']('goal:g-42');
    expect(getOverviewSpy).toHaveBeenLastCalledWith(30, null, 'g-42', null);

    component['onScopeChange']('habit:h-7');
    expect(getOverviewSpy).toHaveBeenLastCalledWith(30, 'h-7', null, null);
  });

  it('shows inline ramp status banner and navigates on heatmap date click', () => {
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component['checkRampUps']();
    fixture.detectChanges();
    const banner = fixture.nativeElement.querySelector(
      '[data-testid="ramp-status-notice"]',
    ) as HTMLElement | null;
    expect(banner?.textContent).toContain('No ramp-up adjustments triggered');

    component['onHeatmapDateSelected']('2026-12-10');
    expect(router.navigate).toHaveBeenCalledWith(['/today'], {
      queryParams: { date: '2026-12-10' },
    });
  });

  it('groups the 4 action buttons inside analytics-action-buttons with file input outside', () => {
    const container = fixture.nativeElement.querySelector(
      '[data-testid="analytics-action-buttons"]',
    ) as HTMLElement | null;
    expect(container).toBeTruthy();
    const buttons = Array.from(container!.querySelectorAll('button'));
    expect(buttons.length).toBe(4);
    expect(container!.querySelector('input[type="file"]')).toBeNull();
    expect(buttons.map((b) => b.getAttribute('data-testid'))).toEqual([
      'check-ramp-up-btn',
      'export-json-btn',
      'export-csv-btn',
      'import-json-btn',
    ]);
  });
});
