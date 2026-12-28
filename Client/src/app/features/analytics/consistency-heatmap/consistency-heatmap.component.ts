import { Component, ElementRef, computed, effect, input, output, viewChild } from '@angular/core';
import { MatTooltipModule } from '@angular/material/tooltip';
import { fromDateOnly, toDateOnly } from '../../../core/api/iso-date';
import { HeatmapCellDto } from '../../../core/models/coach.models';

const MONTH_NAMES = [
  'Jan',
  'Feb',
  'Mar',
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
] as const;

@Component({
  selector: 'app-consistency-heatmap',
  imports: [MatTooltipModule],
  templateUrl: './consistency-heatmap.component.html',
  styleUrl: './consistency-heatmap.component.scss',
})
export class ConsistencyHeatmapComponent {
  readonly cells = input.required<HeatmapCellDto[]>();
  readonly scrollToEnd = input<boolean>(true);
  readonly dateSelected = output<string>();

  private readonly scrollContainer = viewChild<ElementRef<HTMLElement>>('scrollContainer');
  private readonly todayIso = toDateOnly(new Date());

  protected readonly isCompactRange = computed<boolean>(() => this.weekColumns() <= 20);

  protected readonly paddedGrid = computed<(HeatmapCellDto | null)[]>(() => {
    const raw = this.cells();
    if (raw.length === 0) {
      return [];
    }

    const firstDate = fromDateOnly(raw[0].date);
    if (!firstDate) {
      return raw;
    }

    // Align Monday=0..Sunday=6
    const jsDay = firstDate.getDay();
    const mondayIdx = (jsDay + 6) % 7;
    const result: (HeatmapCellDto | null)[] = [];
    for (let i = 0; i < mondayIdx; i++) {
      result.push(null);
    }
    result.push(...raw);
    return result;
  });

  protected readonly weekColumns = computed<number>(() => Math.ceil(this.paddedGrid().length / 7));

  protected readonly monthLabels = computed<string[]>(() => {
    const grid = this.paddedGrid();
    const cols = this.weekColumns();
    const labels: string[] = Array.from({ length: cols }, () => '');

    let prevYm = '';
    let lastLabeledCol = -10;

    for (let col = 0; col < cols; col++) {
      let representative: HeatmapCellDto | null = null;
      for (let row = 0; row < 7; row++) {
        const cell = grid[col * 7 + row];
        if (cell) {
          representative = cell;
          break;
        }
      }
      if (!representative) {
        continue;
      }

      const [yearStr, monthStr, dayStr] = representative.date.split('-');
      const ym = `${yearStr}-${monthStr}`;
      const monthIdx = Number(monthStr) - 1;
      const dayNum = Number(dayStr);

      if (ym !== prevYm) {
        const isFirstAndWideEnough = col === 0 && dayNum <= 15;
        if ((col > 0 || isFirstAndWideEnough) && col - lastLabeledCol >= 3) {
          labels[col] = MONTH_NAMES[monthIdx] ?? '';
          lastLabeledCol = col;
        }
        prevYm = ym;
      }
    }

    return labels;
  });

  constructor() {
    effect(() => {
      const container = this.scrollContainer()?.nativeElement;
      const count = this.cells().length;
      const shouldEnd = this.scrollToEnd();
      if (!container || count === 0) {
        return;
      }

      setTimeout(() => {
        container.scrollLeft = shouldEnd ? container.scrollWidth : 0;
      }, 0);
    });
  }

  protected isFutureDate(date: string): boolean {
    return date > this.todayIso;
  }

  protected onCellClick(cell: HeatmapCellDto): void {
    if (this.isFutureDate(cell.date)) {
      return;
    }
    this.dateSelected.emit(cell.date);
  }

  protected buildTooltip(cell: HeatmapCellDto): string {
    const completedHabits = cell.fullCount + cell.minimumViableCount;
    const milestones = cell.milestonesCompletedCount ?? 0;

    if (
      cell.dueCount === 0 &&
      completedHabits === 0 &&
      cell.plannedSkipCount === 0 &&
      cell.slippedCount === 0 &&
      milestones === 0
    ) {
      return `${cell.date}: No logged activity`;
    }

    const parts: string[] = [];
    if (cell.dueCount > 0) {
      parts.push(`${completedHabits}/${cell.dueCount} habits`);
    } else if (completedHabits > 0) {
      parts.push(`${completedHabits} completed`);
    }

    if (cell.fullCount > 0) {
      parts.push(`${cell.fullCount} full`);
    }
    if (cell.minimumViableCount > 0) {
      parts.push(`${cell.minimumViableCount} min viable`);
    }
    if (cell.plannedSkipCount > 0) {
      parts.push(`${cell.plannedSkipCount} rest/skip`);
    }
    if (cell.slippedCount > 0) {
      parts.push(`${cell.slippedCount} slip(s)`);
    }
    if (cell.missedCount > 0) {
      parts.push(`${cell.missedCount} missed`);
    }
    if (milestones > 0) {
      parts.push(`${milestones} milestone${milestones === 1 ? '' : 's'}`);
    }

    return `${cell.date}: ${parts.join(' · ')}`;
  }
}
