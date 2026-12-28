import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { OnboardingSetupCardComponent } from './onboarding-setup-card.component';

describe('OnboardingSetupCardComponent', () => {
  let fixture: ComponentFixture<OnboardingSetupCardComponent>;

  beforeEach(async () => {
    const prefsSpy = {
      updatePreferences: vi.fn().mockReturnValue(
        of({
          timeZoneId: 'America/Denver',
          activeDayStartLocal: '07:00',
          activeDayEndLocal: '22:00',
          quietHoursStartLocal: '22:30',
          quietHoursEndLocal: '06:30',
          energyPeakWindow: 'Morning',
          aiEnabled: true,
          personaPreset: 'SupportivePragmatic',
          personalContextNote: null,
          enableAtRiskNudgePush: true,
          enableCalendarConflictPush: true,
          enableWeeklyBriefPush: true,
          defaultBufferMinutes: 5,
          modifiedAt: new Date().toISOString(),
          autoProposeScheduleEnabled: true,
          autoProposeHorizonDays: 7,
          autoProposeTimeLocal: '07:00',
          enableAutoProposePush: true,
          lastAutoProposedLocalDate: null,
          lastAutoProposedAtUtc: null,
          hasCompletedOnboarding: true,
        }),
      ),
    };
    const habitsSpy = {
      createHabit: vi.fn().mockReturnValue(of({ id: 'h1' })),
    };

    await TestBed.configureTestingModule({
      imports: [OnboardingSetupCardComponent],
      providers: [
        provideRouter([]),
        { provide: CoachPreferencesService, useValue: prefsSpy },
        { provide: HabitsService, useValue: habitsSpy },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OnboardingSetupCardComponent);
    fixture.detectChanges();
  });

  it('renders step 1 and advances when saved', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('60-Second Setup');
    const nextBtn = el.querySelector('[data-testid="onboarding-step1-next"]') as HTMLButtonElement;
    nextBtn.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Morning Walk');
  });
});
