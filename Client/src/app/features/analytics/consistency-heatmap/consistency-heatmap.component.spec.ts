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

  it('formats multi-habit ratios and completed goal milestones in cell tooltips', async () => {
    await TestBed.configureTestingModule({
      imports: [ConsistencyHeatmapComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(ConsistencyHeatmapComponent);
    fixture.componentRef.setInput('cells', [
      {
        date: '2026-12-23',
        level: 'partial',
        fullCount: 1,
        minimumViableCount: 1,
        plannedSkipCount: 0,
        slippedCount: 0,
        missedCount: 1,
        dueCount: 3,
        milestonesCompletedCount: 2,
      },
    ]);
    fixture.detectChanges();

    const cell = fixture.nativeElement.querySelector('.heat-cell.level-partial') as HTMLElement;
    const aria = cell.getAttribute('aria-label') ?? '';
    expect(aria).toContain('2/3 habits');
    expect(aria).toContain('2 milestones');

    const selected: string[] = [];
    componentRefSubscribe();
    function componentRefSubscribe(): void {
      fixture.componentInstance.dateSelected.subscribe((d) => selected.push(d));
    }
    (cell as HTMLButtonElement).click();
    expect(selected).toEqual(['2026-12-23']);
  });
});
