import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { AnalyticsService } from './analytics.service';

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

  it('fetches analytics overview (with optional heatmapYear) and evaluates ramp-ups', () => {
    service.getOverview(90, null, 2025).subscribe((res) => {
      expect(res.activeHabitsCount).toBe(2);
    });
    const req1 = httpMock.expectOne('/api/analytics/overview?days=90&heatmapYear=2025');
    expect(req1.request.method).toBe('GET');
    req1.flush({ activeHabitsCount: 2 });

    service.evaluateRampUps().subscribe((res) => {
      expect(res.proposalsCreated).toBe(1);
    });
    const req2 = httpMock.expectOne('/api/analytics/ramp-up/evaluate');
    expect(req2.request.method).toBe('POST');
    req2.flush({ proposalsCreated: 1, proposals: [] });
  });
});
