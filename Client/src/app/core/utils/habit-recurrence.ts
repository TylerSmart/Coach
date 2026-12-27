import { fromDateOnly } from '../api/iso-date';
import {
  COACH_WEEKDAY_OPTIONS,
  HabitCadenceType,
  RecurrenceMonthlyDayType,
  RecurrenceMonthlyOrdinal,
  RecurrenceMonthlyPattern,
} from '../models/coach.models';

export const COACH_WEEKDAYS_MASK = 31;

export const COACH_SUNDAY_FIRST_WEEKDAYS: readonly {
  readonly jsDay: number;
  readonly bit: number;
  readonly initial: string;
  readonly short: string;
  readonly full: string;
}[] = [
  { jsDay: 0, bit: 1 << 6, initial: 'S', short: 'Sun', full: 'Sunday' },
  { jsDay: 1, bit: 1 << 0, initial: 'M', short: 'Mon', full: 'Monday' },
  { jsDay: 2, bit: 1 << 1, initial: 'T', short: 'Tue', full: 'Tuesday' },
  { jsDay: 3, bit: 1 << 2, initial: 'W', short: 'Wed', full: 'Wednesday' },
  { jsDay: 4, bit: 1 << 3, initial: 'T', short: 'Thu', full: 'Thursday' },
  { jsDay: 5, bit: 1 << 4, initial: 'F', short: 'Fri', full: 'Friday' },
  { jsDay: 6, bit: 1 << 5, initial: 'S', short: 'Sat', full: 'Saturday' },
];

export const HABIT_CADENCE_OPTIONS: readonly {
  readonly value: HabitCadenceType;
  readonly label: string;
}[] = [
  { value: 'Unscheduled', label: 'Unscheduled (Daily checkbox)' },
  { value: 'Daily', label: 'Daily' },
  { value: 'SpecificWeekdays', label: 'Specific Weekdays' },
  { value: 'EveryNWeeks', label: 'Every N Weeks (e.g. Biweekly)' },
  { value: 'TimesPerWeek', label: 'X Times per Week' },
  { value: 'EveryNDays', label: 'Every N Days' },
  { value: 'Monthly', label: 'Monthly' },
  { value: 'Yearly', label: 'Yearly' },
];

export const RECURRENCE_MONTHLY_PATTERN_OPTIONS: readonly {
  readonly value: RecurrenceMonthlyPattern;
  readonly label: string;
}[] = [
  { value: 'DayOfMonth', label: 'Day of month' },
  { value: 'OrdinalWeekday', label: 'Weekday of month' },
  { value: 'LastDayOfMonth', label: 'Last day of month' },
];

export const RECURRENCE_MONTHLY_ORDINAL_OPTIONS: readonly {
  readonly value: RecurrenceMonthlyOrdinal;
  readonly label: string;
  readonly shortLabel: string;
}[] = [
  { value: 'First', label: 'First', shortLabel: '1st' },
  { value: 'Second', label: 'Second', shortLabel: '2nd' },
  { value: 'Third', label: 'Third', shortLabel: '3rd' },
  { value: 'Fourth', label: 'Fourth', shortLabel: '4th' },
  { value: 'Last', label: 'Last', shortLabel: 'last' },
];

export const RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS: readonly {
  readonly value: RecurrenceMonthlyDayType;
  readonly label: string;
  readonly cadenceLabel: string;
  readonly jsDay?: number;
}[] = [
  { value: 'Sunday', label: 'Sunday', cadenceLabel: 'Sunday', jsDay: 0 },
  { value: 'Monday', label: 'Monday', cadenceLabel: 'Monday', jsDay: 1 },
  { value: 'Tuesday', label: 'Tuesday', cadenceLabel: 'Tuesday', jsDay: 2 },
  { value: 'Wednesday', label: 'Wednesday', cadenceLabel: 'Wednesday', jsDay: 3 },
  { value: 'Thursday', label: 'Thursday', cadenceLabel: 'Thursday', jsDay: 4 },
  { value: 'Friday', label: 'Friday', cadenceLabel: 'Friday', jsDay: 5 },
  { value: 'Saturday', label: 'Saturday', cadenceLabel: 'Saturday', jsDay: 6 },
  { value: 'Weekday', label: 'Weekday (Mon–Fri)', cadenceLabel: 'weekday' },
  { value: 'WeekendDay', label: 'Weekend day (Sat–Sun)', cadenceLabel: 'weekend day' },
];

