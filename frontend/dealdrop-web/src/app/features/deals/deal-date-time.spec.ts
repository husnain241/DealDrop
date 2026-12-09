import { describe, expect, it } from 'vitest';
import { localPickerValue, parseCalendarDate } from './deal-date-time';
import { localToUtc } from './deal-rules';

describe('Deal calendar and time input', () => {
  it('rejects invalid dates and accepts leap days', () => {
    expect(parseCalendarDate('')).toBeNull();
    expect(+parseCalendarDate('02/29/2025')!).toBeNaN();
    expect(+parseCalendarDate('11/31/2026')!).toBeNaN();
    expect(parseCalendarDate('02/29/2028')?.getDate()).toBe(29);
  });

  it('uses the selected date and local time even when their controls hold different days', () => {
    const date = parseCalendarDate('12/31/2026');
    const time = new Date(2026, 5, 2, 23, 45);
    const selected = localPickerValue(date, time);
    expect(selected).toBe('2026-12-31T23:45');
    expect(localToUtc(selected)).toBe(new Date(2026, 11, 31, 23, 45).toISOString());
    expect(localPickerValue(date, null)).toBe('');
  });

  it('preserves an existing instant and its seconds when editors leave the local minute unchanged', () => {
    const original = '2026-12-31T22:45:51+05:00';
    const instant = new Date(original);
    expect(localToUtc(localPickerValue(instant, instant), original)).toBe(original);
  });
});
