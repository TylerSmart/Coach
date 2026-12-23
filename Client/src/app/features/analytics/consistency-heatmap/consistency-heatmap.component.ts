import { Component, computed, input } from '@angular/core';
import { MatTooltipModule } from '@angular/material/tooltip';
import { fromDateOnly } from '../../../core/api/iso-date';
import { HeatmapCellDto } from '../../../core/models/coach.models';

@Component({
  selector: 'app-consistency-heatmap',
  imports: [MatTooltipModule],
  templateUrl: './consistency-heatmap.component.html',
  styleUrl: './consistency-heatmap.component.scss',
})
export class ConsistencyHeatmapComponent {
  readonly cells = input.required<HeatmapCellDto[]>();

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

  protected buildTooltip(cell: HeatmapCellDto): string {
    return `${cell.date}: ${cell.fullCount} full, ${cell.minimumViableCount} min viable, ${cell.plannedSkipCount} rest/skip, ${cell.slippedCount} slip(s)`;
  }
}
