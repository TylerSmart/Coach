import { TestBed } from '@angular/core/testing';
import { TooltipItem } from 'chart.js';
import { TrendChartComponent } from './trend-chart.component';

describe('TrendChartComponent', () => {
  const samplePoints = [
    { date: '2026-12-01', rolling30DayRate: 60, averageHabitStrength: 45 },
    { date: '2026-12-15', rolling30DayRate: 85, averageHabitStrength: 72 },
  ];

  it('renders a Chart.js canvas when points exist and an empty message when empty', async () => {
    await TestBed.configureTestingModule({
      imports: [TrendChartComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrendChartComponent);
    fixture.componentRef.setInput('points', samplePoints);
    fixture.detectChanges();

    const canvas = fixture.nativeElement.querySelector(
      'canvas[data-testid="trend-chart-canvas"]',
    ) as HTMLCanvasElement;
    expect(canvas).not.toBeNull();
    expect(canvas.getAttribute('aria-label')).toContain('Rolling consistency');
    expect(fixture.nativeElement.querySelector('.color-probe')).toBeNull();

    fixture.componentRef.setInput('points', []);
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('canvas[data-testid="trend-chart-canvas"]'),
    ).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Log habits across several days');
  });

  it('builds high-contrast light and dark Chart.js palettes with solid tooltip swatches', async () => {
    await TestBed.configureTestingModule({
      imports: [TrendChartComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrendChartComponent);
    const component = fixture.componentInstance;

    const lightConfig = component['buildConfig'](samplePoints, 'light', "'Roboto', sans-serif");
    expect(lightConfig.data.datasets[0].borderColor).toBe('#1d4ed8');
    expect(lightConfig.data.datasets[1].borderColor).toBe('#0f766e');

    const lightTooltip = lightConfig.options?.plugins?.tooltip;
    expect(lightTooltip?.backgroundColor).toBe('#ffffff');
    expect(lightTooltip?.titleColor).toBe('#0f172a');
    expect(lightTooltip?.bodyColor).toBe('#1e293b');
    expect(lightTooltip?.backgroundColor).not.toBe(lightTooltip?.titleColor);

    const lightLabelColor = lightTooltip?.callbacks?.labelColor;
    expect(lightLabelColor).toBeDefined();
    expect(lightLabelColor?.call({} as never, { datasetIndex: 0 } as TooltipItem<'line'>)).toEqual(
      expect.objectContaining({
        backgroundColor: '#1d4ed8',
        borderColor: '#1d4ed8',
      }),
    );
    expect(lightLabelColor?.call({} as never, { datasetIndex: 1 } as TooltipItem<'line'>)).toEqual(
      expect.objectContaining({
        backgroundColor: '#0f766e',
        borderColor: '#0f766e',
      }),
    );

    const darkConfig = component['buildConfig'](samplePoints, 'dark', "'Roboto', sans-serif");
    expect(darkConfig.data.datasets[0].borderColor).toBe('#60a5fa');
    expect(darkConfig.data.datasets[1].borderColor).toBe('#2dd4bf');

    const darkTooltip = darkConfig.options?.plugins?.tooltip;
    expect(darkTooltip?.backgroundColor).toBe('#1e293b');
    expect(darkTooltip?.titleColor).toBe('#f8fafc');
    expect(darkTooltip?.bodyColor).toBe('#f1f5f9');
    expect(darkTooltip?.backgroundColor).not.toBe(darkTooltip?.titleColor);

    const darkLabelColor = darkTooltip?.callbacks?.labelColor;
    expect(darkLabelColor?.call({} as never, { datasetIndex: 0 } as TooltipItem<'line'>)).toEqual(
      expect.objectContaining({
        backgroundColor: '#60a5fa',
        borderColor: '#60a5fa',
      }),
    );
    expect(darkLabelColor?.call({} as never, { datasetIndex: 1 } as TooltipItem<'line'>)).toEqual(
      expect.objectContaining({
        backgroundColor: '#2dd4bf',
        borderColor: '#2dd4bf',
      }),
    );
  });
});
