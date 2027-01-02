import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';
import { fromDateOnly, fromLocalTime } from '../../../core/api/iso-date';
import type { CalendarConnectionDto, HabitDto } from '../../../core/models/coach.models';
import { CalendarService } from '../../../core/services/calendar/calendar.service';
import { HabitsService } from '../../../core/services/habits/habits.service';
import { HabitDialogComponent } from './habit-dialog.component';

describe('HabitDialogComponent', () => {
  let fixture: ComponentFixture<HabitDialogComponent>;
  let component: HabitDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn>; disableClose: boolean };
  let mockHabitsService: {
    createHabit: ReturnType<typeof vi.fn>;
    updateHabit: ReturnType<typeof vi.fn>;
    notifyHabitsChanged: ReturnType<typeof vi.fn>;
  };

  const savedHabit = { id: 'hab-1', title: 'Saved Habit' } as HabitDto;

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn(), disableClose: false };
    mockHabitsService = {
      createHabit: vi.fn().mockReturnValue(of(savedHabit)),
      updateHabit: vi.fn().mockReturnValue(of(savedHabit)),
      notifyHabitsChanged: vi.fn(),
    };
    await TestBed.configureTestingModule({
      imports: [HabitDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: {} },
        { provide: HabitsService, useValue: mockHabitsService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(HabitDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits QuitAvoid habit with daily cap and autoCleanMode', () => {
    component['form'].patchValue({
      title: 'Cap Caffeine After Noon',
      kind: 'QuitAvoid',
      maxAllowedValue: 2,
      targetUnit: 'cups',
      autoCleanMode: true,
    });
    component['submit']();

    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Cap Caffeine After Noon',
        kind: 'QuitAvoid',
        maxAllowedValue: 2,
        targetUnit: 'cups',
        autoCleanMode: true,
      }),
    );
    expect(mockHabitsService.notifyHabitsChanged).toHaveBeenCalled();
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedHabit);
  });

  it('supports Google Calendar presets including Every weekday, Weekly on day, and Does not repeat', () => {
    component['onRecurrenceChange']({
      cadenceType: 'SpecificWeekdays',
      weekdaysMask: 31, // Mon-Fri
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: null,
      recurrenceDayOfMonth: null,
      recurrenceMonthOfYear: null,
      recurrenceMonthlyPattern: null,
      recurrenceMonthlyOrdinal: null,
      recurrenceMonthlyDayType: null,
    });
    expect(component['cadencePreviewText']()).toContain('Every weekday (Mon - Fri)');

    component['onRecurrenceChange']({
      cadenceType: 'SpecificWeekdays',
      weekdaysMask: 2, // Tue in Coach bitmask
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: null,
      recurrenceDayOfMonth: null,
      recurrenceMonthOfYear: null,
      recurrenceMonthlyPattern: null,
      recurrenceMonthlyOrdinal: null,
      recurrenceMonthlyDayType: null,
    });
    expect(component['cadencePreviewText']()).toContain('Weekly on Tue');
  });

  it('keeps field explanations hidden by default and toggles individually or all at once', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="help-box-title"]')).toBeNull();

    fixture.nativeElement.querySelector('[data-testid="help-btn-title"]').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="help-box-title"]')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="help-box-kind"]')).toBeNull();

    fixture.nativeElement.querySelector('[data-testid="habit-toggle-all-help-btn"]').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="help-box-kind"]')).not.toBeNull();
    expect(component['showAllHelp']()).toBe(true);

    fixture.nativeElement.querySelector('[data-testid="habit-toggle-all-help-btn"]').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="help-box-title"]')).toBeNull();
  });

  it('blocks advancing from Basics without a title and advances once valid', () => {
    expect(component['activeStepIndex']()).toBe(0);
    component['nextStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(0);
    expect(component['form'].controls.title.touched).toBe(true);

    component['form'].controls.title.setValue('Read 15 pages');
    component['nextStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(1);

    component['previousStep']();
    fixture.detectChanges();
    expect(component['activeStepIndex']()).toBe(0);
  });

  it('serializes Datepicker startDate, multiple Timepicker windows, validates range, and renders textareas', () => {
    component['addPreferredWindow']();
    component['preferredWindowsArray'].at(0).patchValue({
      startLocal: fromLocalTime('06:30'),
      endLocal: fromLocalTime('08:00'),
    });
    component['preferredWindowsArray'].at(1).patchValue({
      startLocal: fromLocalTime('21:30'),
      endLocal: fromLocalTime('21:00'),
    });
    component['form'].patchValue({
      title: 'Evening Walk',
      startDate: fromDateOnly('2026-12-20'),
      cueText: 'Right after dinner',
      ifThenPlan: 'If raining, walk indoors for 10 minutes',
      whyStatement: 'Unwind without screens',
    });

    component['submit']();
    expect(component['windowError']()).toContain('after start');
    expect(mockDialogRef.close).not.toHaveBeenCalled();

    component['preferredWindowsArray'].at(1).patchValue({
      startLocal: fromLocalTime('21:00'),
      endLocal: fromLocalTime('22:30'),
    });
    component['submit']();

    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Evening Walk',
        startDate: '2026-12-20',
        preferredWindowStartLocal: '06:30',
        preferredWindowEndLocal: '08:00',
        preferredWindows: [
          { startLocal: '06:30', endLocal: '08:00' },
          { startLocal: '21:00', endLocal: '22:30' },
        ],
        cueText: 'Right after dinner',
        ifThenPlan: 'If raining, walk indoors for 10 minutes',
        whyStatement: 'Unwind without screens',
      }),
    );
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedHabit);

    expect(
      fixture.nativeElement.querySelector('textarea[formcontrolname="cueText"]'),
    ).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('textarea[formcontrolname="ifThenPlan"]'),
    ).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('textarea[formcontrolname="whyStatement"]'),
    ).not.toBeNull();
  });

  it('keeps dialog open with inline error on failure, normalizes cleared bufferMinutes, and retries', () => {
    mockHabitsService.createHabit.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: {
              title: 'One or more validation errors occurred.',
              errors: {
                request: ['The request field is required.'],
                '$.bufferMinutes': ['BufferMinutes must be between 0 and 60.'],
              },
            },
          }),
      ),
    );

    component['form'].patchValue({
      title: 'Nightly Prayer & Scripture Study',
      bufferMinutes: null as unknown as number,
    });
    component['submit']();
    fixture.detectChanges();

    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Nightly Prayer & Scripture Study',
        bufferMinutes: 0,
      }),
    );
    expect(mockDialogRef.close).not.toHaveBeenCalled();
    expect(mockDialogRef.disableClose).toBe(false);
    expect(component['form'].controls.title.value).toBe('Nightly Prayer & Scripture Study');
    const errorEl = fixture.nativeElement.querySelector('[data-testid="habit-save-error"]');
    expect(errorEl?.textContent).toContain('BufferMinutes must be between 0 and 60.');

    component['submit']();
    fixture.detectChanges();
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedHabit);
  });

  it('defaults to inherit calendar scoping and submits per-habit calendar overrides when configured', () => {
    component['calendarSources'].set([
      {
        key: 'google:primary',
        label: 'Personal',
        sourceType: 'Google',
        isDefaultConflictSource: true,
        isPrimary: true,
      },
      {
        key: 'google:wife@example.com',
        label: 'Spouse',
        sourceType: 'Google',
        isDefaultConflictSource: false,
        isPrimary: false,
      },
    ]);

    component['form'].controls.title.setValue('Morning Run');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Morning Run',
        calendarConflictMode: null,
        conflictCalendarIds: [],
      }),
    );

    mockHabitsService.createHabit.mockClear();
    component['form'].controls.title.setValue('Nightly Prayer');
    component['form'].controls.calendarConflictMode.setValue('DefaultPlusAdditional');
    component['toggleCalendarSelection']('google:wife@example.com', true);
    fixture.detectChanges();
    expect(component['additionalSelectableSources']().map((s) => s.key)).toEqual([
      'google:wife@example.com',
    ]);

    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Nightly Prayer',
        calendarConflictMode: 'DefaultPlusAdditional',
        conflictCalendarIds: ['google:wife@example.com'],
      }),
    );
    expect(mockDialogRef.close).toHaveBeenCalledWith(savedHabit);
  });

  it('formats linked goal reminder summary, supports 0 and custom minutes, None override, and validation', () => {
    expect(
      component['formatGoalReminderSummary']({
        calendarReminderMode: 'Custom',
        calendarReminderMinutes: 0,
      } as never),
    ).toBe('at start');
    expect(
      component['formatGoalReminderSummary']({
        calendarReminderMode: 'Custom',
        calendarReminderMinutes: 25,
      } as never),
    ).toBe('25 min before');
    expect(
      component['formatGoalReminderSummary']({
        calendarReminderMode: 'None',
        calendarReminderMinutes: null,
      } as never),
    ).toBe('no reminder');
    expect(
      component['formatGoalReminderSummary']({
        calendarReminderMode: 'Default',
        calendarReminderMinutes: null,
      } as never),
    ).toBe('calendar default');

    component['form'].controls.title.setValue('Stretch');
    expect(component['form'].controls.calendarReminderMode.value).toBe('Inherit');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        calendarReminderMode: null,
        calendarReminderMinutes: null,
      }),
    );

    mockHabitsService.createHabit.mockClear();
    component['form'].controls.calendarReminderMode.setValue('Custom');
    expect(component['form'].controls.calendarReminderMinutes.value).toBe(10);

    component['selectReminderPreset'](0);
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        calendarReminderMode: 'Custom',
        calendarReminderMinutes: 0,
      }),
    );

    mockHabitsService.createHabit.mockClear();
    component['form'].controls.calendarReminderMinutes.setValue(40321);
    component['submit']();
    expect(mockHabitsService.createHabit).not.toHaveBeenCalled();
    expect(component['activeStepIndex']()).toBe(3);

    component['form'].controls.calendarReminderMode.setValue('None');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        calendarReminderMode: 'None',
        calendarReminderMinutes: null,
      }),
    );
  });

  it('supports Unscheduled checkbox habits and disables auto-scheduling', () => {
    component['onRecurrenceChange']({
      cadenceType: 'Unscheduled',
      weekdaysMask: null,
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: null,
      recurrenceDayOfMonth: null,
      recurrenceMonthOfYear: null,
      recurrenceMonthlyPattern: null,
      recurrenceMonthlyOrdinal: null,
      recurrenceMonthlyDayType: null,
    });
    component['form'].patchValue({
      title: 'Take Vitamins',
      autoScheduleEnabled: true,
    });
    component['form'].controls.cadenceType.setValue('Unscheduled');
    expect(component['cadencePreviewText']()).toContain('optional daily checkbox');

    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Take Vitamins',
        cadenceType: 'Unscheduled',
        autoScheduleEnabled: false,
        recurrenceInterval: null,
      }),
    );
  });

  it('supports EveryNWeeks, Monthly ordinal weekday, Monthly day-of-month, and Yearly cadences', () => {
    // Every 2 weeks on Tue & Thu (Coach mask: Tue=2, Thu=8 => 10)
    component['form'].patchValue({
      title: 'Biweekly Vacuum',
    });
    component['onRecurrenceChange']({
      cadenceType: 'EveryNWeeks',
      weekdaysMask: 10,
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: 2,
      recurrenceDayOfMonth: null,
      recurrenceMonthOfYear: null,
      recurrenceMonthlyPattern: null,
      recurrenceMonthlyOrdinal: null,
      recurrenceMonthlyDayType: null,
    });
    expect(component['cadencePreviewText']()).toContain('Every 2 weeks on Tue, Thu');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        cadenceType: 'EveryNWeeks',
        recurrenceInterval: 2,
        weekdaysMask: 10,
      }),
    );

    // Monthly on the 2nd Friday
    mockHabitsService.createHabit.mockClear();
    component['form'].patchValue({
      title: 'Budget Review',
    });
    component['onRecurrenceChange']({
      cadenceType: 'Monthly',
      weekdaysMask: 127,
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: 1,
      recurrenceDayOfMonth: null,
      recurrenceMonthOfYear: null,
      recurrenceMonthlyPattern: 'OrdinalWeekday',
      recurrenceMonthlyOrdinal: 'Second',
      recurrenceMonthlyDayType: 'Friday',
    });
    expect(component['cadencePreviewText']()).toContain('Monthly on the 2nd Friday');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        cadenceType: 'Monthly',
        recurrenceInterval: 1,
        recurrenceMonthlyPattern: 'OrdinalWeekday',
        recurrenceMonthlyOrdinal: 'Second',
        recurrenceMonthlyDayType: 'Friday',
        recurrenceDayOfMonth: null,
      }),
    );

    // Monthly on the 21st
    mockHabitsService.createHabit.mockClear();
    component['form'].patchValue({
      title: 'Pay Rent',
    });
    component['onRecurrenceChange']({
      cadenceType: 'Monthly',
      weekdaysMask: 127,
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: 1,
      recurrenceDayOfMonth: 21,
      recurrenceMonthOfYear: null,
      recurrenceMonthlyPattern: 'DayOfMonth',
      recurrenceMonthlyOrdinal: null,
      recurrenceMonthlyDayType: null,
    });
    expect(component['cadencePreviewText']()).toContain('Monthly on the 21st');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        cadenceType: 'Monthly',
        recurrenceMonthlyPattern: 'DayOfMonth',
        recurrenceDayOfMonth: 21,
      }),
    );

    // Yearly on the last day of December
    mockHabitsService.createHabit.mockClear();
    component['form'].patchValue({
      title: 'Annual Reflection',
    });
    component['onRecurrenceChange']({
      cadenceType: 'Yearly',
      weekdaysMask: 127,
      timesPerWeekTarget: null,
      everyNDaysInterval: null,
      recurrenceInterval: 1,
      recurrenceDayOfMonth: null,
      recurrenceMonthOfYear: 12,
      recurrenceMonthlyPattern: 'LastDayOfMonth',
      recurrenceMonthlyOrdinal: null,
      recurrenceMonthlyDayType: null,
    });
    expect(component['cadencePreviewText']()).toContain('Yearly on the last day of Dec');
    component['submit']();
    expect(mockHabitsService.createHabit).toHaveBeenCalledWith(
      expect.objectContaining({
        cadenceType: 'Yearly',
        recurrenceMonthOfYear: 12,
        recurrenceMonthlyPattern: 'LastDayOfMonth',
      }),
    );
  });

  it('allows standalone and shared habits to select or create custom Google Calendars', async () => {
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
      getConflictSources: vi.fn().mockReturnValue(of([])),
      getWritableGoogleCalendars: vi.fn().mockReturnValue(of([])),
      createCustomGoogleCalendar: vi.fn().mockReturnValue(
        of({
          calendar: {
            id: 'new-habit-cal',
            summary: 'Coach — Daily Walk',
            backgroundColor: null,
            isPrimary: false,
            isCoachCalendar: false,
            accessRole: 'owner',
          },
          wasShared: true,
          sharedWithEmail: 'buddy@example.com',
          shareWarning: null,
        }),
      ),
    };

    const sharedHabit = {
      id: 'hab-shared',
      title: 'Daily Walk',
      cadenceType: 'Daily',
      accessRole: 'Owner',
      sharedMembers: [
        {
          shareId: 'hs-1',
          userId: 'u-2',
          username: 'alex',
          email: 'buddy@example.com',
          role: 'Collaborator',
          status: 'Accepted',
          invitedAt: '2026-12-01T00:00:00Z',
          respondedAtUtc: '2026-12-01T01:00:00Z',
        },
      ],
    } as HabitDto;

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [HabitDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { habit: sharedHabit } },
        { provide: HabitsService, useValue: mockHabitsService },
        { provide: CalendarService, useValue: mockCalendarService },
      ],
    }).compileComponents();

    const localFixture = TestBed.createComponent(HabitDialogComponent);
    const localComp = localFixture.componentInstance;
    localFixture.detectChanges();

    expect(localComp['writableCalendars']().map((c) => c.id)).toEqual(['shared-cal-1']);

    localComp['toggleCreateCalendarPanel']();
    expect(localComp['createCalendarForm'].controls.summary.value).toBe('Coach — Daily Walk');
    localComp['selectShareMemberEmail']('buddy@example.com');
    localComp['createAndSelectCalendar']();

    expect(mockCalendarService.createCustomGoogleCalendar).toHaveBeenCalledWith({
      summary: 'Coach — Daily Walk',
      shareWithEmail: 'buddy@example.com',
      shareRole: 'writer',
      includeInGoalOnlyConflicts: true,
    });
    expect(localComp['form'].controls.targetCalendarId.value).toBe('new-habit-cal');
    expect(localComp['form'].controls.calendarConflictMode.value).toBe('DefaultPlusAdditional');
    expect(localComp['form'].controls.conflictCalendarIds.value).toContain('google:new-habit-cal');

    localComp['submit']();
    expect(mockHabitsService.updateHabit).toHaveBeenCalledWith(
      'hab-shared',
      expect.objectContaining({ targetCalendarId: 'new-habit-cal' }),
    );
  });

  it('allows habit collaborators to view and set their private target calendar destination', async () => {
    const collabHabit = {
      id: 'hab-collab',
      title: 'Shared Walk',
      cadenceType: 'Daily',
      accessRole: 'Collaborator',
      ownerUsername: 'owneruser',
    } as HabitDto;

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [HabitDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: { habit: collabHabit } },
        { provide: HabitsService, useValue: mockHabitsService },
      ],
    }).compileComponents();

    const localFixture = TestBed.createComponent(HabitDialogComponent);
    const localComp = localFixture.componentInstance;
    localFixture.detectChanges();

    expect(localComp['isOwner']).toBe(false);
    expect(
      localFixture.nativeElement.querySelector('[data-testid="habit-target-calendar-section"]'),
    ).not.toBeNull();
    expect(
      localFixture.nativeElement.querySelector('[data-testid="habit-calendar-mode-select"]'),
    ).toBeNull();
  });
});
