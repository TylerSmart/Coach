import { COACH_WEEKDAYS_MASK } from './habit-recurrence';
import {
  HabitRecurrenceValue,
  applyHabitMonthlySubOption,
  buildHabitMonthlySubOptions,
  buildHabitRecurrencePresetOptions,
  buildHabitScheduleForPreset,
  buildHabitValueFromCustom,
  computeAnchorDateRecurrenceInfo,
  matchHabitMonthlySubOption,
  matchHabitPresetForSchedule,
  resolveCustomHabitFields,
} from './recurrence-presets';

describe('recurrence-presets (Coach)', () => {
  it('shows fourth and last weekday options accurately for 2026-02-24, 2026-12-22, 2026-12-27, 2026-12-29, and 2028-02-29', () => {
    // 2026-02-24: 4th AND last Tuesday
    const feb24Opts = buildHabitRecurrencePresetOptions(new Date(2026, 1, 24));
    expect(feb24Opts.map((o) => o.label)).toEqual([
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

    // 2026-12-22: 4th Tuesday only (Dec 29 is 5th)
    const dec22Opts = buildHabitRecurrencePresetOptions(new Date(2026, 11, 22));
    expect(dec22Opts.some((o) => o.label === 'Monthly on the fourth Tuesday')).toBe(true);
    expect(dec22Opts.some((o) => o.label === 'Monthly on the last Tuesday')).toBe(false);

    // 2026-12-27: 4th AND last Sunday
    const dec27Opts = buildHabitRecurrencePresetOptions(new Date(2026, 11, 27));
    expect(dec27Opts.some((o) => o.label === 'Monthly on the fourth Sunday')).toBe(true);
    expect(dec27Opts.some((o) => o.label === 'Monthly on the last Sunday')).toBe(true);

    // 2026-12-29: 5th/last Tuesday only (never fourth/fifth)
    const dec29Opts = buildHabitRecurrencePresetOptions(new Date(2026, 11, 29));
    expect(dec29Opts.some((o) => o.label === 'Monthly on the last Tuesday')).toBe(true);
    expect(dec29Opts.some((o) => o.label.includes('fourth'))).toBe(false);
    expect(dec29Opts.some((o) => o.label.includes('fifth'))).toBe(false);

    // Leap day 2028-02-29: 5th/last Tuesday
    const feb29Opts = buildHabitRecurrencePresetOptions(new Date(2028, 1, 29));
    expect(feb29Opts.some((o) => o.label === 'Monthly on the last Tuesday')).toBe(true);
    expect(feb29Opts.some((o) => o.label === 'Monthly on the 29th')).toBe(true);
    expect(feb29Opts.some((o) => o.label.includes('fourth'))).toBe(false);
  });

  it('maps Sun-Sat pills to Coach Mon=1..Sun=64 bitmask and round-trips presets', () => {
    // Tue Feb 24, 2026 -> Coach Tuesday bit is 1 << 1 = 2; Sunday bit is 1 << 6 = 64
    const anchor = new Date(2026, 1, 24);
    const info = computeAnchorDateRecurrenceInfo(anchor);
    expect(info.weekdayBit).toBe(2);

    const sunInfo = computeAnchorDateRecurrenceInfo(new Date(2026, 11, 27));
    expect(sunInfo.weekdayBit).toBe(64);

    const noneVal = buildHabitScheduleForPreset('none', anchor);
    expect(noneVal.cadenceType).toBe('Unscheduled');
    expect(matchHabitPresetForSchedule(noneVal, anchor)).toBe('none');

    const weeklyVal = buildHabitScheduleForPreset('weekly_on_day', anchor);
    expect(weeklyVal.cadenceType).toBe('SpecificWeekdays');
    expect(weeklyVal.weekdaysMask).toBe(2);
    expect(matchHabitPresetForSchedule(weeklyVal, anchor)).toBe('weekly_on_day');

    const fourthVal = buildHabitScheduleForPreset('monthly_ordinal_nth', anchor);
    expect(fourthVal.cadenceType).toBe('Monthly');
    expect(fourthVal.recurrenceMonthlyOrdinal).toBe('Fourth');
    expect(fourthVal.recurrenceMonthlyDayType).toBe('Tuesday');
    expect(matchHabitPresetForSchedule(fourthVal, anchor)).toBe('monthly_ordinal_nth');

    const lastVal = buildHabitScheduleForPreset('monthly_ordinal_last', anchor);
    expect(lastVal.recurrenceMonthlyOrdinal).toBe('Last');
    expect(matchHabitPresetForSchedule(lastVal, anchor)).toBe('monthly_ordinal_last');

    const domVal = buildHabitScheduleForPreset('monthly_day_of_month', anchor);
    expect(domVal.recurrenceDayOfMonth).toBe(24);
    expect(matchHabitPresetForSchedule(domVal, anchor)).toBe('monthly_day_of_month');

    const weekdaysVal = buildHabitScheduleForPreset('weekdays', anchor);
    expect(weekdaysVal.weekdaysMask).toBe(COACH_WEEKDAYS_MASK);
    expect(matchHabitPresetForSchedule(weekdaysVal, anchor)).toBe('weekdays');

    const timesVal = buildHabitScheduleForPreset('times_per_week', anchor);
    expect(timesVal.cadenceType).toBe('TimesPerWeek');
    expect(timesVal.timesPerWeekTarget).toBe(3);
    expect(matchHabitPresetForSchedule(timesVal, anchor)).toBe('times_per_week');
  });

  it('maps Custom day/week/month/year units to Coach cadences and monthly sub-options', () => {
    const anchor = new Date(2026, 1, 24);
    const subOpts = buildHabitMonthlySubOptions(anchor, 'Monthly');
    expect(subOpts.map((o) => o.label)).toEqual([
      'Monthly on day 24',
      'Monthly on the fourth Tuesday',
      'Monthly on the last Tuesday',
      'Monthly on the last day',
      'Monthly on another day...',
      'Monthly on another weekday...',
    ]);

    // Custom 3 days -> EveryNDays
    const every3Days = buildHabitValueFromCustom(
      {
        unit: 'day',
        interval: 3,
        weekdaysMask: 2,
        monthOfYear: 2,
        dayOfMonth: 24,
        monthlyPattern: 'DayOfMonth',
        monthlyOrdinal: 'Fourth',
        monthlyDayType: 'Tuesday',
      },
      anchor,
    );
    expect(every3Days.cadenceType).toBe('EveryNDays');
    expect(every3Days.everyNDaysInterval).toBe(3);
    expect(resolveCustomHabitFields(every3Days, anchor).unit).toBe('day');
    expect(resolveCustomHabitFields(every3Days, anchor).interval).toBe(3);

    // Custom 2 weeks on Sun(64) + Tue(2) = 66 -> EveryNWeeks
    const biweeklySunTue = buildHabitValueFromCustom(
      {
        unit: 'week',
        interval: 2,
        weekdaysMask: 66,
        monthOfYear: 2,
        dayOfMonth: 24,
        monthlyPattern: 'DayOfMonth',
        monthlyOrdinal: 'Fourth',
        monthlyDayType: 'Tuesday',
      },
      anchor,
    );
    expect(biweeklySunTue.cadenceType).toBe('EveryNWeeks');
    expect(biweeklySunTue.recurrenceInterval).toBe(2);
    expect(biweeklySunTue.weekdaysMask).toBe(66);
    expect(matchHabitPresetForSchedule(biweeklySunTue, anchor)).toBe('custom');

    // Custom monthly 2nd Friday
    const monthlyFields = applyHabitMonthlySubOption(
      'custom_weekday',
      anchor,
      resolveCustomHabitFields(biweeklySunTue, anchor),
    );
    const secondFridayHabit: HabitRecurrenceValue = buildHabitValueFromCustom(
      {
        ...monthlyFields,
        unit: 'month',
        interval: 1,
        monthlyOrdinal: 'Second',
        monthlyDayType: 'Friday',
      },
      anchor,
    );
    expect(secondFridayHabit.cadenceType).toBe('Monthly');
    expect(secondFridayHabit.recurrenceMonthlyOrdinal).toBe('Second');
    expect(secondFridayHabit.recurrenceMonthlyDayType).toBe('Friday');
    expect(matchHabitMonthlySubOption(secondFridayHabit, anchor)).toBe('custom_weekday');
  });
});
