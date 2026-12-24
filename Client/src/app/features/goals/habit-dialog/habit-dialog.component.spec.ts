import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of, throwError } from 'rxjs';
import { fromDateOnly, fromLocalTime } from '../../../core/api/iso-date';
import type { HabitDto } from '../../../core/models/coach.models';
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

  it('supports SpecificWeekdays bitmask toggling', () => {
    component['form'].controls.cadenceType.setValue('SpecificWeekdays');
    const initial = component['weekdaysMask']();
    component['toggleWeekday'](1);
    expect(component['weekdaysMask']()).not.toBe(initial);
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
});
