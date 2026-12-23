import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { DayScheduleDto } from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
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

    await TestBed.configureTestingModule({
      imports: [SchedulePlannerComponent],
      providers: [
        provideRouter([]),
        { provide: ScheduleService, useValue: mockScheduleService },
        { provide: CalendarService, useValue: { syncNow: vi.fn().mockReturnValue(of({})) } },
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
});
