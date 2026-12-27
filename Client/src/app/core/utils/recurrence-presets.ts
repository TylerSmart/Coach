import {
  HabitCadenceType,
  RecurrenceMonthlyDayType,
  RecurrenceMonthlyOrdinal,
  RecurrenceMonthlyPattern,
} from '../models/coach.models';
import {
  COACH_SUNDAY_FIRST_WEEKDAYS,
  COACH_WEEKDAYS_MASK,
  formatHabitCadence,
  formatOrdinalNumber,
} from './habit-recurrence';

export interface HabitRecurrenceValue {
  readonly cadenceType: HabitCadenceType;
  readonly weekdaysMask: number | null;
  readonly timesPerWeekTarget: number | null;
  readonly everyNDaysInterval: number | null;
  readonly recurrenceInterval: number | null;
  readonly recurrenceDayOfMonth: number | null;
  readonly recurrenceMonthOfYear: number | null;
  readonly recurrenceMonthlyPattern: RecurrenceMonthlyPattern | null;
  readonly recurrenceMonthlyOrdinal: RecurrenceMonthlyOrdinal | null;
  readonly recurrenceMonthlyDayType: RecurrenceMonthlyDayType | null;
}

export type HabitRecurrencePresetKey =
  | 'none'
  | 'daily'
  | 'weekly_on_day'
  | 'monthly_ordinal_nth'
  | 'monthly_ordinal_last'
  | 'monthly_day_of_month'
  | 'weekdays'
  | 'times_per_week'
  | 'custom';

export interface HabitRecurrencePresetOption {
  readonly key: HabitRecurrencePresetKey;
  readonly label: string;
}

export type CustomHabitUnit = 'day' | 'week' | 'month' | 'year';

export type HabitMonthlySubOptionKey =
  | 'anchor_day'
  | 'anchor_ordinal_nth'
  | 'anchor_ordinal_last'
  | 'last_day'
  | 'custom_day'
  | 'custom_weekday';

export interface HabitMonthlySubOption {
  readonly key: HabitMonthlySubOptionKey;
  readonly label: string;
}

export interface CustomHabitFields {
  readonly unit: CustomHabitUnit;
  readonly interval: number;
  readonly weekdaysMask: number;
  readonly monthOfYear: number;
  readonly dayOfMonth: number | null;
  readonly monthlyPattern: RecurrenceMonthlyPattern;
  readonly monthlyOrdinal: RecurrenceMonthlyOrdinal;
  readonly monthlyDayType: RecurrenceMonthlyDayType;
}

export interface AnchorDateHabitRecurrenceInfo {
  readonly date: Date;
  readonly jsDay: number;
  readonly dayOfWeekFull: RecurrenceMonthlyDayType;
  readonly weekdayBit: number;
  readonly dayOfMonth: number;
  readonly dayOfMonthOrdinal: string;
  readonly monthOfYear: number;
  readonly daysInMonth: number;
  readonly weekIndex: number;
  readonly nthOrdinal: RecurrenceMonthlyOrdinal | null;
  readonly nthOrdinalWord: string | null;
  readonly isLastWeekdayOfMonth: boolean;
}

const ORDINAL_ENUMS: readonly (RecurrenceMonthlyOrdinal | null)[] = [
  null,
  'First',
  'Second',
  'Third',
  'Fourth',
];

const ORDINAL_WORDS: readonly (string | null)[] = [null, 'first', 'second', 'third', 'fourth'];

export const CUSTOM_UNIT_MAX_INTERVAL: Record<CustomHabitUnit, number> = {
  day: 365,
  week: 52,
  month: 24,
  year: 10,
};

export function computeAnchorDateRecurrenceInfo(
  anchorDate?: Date | null,
): AnchorDateHabitRecurrenceInfo {
  const source = anchorDate && !Number.isNaN(anchorDate.getTime()) ? anchorDate : new Date();
  const date = new Date(source.getFullYear(), source.getMonth(), source.getDate());
  const jsDay = date.getDay();
  const weekdayOpt =
    COACH_SUNDAY_FIRST_WEEKDAYS.find((d) => d.jsDay === jsDay) ?? COACH_SUNDAY_FIRST_WEEKDAYS[0];
  const dayOfMonth = date.getDate();
  const monthOfYear = date.getMonth() + 1;
  const daysInMonth = new Date(date.getFullYear(), monthOfYear, 0).getDate();
  const weekIndex = Math.floor((dayOfMonth - 1) / 7) + 1;
  const isLastWeekdayOfMonth = dayOfMonth + 7 > daysInMonth;
  const nthOrdinal = weekIndex <= 4 ? (ORDINAL_ENUMS[weekIndex] ?? null) : null;
  const nthOrdinalWord = weekIndex <= 4 ? (ORDINAL_WORDS[weekIndex] ?? null) : null;

  return {
    date,
    jsDay,
    dayOfWeekFull: weekdayOpt.full as RecurrenceMonthlyDayType,
    weekdayBit: weekdayOpt.bit,
    dayOfMonth,
    dayOfMonthOrdinal: formatOrdinalNumber(dayOfMonth),
    monthOfYear,
    daysInMonth,
    weekIndex,
    nthOrdinal,
    nthOrdinalWord,
    isLastWeekdayOfMonth,
  };
}

