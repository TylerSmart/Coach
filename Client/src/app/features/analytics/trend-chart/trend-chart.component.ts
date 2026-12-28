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

interface ChartThemePalette {
  readonly consistencyColor: string;
  readonly consistencyFill: string;
  readonly strengthColor: string;
  readonly pointBorder: string;
  readonly textPrimary: string;
  readonly textMuted: string;
  readonly gridColor: string;
  readonly axisBorder: string;
  readonly tooltipBg: string;
  readonly tooltipTitle: string;
  readonly tooltipBody: string;
  readonly tooltipBorder: string;
}

const CHART_PALETTES: Record<'light' | 'dark', ChartThemePalette> = {
  light: {
    consistencyColor: '#1d4ed8',
    consistencyFill: 'rgba(29, 78, 216, 0.14)',
    strengthColor: '#0f766e',
    pointBorder: '#ffffff',
    textPrimary: '#0f172a',
    textMuted: '#334155',
    gridColor: 'rgba(100, 116, 139, 0.24)',
    axisBorder: '#94a3b8',
    tooltipBg: '#ffffff',
    tooltipTitle: '#0f172a',
    tooltipBody: '#1e293b',
    tooltipBorder: '#94a3b8',
  },
  dark: {
    consistencyColor: '#60a5fa',
    consistencyFill: 'rgba(96, 165, 250, 0.16)',
    strengthColor: '#2dd4bf',
    pointBorder: '#0f172a',
    textPrimary: '#f8fafc',
    textMuted: '#cbd5e1',
    gridColor: 'rgba(148, 163, 184, 0.22)',
    axisBorder: '#64748b',
    tooltipBg: '#1e293b',
    tooltipTitle: '#f8fafc',
    tooltipBody: '#f1f5f9',
    tooltipBorder: '#64748b',
  },
};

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

  readonly points = input.required<StrengthTrendPointDto[]>();
  readonly heightPx = input<number>(240);

  private chartInstance: Chart<'line', (number | null)[], string> | null = null;

  constructor() {
    effect(() => {
      const canvas = this.chartCanvas()?.nativeElement;
      const pts = this.points();

      // Track theme changes so Light/Dark mode (including OS switches) repaints Canvas colors immediately.
      void this.themeService?.effectiveTheme();
      void this.themeService?.mode();
      void this.themeService?.themeColor();
      void this.themeService?.fontFamilyDef();

      if (!canvas || pts.length === 0) {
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

      const theme = this.resolveEffectiveTheme();
      const fontFamily = this.themeService?.fontFamilyDef()?.fontFamily ?? "'Roboto', sans-serif";
      const config = this.buildConfig(pts, theme, fontFamily);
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

  protected resolveEffectiveTheme(): 'light' | 'dark' {
    const svcTheme = this.themeService?.effectiveTheme();
    if (svcTheme === 'light' || svcTheme === 'dark') {
      return svcTheme;
    }
    if (typeof document !== 'undefined') {
      const dataTheme = document.documentElement.getAttribute('data-theme');
      if (dataTheme === 'dark' || dataTheme === 'light') {
        return dataTheme;
      }
      const colorScheme = document.documentElement.style.colorScheme;
      if (colorScheme === 'dark' || colorScheme === 'light') {
        return colorScheme;
      }
    }
    if (typeof window !== 'undefined' && typeof window.matchMedia === 'function') {
      if (window.matchMedia('(prefers-color-scheme: dark)').matches) {
        return 'dark';
      }
    }
    return 'light';
  }

  protected buildConfig(
    pts: readonly StrengthTrendPointDto[],
    theme: 'light' | 'dark' = this.resolveEffectiveTheme(),
    fontFamily = "'Roboto', sans-serif",
  ): ChartConfiguration<'line', (number | null)[], string> {
    const palette = CHART_PALETTES[theme];

    const labels = pts.map((p) => formatShortDate(p.date));
    const rawDates = pts.map((p) => p.date);
    const isDense = pts.length > 30;
    const pointRadius = pts.length <= 2 ? 4 : isDense ? 2 : 3;

    return {
      type: 'line',
      data: {
        labels,
        datasets: [
          {
            label: 'Rolling 30-Day Consistency (%)',
            data: pts.map((p) => p.rolling30DayRate),
            borderColor: palette.consistencyColor,
            backgroundColor: palette.consistencyFill,
            pointBackgroundColor: palette.consistencyColor,
            pointBorderColor: palette.pointBorder,
            pointBorderWidth: 1.5,
            pointHoverBackgroundColor: palette.consistencyColor,
            pointHoverBorderColor: palette.pointBorder,
            pointHoverBorderWidth: 2,
            fill: true,
            borderWidth: 2.5,
            tension: 0.25,
            spanGaps: true,
            clip: false,
            pointRadius,
            pointHoverRadius: 6,
            pointHitRadius: 12,
          },
          {
            label: 'Habit Strength (0–100)',
            data: pts.map((p) => p.averageHabitStrength),
            borderColor: palette.strengthColor,
            backgroundColor: palette.strengthColor,
            pointBackgroundColor: palette.strengthColor,
            pointBorderColor: palette.pointBorder,
            pointBorderWidth: 1.5,
            pointHoverBackgroundColor: palette.strengthColor,
            pointHoverBorderColor: palette.pointBorder,
            pointHoverBorderWidth: 2,
            fill: false,
            borderWidth: 2.5,
            borderDash: [6, 4],
            tension: 0.25,
            spanGaps: true,
            clip: false,
            pointRadius,
            pointHoverRadius: 6,
            pointHitRadius: 12,
          },
        ],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: false,
        layout: {
          padding: {
            top: 8,
            right: 12,
            bottom: 4,
            left: 4,
          },
        },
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
              color: palette.textPrimary,
              boxWidth: 10,
              boxHeight: 10,
              padding: 16,
              usePointStyle: true,
              pointStyle: 'circle',
              font: {
                family: fontFamily,
                size: 12,
                weight: 600,
              },
              generateLabels: (chart) => {
                const baseGenerator = Chart.defaults.plugins.legend.labels.generateLabels;
                const items = typeof baseGenerator === 'function' ? baseGenerator(chart) : [];
                return items.map((item) => {
                  const ds = chart.data.datasets[item.datasetIndex ?? 0];
                  const solid =
                    typeof ds?.borderColor === 'string' ? ds.borderColor : palette.consistencyColor;
                  return {
                    ...item,
                    fillStyle: solid,
                    strokeStyle: solid,
                    fontColor: palette.textPrimary,
                  };
                });
              },
            },
          },
          tooltip: {
            enabled: true,
            backgroundColor: palette.tooltipBg,
            titleColor: palette.tooltipTitle,
            bodyColor: palette.tooltipBody,
            borderColor: palette.tooltipBorder,
            borderWidth: 1.5,
            cornerRadius: 8,
            padding: 12,
            caretSize: 6,
            titleMarginBottom: 6,
            bodySpacing: 6,
            displayColors: true,
            boxWidth: 10,
            boxHeight: 10,
            boxPadding: 6,
            titleFont: {
              family: fontFamily,
              size: 12,
              weight: 'bold',
            },
            bodyFont: {
              family: fontFamily,
              size: 12,
              weight: 500,
            },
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
              labelColor: (context) => {
                const color =
                  context.datasetIndex === 0 ? palette.consistencyColor : palette.strengthColor;
                return {
                  borderColor: color,
                  backgroundColor: color,
                  borderWidth: 2,
                  borderRadius: 2,
                };
              },
            },
          },
        },
        scales: {
          x: {
            ticks: {
              color: palette.textMuted,
              padding: 6,
              maxTicksLimit: 7,
              maxRotation: 0,
              font: {
                family: fontFamily,
                size: 11.5,
                weight: 500,
              },
            },
            grid: {
              color: palette.gridColor,
              drawTicks: false,
            },
            border: {
              color: palette.axisBorder,
            },
          },
          y: {
            min: 0,
            max: 100,
            ticks: {
              color: palette.textMuted,
              padding: 8,
              stepSize: 25,
              callback: (val) => `${val}`,
              font: {
                family: fontFamily,
                size: 11.5,
                weight: 500,
              },
            },
            grid: {
              color: palette.gridColor,
              drawTicks: false,
            },
            border: {
              color: palette.axisBorder,
            },
          },
        },
      },
    };
  }
}
