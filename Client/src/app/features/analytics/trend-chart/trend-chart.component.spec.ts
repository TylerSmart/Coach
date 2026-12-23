import { TestBed } from '@angular/core/testing';
import { TrendChartComponent } from './trend-chart.component';

describe('TrendChartComponent', () => {
  it('renders a Chart.js canvas when points exist and an empty message when empty', async () => {
    await TestBed.configureTestingModule({
      imports: [TrendChartComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrendChartComponent);
    fixture.componentRef.setInput('points', [
      { date: '2026-12-01', rolling30DayRate: 60, averageHabitStrength: 45 },
      { date: '2026-12-15', rolling30DayRate: 85, averageHabitStrength: 72 },
    ]);
    fixture.detectChanges();

    const canvas = fixture.nativeElement.querySelector(
      'canvas[data-testid="trend-chart-canvas"]',
    ) as HTMLCanvasElement;
    expect(canvas).not.toBeNull();
    expect(canvas.getAttribute('aria-label')).toContain('Rolling consistency');

    fixture.componentRef.setInput('points', []);
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('canvas[data-testid="trend-chart-canvas"]'),
    ).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Log habits across several days');
  });
});