export function buildHabitRecurrencePresetOptions(
  anchorDate?: Date | null,
): readonly HabitRecurrencePresetOption[] {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);
  const options: HabitRecurrencePresetOption[] = [
    { key: 'none', label: 'Does not repeat' },
    { key: 'daily', label: 'Daily' },
    { key: 'weekly_on_day', label: `Weekly on ${info.dayOfWeekFull}` },
  ];

  if (info.nthOrdinal !== null && info.nthOrdinalWord !== null) {
    options.push({
      key: 'monthly_ordinal_nth',
      label: `Monthly on the ${info.nthOrdinalWord} ${info.dayOfWeekFull}`,
    });
  }
  if (info.isLastWeekdayOfMonth) {
    options.push({
      key: 'monthly_ordinal_last',
      label: `Monthly on the last ${info.dayOfWeekFull}`,
    });
  }

  options.push({
    key: 'monthly_day_of_month',
    label: `Monthly on the ${info.dayOfMonthOrdinal}`,
  });
  options.push({ key: 'weekdays', label: 'Every weekday (Mon - Fri)' });
  options.push({ key: 'times_per_week', label: 'X times per week (flexible)' });
  options.push({ key: 'custom', label: 'Custom...' });
  return options;
}

export function buildHabitScheduleForPreset(
  preset: HabitRecurrencePresetKey,
  anchorDate: Date | null | undefined,
  currentValue?: HabitRecurrenceValue | null,
): HabitRecurrenceValue {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);

  switch (preset) {
    case 'none':
      return {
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
      };

    case 'daily':
      return {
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
      };

    case 'weekly_on_day':
      return {
        cadenceType: 'SpecificWeekdays',
        weekdaysMask: info.weekdayBit,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: null,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: null,
        recurrenceMonthlyOrdinal: null,
        recurrenceMonthlyDayType: null,
      };

    case 'monthly_ordinal_nth':
      return {
        cadenceType: 'Monthly',
        weekdaysMask: 127,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: 1,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: 'OrdinalWeekday',
        recurrenceMonthlyOrdinal: info.nthOrdinal ?? 'Last',
        recurrenceMonthlyDayType: info.dayOfWeekFull,
      };

    case 'monthly_ordinal_last':
      return {
        cadenceType: 'Monthly',
        weekdaysMask: 127,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: 1,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: 'OrdinalWeekday',
        recurrenceMonthlyOrdinal: 'Last',
        recurrenceMonthlyDayType: info.dayOfWeekFull,
      };

    case 'monthly_day_of_month':
      return {
        cadenceType: 'Monthly',
        weekdaysMask: 127,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: 1,
        recurrenceDayOfMonth: info.dayOfMonth,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: 'DayOfMonth',
        recurrenceMonthlyOrdinal: null,
        recurrenceMonthlyDayType: null,
      };

    case 'weekdays':
      return {
        cadenceType: 'SpecificWeekdays',
        weekdaysMask: COACH_WEEKDAYS_MASK,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: null,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: null,
        recurrenceMonthlyOrdinal: null,
        recurrenceMonthlyDayType: null,
      };

    case 'times_per_week':
      return {
        cadenceType: 'TimesPerWeek',
        weekdaysMask: 127,
        timesPerWeekTarget: Math.min(7, Math.max(1, currentValue?.timesPerWeekTarget ?? 3)),
        everyNDaysInterval: null,
        recurrenceInterval: null,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: null,
        recurrenceMonthlyOrdinal: null,
        recurrenceMonthlyDayType: null,
      };

    case 'custom': {
      if (
        !currentValue ||
        currentValue.cadenceType === 'Unscheduled' ||
        currentValue.cadenceType === 'Daily' ||
        currentValue.cadenceType === 'TimesPerWeek'
      ) {
        return buildHabitValueFromCustom(
          {
            unit: 'week',
            interval: 1,
            weekdaysMask: info.weekdayBit,
            monthOfYear: info.monthOfYear,
            dayOfMonth: info.dayOfMonth,
            monthlyPattern: 'DayOfMonth',
            monthlyOrdinal: info.nthOrdinal ?? 'First',
            monthlyDayType: info.dayOfWeekFull,
          },
          anchorDate,
        );
      }

      const custom = resolveCustomHabitFields(currentValue, anchorDate);
      return buildHabitValueFromCustom(custom, anchorDate);
    }
  }
}

