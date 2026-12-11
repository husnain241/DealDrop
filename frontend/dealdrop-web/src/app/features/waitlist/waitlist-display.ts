import { StatusTone } from '../../shared/status-badge';
import { WaitlistEntry, WaitlistStatus } from './waitlist-api';

export const waitlistTones: Record<WaitlistStatus, StatusTone> = {
  Waiting: 'info',
  Offered: 'warning',
  Claimed: 'success',
  Expired: 'neutral',
  Cancelled: 'neutral',
};

const reasons = new Map([
  ['CustomerIneligible', 'Account ineligible'],
  ['CustomerLimitReached', 'Customer limit reached'],
  ['DealEnded', 'Deal ended'],
  ['OfferExpired', 'Offer expired'],
  ['LeftWaitlist', 'Customer left the waitlist'],
  ['OfferDeclined', 'Customer declined the offer'],
]);

export function waitlistReason(reason: string | null): string {
  return reason ? (reasons.get(reason) ?? reason) : '';
}

export function canClaimOffer(entry: WaitlistEntry, now: number): boolean {
  return (
    entry.status === 'Offered' && !!entry.offerExpiresAt && now < Date.parse(entry.offerExpiresAt)
  );
}

export function offerCountdown(entry: WaitlistEntry, now: number): string {
  if (!canClaimOffer(entry, now)) return 'Offer window ended';
  const remaining = Math.ceil((Date.parse(entry.offerExpiresAt!) - now) / 1_000);
  return Math.floor(remaining / 60) + 'm ' + (remaining % 60) + 's to claim';
}
