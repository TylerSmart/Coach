import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter, Router } from '@angular/router';
import { of, Subject } from 'rxjs';
import { DayScheduleDto } from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { CoachPreferencesService } from '../../../core/services/coach-preferences/coach-preferences.service';
import { CoachRealtimeService } from '../../../core/services/coach-realtime/coach-realtime.service';
import { CoachAiService } from '../../../core/services/coach/coach-ai.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { RoutinesService } from '../../../core/services/routines/routines.service';
import { ScheduleService } from '../../../core/services/schedule/schedule.service';
import { SchedulePlannerComponent } from './schedule-planner.component';

describe('SchedulePlannerComponent', () => {
  let fixture: ComponentFixture<SchedulePlannerComponent>;
  let component: SchedulePlannerComponent;
  let mockScheduleService: {
    scheduleChanged$: Subject<void>;
    getSchedule: ReturnType<typeof vi.fn>;
    proposeSchedule: ReturnType<typeof vi.fn>;
    confirmBlocks: ReturnType<typeof vi.fn>;
    resolveConflict: ReturnType<typeof vi.fn>;
    notifyScheduleChanged: ReturnType<typeof vi.fn>;
  };

  const sampleSchedule: DayScheduleDto = {
    startDate: '2026-12-22',
    endDate: '2026-12-22',
    timeZoneId: 'America/Denver',
    externalEvents: [],
    blocks: [
      {
        id: 'b-1',
        habitId: 'h-1',
        habitTitle: 'Morning Walk',
        routineStackId: null,
        routineStackName: null,
        goalMilestoneId: null,
        goalMilestoneTitle: null,
        title: 'Morning Walk',
        notes: null,
        localDate: '2026-12-22',
        startUtc: '2026-12-22T15:00:00Z',
        endUtc: '2026-12-22T15:30:00Z',
        durationMinutes: 30,
        bufferMinutes: 5,
        status: 'Proposed',
        hasConflict: false,
        conflictReason: null,
        externalGoogleEventId: null,
        isMinimumViable: false,
        aiRationale: null,
      },
    ],
    unplacedItems: [],
    conflictCount: 0,
    proposedCount: 1,
  };

  beforeEach(async () => {
    mockScheduleService = {
      scheduleChanged$: new Subject<void>(),
      getSchedule: vi.fn().mockReturnValue(of(sampleSchedule)),
      proposeSchedule: vi.fn().mockReturnValue(of(sampleSchedule)),
      confirmBlocks: vi.fn().mockReturnValue(
        of({
          ...sampleSchedule,
          proposedCount: 0,
          blocks: [{ ...sampleSchedule.blocks[0], status: 'Confirmed' }],
        }),
      ),
      resolveConflict: vi.fn(),
      notifyScheduleChanged: vi.fn(),
    };

    const defaultPrefs = {
      timeZoneId: 'UTC',
      activeDayStartLocal: '07:00',
      activeDayEndLocal: '22:00',
      quietHoursStartLocal: '22:30',
      quietHoursEndLocal: '06:30',
      energyPeakWindow: 'Morning',
      aiEnabled: true,
      personaPreset: 'SupportivePragmatic',
      personalContextNote: null,
      morningRitualTimeLocal: '07:30',
      eveningRitualTimeLocal: '20:30',
      enableMorningPush: true,
      enableEveningPush: true,
      enableAtRiskNudgePush: true,
      enableCalendarConflictPush: true,
      enableWeeklyBriefPush: true,
      defaultBufferMinutes: 5,
      modifiedAt: '2026-12-01T00:00:00Z',
      autoProposeScheduleEnabled: true,
      autoProposeHorizonDays: 7,
      autoProposeTimeLocal: '07:00',
      enableAutoProposePush: true,
      lastAutoProposedLocalDate: null,
      lastAutoProposedAtUtc: null,
    };

    await TestBed.configureTestingModule({
      imports: [SchedulePlannerComponent],
      providers: [
        provideRouter([]),
        { provide: ScheduleService, useValue: mockScheduleService },
        { provide: CalendarService, useValue: { syncNow: vi.fn().mockReturnValue(of({})) } },
        {
          provide: CoachPreferencesService,
          useValue: {
            getPreferences: vi.fn().mockReturnValue(of(defaultPrefs)),
            updatePreferences: vi
              .fn()
              .mockReturnValue(of({ ...defaultPrefs, timeZoneId: 'America/Denver' })),
          },
        },
        {
          provide: CoachAiService,
          useValue: { getScheduleAdvice: vi.fn(), respondToProposal: vi.fn() },
        },
        { provide: HabitsService, useValue: { getHabits: vi.fn().mockReturnValue(of([])) } },
        { provide: RoutinesService, useValue: { getAll: vi.fn().mockReturnValue(of([])) } },
        {
          provide: CoachRealtimeService,
          useValue: { events$: new Subject(), isConnected: signal(false) },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(null) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(SchedulePlannerComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('displays draft schedule proposals and confirms them on click', () => {
    expect(component).toBeTruthy();
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('1 draft block(s) waiting for confirmation');
    expect(text).toContain('Morning Walk');

    component['confirmAllProposals']();
    expect(mockScheduleService.confirmBlocks).toHaveBeenCalledWith({
      blockIds: ['b-1'],
      syncToGoogleCalendar: true,
    });
  });

  it('switches 7-day mode to horizontal board with 7 day columns', () => {
    const scheduleSvc = TestBed.inject(ScheduleService) as unknown as {
      getSchedule: ReturnType<typeof vi.fn>;
    };
    const start = component['startDate']();
    const baseParts = start.split('-').map(Number);
    const endDt = new Date(baseParts[0], baseParts[1] - 1, baseParts[2] + 6);
    const end = `${endDt.getFullYear()}-${String(endDt.getMonth() + 1).padStart(2, '0')}-${String(endDt.getDate()).padStart(2, '0')}`;
    scheduleSvc.getSchedule.mockReturnValue(
      of({
        startDate: start,
        endDate: end,
        timeZoneId: 'America/Denver',
        blocks: [],
        externalEvents: [],
        unplacedItems: [],
        proposedCount: 0,
        conflictCount: 0,
      }),
    );

    component['setViewDays'](7);
    fixture.detectChanges();

    const container = fixture.nativeElement.querySelector(
      '[data-testid="schedule-days-container"]',
    ) as HTMLElement;
    expect(container.classList.contains('days-board')).toBe(true);
    expect(fixture.nativeElement.querySelectorAll('.day-card').length).toBe(7);
  });

  it('formats times in schedule timeZoneId and updates timezone from mismatch banner', () => {
    const prefsSvc = TestBed.inject(CoachPreferencesService) as unknown as {
      updatePreferences: ReturnType<typeof vi.fn>;
    };
    component['schedule'].set({
      startDate: '2026-12-22',
      endDate: '2026-12-22',
      timeZoneId: 'America/Denver',
      blocks: [],
      externalEvents: [],
      unplacedItems: [],
      proposedCount: 0,
      conflictCount: 0,
    });
    const formatted = component['formatTimeRange'](
      '2026-12-23T02:00:00Z',
      '2026-12-23T03:00:00Z',
    ).replace(/\s+/g, ' ');
    expect(formatted).toContain('7:00 PM');
    expect(formatted).toContain('8:00 PM');

    // Simulate backend on UTC while browser is America/Denver
    (component as unknown as { browserTimeZone: string | null }).browserTimeZone = 'America/Denver';
    component['schedule'].set({
      startDate: '2026-12-22',
      endDate: '2026-12-22',
      timeZoneId: 'UTC',
      blocks: [],
      externalEvents: [],
      unplacedItems: [],
      proposedCount: 0,
      conflictCount: 0,
    });
    fixture.detectChanges();

    const switchBtn = fixture.nativeElement.querySelector(
      '[data-testid="switch-browser-tz-btn"]',
    ) as HTMLButtonElement | null;
    expect(switchBtn).toBeTruthy();
    switchBtn!.click();

    expect(prefsSvc.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({ timeZoneId: 'America/Denver' }),
    );
  });

  it('displays auto-propose status pill and activates 7-day board on days=7 query param', async () => {
    const pill = fixture.nativeElement.querySelector(
      '[data-testid="auto-propose-status-pill"]',
    ) as HTMLAnchorElement | null;
    expect(pill).toBeTruthy();
    expect(pill?.textContent).toContain('Auto-propose: 7d');

    const router = TestBed.inject(Router);
    await router.navigate([], { queryParams: { days: '7' } });
    fixture.detectChanges();

    expect(component['viewDays']()).toBe(7);
    expect(mockScheduleService.getSchedule).toHaveBeenLastCalledWith(component['startDate'](), 7);
  });
});
