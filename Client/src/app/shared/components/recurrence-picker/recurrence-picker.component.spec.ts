import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { COACH_WEEKDAYS_MASK } from '../../../core/utils/habit-recurrence';
import { HabitRecurrenceValue } from '../../../core/utils/recurrence-presets';
import { RecurrencePickerComponent } from './recurrence-picker.component';

@Component({
  imports: [RecurrencePickerComponent],
  template: `
    <app-recurrence-picker
      [value]="value()"
      [anchorDate]="anchorDate()"
      (valueChange)="onChanged($event)"
    />
  `,
})
class TestHostComponent {
  readonly value = signal<HabitRecurrenceValue>({
    cadenceType: 'Daily',
    weekdaysMask: 127,
    timesPerWeekTarget: null,
    everyNDaysInterval: null,
    recurrenceInterval: null,
    recurrenceDayOfMonth: null,
    recurrenceMonthOfYear: null,
    recurrenceMonthlyPattern: null,
    recurrenceMonthlyOrdinal: null,
    recurrenceMonthlyDayType: null,
  });
  readonly anchorDate = signal<Date | null>(new Date(2026, 1, 24)); // Tue Feb 24, 2026
  readonly emitted: HabitRecurrenceValue[] = [];

  onChanged(next: HabitRecurrenceValue): void {
    this.emitted.push(next);
    this.value.set(next);
  }
}

describe('RecurrencePickerComponent (Coach)', () => {
  let fixture: ComponentFixture<TestHostComponent>;
  let host: TestHostComponent;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TestHostComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(TestHostComponent);
    host = fixture.componentInstance;
    fixture.detectChanges();
  });

  function getPicker(): RecurrencePickerComponent {
    return fixture.debugElement.children[0].componentInstance as RecurrencePickerComponent;
  }

  it('shows fourth and last options for Feb 24, 2026 and only last for Dec 29, 2026', () => {
    const picker = getPicker();
    expect(picker['presetOptions']().map((o) => o.label)).toEqual([
      'Does not repeat',
      'Daily',
      'Weekly on Tuesday',
      'Monthly on the fourth Tuesday',
      'Monthly on the last Tuesday',
      'Monthly on the 24th',
      'Every weekday (Mon - Fri)',
      'X times per week (flexible)',
      'Custom...',
    ]);

    host.anchorDate.set(new Date(2026, 11, 29));
    fixture.detectChanges();
    const dec29Labels = picker['presetOptions']().map((o) => o.label);
    expect(dec29Labels).toContain('Monthly on the last Tuesday');
    expect(dec29Labels.some((l) => l.includes('fourth'))).toBe(false);
  });

  it('keeps Custom panel open during live edits and maps Sun-Sat pills to Coach bitmask', () => {
    const picker = getPicker();
    picker['onPresetSelected']('custom');
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('[data-testid="habit-recurrence-custom-panel"]'),
    ).toBeTruthy();
    expect(picker['customFields']().unit).toBe('week');
    expect(host.value().weekdaysMask).toBe(2);

    // Change to 1 day (Daily cadence under the hood, yet panel stays in Custom!)
    picker['onCustomUnitChanged']('day');
    fixture.detectChanges();
    picker['onCustomIntervalChanged'](1);
    fixture.detectChanges();
    expect(picker['selectedPreset']()).toBe('custom');
    expect(host.value().cadenceType).toBe('Daily');

    // Switch to 2 weeks and toggle Sunday (bit 64 in Coach!) alongside Tuesday (bit 2)
    picker['onCustomUnitChanged']('week');
    fixture.detectChanges();
    picker['onCustomIntervalChanged'](2);
    fixture.detectChanges();

    const sunBtn = fixture.nativeElement.querySelector(
      '[data-testid="habit-recurrence-weekday-0"] button',
    ) as HTMLButtonElement;
    expect(sunBtn.getAttribute('aria-label')).toBe('Sunday');

    // Cannot deselect the last remaining weekday (Tuesday = bit 2)
    picker['toggleWeekday'](2);
    fixture.detectChanges();
    expect(host.value().weekdaysMask).toBe(2);

    // Toggle Sunday (64) on -> mask becomes 66
    sunBtn.click();
    fixture.detectChanges();
    expect(host.value().cadenceType).toBe('EveryNWeeks');
    expect(host.value().recurrenceInterval).toBe(2);
    expect(host.value().weekdaysMask).toBe(66);
    expect(picker['triggerLabel']()).toBe('Every 2 weeks on Tue, Sun');
  });

  it('updates date-anchored preset when anchorDate changes and maps Does not repeat to Unscheduled', () => {
    const picker = getPicker();
    picker['onPresetSelected']('weekly_on_day');
    fixture.detectChanges();
    expect(host.value().weekdaysMask).toBe(2); // Tuesday

    // Move anchor date to Thursday Feb 26 -> Coach Thursday bit = 8
    host.anchorDate.set(new Date(2026, 1, 26));
    fixture.detectChanges();
    expect(host.value().weekdaysMask).toBe(8);
    expect(picker['triggerLabel']()).toBe('Weekly on Thursday');

    picker['onPresetSelected']('weekdays');
    fixture.detectChanges();
    expect(host.value().weekdaysMask).toBe(COACH_WEEKDAYS_MASK);

    picker['onPresetSelected']('none');
    fixture.detectChanges();
    expect(host.value().cadenceType).toBe('Unscheduled');
  });
});
