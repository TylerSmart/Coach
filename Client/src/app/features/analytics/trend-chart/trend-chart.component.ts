import { Component, DestroyRef, ElementRef, effect, inject, input, viewChild } from '@angular/core';
import {
  CategoryScale,
  Chart,
  ChartConfiguration,
  Filler,
  Legend,
  LinearScale,
  LineController,
  LineElement,
  PointElement,
  Tooltip,
} from 'chart.js';
import { fromDateOnly } from '../../../core/api/iso-date';
import { StrengthTrendPointDto } from '../../../core/models/coach.models';
import { ThemeService } from '../../../core/services/theme/theme.service';

Chart.register(
  CategoryScale,
  LinearScale,
  LineController,
  LineElement,
  PointElement,
  Filler,
  Tooltip,
  Legend,
);

function toRgba(cssColor: string, alpha: number): string {
  const match = cssColor.match(/^rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)/i);
  if (!match) {
    return cssColor;
  }
  return `rgba(${match[1]}, ${match[2]}, ${match[3]}, ${alpha})`;
}

function formatShortDate(isoDate: string): string {
  const parsed = fromDateOnly(isoDate);
  if (!parsed) {
    return isoDate;
  }
  return parsed.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
}

@Component({
  selector: 'app-trend-chart',
  imports: [],
  templateUrl: './trend-chart.component.html',
  styleUrl: './trend-chart.component.scss',
})
export class TrendChartComponent {
  private readonly themeService = inject(ThemeService, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  private readonly chartCanvas = viewChild<ElementRef<HTMLCanvasElement>>('chartCanvas');
  private readonly colorProbe = viewChild<ElementRef<HTMLElement>>('colorProbe');

  readonly points = input.required<StrengthTrendPointDto[]>();
  readonly heightPx = input<number>(220);

  private chartInstance: Chart<'line', (number | null)[], string> | null = null;

  constructor() {
    effect(() => {
      const canvas = this.chartCanvas()?.nativeElement;
      const probe = this.colorProbe()?.nativeElement;
      const pts = this.points();

      // Track theme changes so Light/Dark mode (including OS switches) repaints Canvas colors immediately.
      void this.themeService?.effectiveTheme();
      void this.themeService?.mode();
      void this.themeService?.themeColor();

      if (!canvas || !probe || pts.length === 0) {
        if (pts.length === 0) {
          this.chartInstance?.destroy();
          this.chartInstance = null;
        }
        return;
      }

      if (typeof navigator !== 'undefined' && /jsdom/i.test(navigator.userAgent)) {
        return;
      }

      const ctx = (() => {
        try {
          return canvas.getContext('2d');
        } catch {
          return null;
        }
      })();
      if (!ctx) {
        return;
      }

      const config = this.buildConfig(probe, pts);
      if (this.chartInstance) {
        this.chartInstance.data = config.data;
        if (config.options) {
          this.chartInstance.options = config.options;
        }
        this.chartInstance.update('none');
      } else {
        this.chartInstance = new Chart(ctx, config);
      }
    });

    this.destroyRef.onDestroy(() => {
      this.chartInstance?.destroy();
      this.chartInstance = null;
    });
  }

  private resolveColor(probe: HTMLElement, cssExpr: string, fallback: string): string {
    if (typeof getComputedStyle === 'undefined') {
      return fallback;
    }
    probe.style.color = cssExpr;
    return getComputedStyle(probe).color || fallback;
  }

  private buildConfig(
    probe: HTMLElement,
    pts: readonly StrengthTrendPointDto[],
  ): ChartConfiguration<'line', (number | null)[], string> {
    const textMuted = this.resolveColor(probe, 'var(--mat-sys-on-surface-variant)', '#6b7280');
    const textPrimary = this.resolveColor(probe, 'var(--mat-sys-on-surface)', '#1f2937');
    const surfaceTooltip = this.resolveColor(
      probe,
      'var(--mat-sys-surface-container-highest)',
      '#1e293b',
    );
    const outline = this.resolveColor(probe, 'var(--mat-sys-outline-variant)', '#cbd5e1');
    const gridColor = toRgba(outline, 0.35);

    const consistencyColor = this.resolveColor(probe, 'var(--app-chart-1, #1d4ed8)', '#1d4ed8');
    const strengthColor = this.resolveColor(probe, 'var(--app-chart-3, #0f766e)', '#0f766e');

    const labels = pts.map((p) => formatShortDate(p.date));
    const rawDates = pts.map((p) => p.date);
    const isDense = pts.length > 30;
    const pointRadius = pts.length <= 2 ? 4 : isDense ? 1.5 : 2.5;

    return {
      type: 'line',
      data: {
        labels,
        datasets: [
          {
            label: 'Rolling 30-Day Consistency (%)',
            data: pts.map((p) => p.rolling30DayRate),
            borderColor: consistencyColor,
            backgroundColor: toRgba(consistencyColor, 0.14),
            fill: true,
            borderWidth: 2,
            tension: 0.25,
            spanGaps: true,
            pointRadius,
            pointHoverRadius: 5,
            pointHitRadius: 12,
          },
          {
            label: 'Habit Strength (0–100)',
            data: pts.map((p) => p.averageHabitStrength),
            borderColor: strengthColor,
            backgroundColor: strengthColor,
            fill: false,
            borderWidth: 2,
            borderDash: [5, 4],
            tension: 0.25,
            spanGaps: true,
            pointRadius,
            pointHoverRadius: 5,
            pointHitRadius: 12,
          },
        ],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: false,
        interaction: {
          mode: 'index',
          intersect: false,
        },
        plugins: {
          legend: {
            display: true,
            position: 'top',
            align: 'end',
            labels: {
              color: textMuted,
              boxWidth: 10,
              boxHeight: 10,
              usePointStyle: true,
              font: { size: 11 },
            },
          },
          tooltip: {
            enabled: true,
            backgroundColor: surfaceTooltip,
            titleColor: textPrimary,
            bodyColor: textPrimary,
            borderColor: outline,
            borderWidth: 1,
            padding: 8,
            callbacks: {
              title: (items) => {
                const idx = items[0]?.dataIndex ?? 0;
                return rawDates[idx] ?? items[0]?.label ?? '';
              },
              label: (context) => {
                const value = context.parsed.y;
                const formatted =
                  value === null || Number.isNaN(value)
                    ? '—'
                    : Number.isInteger(value)
                      ? value.toLocaleString()
                      : value.toLocaleString(undefined, { maximumFractionDigits: 1 });
                const suffix = context.datasetIndex === 0 ? '%' : ' / 100';
                return ` ${context.dataset.label}: ${formatted}${suffix}`;
              },
            },
          },
        },
        scales: {
          x: {
            ticks: {
              color: textMuted,
              maxTicksLimit: 6,
              maxRotation: 0,
              font: { size: 10 },
            },
            grid: {
              color: gridColor,
              drawTicks: false,
            },
            border: {
              color: outline,
            },
          },
          y: {
            min: 0,
            max: 100,
            ticks: {
              color: textMuted,
              stepSize: 25,
              font: { size: 10 },
            },
            grid: {
              color: gridColor,
              drawTicks: false,
            },
            border: {
              color: outline,
            },
          },
        },
      },
    };
  }
}
