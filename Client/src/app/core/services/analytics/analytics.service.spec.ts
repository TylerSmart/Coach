import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { AnalyticsService, parseAnalyticsScope } from './analytics.service';

describe('AnalyticsService', () => {
  let service: AnalyticsService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), AnalyticsService],
    });
    service = TestBed.inject(AnalyticsService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches analytics overview, scoped yearly heatmap, and evaluates ramp-ups', () => {
    service.getOverview(90, null, 'goal-1', 2025).subscribe((res) => {
      expect(res.activeHabitsCount).toBe(2);
    });
    const req1 = httpMock.expectOne(
      '/api/analytics/overview?days=90&goalId=goal-1&heatmapYear=2025',
    );
    expect(req1.request.method).toBe('GET');
    req1.flush({ activeHabitsCount: 2 });

    service.getHeatmap(365, 'hab-1', null, 2026).subscribe((res) => {
      expect(res.includedHabitsCount).toBe(1);
    });
    const req2 = httpMock.expectOne('/api/analytics/heatmap?days=365&habitId=hab-1&year=2026');
    expect(req2.request.method).toBe('GET');
    req2.flush({ includedHabitsCount: 1, cells: [] });

    service.evaluateRampUps().subscribe((res) => {
      expect(res.proposalsCreated).toBe(1);
    });
    const req3 = httpMock.expectOne('/api/analytics/ramp-up/evaluate');
    expect(req3.request.method).toBe('POST');
    req3.flush({ proposalsCreated: 1, proposals: [] });
  });

  it('parses scope strings cleanly into habitId and goalId', () => {
    expect(parseAnalyticsScope('all')).toEqual({ habitId: null, goalId: null });
    expect(parseAnalyticsScope('habit:abc-1')).toEqual({ habitId: 'abc-1', goalId: null });
    expect(parseAnalyticsScope('goal:xyz-2')).toEqual({ habitId: null, goalId: 'xyz-2' });
  });
});
