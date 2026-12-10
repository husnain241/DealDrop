import { Injectable } from '@angular/core';
import { NativeDateAdapter } from '@angular/material/core';
import { localInputValue } from './deal-rules';

@Injectable()
export class DealDateAdapter extends NativeDateAdapter {
  override parse(value: unknown): Date | null {
    if (typeof value !== 'string') return super.parse(value);
    return parseCalendarDate(value);
  }

  override parseTime(value: unknown): Date | null {
    if (typeof value === 'string' && value.trim() &&
        !/^(?:[01]?\d|2[0-3])(?::[0-5]\d)?(?:\s*[ap]m)?$/i.test(value.trim())) {
      return this.invalid();
    }
    return super.parseTime(value);
  }
}

export function parseCalendarDate(value: string): Date | null {
  const text = value.trim();
  if (!text) return null;
  const parts = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(text);
  if (!parts) return new Date(NaN);
  const [, month, day, year] = parts;
  const date = new Date(0);
  date.setFullYear(+year, +month - 1, +day);
  date.setHours(12, 0, 0, 0);
  return +year > 0 && date.getFullYear() === +year && date.getMonth() === +month - 1 &&
    date.getDate() === +day ? date : new Date(NaN);
}

export function localPickerValue(date: Date | null, time: Date | null): string {
  if (!date || !time || !Number.isFinite(+date) || !Number.isFinite(+time)) return '';
  return localInputValue(date.toISOString()).split('T')[0] + 'T' +
    localInputValue(time.toISOString()).split('T')[1];
}
