import { Account } from '../auth/auth.service';
import { Deal } from '../deals/deal-api';
import { Reservation, ReservationStatus } from './reservation-api';

export function quantityLimit(deal: Deal): number {
  return Math.min(deal.availableStock, deal.customerLimit);
}

export function validQuantity(quantity: number | null, deal: Deal): quantity is number {
  return (
    quantity !== null &&
    Number.isInteger(quantity) &&
    quantity >= 1 &&
    quantity <= quantityLimit(deal)
  );
}

export function canReserve(user: Account | null, deal: Deal): boolean {
  return (
    user?.role === 'Customer' && user.isActive && deal.status === 'Live' && quantityLimit(deal) > 0
  );
}

export function canCancel(user: Account | null, reservation: Reservation, now: number): boolean {
  return (
    user?.role === 'Customer' &&
    user.isActive &&
    user.id === reservation.customerId &&
    reservation.status === 'Held' &&
    now < Date.parse(reservation.expiresAt)
  );
}

export function statusLabel(status: ReservationStatus): string {
  return status === 'PaymentPending' ? 'Payment pending' : status;
}

export function remainingHold(reservation: Reservation, now: number): string {
  const seconds = Math.max(0, Math.ceil((Date.parse(reservation.expiresAt) - now) / 1000));
  return seconds
    ? `${Math.floor(seconds / 60)}m ${seconds % 60}s remaining`
    : 'Checking hold status…';
}

export function nextHoldRefresh(reservations: Reservation[], serverTime: number): number | null {
  const held = reservations.filter((item) => item.status === 'Held');
  if (!held.length) return null;
  const remaining = Math.min(...held.map((item) => Date.parse(item.expiresAt) - serverTime));
  return remaining <= 0 ? 5000 : Math.max(1000, Math.min(remaining, 30_000));
}
