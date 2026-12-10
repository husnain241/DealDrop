import { Account } from '../auth/auth.service';
import { Reservation } from '../reservations/reservation-api';
import { canCancel } from '../reservations/reservation-rules';

export const testCards = [
  { scenario: 'approve', label: 'Approved', number: '4242424242424242' },
  { scenario: 'decline', label: 'Declined', number: '4000000000000002' },
  { scenario: 'timeout', label: 'Timeout', number: '4000000000000119' },
] as const;

export type TestCard = (typeof testCards)[number];
export type TestScenario = TestCard['scenario'];

export function findTestCard(input: string): TestCard | undefined {
  return testCards.find(({ number }) => number === input.replace(/[ -]/g, ''));
}

export function canPay(user: Account | null, reservation: Reservation, now: number): boolean {
  return canCancel(user, reservation, now);
}
