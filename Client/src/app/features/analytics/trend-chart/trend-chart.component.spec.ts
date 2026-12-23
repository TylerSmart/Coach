import { TestBed } from '@angular/core/testing';
import { TrendChartComponent } from './trend-chart.component';

describe('TrendChartComponent', () => {
  it('renders SVG trend curves from points', async () => {
    await TestBed.configureTestingModule({
      imports: [TrendChartComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrendChartComponent);
    fixture.componentRef.setInput('points', [
      { date: '2026-12-01', rolling30DayRate: 60, averageHabitStrength: 45 },
      { date: '2026-12-15', rolling30DayRate: 85, averageHabitStrength: 72 },
    ]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelectorAll('polyline').length).toBe(2);
    expect(fixture.nativeElement.textContent).toContain('2026-12-15');
  });
});
