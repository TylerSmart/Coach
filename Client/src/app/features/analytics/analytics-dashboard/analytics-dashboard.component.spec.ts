import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { AnalyticsService } from '../../../core/services/analytics/analytics.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { AnalyticsDashboardComponent } from './analytics-dashboard.component';

describe('AnalyticsDashboardComponent', () => {
  let fixture: ComponentFixture<AnalyticsDashboardComponent>;
  let component: AnalyticsDashboardComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AnalyticsDashboardComponent],
      providers: [
        {
          provide: AnalyticsService,
          useValue: {
            getOverview: vi.fn().mockReturnValue(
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
                byEnergyPulse: [],
                goalTimelines: [],
              }),
            ),
            evaluateRampUps: vi.fn().mockReturnValue(of({ proposalsCreated: 0, proposals: [] })),
            exportJson: vi.fn(),
            exportCsv: vi.fn(),
          },
        },
        { provide: HabitsService, useValue: { getHabits: vi.fn().mockReturnValue(of([])) } },
        { provide: CoachAiService, useValue: { respondToProposal: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AnalyticsDashboardComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders KPIs and slip friction breakdown', () => {
    expect(component).toBeTruthy();
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('88.5%');
    expect(text).toContain('TooTired');
  });
});
