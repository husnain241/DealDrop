import { CreateDealInput, Deal, DealInput, Inventory } from './deal-api';
import { localToUtc, maximumStock, safeImageUrl } from './deal-rules';

export interface DealFormValue {
  title: string;
  description: string;
  imageUrl: string;
  originalPrice: number | null;
  dealPrice: number | null;
  currency: string;
  totalStock: number | null;
  goLiveAt: string;
  endAt: string;
  customerLimit: number | null;
  holdDurationSeconds: number | null;
}

type FormResult = { input: DealInput | CreateDealInput } | { error: string };

export function buildDealInput(value: DealFormValue, original?: Deal): FormResult {
  const title = value.title.trim();
  const description = value.description.trim();
  const imageUrl = value.imageUrl.trim();
  const currency = value.currency.trim().toUpperCase();

  if (!title || Array.from(title).length > 200 || /\p{Cc}/u.test(title))
    return { error: 'Enter a title of 1 to 200 characters.' };
  if (!description || description.length > 4000 || description.includes('\0'))
    return { error: 'Enter a description of 1 to 4000 characters.' };
  if (!safeImageUrl(imageUrl))
    return { error: 'Enter an absolute HTTP or HTTPS image URL without credentials.' };
  if (
    !money(value.originalPrice) ||
    !money(value.dealPrice) ||
    value.dealPrice >= value.originalPrice
  ) {
    return {
      error:
        'Enter positive prices with up to two decimal places and a deal price below the original price.',
    };
  }
  if (!/^[A-Z]{3}$/.test(currency)) return { error: 'Use a three-letter currency code.' };
  const goLiveAt = localToUtc(value.goLiveAt, original?.goLiveAt);
  const endAt = localToUtc(value.endAt, original?.endAt);
  if (!goLiveAt || !endAt || Date.parse(endAt) <= Date.parse(goLiveAt)) {
    return { error: 'Enter valid local times with an end time after the start time.' };
  }
  if (!positiveInteger(value.customerLimit) || !positiveInteger(value.holdDurationSeconds)) {
    return { error: 'The customer limit and hold duration must be positive whole numbers.' };
  }
  const input: DealInput = {
    title,
    description,
    imageUrl,
    originalPrice: value.originalPrice,
    dealPrice: value.dealPrice,
    currency,
    goLiveAt,
    endAt,
    customerLimit: value.customerLimit,
    holdDurationSeconds: value.holdDurationSeconds,
  };
  if (original) return { input };
  if (
    value.totalStock === null ||
    !Number.isInteger(value.totalStock) ||
    value.totalStock < 0 ||
    value.totalStock > maximumStock
  ) {
    return { error: 'Enter initial stock as a nonnegative whole number.' };
  }
  return { input: { ...input, totalStock: value.totalStock } };
}

export function adjustmentError(
  delta: number | null,
  reason: string,
  inventory: Inventory,
): string | null {
  if (delta === null || !Number.isInteger(delta) || !delta || Math.abs(delta) > maximumStock) {
    return 'Enter a nonzero whole-number adjustment.';
  }
  if (!reason.trim() || reason.trim().length > 500 || reason.includes('\0')) {
    return 'Enter an adjustment reason of 1 to 500 characters.';
  }
  if (inventory.availableStock + delta < 0)
    return 'The adjustment would remove more stock than is available.';
  if (inventory.totalStock + delta > maximumStock)
    return 'The resulting stock exceeds the supported balance.';
  return null;
}

function money(value: number | null): value is number {
  return (
    value !== null &&
    value > 0 &&
    value <= Number.MAX_SAFE_INTEGER / 100 &&
    /^\d+(\.\d{1,2})?$/.test(String(value))
  );
}

function positiveInteger(value: number | null): value is number {
  return value !== null && Number.isInteger(value) && value > 0 && value <= maximumStock;
}