export const RECURRENCE_MONTH_OPTIONS: readonly {
  readonly value: number;
  readonly label: string;
  readonly shortLabel: string;
}[] = [
  { value: 1, label: 'January', shortLabel: 'Jan' },
  { value: 2, label: 'February', shortLabel: 'Feb' },
  { value: 3, label: 'March', shortLabel: 'Mar' },
  { value: 4, label: 'April', shortLabel: 'Apr' },
  { value: 5, label: 'May', shortLabel: 'May' },
  { value: 6, label: 'June', shortLabel: 'Jun' },
  { value: 7, label: 'July', shortLabel: 'Jul' },
  { value: 8, label: 'August', shortLabel: 'Aug' },
  { value: 9, label: 'September', shortLabel: 'Sep' },
  { value: 10, label: 'October', shortLabel: 'Oct' },
  { value: 11, label: 'November', shortLabel: 'Nov' },
  { value: 12, label: 'December', shortLabel: 'Dec' },
];

export interface HabitRecurrenceSpec {
  readonly cadenceType: HabitCadenceType;
  readonly weekdaysMask?: number | null;
  readonly timesPerWeekTarget?: number | null;
  readonly everyNDaysInterval?: number | null;
  readonly startDate?: string | Date | null;
  readonly recurrenceInterval?: number | null;
  readonly recurrenceDayOfMonth?: number | null;
  readonly recurrenceMonthOfYear?: number | null;
  readonly recurrenceMonthlyPattern?: RecurrenceMonthlyPattern | null;
  readonly recurrenceMonthlyOrdinal?: RecurrenceMonthlyOrdinal | null;
  readonly recurrenceMonthlyDayType?: RecurrenceMonthlyDayType | null;
}

const MS_PER_DAY = 86_400_000;

function toLocalDay(date: Date): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate());
}

function parseStartDate(value?: string | Date | null): Date {
  if (value instanceof Date && !Number.isNaN(value.getTime())) {
    return toLocalDay(value);
  }
  if (typeof value === 'string') {
    const parsed = fromDateOnly(value);
    if (parsed) {
      return toLocalDay(parsed);
    }
  }
  return toLocalDay(new Date());
}

/**
 * Coach weekday bitmask: Mon = 1 << 0 ... Sun = 1 << 6.
 */
function coachBitForJsDay(jsDay: number): number {
  const index = (jsDay + 6) % 7;
  return 1 << index;
}

function getMondayOfWeek(date: Date): Date {
  const diff = (date.getDay() + 6) % 7;
  return new Date(date.getFullYear(), date.getMonth(), date.getDate() - diff);
}

function wholeDayDiff(later: Date, earlier: Date): number {
  const utcLater = Date.UTC(later.getFullYear(), later.getMonth(), later.getDate());
  const utcEarlier = Date.UTC(earlier.getFullYear(), earlier.getMonth(), earlier.getDate());
  return Math.round((utcLater - utcEarlier) / MS_PER_DAY);
}

function daysInMonth(year: number, month1Based: number): number {
  return new Date(year, month1Based, 0).getDate();
}

function matchesDayType(jsDay: number, isWeekdayTarget: boolean): boolean {
  const isWeekend = jsDay === 0 || jsDay === 6;
  return isWeekdayTarget ? !isWeekend : isWeekend;
}

function ordinalNumberFromEnum(ord?: RecurrenceMonthlyOrdinal | null): number {
  switch (ord) {
    case 'Second':
      return 2;
    case 'Third':
      return 3;
    case 'Fourth':
      return 4;
    case 'Last':
      return 5;
    default:
      return 1;
  }
}

export function formatOrdinalNumber(n: number): string {
  const mod100 = n % 100;
  if (mod100 >= 11 && mod100 <= 13) {
    return `${n}th`;
  }
  switch (n % 10) {
    case 1:
      return `${n}st`;
    case 2:
      return `${n}nd`;
    case 3:
      return `${n}rd`;
    default:
      return `${n}th`;
  }
}

export function formatCoachWeekdayMask(mask: number): string {
  return COACH_WEEKDAY_OPTIONS.filter((opt) => (mask & opt.bit) !== 0)
    .map((opt) => opt.short)
    .join(', ');
}

