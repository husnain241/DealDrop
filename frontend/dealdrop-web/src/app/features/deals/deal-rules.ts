import { Account } from '../auth/auth.service';
import { Deal, StaffDeal } from './deal-api';

export const maximumStock = 2_147_483_647;

export function staffActions(user: Account | null, item: StaffDeal) {
  const admin = user?.isActive === true && user.role === 'Admin';
  const owner =
    user?.isActive === true &&
    user.role === 'DealManager' &&
    user.id.toLowerCase() === item.createdByUserId.toLowerCase();
  const draft = (admin || owner) && item.deal.status === 'Draft';
  return { edit: draft, schedule: draft, adjust: admin && item.deal.status !== 'Ended' };
}

export function safeImageUrl(value: string): string | null {
  const url = value.trim();
  if (!/^https?:\/\//i.test(url) || url.length > 2048 || /[\s\p{Cc}\\]/u.test(url)) return null;
  try {
    const parsed = new URL(url);
    if (
      (parsed.protocol === 'http:' || parsed.protocol === 'https:') &&
      parsed.hostname &&
      !parsed.username &&
      !parsed.password
    )
      return parsed.href;
  } catch {
    // Partial input, relative paths, and unsupported URLs use the fallback.
  }
  return null;
}

export function discount(deal: Deal): number {
  return Math.round((100 * (deal.originalPrice - deal.dealPrice)) / deal.originalPrice);
}

export function statusLabel(status: Deal['status']): string {
  return status === 'SoldOut' ? 'Sold out' : status;
}

export function dealDeadline(deal: Deal): number {
  return Date.parse(deal.status === 'Scheduled' ? deal.goLiveAt : deal.endAt);
}

export function countdownLabel(deal: Deal, now: number): string {
  const remaining = Math.max(0, Math.ceil((dealDeadline(deal) - now) / 1000));
  if (!remaining) return 'Checking availability…';
  const days = Math.floor(remaining / 86400);
  const hours = Math.floor((remaining % 86400) / 3600);
  const minutes = Math.floor((remaining % 3600) / 60);
  const seconds = remaining % 60;
  const duration = days
    ? `${days}d ${hours}h`
    : hours
      ? `${hours}h ${minutes}m`
      : `${minutes}m ${seconds}s`;
  return `${deal.status === 'Scheduled' ? 'Starts in' : 'Ends in'} ${duration}`;
}

export function refreshDelay(deals: Deal[], now: number): number {
  return Math.max(1000, Math.min(30_000, ...deals.map((deal) => dealDeadline(deal) - now)));
}

export function localInputValue(instant: string): string {
  const value = new Date(instant);
  const pad = (part: number) => String(part).padStart(2, '0');
  return `${value.getFullYear()}-${pad(value.getMonth() + 1)}-${pad(value.getDate())}T${pad(value.getHours())}:${pad(value.getMinutes())}`;
}

export function localToUtc(local: string, original?: string): string | null {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(local)) return null;
  if (original && localInputValue(original) === local) return original;
  const value = new Date(local);
  return Number.isFinite(+value) && localInputValue(value.toISOString()) === local
    ? value.toISOString()
    : null;
}
