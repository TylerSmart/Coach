import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Subject, of } from 'rxjs';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { WeeklyBriefsComponent } from './weekly-briefs.component';

describe('WeeklyBriefsComponent', () => {
  let fixture: ComponentFixture<WeeklyBriefsComponent>;
  let component: WeeklyBriefsComponent;

  beforeEach(async () => {
    const changed = new Subject<void>();
    await TestBed.configureTestingModule({
      imports: [WeeklyBriefsComponent],
      providers: [
        {
          provide: CoachAiService,
          useValue: {
            coachAiChanged$: changed.asObservable(),
            getWeeklyBriefs: vi.fn().mockReturnValue(of([])),
            listJobs: vi.fn().mockReturnValue(of([])),
            generateWeeklyBrief: vi.fn(),
            respondToProposal: vi.fn(),
          },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(WeeklyBriefsComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('creates and loads empty briefs list', () => {
    expect(component).toBeTruthy();
  });
});