export function resolveDateInMonth(
  year: number,
  month1Based: number,
  pattern: RecurrenceMonthlyPattern | null | undefined,
  dayOfMonth: number | null | undefined,
  ordinal: RecurrenceMonthlyOrdinal | null | undefined,
  dayType: RecurrenceMonthlyDayType | null | undefined,
  fallbackDay: number,
): Date {
  const totalDays = daysInMonth(year, month1Based);
  const monthIdx = month1Based - 1;

  if (pattern === 'LastDayOfMonth') {
    return new Date(year, monthIdx, totalDays);
  }

  if (pattern === 'OrdinalWeekday') {
    const safeOrd = ordinal ?? 'First';
    const safeDayType = dayType ?? 'Monday';
    const dayOpt = RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS.find((d) => d.value === safeDayType);

    if (dayOpt?.jsDay !== undefined) {
      const targetDow = dayOpt.jsDay;
      if (safeOrd === 'Last') {
        const lastDate = new Date(year, monthIdx, totalDays);
        const diff = (lastDate.getDay() - targetDow + 7) % 7;
        return new Date(year, monthIdx, totalDays - diff);
      }

      const firstDow = new Date(year, monthIdx, 1).getDay();
      const offset = (targetDow - firstDow + 7) % 7;
      const ordNum = ordinalNumberFromEnum(safeOrd);
      const day = 1 + offset + (ordNum - 1) * 7;
      return new Date(year, monthIdx, Math.min(day, totalDays));
    }

    const isWeekdayTarget = safeDayType === 'Weekday';
    if (safeOrd === 'Last') {
      for (let d = totalDays; d >= 1; d--) {
        const candidate = new Date(year, monthIdx, d);
        if (matchesDayType(candidate.getDay(), isWeekdayTarget)) {
          return candidate;
        }
      }
      return new Date(year, monthIdx, totalDays);
    }

    const targetCount = ordinalNumberFromEnum(safeOrd);
    let count = 0;
    for (let d = 1; d <= totalDays; d++) {
      const candidate = new Date(year, monthIdx, d);
      if (matchesDayType(candidate.getDay(), isWeekdayTarget)) {
        count++;
        if (count === targetCount) {
          return candidate;
        }
      }
    }
    return new Date(year, monthIdx, totalDays);
  }

  const desiredDay = dayOfMonth ?? fallbackDay;
  const clampedDay = Math.min(Math.max(1, Math.min(31, Math.round(desiredDay))), totalDays);
  return new Date(year, monthIdx, clampedDay);
}

export function isHabitScheduledOnDate(spec: HabitRecurrenceSpec, date: Date): boolean {
  const target = toLocalDay(date);
  const start = parseStartDate(spec.startDate);
  if (wholeDayDiff(target, start) < 0) {
    return false;
  }

  switch (spec.cadenceType) {
    case 'Unscheduled':
      return false;

    case 'Daily':
    case 'TimesPerWeek':
      return true;

    case 'SpecificWeekdays': {
      const mask = spec.weekdaysMask ?? 127;
      return (mask & coachBitForJsDay(target.getDay())) !== 0;
    }

    case 'EveryNDays': {
      const interval = Math.max(
        2,
        Math.round(spec.everyNDaysInterval ?? spec.recurrenceInterval ?? 2),
      );
      return wholeDayDiff(target, start) % interval === 0;
    }

    case 'EveryNWeeks': {
      const intervalWeeks = Math.max(1, Math.round(spec.recurrenceInterval ?? 2));
      let mask = (spec.weekdaysMask ?? 0) & 127;
      if (mask === 0) {
        mask = coachBitForJsDay(start.getDay());
      }
      if ((mask & coachBitForJsDay(target.getDay())) === 0) {
        return false;
      }
      const weeksDiff = Math.floor(
        wholeDayDiff(getMondayOfWeek(target), getMondayOfWeek(start)) / 7,
      );
      return weeksDiff >= 0 && weeksDiff % intervalWeeks === 0;
    }

    case 'Monthly': {
      const intervalMonths = Math.max(1, Math.round(spec.recurrenceInterval ?? 1));
      const monthsDiff =
        (target.getFullYear() - start.getFullYear()) * 12 + (target.getMonth() - start.getMonth());
      if (monthsDiff < 0 || monthsDiff % intervalMonths !== 0) {
        return false;
      }
      const match = resolveDateInMonth(
        target.getFullYear(),
        target.getMonth() + 1,
        spec.recurrenceMonthlyPattern,
        spec.recurrenceDayOfMonth,
        spec.recurrenceMonthlyOrdinal,
        spec.recurrenceMonthlyDayType,
        start.getDate(),
      );
      return wholeDayDiff(target, match) === 0;
    }

    case 'Yearly': {
      const intervalYears = Math.max(1, Math.round(spec.recurrenceInterval ?? 1));
      const targetMonth = Math.min(
        12,
        Math.max(1, Math.round(spec.recurrenceMonthOfYear ?? start.getMonth() + 1)),
      );
      if (target.getMonth() + 1 !== targetMonth) {
        return false;
      }
      const yearsDiff = target.getFullYear() - start.getFullYear();
      if (yearsDiff < 0 || yearsDiff % intervalYears !== 0) {
        return false;
      }
      const match = resolveDateInMonth(
        target.getFullYear(),
        targetMonth,
        spec.recurrenceMonthlyPattern,
        spec.recurrenceDayOfMonth,
        spec.recurrenceMonthlyOrdinal,
        spec.recurrenceMonthlyDayType,
        start.getDate(),
      );
      return wholeDayDiff(target, match) === 0;
    }

    default:
      return true;
  }
}

