import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';
import { fromDateOnly } from '../../../core/api/iso-date';
import type { CalendarConnectionDto, GoalDto } from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { GoalsService } from '../../../core/services/goals/goals.service';
import { GoalDialogComponent } from './goal-dialog.component';

describe('GoalDialogComponent', () => {
  let fixture: ComponentFixture<GoalDialogComponent>;
  let component: GoalDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn>; disableClose: boolean };
  let mockGoalsService: {
    createGoal: ReturnType<typeof vi.fn>;
    updateGoal: ReturnType<typeof vi.fn>;
    notifyGoalsChanged: ReturnType<typeof vi.fn>;
  };

  const savedGoal = { id: 'goal-1', title: 'Saved Goal' } as GoalDto;

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn(), disableClose: false };
    mockGoalsService = {
      createGoal: vi.fn().mockReturnValue(of(savedGoal)),
      updateGoal: vi.fn().mockReturnValue(of(savedGoal)),
      notifyGoalsChanged: vi.fn(),
    };
    await TestBed.configureTestingModule({
      imports: [GoalDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { lifeAreas: [] } },
        { provide: GoalsService, useValue: mockGoalsService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GoalDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits valid goal form payload', () => {
    component['form'].patchValue({
      title: 'Read 12 Nonfiction Books',
      targetDate: fromDateOnly('2027-06-30'),
      targetValue: 12,
      targetUnit: 'books',
      whyStatement: 'Keep learning all year',
    });
    component['submit']();

    expect(mockGoalsService.createGoal).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Read 12 Nonfiction Books',
        targetDate: '2027-06-30',
        targetValue: 12,
        targetUnit: 'books',
        whyStatement: 'Keep learning all year',
      }),
    );
    expect(mockGoalsService.notifyGoalsChanged).toHaveBeenCalled();
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedGoal);
  });

  it('keeps field explanations hidden by default and toggles individually or all at once', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="goal-help-box-title"]')).toBeNull();

    fixture.nativeElement.querySelector('[data-testid="goal-help-btn-title"]').click();
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="goal-help-box-title"]'),
    ).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="goal-help-box-organization"]'),
    ).toBeNull();

    fixture.nativeElement.querySelector('[data-testid="goal-toggle-all-help-btn"]').click();
    fixture.detectChanges();
    expect(
      fixture.nativeElement.querySelector('[data-testid="goal-help-box-organization"]'),
    ).not.toBeNull();
    expect(component['showAllHelp']()).toBe(true);

    fixture.nativeElement.querySelector('[data-testid="goal-toggle-all-help-btn"]').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="goal-help-box-title"]')).toBeNull();
  });

  it('blocks advancing from Basics without a title and advances once valid', () => {
    expect(component['activeStepIndex']()).toBe(0);
    component['nextStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(0);
    expect(component['form'].controls.title.touched).toBe(true);

    component['form'].controls.title.setValue('Run a 10K');
    component['nextStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(1);

    component['previousStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(0);
  });

  it('submits calendarConflictMode and selected conflictCalendarIds from Calendars step', () => {
    component['form'].controls.title.setValue('Rock Climbing with Wife');
    component['form'].controls.calendarConflictMode.setValue('DefaultPlusAdditional');
    component['toggleCalendarSelection']('google:wife@example.com', true);
    component['submit']();

    expect(mockGoalsService.createGoal).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Rock Climbing with Wife',
        calendarConflictMode: 'DefaultPlusAdditional',
        conflictCalendarIds: ['google:wife@example.com'],
      }),
    );
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedGoal);
  });

  it('keeps dialog open with inline error on failure and closes on successful retry', () => {
    mockGoalsService.createGoal.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: { detail: 'Goal validation failed on server.' },
          }),
      ),
    );

    component['form'].controls.title.setValue('Climb 5.11 outdoors');
    component['submit']();
    fixture.detectChanges();

    expect(mockDialogRef.close).not.toHaveBeenCalled();
    expect(mockDialogRef.disableClose).toBe(false);
    expect(component['form'].controls.title.value).toBe('Climb 5.11 outdoors');
    const errorEl = fixture.nativeElement.querySelector('[data-testid="goal-save-error"]');
    expect(errorEl?.textContent).toContain('Goal validation failed on server.');

    component['submit']();
    fixture.detectChanges();
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedGoal);
  });

  it('defaults Custom calendar reminder to 10, supports presets including 0, clears on None, and validates minutes', () => {
    component['form'].controls.title.setValue('Read 12 books');
    component['form'].controls.calendarReminderMode.setValue('Custom');
    expect(component['form'].controls.calendarReminderMinutes.value).toBe(10);

    component['selectReminderPreset'](0);
    component['submit']();
    expect(mockGoalsService.createGoal).toHaveBeenCalledWith(
      expect.objectContaining({
        calendarReminderMode: 'Custom',
        calendarReminderMinutes: 0,
      }),
    );

    mockGoalsService.createGoal.mockClear();
    component['selectReminderPreset'](15);
    component['submit']();
    expect(mockGoalsService.createGoal).toHaveBeenCalledWith(
      expect.objectContaining({
        calendarReminderMode: 'Custom',
        calendarReminderMinutes: 15,
      }),
    );

    mockGoalsService.createGoal.mockClear();
    component['form'].controls.calendarReminderMinutes.setValue(null);
    component['submit']();
    expect(mockGoalsService.createGoal).not.toHaveBeenCalled();
    expect(component['activeStepIndex']()).toBe(3);

    component['form'].controls.calendarReminderMode.setValue('None');
    component['submit']();
    expect(mockGoalsService.createGoal).toHaveBeenCalledWith(
      expect.objectContaining({
        calendarReminderMode: 'None',
        calendarReminderMinutes: null,
      }),
    );
  });

  it('allows creating and selecting a custom shared Google Calendar with collaborator quick-pick', async () => {
    const mockCalendarService = {
      getStatus: vi.fn().mockReturnValue(
        of({
          id: 'conn-1',
          provider: 'Google',
          isConfiguredOnServer: true,
          isConnected: true,
          accountEmail: 'owner@example.com',
          coachCalendarId: 'coach-cal',
          coachCalendarName: 'Coach',
          selectedReadCalendarIds: ['primary'],
          availableCalendars: [
            {
              id: 'primary',
              summary: 'Personal',
              backgroundColor: null,
              isPrimary: true,
              isCoachCalendar: false,
              accessRole: 'owner',
            },
            {
              id: 'coach-cal',
              summary: 'Coach',
              backgroundColor: null,
              isPrimary: false,
              isCoachCalendar: true,
              accessRole: 'owner',
            },
            {
              id: 'shared-cal-1',
              summary: 'Existing Shared',
              backgroundColor: null,
              isPrimary: false,
              isCoachCalendar: false,
              accessRole: 'writer',
            },
          ],
          lastSyncedAtUtc: null,
          lastError: null,
        } satisfies CalendarConnectionDto),
      ),
      getWritableGoogleCalendars: vi.fn().mockReturnValue(of([])),
      createCustomGoogleCalendar: vi.fn().mockReturnValue(
        of({
          calendar: {
            id: 'new-shared-cal',
            summary: 'Coach — Partner Run',
            backgroundColor: null,
            isPrimary: false,
            isCoachCalendar: false,
            accessRole: 'owner',
          },
          wasShared: true,
          sharedWithEmail: 'partner@example.com',
          shareWarning: null,
        }),
      ),
    };

    const sharedGoal = {
      id: 'goal-shared',
      title: 'Partner Run',
      accessRole: 'Owner',
      sharedMembers: [
        {
          shareId: 's-1',
          userId: 'u-2',
          username: 'alex',
          email: 'partner@example.com',
          role: 'Collaborator',
          status: 'Accepted',
          invitedAt: '2026-12-01T00:00:00Z',
          respondedAtUtc: '2026-12-01T01:00:00Z',
        },
      ],
    } as GoalDto;

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [GoalDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { goal: sharedGoal, lifeAreas: [] } },
        { provide: GoalsService, useValue: mockGoalsService },
        { provide: CalendarService, useValue: mockCalendarService },
      ],
    }).compileComponents();

    const localFixture = TestBed.createComponent(GoalDialogComponent);
    const localComp = localFixture.componentInstance;
    localFixture.detectChanges();

    expect(localComp['writableCalendars']().map((c) => c.id)).toEqual(['shared-cal-1']);

    localComp['toggleCreateCalendarPanel']();
    expect(localComp['createCalendarForm'].controls.summary.value).toBe('Coach — Partner Run');
    localComp['selectShareMemberEmail']('partner@example.com');
    localComp['createAndSelectCalendar']();

    expect(mockCalendarService.createCustomGoogleCalendar).toHaveBeenCalledWith({
      summary: 'Coach — Partner Run',
      shareWithEmail: 'partner@example.com',
      shareRole: 'writer',
      includeInGoalOnlyConflicts: true,
    });
    expect(localComp['form'].controls.targetCalendarId.value).toBe('new-shared-cal');
    expect(localComp['form'].controls.calendarConflictMode.value).toBe('DefaultPlusAdditional');
    expect(localComp['form'].controls.conflictCalendarIds.value).toContain('google:new-shared-cal');

    localComp['submit']();
    expect(mockGoalsService.updateGoal).toHaveBeenCalledWith(
      'goal-shared',
      expect.objectContaining({ targetCalendarId: 'new-shared-cal' }),
    );
  });

  it('keeps Step 4 accessible for collaborators so they can choose a private calendar destination', async () => {
    const collabGoal = {
      id: 'goal-collab',
      title: 'Shared Goal',
      accessRole: 'Collaborator',
      ownerUsername: 'owneruser',
    } as GoalDto;

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [GoalDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { goal: collabGoal, lifeAreas: [] } },
        { provide: GoalsService, useValue: mockGoalsService },
      ],
    }).compileComponents();

    const localFixture = TestBed.createComponent(GoalDialogComponent);
    const localComp = localFixture.componentInstance;
    localFixture.detectChanges();

    expect(localComp['isOwner']).toBe(false);
    expect(localComp['totalSteps']).toBe(4);
    expect(
      localFixture.nativeElement.querySelector('[data-testid="goal-target-calendar-section"]'),
    ).not.toBeNull();
    expect(
      localFixture.nativeElement.querySelector('[data-testid="goal-calendar-mode-select"]'),
    ).toBeNull();
  });
});
