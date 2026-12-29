import { Component, computed, effect, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonToggleChange, MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  RecurrenceMonthlyDayType,
  RecurrenceMonthlyOrdinal,
} from '../../../core/models/coach.models';
import {
  COACH_SUNDAY_FIRST_WEEKDAYS,
  RECURRENCE_MONTH_OPTIONS,
  RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS,
  RECURRENCE_MONTHLY_ORDINAL_OPTIONS,
} from '../../../core/utils/habit-recurrence';
import {
  CUSTOM_UNIT_MAX_INTERVAL,
  CustomHabitFields,
  CustomHabitUnit,
  HabitMonthlySubOption,
  HabitMonthlySubOptionKey,
  HabitRecurrencePresetKey,
  HabitRecurrencePresetOption,
  HabitRecurrenceValue,
  applyHabitMonthlySubOption,
  buildHabitMonthlySubOptions,
  buildHabitRecurrencePresetOptions,
  buildHabitScheduleForPreset,
  buildHabitValueFromCustom,
  computeAnchorDateRecurrenceInfo,
  formatHabitRecurrenceTriggerLabel,
  matchHabitMonthlySubOption,
  matchHabitPresetForSchedule,
  resolveCustomHabitFields,
  serializeHabitRecurrenceValueKey,
} from '../../../core/utils/recurrence-presets';

@Component({
  selector: 'app-recurrence-picker',
  imports: [
    FormsModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatSelectModule,
    MatTooltipModule,
  ],
  templateUrl: './recurrence-picker.component.html',
  styleUrl: './recurrence-picker.component.scss',
})
export class RecurrencePickerComponent {
  readonly value = input.required<HabitRecurrenceValue>();
  readonly anchorDate = input<Date | null>(null);
  readonly label = input<string>('Repeat');
  readonly selectTestId = input<string>('habit-cadence-select');
  readonly testIdPrefix = input<string>('habit-recurrence');

  readonly valueChange = output<HabitRecurrenceValue>();

  protected readonly weekdays = COACH_SUNDAY_FIRST_WEEKDAYS;
  protected readonly monthOptions = RECURRENCE_MONTH_OPTIONS;
  protected readonly monthlyOrdinalOptions = RECURRENCE_MONTHLY_ORDINAL_OPTIONS;
  protected readonly monthlyDayTypeOptions = RECURRENCE_MONTHLY_DAY_TYPE_OPTIONS;

  protected readonly selectedPreset = signal<HabitRecurrencePresetKey>('daily');
  protected readonly monthlySubChoice = signal<HabitMonthlySubOptionKey>('anchor_day');

  private lastExternalStateKey: string | null = null;
  private lastAnchorKey: string | null = null;

  protected readonly customFields = computed<CustomHabitFields>(() =>
    resolveCustomHabitFields(this.value(), this.anchorDate()),
  );

  protected readonly customMaxInterval = computed<number>(
    () => CUSTOM_UNIT_MAX_INTERVAL[this.customFields().unit],
  );

  protected readonly presetOptions = computed<readonly HabitRecurrencePresetOption[]>(() =>
    buildHabitRecurrencePresetOptions(this.anchorDate()),
  );

  protected readonly triggerLabel = computed<string>(() =>
    formatHabitRecurrenceTriggerLabel(this.selectedPreset(), this.value(), this.anchorDate()),
  );

  protected readonly unitOptions = computed(() => {
    const plural = this.customFields().interval !== 1;
    return [
      { value: 'day' as CustomHabitUnit, label: plural ? 'days' : 'day' },
      { value: 'week' as CustomHabitUnit, label: plural ? 'weeks' : 'week' },
      { value: 'month' as CustomHabitUnit, label: plural ? 'months' : 'month' },
      { value: 'year' as CustomHabitUnit, label: plural ? 'years' : 'year' },
    ];
  });

  protected readonly monthlySubOptions = computed<readonly HabitMonthlySubOption[]>(() =>
    buildHabitMonthlySubOptions(
      this.anchorDate(),
      this.customFields().unit === 'year' ? 'Yearly' : 'Monthly',
    ),
  );

  constructor() {
    effect(() => {
      const val = this.value();
      const anchor = this.anchorDate();
      const stateKey = serializeHabitRecurrenceValueKey(val);
      const anchorKey = anchor
        ? `${anchor.getFullYear()}-${anchor.getMonth()}-${anchor.getDate()}`
        : '';

      if (stateKey !== this.lastExternalStateKey) {
        this.lastExternalStateKey = stateKey;
        this.lastAnchorKey = anchorKey;
        const matched = matchHabitPresetForSchedule(val, anchor);
        untracked(() => {
          this.selectedPreset.set(matched);
          if (matched === 'custom') {
            this.monthlySubChoice.set(matchHabitMonthlySubOption(val, anchor));
          }
        });
        return;
      }

      if (anchorKey !== this.lastAnchorKey) {
        this.lastAnchorKey = anchorKey;
        untracked(() => {
          const currentPreset = this.selectedPreset();
          if (currentPreset === 'custom') {
            this.monthlySubChoice.set(matchHabitMonthlySubOption(val, anchor));
            return;
          }
          if (
            currentPreset === 'weekly_on_day' ||
            currentPreset === 'monthly_ordinal_nth' ||
            currentPreset === 'monthly_ordinal_last' ||
            currentPreset === 'monthly_day_of_month'
          ) {
            const info = computeAnchorDateRecurrenceInfo(anchor);
            let targetPreset: HabitRecurrencePresetKey = currentPreset;
            if (currentPreset === 'monthly_ordinal_nth' && info.nthOrdinal === null) {
              targetPreset = 'monthly_ordinal_last';
            } else if (currentPreset === 'monthly_ordinal_last' && !info.isLastWeekdayOfMonth) {
              targetPreset = 'monthly_ordinal_nth';
            }
            this.selectedPreset.set(targetPreset);
            const nextVal = buildHabitScheduleForPreset(targetPreset, anchor, val);
            if (
              serializeHabitRecurrenceValueKey(nextVal) !== serializeHabitRecurrenceValueKey(val)
            ) {
              this.emitValue(nextVal);
            }
          }
        });
      }
    });
  }