export function matchHabitPresetForSchedule(
  value: HabitRecurrenceValue,
  anchorDate?: Date | null,
): HabitRecurrencePresetKey {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);

  switch (value.cadenceType) {
    case 'Unscheduled':
      return 'none';

    case 'Daily':
      return 'daily';

    case 'TimesPerWeek':
      return 'times_per_week';

    case 'SpecificWeekdays': {
      const mask = (value.weekdaysMask ?? 0) & 127;
      if (mask === COACH_WEEKDAYS_MASK) {
        return 'weekdays';
      }
      if (mask === info.weekdayBit) {
        return 'weekly_on_day';
      }
      return 'custom';
    }

    case 'Monthly': {
      const interval = Math.max(1, Math.round(value.recurrenceInterval ?? 1));
      if (interval !== 1) {
        return 'custom';
      }
      const pattern = value.recurrenceMonthlyPattern ?? 'DayOfMonth';
      if (pattern === 'DayOfMonth') {
        const dom = value.recurrenceDayOfMonth ?? info.dayOfMonth;
        return dom === info.dayOfMonth ? 'monthly_day_of_month' : 'custom';
      }
      if (pattern === 'OrdinalWeekday') {
        if (
          info.nthOrdinal !== null &&
          value.recurrenceMonthlyOrdinal === info.nthOrdinal &&
          value.recurrenceMonthlyDayType === info.dayOfWeekFull
        ) {
          return 'monthly_ordinal_nth';
        }
        if (
          info.isLastWeekdayOfMonth &&
          value.recurrenceMonthlyOrdinal === 'Last' &&
          value.recurrenceMonthlyDayType === info.dayOfWeekFull
        ) {
          return 'monthly_ordinal_last';
        }
      }
      return 'custom';
    }

    default:
      return 'custom';
  }
}

export function resolveCustomHabitFields(
  value: HabitRecurrenceValue,
  anchorDate?: Date | null,
): CustomHabitFields {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);
  const baseOrdinal = value.recurrenceMonthlyOrdinal ?? info.nthOrdinal ?? 'First';
  const baseDayType = value.recurrenceMonthlyDayType ?? info.dayOfWeekFull;
  const basePattern = value.recurrenceMonthlyPattern ?? 'DayOfMonth';
  const baseDom = value.recurrenceDayOfMonth ?? info.dayOfMonth;
  const baseMonth = value.recurrenceMonthOfYear ?? info.monthOfYear;

  switch (value.cadenceType) {
    case 'EveryNDays':
      return {
        unit: 'day',
        interval: Math.min(365, Math.max(2, Math.round(value.everyNDaysInterval ?? 2))),
        weekdaysMask: info.weekdayBit,
        monthOfYear: baseMonth,
        dayOfMonth: baseDom,
        monthlyPattern: basePattern,
        monthlyOrdinal: baseOrdinal,
        monthlyDayType: baseDayType,
      };

    case 'SpecificWeekdays':
      return {
        unit: 'week',
        interval: 1,
        weekdaysMask: (value.weekdaysMask ?? 0) & 127 || info.weekdayBit,
        monthOfYear: baseMonth,
        dayOfMonth: baseDom,
        monthlyPattern: basePattern,
        monthlyOrdinal: baseOrdinal,
        monthlyDayType: baseDayType,
      };

    case 'EveryNWeeks':
      return {
        unit: 'week',
        interval: Math.min(52, Math.max(1, Math.round(value.recurrenceInterval ?? 2))),
        weekdaysMask: (value.weekdaysMask ?? 0) & 127 || info.weekdayBit,
        monthOfYear: baseMonth,
        dayOfMonth: baseDom,
        monthlyPattern: basePattern,
        monthlyOrdinal: baseOrdinal,
        monthlyDayType: baseDayType,
      };

    case 'Monthly':
      return {
        unit: 'month',
        interval: Math.min(24, Math.max(1, Math.round(value.recurrenceInterval ?? 1))),
        weekdaysMask: info.weekdayBit,
        monthOfYear: baseMonth,
        dayOfMonth: baseDom,
        monthlyPattern: basePattern,
        monthlyOrdinal: baseOrdinal,
        monthlyDayType: baseDayType,
      };

    case 'Yearly':
      return {
        unit: 'year',
        interval: Math.min(10, Math.max(1, Math.round(value.recurrenceInterval ?? 1))),
        weekdaysMask: info.weekdayBit,
        monthOfYear: Math.min(12, Math.max(1, Math.round(baseMonth))),
        dayOfMonth: baseDom,
        monthlyPattern: basePattern,
        monthlyOrdinal: baseOrdinal,
        monthlyDayType: baseDayType,
      };

    default:
      return {
        unit: 'day',
        interval: 1,
        weekdaysMask: info.weekdayBit,
        monthOfYear: baseMonth,
        dayOfMonth: baseDom,
        monthlyPattern: basePattern,
        monthlyOrdinal: baseOrdinal,
        monthlyDayType: baseDayType,
      };
  }
}

