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
    restoreIgnoredConflicts: ReturnType<typeof vi.fn>;
    completeBlock: ReturnType<typeof vi.fn>;
    rescheduleBlock: ReturnType<typeof vi.fn>;
    updateBlock: ReturnType<typeof vi.fn>;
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
      resolveConflict: vi.fn().mockReturnValue(
        of({
          ...sampleSchedule.blocks[0],
          status: 'Confirmed',
          hasConflict: false,
          hasIgnoredConflicts: true,
        }),
      ),
      restoreIgnoredConflicts: vi.fn().mockReturnValue(
        of({
          ...sampleSchedule.blocks[0],
          status: 'ConflictDetected',
          hasConflict: true,
          hasIgnoredConflicts: false,
        }),
      ),
      completeBlock: vi.fn().mockReturnValue(
        of({
          ...sampleSchedule.blocks[0],
          status: 'Completed',
        }),
      ),
      rescheduleBlock: vi.fn().mockReturnValue(
        of({
          ...sampleSchedule.blocks[0],
          status: 'Synced',
        }),
      ),
      updateBlock: vi.fn().mockReturnValue(
        of({
          ...sampleSchedule.blocks[0],
        }),
      ),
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
        {
          provide: MatSnackBar,
          useValue: { open: vi.fn().mockReturnValue({ onAction: () => new Subject<void>() }) },
        },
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

  it('displays auto-propose status pill and activates wide 7-day board with overflow-aware scroll controls', async () => {
    const pill = fixture.nativeElement.querySelector(
      '[data-testid="auto-propose-status-pill"]',
    ) as HTMLAnchorElement | null;
    expect(pill).toBeTruthy();
    expect(pill?.textContent).toContain('Auto-propose: 7d');

    const pageEl = fixture.nativeElement.querySelector('.schedule-page') as HTMLElement | null;
    expect(pageEl?.classList.contains('is-week-view')).toBe(false);
    expect(fixture.nativeElement.querySelector('[data-testid="board-scroll-controls"]')).toBeNull();

    const router = TestBed.inject(Router);
    await router.navigate([], { queryParams: { days: '7' } });
    fixture.detectChanges();

    expect(component['viewDays']()).toBe(7);
    expect(mockScheduleService.getSchedule).toHaveBeenLastCalledWith(component['startDate'](), 7);
    expect(pageEl?.classList.contains('is-week-view')).toBe(true);

    const boardEl = fixture.nativeElement.querySelector(
      '[data-testid="schedule-days-container"]',
    ) as HTMLDivElement | null;
    expect(boardEl?.classList.contains('days-board')).toBe(true);

    // Wide desktop where all 7 columns fit: scroll controls stay hidden
    expect(fixture.nativeElement.querySelector('[data-testid="board-scroll-controls"]')).toBeNull();

    // Narrower desktop where columns overflow: scroll controls appear with edge states
    Object.defineProperty(boardEl!, 'clientWidth', { configurable: true, value: 1000 });
    Object.defineProperty(boardEl!, 'scrollWidth', { configurable: true, value: 1600 });
    boardEl!.scrollLeft = 0;
    window.dispatchEvent(new Event('resize'));
    fixture.detectChanges();

    const scrollControls = fixture.nativeElement.querySelector(
      '[data-testid="board-scroll-controls"]',
    ) as HTMLElement | null;
    expect(scrollControls).toBeTruthy();

    const leftBtn = fixture.nativeElement.querySelector(
      '[data-testid="board-scroll-left"]',
    ) as HTMLButtonElement | null;
    const rightBtn = fixture.nativeElement.querySelector(
      '[data-testid="board-scroll-right"]',
    ) as HTMLButtonElement | null;
    expect(leftBtn?.disabled).toBe(true);
    expect(rightBtn?.disabled).toBe(false);

    const scrollSpy = vi.fn();
    boardEl!.scrollBy = scrollSpy;
    rightBtn!.click();

    expect(scrollSpy).toHaveBeenCalledWith(
      expect.objectContaining({ left: expect.any(Number), behavior: 'smooth' }),
    );
    expect((scrollSpy.mock.calls[0][0] as ScrollToOptions).left).toBeGreaterThan(0);

    boardEl!.scrollLeft = 300;
    boardEl!.dispatchEvent(new Event('scroll'));
    fixture.detectChanges();

    expect(leftBtn?.disabled).toBe(false);
    leftBtn!.click();
    expect((scrollSpy.mock.calls[1][0] as ScrollToOptions).left).toBeLessThan(0);
  });

  it('shows overdue action buttons for Daily vs Weekly blocks and handles ?block highlight', async () => {
    const pastStart = new Date(Date.now() - 2 * 3_600_000).toISOString();
    const pastEnd = new Date(Date.now() - 3_600_000).toISOString();
    const startParts = component['startDate']().split('-').map(Number);
    const targetDt = new Date(startParts[0], startParts[1] - 1, startParts[2] - 1);
    const targetDate = `${targetDt.getFullYear()}-${String(targetDt.getMonth() + 1).padStart(2, '0')}-${String(targetDt.getDate()).padStart(2, '0')}`;

    const dailyOverdueBlock = {
      ...sampleSchedule.blocks[0],
      id: 'b-daily',
      title: 'Evening Journal',
      localDate: targetDate,
      startUtc: pastStart,
      endUtc: pastEnd,
      status: 'Synced' as const,
      habitCadenceType: 'Daily' as const,
    };
    const weeklyOverdueBlock = {
      ...sampleSchedule.blocks[0],
      id: 'b-weekly',
      habitId: 'h-2',
      habitTitle: 'Strength Gym',
      title: 'Strength Gym',
      localDate: targetDate,
      startUtc: pastStart,
      endUtc: pastEnd,
      status: 'Confirmed' as const,
      habitCadenceType: 'TimesPerWeek' as const,
    };

    mockScheduleService.getSchedule.mockReturnValue(
      of({
        ...sampleSchedule,
        startDate: targetDate,
        endDate: targetDate,
        proposedCount: 0,
        blocks: [dailyOverdueBlock, weeklyOverdueBlock],
      }),
    );

    const router = TestBed.inject(Router);
    await router.navigate([], { queryParams: { date: targetDate, block: 'b-weekly' } });
    fixture.detectChanges();

    const dailyEl = fixture.nativeElement.querySelector(
      '[data-testid="schedule-block-b-daily"]',
    ) as HTMLElement | null;
    const weeklyEl = fixture.nativeElement.querySelector(
      '[data-testid="schedule-block-b-weekly"]',
    ) as HTMLElement | null;

    expect(dailyEl?.classList.contains('is-overdue')).toBe(true);
    expect(weeklyEl?.classList.contains('is-overdue')).toBe(true);
    expect(weeklyEl?.classList.contains('is-highlighted')).toBe(true);

    // Daily block shows Complete, Later Today, Min Viable, Skip (and NOT Later This Week)
    expect(dailyEl?.querySelector('[data-testid="overdue-later-week-btn"]')).toBeNull();
    expect(dailyEl?.querySelector('[data-testid="overdue-min-viable-btn"]')).toBeTruthy();

    // Weekly block shows Later This Week
    const laterWeekBtn = weeklyEl?.querySelector(
      '[data-testid="overdue-later-week-btn"]',
    ) as HTMLButtonElement | null;
    expect(laterWeekBtn).toBeTruthy();

    const laterTodayBtn = dailyEl?.querySelector(
      '[data-testid="overdue-later-today-btn"]',
    ) as HTMLButtonElement | null;
    laterTodayBtn!.click();
    expect(mockScheduleService.rescheduleBlock).toHaveBeenCalledWith('b-daily', {
      scope: 'LaterToday',
      shrinkToMinimumViable: false,
    });

    laterWeekBtn!.click();
    expect(mockScheduleService.rescheduleBlock).toHaveBeenCalledWith('b-weekly', {
      scope: 'LaterThisWeek',
      shrinkToMinimumViable: false,
    });

    const completeBtn = dailyEl?.querySelector(
      '[data-testid="overdue-complete-btn"]',
    ) as HTMLButtonElement | null;
    completeBtn!.click();
    expect(mockScheduleService.completeBlock).toHaveBeenCalledWith('b-daily', {
      asMinimumViable: false,
    });
  });

  it('places multi-day all-day events across spanned local dates in America/Denver and Asia/Tokyo without bleeding onto prior day', () => {
    const denverTrip = {
      id: 'ext-trip-1',
      sourceType: 'Google',
      sourceLabel: 'Personal',
      externalCalendarId: 'primary',
      title: 'Winter Break Trip',
      startUtc: '2026-12-25T07:00:00Z',
      endUtc: '2026-12-28T07:00:00Z',
      isAllDay: true,
      busyState: 'Busy' as const,
      isCoachOwned: false,
    };

    component['startDate'].set('2026-12-24');
    component['viewDays'].set(1);
    component['schedule'].set({
      startDate: '2026-12-24',
      endDate: '2026-12-24',
      timeZoneId: 'America/Denver',
      externalEvents: [denverTrip],
      blocks: [],
      unplacedItems: [],
      conflictCount: 0,
      proposedCount: 0,
    });
    fixture.detectChanges();

    expect(component['groupedDays']()[0].entries.length).toBe(0);

    component['viewDays'].set(7);
    component['schedule'].set({
      startDate: '2026-12-24',
      endDate: '2026-12-30',
      timeZoneId: 'America/Denver',
      externalEvents: [denverTrip],
      blocks: [],
      unplacedItems: [],
      conflictCount: 0,
      proposedCount: 0,
    });
    fixture.detectChanges();

    const denverGroups = component['groupedDays']();
    expect(denverGroups.find((g) => g.localDate === '2026-12-24')?.entries.length).toBe(0);
    expect(denverGroups.find((g) => g.localDate === '2026-12-25')?.entries.length).toBe(1);
    expect(denverGroups.find((g) => g.localDate === '2026-12-26')?.entries.length).toBe(1);
    expect(denverGroups.find((g) => g.localDate === '2026-12-27')?.entries.length).toBe(1);
    expect(denverGroups.find((g) => g.localDate === '2026-12-28')?.entries.length).toBe(0);

    // Asia/Tokyo (UTC+9): Dec 25 local midnight is 2026-12-24T15:00:00Z -> must land on Dec 25, not Dec 24!
    component['schedule'].set({
      startDate: '2026-12-24',
      endDate: '2026-12-30',
      timeZoneId: 'Asia/Tokyo',
      externalEvents: [
        {
          ...denverTrip,
          id: 'ext-tokyo-1',
          startUtc: '2026-12-24T15:00:00Z',
          endUtc: '2026-12-25T15:00:00Z',
        },
      ],
      blocks: [],
      unplacedItems: [],
      conflictCount: 0,
      proposedCount: 0,
    });
    fixture.detectChanges();

    const tokyoGroups = component['groupedDays']();
    expect(tokyoGroups.find((g) => g.localDate === '2026-12-24')?.entries.length).toBe(0);
    expect(tokyoGroups.find((g) => g.localDate === '2026-12-25')?.entries.length).toBe(1);
    expect(tokyoGroups.find((g) => g.localDate === '2026-12-26')?.entries.length).toBe(0);
  });

  it('ignores a block conflict on click, renders Overlap allowed chip, and restores conflict warnings', () => {
    component['schedule'].set({
      ...sampleSchedule,
      proposedCount: 0,
      conflictCount: 1,
      blocks: [
        {
          ...sampleSchedule.blocks[0],
          status: 'ConflictDetected',
          hasConflict: true,
          conflictReason: 'Overlaps with "Personal Errand"',
          hasIgnoredConflicts: false,
        },
      ],
    });
    fixture.detectChanges();

    const ignoreBtn = fixture.nativeElement.querySelector(
      '[data-testid="ignore-conflict-btn"]',
    ) as HTMLButtonElement | null;
    expect(ignoreBtn).toBeTruthy();
    ignoreBtn!.click();

    expect(mockScheduleService.resolveConflict).toHaveBeenCalledWith('b-1', {
      action: 'IgnoreConflict',
    });

    component['schedule'].set({
      ...sampleSchedule,
      proposedCount: 0,
      conflictCount: 0,
      blocks: [
        {
          ...sampleSchedule.blocks[0],
          status: 'Confirmed',
          hasConflict: false,
          conflictReason: null,
          hasIgnoredConflicts: true,
        },
      ],
    });
    fixture.detectChanges();

    const chip = fixture.nativeElement.querySelector(
      '[data-testid="overlap-allowed-chip"]',
    ) as HTMLElement | null;
    expect(chip?.textContent).toContain('Overlap allowed');

    const restoreBtn = fixture.nativeElement.querySelector(
      '[data-testid="restore-conflict-check-btn"]',
    ) as HTMLButtonElement | null;
    expect(restoreBtn).toBeTruthy();
    restoreBtn!.click();

    expect(mockScheduleService.restoreIgnoredConflicts).toHaveBeenCalledWith('b-1');
  });

  it('toggles Time Grid layout, clears stale AI advice on range change, and shows emptyProposalHint', () => {
    const gridBtn = fixture.nativeElement.querySelector(
      '[data-testid="schedule-layout-grid-btn"]',
    ) as HTMLButtonElement;
    gridBtn.click();
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="schedule-time-grid"]'),
    ).not.toBeNull();
    const gridBlock = fixture.nativeElement.querySelector(
      '[data-testid="grid-block-b-1"]',
    ) as HTMLElement | null;
    expect(gridBlock).not.toBeNull();
    expect(gridBlock?.style.left).toContain('2px');
    expect(gridBlock?.style.width).toContain('4px');
    expect(gridBlock?.querySelector('[data-testid="grid-block-resize-handle"]')).not.toBeNull();

    component['scheduleAdvice'].set({
      summary: 'Old range advice',
      suggestions: [],
      proposals: [],
      usedFallback: true,
    });
    component['shiftRange'](1);
    expect(component['scheduleAdvice']()).toBeNull();

    const snackBar = TestBed.inject(MatSnackBar);
    mockScheduleService.proposeSchedule.mockReturnValue(
      of({
        ...sampleSchedule,
        proposedCount: 0,
        blocks: [],
        emptyProposalHint: 'Enable Auto-schedule on a habit first.',
      }),
    );
    component['proposeSchedule']();
    expect(snackBar.open).toHaveBeenCalledWith(
      'Enable Auto-schedule on a habit first.',
      'Close',
      expect.any(Object),
    );
  });

  it('renders unified 7-day time-grid-matrix inside grid scroll body with aligned headers and is-last-col flags', () => {
    const start = component['startDate']();
    const baseParts = start.split('-').map(Number);
    const endDt = new Date(baseParts[0], baseParts[1] - 1, baseParts[2] + 6);
    const end = `${endDt.getFullYear()}-${String(endDt.getMonth() + 1).padStart(2, '0')}-${String(endDt.getDate()).padStart(2, '0')}`;

    mockScheduleService.getSchedule.mockReturnValue(
      of({
        startDate: start,
        endDate: end,
        timeZoneId: 'America/Denver',
        externalEvents: [],
        blocks: [],
        unplacedItems: [],
        proposedCount: 0,
        conflictCount: 0,
      }),
    );

    component['setViewDays'](7);
    component['setViewLayout']('grid');
    fixture.detectChanges();

    const matrix = fixture.nativeElement.querySelector(
      '.time-grid-scroll-body > .time-grid-matrix',
    ) as HTMLElement | null;
    expect(matrix).not.toBeNull();
    expect(matrix?.style.getPropertyValue('--grid-day-count').trim()).toBe('7');

    const headers = Array.from(matrix!.querySelectorAll('.time-grid-day-head')) as HTMLElement[];
    const cols = Array.from(matrix!.querySelectorAll('.grid-day-col')) as HTMLElement[];

    expect(headers.length).toBe(7);
    expect(cols.length).toBe(7);

    for (let i = 0; i < 7; i++) {
      expect(headers[i].getAttribute('data-head-day')).toBe(cols[i].getAttribute('data-day'));
      expect(headers[i].classList.contains('is-last-col')).toBe(i === 6);
      expect(cols[i].classList.contains('is-last-col')).toBe(i === 6);
    }
  });

  it('lays out overlapping multi-calendar events and blocks side-by-side, toggles legend, inspects overlaps, and skips touch drag', () => {
    const start = component['startDate']();
    const parts = start.split('-').map(Number);
    const localStart = new Date(parts[0], parts[1] - 1, parts[2], 9, 0, 0, 0);
    const iso = (minOffset: number) =>
      new Date(localStart.getTime() + minOffset * 60_000).toISOString();

    mockScheduleService.getSchedule.mockReturnValue(
      of({
        startDate: start,
        endDate: start,
        timeZoneId: Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC',
        externalEvents: [
          {
            id: 'ext-work',
            sourceType: 'Ics',
            sourceLabel: 'Work',
            externalCalendarId: 'work',
            title: 'Standup & Review',
            startUtc: iso(0),
            endUtc: iso(60),
            isAllDay: false,
            busyState: 'Busy',
            isCoachOwned: false,
            calendarSourceKey: 'ics:work',
          },
          {
            id: 'ext-wife',
            sourceType: 'Ics',
            sourceLabel: 'Wife',
            externalCalendarId: 'wife',
            title: 'Dentist Pickup',
            startUtc: iso(15),
            endUtc: iso(75),
            isAllDay: false,
            busyState: 'Busy',
            isCoachOwned: false,
            calendarSourceKey: 'ics:wife',
          },
        ],
        blocks: [
          {
            ...sampleSchedule.blocks[0],
            id: 'b-overlap',
            title: 'Focus Sprint',
            localDate: start,
            startUtc: iso(30),
            endUtc: iso(60),
            durationMinutes: 30,
          },
        ],
        unplacedItems: [],
        proposedCount: 1,
        conflictCount: 1,
      }),
    );

    component['setViewDays'](1);
    component['setViewLayout']('grid');
    component['loadSchedule'](false);
    fixture.detectChanges();

    const col = component['gridColumns']()[0];
    expect(col.timedEvents.length).toBe(2);
    expect(col.timedBlocks.length).toBe(1);
    // 3 overlapping items -> 3 equal lanes (~33.33% each) with distinct left offsets and tones
    expect(col.timedEvents[0].toneIndex).not.toBe(col.timedEvents[1].toneIndex);
    const lefts = [
      col.timedEvents[0].leftPct,
      col.timedEvents[1].leftPct,
      col.timedBlocks[0].leftPct,
    ].sort((a, b) => a - b);
    expect(lefts[0]).toBeCloseTo(0, 1);
    expect(lefts[1]).toBeCloseTo(33.33, 1);
    expect(lefts[2]).toBeCloseTo(66.67, 1);

    // Legend toggle hides a source and restores it
    const legendBtn = fixture.nativeElement.querySelector(
      '[data-testid="grid-legend-source-1"] .mdc-evolution-chip__action--primary',
    ) as HTMLElement | null;
    expect(legendBtn).toBeTruthy();
    legendBtn!.click();
    fixture.detectChanges();
    expect(component['gridColumns']()[0].timedEvents.length).toBe(1);
    legendBtn!.click();
    fixture.detectChanges();
    expect(component['gridColumns']()[0].timedEvents.length).toBe(2);

    // Clicking an external event opens ExternalEventDetailDialogComponent
    const dialog = TestBed.inject(MatDialog) as unknown as { open: ReturnType<typeof vi.fn> };
    const extEl = fixture.nativeElement.querySelector(
      '[data-testid="grid-external-ext-work"]',
    ) as HTMLElement | null;
    expect(extEl).toBeTruthy();
    extEl!.click();
    expect(dialog.open).toHaveBeenCalledWith(
      expect.any(Function),
      expect.objectContaining({
        data: expect.objectContaining({
          event: expect.objectContaining({ id: 'ext-work' }),
        }),
      }),
    );

    // Touch pointerdown does NOT activate gridDrag
    const touchEvent = {
      pointerType: 'touch',
      button: 0,
      clientX: 10,
      clientY: 10,
      target: document.createElement('div'),
      preventDefault: vi.fn(),
      stopPropagation: vi.fn(),
    } as unknown as PointerEvent;
    component['onGridBlockPointerDown'](touchEvent, col.timedBlocks[0].block, 570, 30, 'move');
    expect(component['gridDrag']()).toBeNull();
    expect(touchEvent.preventDefault).not.toHaveBeenCalled();

    // Early-hours toggle switches 6 AM..11 PM -> 12 AM..11 PM
    expect(component['gridStartHour']()).toBe(6);
    const earlyToggle = fixture.nativeElement.querySelector(
      '[data-testid="toggle-early-hours-btn"]',
    ) as HTMLButtonElement | null;
    expect(earlyToggle).toBeTruthy();
    earlyToggle!.click();
    fixture.detectChanges();
    expect(component['gridStartHour']()).toBe(0);
  });

  it('surfaces calendar sync warnings with Settings action and keeps normal toast when clean', () => {
    const calendarSvc = TestBed.inject(CalendarService) as unknown as {
      syncNow: ReturnType<typeof vi.fn>;
    };
    const snackBar = TestBed.inject(MatSnackBar) as unknown as {
      open: ReturnType<typeof vi.fn>;
    };
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const action$ = new Subject<void>();
    snackBar.open.mockReturnValue({ onAction: () => action$ });
    calendarSvc.syncNow.mockReturnValue(
      of({
        syncedGoogleEvents: 0,
        syncedIcsEvents: 0,
        conflictsDetected: 0,
        warnings: ['Google Calendar sync warning: invalid_grant'],
        syncedAtUtc: '2027-01-02T01:16:39Z',
      }),
    );

    component['syncCalendars']();
    expect(snackBar.open).toHaveBeenCalledWith(
      expect.stringContaining('invalid_grant'),
      'Settings',
      expect.objectContaining({ duration: 7000 }),
    );

    action$.next();
    expect(navSpy).toHaveBeenCalledWith(['/settings'], { queryParams: { tab: 'calendar' } });

    calendarSvc.syncNow.mockReturnValue(
      of({
        syncedGoogleEvents: 2,
        syncedIcsEvents: 1,
        conflictsDetected: 0,
        warnings: [],
        syncedAtUtc: '2027-01-02T01:16:45Z',
      }),
    );

    component['syncCalendars']();
    expect(snackBar.open).toHaveBeenCalledWith(
      'Synced 3 event(s). 0 conflict(s) detected.',
      'Close',
      expect.objectContaining({ duration: 4000 }),
    );
  });
});
