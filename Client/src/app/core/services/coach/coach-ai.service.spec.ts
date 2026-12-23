import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { CoachAiService } from './coach-ai.service';

describe('CoachAiService', () => {
  let service: CoachAiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), CoachAiService],
    });
    service = TestBed.inject(CoachAiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('requests SOS pep talk and responds to proposal', () => {
    service.getSosPepTalk('hab-1', 'stressed').subscribe((res) => {
      expect(res.usedFallback).toBe(true);
    });
    const req1 = httpMock.expectOne('/api/coach/sos-pep-talk');
    expect(req1.request.method).toBe('POST');
    req1.flush({ message: 'Pause 10m', actionSteps: ['Breathe'], usedFallback: true });

    service.respondToProposal('prop-1', true).subscribe((res) => {
      expect(res.mutationApplied).toBe(true);
    });
    const req2 = httpMock.expectOne('/api/coach/proposals/prop-1/respond');
    expect(req2.request.body).toEqual({ accept: true });
    req2.flush({
      proposal: { id: 'prop-1', status: 'Accepted' },
      mutationApplied: true,
      summary: 'Ok',
    });
  });
});
