import { TestBed } from '@angular/core/testing';
import { ConsistencyHeatmapComponent } from './consistency-heatmap.component';

describe('ConsistencyHeatmapComponent', () => {
  it('renders heatmap cells and legend', async () => {
    await TestBed.configureTestingModule({
      imports: [ConsistencyHeatmapComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(ConsistencyHeatmapComponent);
    fixture.componentRef.setInput('cells', [
      {
        date: '2026-12-21',
        level: 'full',
        fullCount: 2,
        minimumViableCount: 0,
        plannedSkipCount: 0,
        slippedCount: 0,
        missedCount: 0,
        dueCount: 2,
      },
    ]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Full');
    expect(fixture.nativeElement.querySelectorAll('.heat-cell.level-full').length).toBe(1);
  });
});