export function buildHabitValueFromCustom(
  fields: CustomHabitFields,
  anchorDate?: Date | null,
): HabitRecurrenceValue {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);
  const maxInterval = CUSTOM_UNIT_MAX_INTERVAL[fields.unit];
  const interval = Math.min(maxInterval, Math.max(1, Math.round(fields.interval || 1)));

  switch (fields.unit) {
    case 'day':
      if (interval === 1) {
        return {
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
        };
      }
      return {
        cadenceType: 'EveryNDays',
        weekdaysMask: 127,
        timesPerWeekTarget: null,
        everyNDaysInterval: interval,
        recurrenceInterval: null,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: null,
        recurrenceMonthlyOrdinal: null,
        recurrenceMonthlyDayType: null,
      };

    case 'week': {
      const mask = fields.weekdaysMask & 127 || info.weekdayBit;
      if (interval === 1) {
        return {
          cadenceType: 'SpecificWeekdays',
          weekdaysMask: mask,
          timesPerWeekTarget: null,
          everyNDaysInterval: null,
          recurrenceInterval: null,
          recurrenceDayOfMonth: null,
          recurrenceMonthOfYear: null,
          recurrenceMonthlyPattern: null,
          recurrenceMonthlyOrdinal: null,
          recurrenceMonthlyDayType: null,
        };
      }
      return {
        cadenceType: 'EveryNWeeks',
        weekdaysMask: mask,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: interval,
        recurrenceDayOfMonth: null,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: null,
        recurrenceMonthlyOrdinal: null,
        recurrenceMonthlyDayType: null,
      };
    }

    case 'month':
      return {
        cadenceType: 'Monthly',
        weekdaysMask: 127,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: interval,
        recurrenceMonthOfYear: null,
        recurrenceMonthlyPattern: fields.monthlyPattern,
        recurrenceDayOfMonth:
          fields.monthlyPattern === 'DayOfMonth'
            ? Math.min(31, Math.max(1, Math.round(fields.dayOfMonth ?? info.dayOfMonth)))
            : null,
        recurrenceMonthlyOrdinal:
          fields.monthlyPattern === 'OrdinalWeekday' ? fields.monthlyOrdinal : null,
        recurrenceMonthlyDayType:
          fields.monthlyPattern === 'OrdinalWeekday' ? fields.monthlyDayType : null,
      };

    case 'year':
      return {
        cadenceType: 'Yearly',
        weekdaysMask: 127,
        timesPerWeekTarget: null,
        everyNDaysInterval: null,
        recurrenceInterval: interval,
        recurrenceMonthOfYear: Math.min(
          12,
          Math.max(1, Math.round(fields.monthOfYear || info.monthOfYear)),
        ),
        recurrenceMonthlyPattern: fields.monthlyPattern,
        recurrenceDayOfMonth:
          fields.monthlyPattern === 'DayOfMonth'
            ? Math.min(31, Math.max(1, Math.round(fields.dayOfMonth ?? info.dayOfMonth)))
            : null,
        recurrenceMonthlyOrdinal:
          fields.monthlyPattern === 'OrdinalWeekday' ? fields.monthlyOrdinal : null,
        recurrenceMonthlyDayType:
          fields.monthlyPattern === 'OrdinalWeekday' ? fields.monthlyDayType : null,
      };
  }
}

