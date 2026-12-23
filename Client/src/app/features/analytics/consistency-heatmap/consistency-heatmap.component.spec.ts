import { TestBed } from '@angular/core/testing';
import { ConsistencyHeatmapComponent } from './consistency-heatmap.component';

describe('ConsistencyHeatmapComponent', () => {
  it('renders 1-year heatmap cells, month labels, and legend', async () => {
    await TestBed.configureTestingModule({
      imports: [ConsistencyHeatmapComponent],
    }).compileComponents();

    const cells = ['2026-01-01', '2026-01-15', '2026-02-01', '2026-03-01', '2026-12-21'].map(
      (date) => ({
        date,
        level: 'full' as const,
        fullCount: 2,
        minimumViableCount: 0,
        plannedSkipCount: 0,
        slippedCount: 0,
        missedCount: 0,
        dueCount: 2,
      }),
    );

    const fixture = TestBed.createComponent(ConsistencyHeatmapComponent);
    fixture.componentRef.setInput('cells', cells);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Full');
    expect(fixture.nativeElement.textContent).toContain('Jan');
    expect(fixture.nativeElement.querySelectorAll('.heat-cell.level-full').length).toBe(5);
  });
});
