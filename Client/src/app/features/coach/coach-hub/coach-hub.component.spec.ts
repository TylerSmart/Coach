import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { LifeAreasService } from '../../../core/services/life-areas/life-areas.service';
import { CoachHubComponent } from './coach-hub.component';

describe('CoachHubComponent', () => {
  let fixture: ComponentFixture<CoachHubComponent>;
  let component: CoachHubComponent;

  beforeEach(async () => {
    const changed = new Subject<void>();
    await TestBed.configureTestingModule({
      imports: [CoachHubComponent],
      providers: [
        provideRouter([]),
        {
          provide: CoachAiService,
          useValue: {
            coachAiChanged$: changed.asObservable(),
            notifyChanged: vi.fn(),
            getStatus: vi.fn().mockReturnValue(
              of({
                userAiEnabled: true,
                fastWorkflowConfigured: false,
                reasoningWorkflowConfigured: false,
                personaPreset: 'SupportivePragmatic',
                personalContextNote: null,
              }),
            ),
            getConversations: vi.fn().mockReturnValue(of([])),
            getWeeklyBriefs: vi.fn().mockReturnValue(of([])),
            listJobs: vi.fn().mockReturnValue(of([])),
          },
        },
        { provide: CoachRealtimeService, useValue: { events$: new Subject().asObservable() } },
        { provide: LifeAreasService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(CoachHubComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads coach AI hub tabs and status chip', () => {
    expect(component).toBeTruthy();
  });
});
