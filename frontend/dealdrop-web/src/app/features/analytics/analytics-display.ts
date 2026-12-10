const day = 86_400_000;

export function utcCalendarRange(from: Date, through: Date): { from: string; to: string } | null {
  const start = Date.UTC(from.getFullYear(), from.getMonth(), from.getDate());
  const end = Date.UTC(through.getFullYear(), through.getMonth(), through.getDate() + 1);
  if (
    !Number.isFinite(start) ||
    !Number.isFinite(end) ||
    from.getFullYear() < 1970 ||
    through.getFullYear() < 1970 ||
    new Date(end).getUTCFullYear() >= 9999 ||
    end <= start ||
    end - start > 366 * day
  ) {
    return null;
  }
  return { from: new Date(start).toISOString(), to: new Date(end).toISOString() };
}

export function calendarDate(utc: string, exclusiveEnd = false): Date {
  const date = new Date(Date.parse(utc) - (exclusiveEnd ? 1 : 0));
  return new Date(date.getUTCFullYear(), date.getUTCMonth(), date.getUTCDate(), 12);
}

export function moneyLabel(amount: string, currency: string, locale: string): string {
  const [whole, fraction = ''] = amount.split('.');
  const formatter = new Intl.NumberFormat(locale, {
    style: 'currency',
    currency,
    currencyDisplay: 'code',
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
  const fractionalDigits = new Intl.NumberFormat(locale, {
    minimumIntegerDigits: 2,
    useGrouping: false,
  }).format(Number(fraction.padEnd(2, '0')));
  return formatter
    .formatToParts(BigInt(whole))
    .map((part) => (part.type === 'fraction' ? fractionalDigits : part.value))
    .join('');
}

export function trendHeights(values: readonly (string | number | null)[]): number[] {
  const quantities = values.map((value) => Number(value ?? 0));
  const peak = Math.max(0, ...quantities);
  return quantities.map((quantity) => (peak > 0 ? (quantity / peak) * 100 : 0));
}