export function getNextHabitOccurrenceDate(
  spec: HabitRecurrenceSpec,
  referenceDate: Date = new Date(),
): Date | null {
  if (spec.cadenceType === 'Unscheduled') {
    return null;
  }

  const start = parseStartDate(spec.startDate);
  const ref = toLocalDay(referenceDate);
  const cursor = wholeDayDiff(ref, start) < 0 ? start : ref;

  if (spec.cadenceType === 'Monthly') {
    const intervalMonths = Math.max(1, Math.round(spec.recurrenceInterval ?? 1));
    const monthsDiff =
      (cursor.getFullYear() - start.getFullYear()) * 12 + (cursor.getMonth() - start.getMonth());
    const offset = monthsDiff % intervalMonths;
    let monthCursor = new Date(cursor.getFullYear(), cursor.getMonth(), 1);
    if (offset !== 0) {
      monthCursor = new Date(
        monthCursor.getFullYear(),
        monthCursor.getMonth() + (intervalMonths - offset),
        1,
      );
    }

    for (let i = 0; i < 120; i++) {
      const target = resolveDateInMonth(
        monthCursor.getFullYear(),
        monthCursor.getMonth() + 1,
        spec.recurrenceMonthlyPattern,
        spec.recurrenceDayOfMonth,
        spec.recurrenceMonthlyOrdinal,
        spec.recurrenceMonthlyDayType,
        start.getDate(),
      );
      if (wholeDayDiff(target, cursor) >= 0) {
        return target;
      }
      monthCursor = new Date(monthCursor.getFullYear(), monthCursor.getMonth() + intervalMonths, 1);
    }
    return null;
  }

  if (spec.cadenceType === 'Yearly') {
    const intervalYears = Math.max(1, Math.round(spec.recurrenceInterval ?? 1));
    const targetMonth = Math.min(
      12,
      Math.max(1, Math.round(spec.recurrenceMonthOfYear ?? start.getMonth() + 1)),
    );
    const yearsDiff = cursor.getFullYear() - start.getFullYear();
    const offset = yearsDiff % intervalYears;
    let year =
      offset === 0 ? cursor.getFullYear() : cursor.getFullYear() + (intervalYears - offset);

    for (let i = 0; i < 100; i++) {
      const target = resolveDateInMonth(
        year,
        targetMonth,
        spec.recurrenceMonthlyPattern,
        spec.recurrenceDayOfMonth,
        spec.recurrenceMonthlyOrdinal,
        spec.recurrenceMonthlyDayType,
        start.getDate(),
      );
      if (wholeDayDiff(target, cursor) >= 0) {
        return target;
      }
      year += intervalYears;
    }
    return null;
  }

  for (let i = 0; i < 3660; i++) {
    const candidate = new Date(cursor.getFullYear(), cursor.getMonth(), cursor.getDate() + i);
    if (isHabitScheduledOnDate(spec, candidate)) {
      return candidate;
    }
  }
  return null;
}

