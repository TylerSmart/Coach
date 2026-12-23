import { Injectable, Provider } from '@angular/core';
import {
  DateAdapter,
  MAT_DATE_FORMATS,
  MAT_NATIVE_DATE_FORMATS,
  NativeDateAdapter,
} from '@angular/material/core';
import { MAT_TIMEPICKER_CONFIG } from '@angular/material/timepicker';

const ISO_DATE_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;

@Injectable()
export class CoachDateAdapter extends NativeDateAdapter {
  override parse(value: unknown, parseFormat?: unknown): Date | null {
    if (typeof value === 'string') {
      const match = ISO_DATE_PATTERN.exec(value.trim());
      if (match) {
        return new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
      }
    }

    return super.parse(value, parseFormat);
  }
}

export function provideCoachDateAdapter(): Provider[] {
  return [
    { provide: DateAdapter, useClass: CoachDateAdapter },
    { provide: MAT_DATE_FORMATS, useValue: MAT_NATIVE_DATE_FORMATS },
    { provide: MAT_TIMEPICKER_CONFIG, useValue: { interval: '15m' } },
  ];
}
