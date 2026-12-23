import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { AdminLlmService } from './admin-llm.service';

describe('AdminLlmService', () => {
  let service: AdminLlmService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), AdminLlmService],
    });
    service = TestBed.inject(AdminLlmService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches overview and probes connection', () => {
    service.getOverview().subscribe((res) => {
      expect(res.connections).toEqual([]);
    });
    const req1 = httpMock.expectOne('/api/admin/llm');
    expect(req1.request.method).toBe('GET');
    req1.flush({ connections: [], models: [], profiles: [], workflows: {} });

    service.probeConnection('conn-1').subscribe((res) => {
      expect(res.isReachable).toBe(true);
    });
    const req2 = httpMock.expectOne('/api/admin/llm/connections/conn-1/probe');
    expect(req2.request.method).toBe('POST');
    req2.flush({
      isReachable: true,
      provider: 'Ollama',
      normalizedBaseUrl: 'http://127.0.0.1:11434',
      latencyMs: 12,
      models: ['qwen2.5:7b'],
      errorMessage: null,
    });
  });
});