  protected onPresetSelected(nextPreset: HabitRecurrencePresetKey): void {
    this.selectedPreset.set(nextPreset);
    const nextVal = buildHabitScheduleForPreset(nextPreset, this.anchorDate(), this.value());
    if (nextPreset === 'custom') {
      this.monthlySubChoice.set(matchHabitMonthlySubOption(nextVal, this.anchorDate()));
    }
    this.emitValue(nextVal);
  }

  protected onTimesPerWeekChanged(raw: string | number): void {
    const parsed = Number(raw);
    if (!Number.isFinite(parsed)) {
      return;
    }
    const clamped = Math.min(7, Math.max(1, Math.round(parsed)));
    this.emitValue({
      ...this.value(),
      timesPerWeekTarget: clamped,
    });
  }

  protected onCustomIntervalChanged(raw: string | number): void {
    const parsed = Number(raw);
    if (!Number.isFinite(parsed)) {
      return;
    }
    const fields = this.customFields();
    const clamped = Math.min(
      CUSTOM_UNIT_MAX_INTERVAL[fields.unit],
      Math.max(1, Math.round(parsed)),
    );
    this.emitCustom({ ...fields, interval: clamped });
  }

  protected onCustomUnitChanged(unit: CustomHabitUnit): void {
    const fields = this.customFields();
    const info = computeAnchorDateRecurrenceInfo(this.anchorDate());
    const clampedInterval = Math.min(CUSTOM_UNIT_MAX_INTERVAL[unit], Math.max(1, fields.interval));
    const nextFields: CustomHabitFields = {
      ...fields,
      unit,
      interval: clampedInterval,
      weekdaysMask: unit === 'week' ? fields.weekdaysMask || info.weekdayBit : fields.weekdaysMask,
      monthOfYear: unit === 'year' ? fields.monthOfYear || info.monthOfYear : fields.monthOfYear,
    };
    const nextVal = buildHabitValueFromCustom(nextFields, this.anchorDate());
    if (unit === 'month' || unit === 'year') {
      this.monthlySubChoice.set(matchHabitMonthlySubOption(nextVal, this.anchorDate()));
    }
    this.emitValue(nextVal);
  }

  protected readonly selectedWeekdayBits = computed<number[]>(() =>
    this.weekdays.filter((d) => this.isWeekdaySelected(d.bit)).map((d) => d.bit),
  );

  protected isWeekdaySelected(bit: number): boolean {
    return (this.customFields().weekdaysMask & bit) !== 0;
  }

  protected onWeekdaysSelectionChange(event: MatButtonToggleChange): void {
    const selected = (Array.isArray(event.value) ? event.value : []) as number[];
    const nextMask = selected.reduce((acc, bit) => acc | bit, 0) & 127;
    if (nextMask === 0) {
      event.source.checked = true;
      return;
    }
    this.emitCustom({
      ...this.customFields(),
      weekdaysMask: nextMask,
    });
  }

  protected toggleWeekday(bit: number): void {
    const fields = this.customFields();
    const mask = fields.weekdaysMask & 127;
    if ((mask & bit) !== 0 && (mask & ~bit) === 0) {
      return;
    }
    this.emitCustom({
      ...fields,
      weekdaysMask: mask ^ bit,
    });
  }

  protected onCustomMonthOfYearChanged(month: number): void {
    const fields = this.customFields();
    this.emitCustom({
      ...fields,
      monthOfYear: Math.min(12, Math.max(1, Math.round(month))),
    });
  }

  protected onMonthlySubSelected(subKey: HabitMonthlySubOptionKey): void {
    this.monthlySubChoice.set(subKey);
    const nextFields = applyHabitMonthlySubOption(subKey, this.anchorDate(), this.customFields());
    this.emitCustom(nextFields);
  }

  protected onCustomDayOfMonthChanged(raw: string | number | null): void {
    if (raw === null || raw === '' || raw === undefined) {
      return;
    }
    const parsed = Number(raw);
    if (!Number.isFinite(parsed)) {
      return;
    }
    const clamped = Math.min(31, Math.max(1, Math.round(parsed)));
    this.emitCustom({
      ...this.customFields(),
      dayOfMonth: clamped,
    });
  }

  protected onCustomOrdinalChanged(ordinal: RecurrenceMonthlyOrdinal): void {
    this.emitCustom({
      ...this.customFields(),
      monthlyOrdinal: ordinal,
    });
  }

  protected onCustomDayTypeChanged(dayType: RecurrenceMonthlyDayType): void {
    this.emitCustom({
      ...this.customFields(),
      monthlyDayType: dayType,
    });
  }

  private emitCustom(fields: CustomHabitFields): void {
    this.emitValue(buildHabitValueFromCustom(fields, this.anchorDate()));
  }

  private emitValue(nextVal: HabitRecurrenceValue): void {
    this.lastExternalStateKey = serializeHabitRecurrenceValueKey(nextVal);
    this.valueChange.emit(nextVal);
  }
}
