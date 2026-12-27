import {
  formatHabitCadence,
  getNextHabitOccurrenceDate,
  isHabitScheduledOnDate,
} from './habit-recurrence';

describe('habit-recurrence', () => {
  it('handles Unscheduled habits cleanly', () => {
    const spec = { cadenceType: 'Unscheduled' as const, startDate: '2026-06-01' };
    expect(isHabitScheduledOnDate(spec, new Date(2026, 5, 15))).toBe(false);
    expect(getNextHabitOccurrenceDate(spec, new Date(2026, 5, 15))).toBeNull();
    expect(formatHabitCadence(spec)).toBe('Unscheduled');
  });

  it('evaluates EveryNWeeks using Coach Monday=1..Sunday=64 bitmask', () => {
    // 2026-06-02 is Tuesday; Coach mask: Tue = 1<<1 (2), Thu = 1<<3 (8)
    const spec = {
      cadenceType: 'EveryNWeeks' as const,
      startDate: '2026-06-02',
      recurrenceInterval: 2,
      weekdaysMask: 2 | 8,
    };
    expect(formatHabitCadence(spec)).toBe('Every 2 weeks on Tue, Thu');
    expect(isHabitScheduledOnDate(spec, new Date(2026, 5, 2))).toBe(true);
    expect(isHabitScheduledOnDate(spec, new Date(2026, 5, 4))).toBe(true);
    expect(isHabitScheduledOnDate(spec, new Date(2026, 5, 9))).toBe(false);
    expect(isHabitScheduledOnDate(spec, new Date(2026, 5, 16))).toBe(true);
  });

  it('evaluates Monthly day-of-month, ordinal weekday, and last-day patterns', () => {
    const monthly21 = {
      cadenceType: 'Monthly' as const,
      startDate: '2026-01-01',
      recurrenceInterval: 1,
      recurrenceMonthlyPattern: 'DayOfMonth' as const,
      recurrenceDayOfMonth: 21,
    };
    expect(formatHabitCadence(monthly21)).toBe('Monthly on the 21st');
    expect(isHabitScheduledOnDate(monthly21, new Date(2026, 1, 21))).toBe(true);
    expect(isHabitScheduledOnDate(monthly21, new Date(2026, 1, 22))).toBe(false);

    const secondFri = {
      cadenceType: 'Monthly' as const,
      startDate: '2026-01-01',
      recurrenceInterval: 1,
      recurrenceMonthlyPattern: 'OrdinalWeekday' as const,
      recurrenceMonthlyOrdinal: 'Second' as const,
      recurrenceMonthlyDayType: 'Friday' as const,
    };
    expect(formatHabitCadence(secondFri)).toBe('Monthly on the 2nd Friday');
    expect(isHabitScheduledOnDate(secondFri, new Date(2026, 1, 13))).toBe(true);
    expect(isHabitScheduledOnDate(secondFri, new Date(2026, 1, 6))).toBe(false);

    const lastDay = {
      cadenceType: 'Monthly' as const,
      startDate: '2026-01-01',
      recurrenceInterval: 1,
      recurrenceMonthlyPattern: 'LastDayOfMonth' as const,
    };
    expect(formatHabitCadence(lastDay)).toBe('Monthly on the last day');
    expect(isHabitScheduledOnDate(lastDay, new Date(2026, 1, 28))).toBe(true);
  });

  it('evaluates Yearly patterns with leap-year clamping', () => {
    const feb29 = {
      cadenceType: 'Yearly' as const,
      startDate: '2024-02-29',
      recurrenceInterval: 1,
      recurrenceMonthOfYear: 2,
      recurrenceMonthlyPattern: 'DayOfMonth' as const,
      recurrenceDayOfMonth: 29,
    };
    expect(formatHabitCadence(feb29)).toBe('Yearly on Feb 29');
    expect(isHabitScheduledOnDate(feb29, new Date(2025, 1, 28))).toBe(true);
    expect(isHabitScheduledOnDate(feb29, new Date(2028, 1, 29))).toBe(true);
  });

  it('formats Every weekday (Mon - Fri) and single weekday schedules accurately', () => {
    expect(
      formatHabitCadence({
        cadenceType: 'SpecificWeekdays',
        weekdaysMask: 31,
        startDate: '2026-12-21',
      }),
    ).toBe('Every weekday (Mon - Fri)');

    expect(
      formatHabitCadence({
        cadenceType: 'SpecificWeekdays',
        weekdaysMask: 2, // Tue in Coach mask
        startDate: '2026-12-22',
      }),
    ).toBe('Weekly on Tue');
  });
});
