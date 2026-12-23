import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { fromDateOnly, fromLocalTime } from '../../../core/api/iso-date';
import { HabitDialogComponent } from './habit-dialog.component';

describe('HabitDialogComponent', () => {
  let fixture: ComponentFixture<HabitDialogComponent>;
  let component: HabitDialogComponent;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    await TestBed.configureTestingModule({
      imports: [HabitDialogComponent],
      providers: [
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MAT_DIALOG_DATA, useValue: {} },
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

    expect(mockDialogRef.close).toHaveBeenCalledWith(
      expect.objectContaining({
        title: 'Cap Caffeine After Noon',
        kind: 'QuitAvoid',
        maxAllowedValue: 2,
        targetUnit: 'cups',
        autoCleanMode: true,
      }),
    );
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

    expect(mockDialogRef.close).toHaveBeenCalledWith(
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
});
