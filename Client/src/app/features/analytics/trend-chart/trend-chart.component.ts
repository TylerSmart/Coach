import { Component, computed, input } from '@angular/core';
import { StrengthTrendPointDto } from '../../../core/models/coach.models';

@Component({
  selector: 'app-trend-chart',
  imports: [],
  templateUrl: './trend-chart.component.html',
  styleUrl: './trend-chart.component.scss',
})
export class TrendChartComponent {
  readonly points = input.required<StrengthTrendPointDto[]>();

  private readonly width = 600;
  private readonly height = 160;
  private readonly padY = 8;

  protected readonly chartGeometry = computed(() => {
    const pts = this.points();
    if (pts.length === 0) {
      return null;
    }

    const innerH = this.height - this.padY * 2;

    const toX = (idx: number) =>
      pts.length === 1 ? this.width / 2 : (idx / (pts.length - 1)) * this.width;

    const toY = (pct: number) =>
      this.padY + innerH - (Math.max(0, Math.min(100, pct)) / 100) * innerH;

    const consistencyPoints = pts
      .map((p, i) => `${toX(i).toFixed(1)},${toY(p.rolling30DayRate).toFixed(1)}`)
      .join(' ');

    const strengthPoints = pts
      .map((p, i) => `${toX(i).toFixed(1)},${toY(p.averageHabitStrength).toFixed(1)}`)
      .join(' ');

    const dots = pts.map((p, i) => ({
      xPct: (toX(i) / this.width) * 100,
      yRatePct: (toY(p.rolling30DayRate) / this.height) * 100,
      yStrengthPct: (toY(p.averageHabitStrength) / this.height) * 100,
      date: p.date,
      rate: p.rolling30DayRate,
      strength: p.averageHabitStrength,
    }));

    return {
      consistencyPoints,
      strengthPoints,
      dots,
      startDate: pts[0].date,
      endDate: pts[pts.length - 1].date,
    };
  });
}
