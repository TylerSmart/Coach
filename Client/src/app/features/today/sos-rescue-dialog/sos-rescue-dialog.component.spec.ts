import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { TodayService } from '../../../core/services/today/today.service';
import { SosRescueDialogComponent } from './sos-rescue-dialog.component';

describe('SosRescueDialogComponent', () => {
  let fixture: ComponentFixture<SosRescueDialogComponent>;
  let component: SosRescueDialogComponent;
  let mockTodayService: {
    getSosContext: ReturnType<typeof vi.fn>;
    requestRefresh: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    mockTodayService = {
      getSosContext: vi.fn().mockReturnValue(
        of({
          habitId: 'h-1',
          habitTitle: 'Skip Afternoon Sugar',
          habitKind: 'QuitAvoid',
          goalTitle: 'Steady Energy',
          whyStatement: 'Avoid the 3pm crash',
          ifThenPlan: 'Drink sparkling water and take a 3-minute walk.',
          minimumViableTitle: 'One glass of water first',
          minimumViableTarget: null,
          targetUnit: null,
          recommendedPauseSeconds: 180,
          currentStreak: 5,
          consistency30Day: 88,
          isNeverMissTwiceActive: false,
          deterministicGuidance: 'Wait 3 minutes before deciding.',
        }),
      ),
      requestRefresh: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [SosRescueDialogComponent],
      providers: [
        { provide: TodayService, useValue: mockTodayService },
        {
          provide: HabitsService,
          useValue: {
            getHabits: vi.fn().mockReturnValue(of([])),
            recordLog: vi.fn().mockReturnValue(of({})),
            notifyHabitsChanged: vi.fn(),
          },
        },
        {
          provide: CoachAiService,
          useValue: {
            getSosPepTalk: vi
              .fn()
              .mockReturnValue(
                of({ message: 'Pause', actionSteps: ['Breathe'], usedFallback: true }),
              ),
          },
        },
        { provide: MatDialog, useValue: { open: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MAT_DIALOG_DATA, useValue: null },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SosRescueDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads SOS context and formats urge pause timer', () => {
    expect(component).toBeTruthy();
    expect(mockTodayService.getSosContext).toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Avoid the 3pm crash');
    expect(fixture.nativeElement.textContent).toContain('03:00');
  });
});