export function formatHabitCadence(spec: HabitRecurrenceSpec): string {
  const start = parseStartDate(spec.startDate);

  switch (spec.cadenceType) {
    case 'Unscheduled':
      return 'Unscheduled';

    case 'Daily':
      return 'Daily';

    case 'SpecificWeekdays': {
      const mask = spec.weekdaysMask ?? 127;
      if (mask === COACH_WEEKDAYS_MASK) {
        return 'Every weekday (Mon - Fri)';
      }
      const days = formatCoachWeekdayMask(mask);
      return days ? `Weekly on ${days}` : 'Weekly';
    }

    case 'TimesPerWeek':
      return `${Math.min(7, Math.max(1, Math.round(spec.timesPerWeekTarget ?? 3)))}x per week`;

    case 'EveryNDays': {
      const interval = Math.max(
        2,
        Math.round(spec.everyNDaysInterval ?? spec.recurrenceInterval ?? 2),
      );
      return `Every ${interval} days`;
    }

    case 'EveryNWeeks': {
      const interval = Math.max(1, Math.round(spec.recurrenceInterval ?? 2));
      const base = interval === 1 ? 'Weekly' : `Every ${interval} weeks`;
      const mask = (spec.weekdaysMask ?? 0) & 127;
      if (mask === 0) {
        return base;
      }
      const days = formatCoachWeekdayMask(mask);
      return days ? `${base} on ${days}` : base;
    }

    case 'Monthly': {
      const interval = Math.max(1, Math.round(spec.recurrenceInterval ?? 1));
      const base = interval === 1 ? 'Monthly' : `Every ${interval} months`;
      const pattern = spec.recurrenceMonthlyPattern ?? 'DayOfMonth';

      if (pattern === 'LastDayOfMonth') {
        return `${base} on the last day`;
      }
      if (pattern === 'OrdinalWeekday') {
        const ordOpt =
          RECURRENCE_MONTHLY_ORDINAL_OPTIONS.find(
            (o) => o.value === spec.recurrenceMonthlyOrdinal,
          ) ?? RECURRENCE_MONTHLY_ORDINAL_OPTIONS[0];
        const dayOpt =
          RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS.find(
            (d) => d.value === spec.recurrenceMonthlyDayType,
          ) ?? RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS[1];
        return `${base} on the ${ordOpt.shortLabel} ${dayOpt.cadenceLabel}`;
      }

      const dom = Math.min(
        31,
        Math.max(1, Math.round(spec.recurrenceDayOfMonth ?? start.getDate())),
      );
      return `${base} on the ${formatOrdinalNumber(dom)}`;
    }

    case 'Yearly': {
      const interval = Math.max(1, Math.round(spec.recurrenceInterval ?? 1));
      const base = interval === 1 ? 'Yearly' : `Every ${interval} years`;
      const month = Math.min(
        12,
        Math.max(1, Math.round(spec.recurrenceMonthOfYear ?? start.getMonth() + 1)),
      );
      const monthName = RECURRENCE_MONTH_OPTIONS[month - 1]?.shortLabel ?? 'Jan';
      const pattern = spec.recurrenceMonthlyPattern ?? 'DayOfMonth';

      if (pattern === 'LastDayOfMonth') {
        return `${base} on the last day of ${monthName}`;
      }
      if (pattern === 'OrdinalWeekday') {
        const ordOpt =
          RECURRENCE_MONTHLY_ORDINAL_OPTIONS.find(
            (o) => o.value === spec.recurrenceMonthlyOrdinal,
          ) ?? RECURRENCE_MONTHLY_ORDINAL_OPTIONS[0];
        const dayOpt =
          RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS.find(
            (d) => d.value === spec.recurrenceMonthlyDayType,
          ) ?? RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS[1];
        return `${base} on the ${ordOpt.shortLabel} ${dayOpt.cadenceLabel} of ${monthName}`;
      }

      const dom = Math.min(
        31,
        Math.max(1, Math.round(spec.recurrenceDayOfMonth ?? start.getDate())),
      );
      return `${base} on ${monthName} ${dom}`;
    }

    default:
      return 'Daily';
  }
}