export function buildHabitMonthlySubOptions(
  anchorDate?: Date | null,
  unitLabel: 'Monthly' | 'Yearly' = 'Monthly',
): readonly HabitMonthlySubOption[] {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);
  const options: HabitMonthlySubOption[] = [
    { key: 'anchor_day', label: `${unitLabel} on day ${info.dayOfMonth}` },
  ];

  if (info.nthOrdinal !== null && info.nthOrdinalWord !== null) {
    options.push({
      key: 'anchor_ordinal_nth',
      label: `${unitLabel} on the ${info.nthOrdinalWord} ${info.dayOfWeekFull}`,
    });
  }
  if (info.isLastWeekdayOfMonth) {
    options.push({
      key: 'anchor_ordinal_last',
      label: `${unitLabel} on the last ${info.dayOfWeekFull}`,
    });
  }

  options.push({ key: 'last_day', label: `${unitLabel} on the last day` });
  options.push({ key: 'custom_day', label: `${unitLabel} on another day...` });
  options.push({ key: 'custom_weekday', label: `${unitLabel} on another weekday...` });
  return options;
}

export function matchHabitMonthlySubOption(
  value: HabitRecurrenceValue,
  anchorDate?: Date | null,
): HabitMonthlySubOptionKey {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);
  const pattern = value.recurrenceMonthlyPattern ?? 'DayOfMonth';

  if (pattern === 'LastDayOfMonth') {
    return 'last_day';
  }

  if (pattern === 'OrdinalWeekday') {
    if (
      info.nthOrdinal !== null &&
      value.recurrenceMonthlyOrdinal === info.nthOrdinal &&
      value.recurrenceMonthlyDayType === info.dayOfWeekFull
    ) {
      return 'anchor_ordinal_nth';
    }
    if (
      info.isLastWeekdayOfMonth &&
      value.recurrenceMonthlyOrdinal === 'Last' &&
      value.recurrenceMonthlyDayType === info.dayOfWeekFull
    ) {
      return 'anchor_ordinal_last';
    }
    return 'custom_weekday';
  }

  if (value.recurrenceDayOfMonth === null || value.recurrenceDayOfMonth === info.dayOfMonth) {
    return 'anchor_day';
  }

  return 'custom_day';
}

export function applyHabitMonthlySubOption(
  subKey: HabitMonthlySubOptionKey,
  anchorDate: Date | null | undefined,
  fields: CustomHabitFields,
): CustomHabitFields {
  const info = computeAnchorDateRecurrenceInfo(anchorDate);

  switch (subKey) {
    case 'anchor_day':
      return {
        ...fields,
        monthlyPattern: 'DayOfMonth',
        dayOfMonth: info.dayOfMonth,
      };

    case 'anchor_ordinal_nth':
      return {
        ...fields,
        monthlyPattern: 'OrdinalWeekday',
        monthlyOrdinal: info.nthOrdinal ?? 'Last',
        monthlyDayType: info.dayOfWeekFull,
      };

    case 'anchor_ordinal_last':
      return {
        ...fields,
        monthlyPattern: 'OrdinalWeekday',
        monthlyOrdinal: 'Last',
        monthlyDayType: info.dayOfWeekFull,
      };

    case 'last_day':
      return {
        ...fields,
        monthlyPattern: 'LastDayOfMonth',
      };

    case 'custom_day':
      return {
        ...fields,
        monthlyPattern: 'DayOfMonth',
        dayOfMonth: fields.dayOfMonth ?? info.dayOfMonth,
      };

    case 'custom_weekday':
      return {
        ...fields,
        monthlyPattern: 'OrdinalWeekday',
        monthlyOrdinal: fields.monthlyOrdinal ?? info.nthOrdinal ?? 'First',
        monthlyDayType: fields.monthlyDayType ?? info.dayOfWeekFull,
      };
  }
}

export function formatHabitRecurrenceTriggerLabel(
  preset: HabitRecurrencePresetKey,
  value: HabitRecurrenceValue,
  anchorDate?: Date | null,
): string {
  if (preset !== 'custom') {
    const options = buildHabitRecurrencePresetOptions(anchorDate);
    const matched = options.find((o) => o.key === preset);
    if (matched) {
      return matched.label;
    }
  }

  return formatHabitCadence({
    ...value,
    startDate: anchorDate ?? new Date(),
  });
}

export function serializeHabitRecurrenceValueKey(value: HabitRecurrenceValue): string {
  return [
    value.cadenceType,
    value.weekdaysMask ?? '',
    value.timesPerWeekTarget ?? '',
    value.everyNDaysInterval ?? '',
    value.recurrenceInterval ?? '',
    value.recurrenceDayOfMonth ?? '',
    value.recurrenceMonthOfYear ?? '',
    value.recurrenceMonthlyPattern ?? '',
    value.recurrenceMonthlyOrdinal ?? '',
    value.recurrenceMonthlyDayType ?? '',
  ].join('|');
}
