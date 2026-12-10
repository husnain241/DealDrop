import { Component, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, switchMap, timer } from 'rxjs';
import { StatusBadge, StatusTone } from '../../shared/status-badge';
import { Timed } from '../deals/deal-api';
import { Reservation, ReservationStatus } from './reservation-api';
import { nextHoldRefresh, statusLabel } from './reservation-rules';

export class HoldClock {
  readonly now = signal(Date.now());
  private base = Date.now();
  private origin = performance.now();

  constructor() {
    timer(1000, 1000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.now.set(this.base + performance.now() - this.origin));
  }

  sync(serverTime: number): void {
    this.base = serverTime;
    this.origin = performance.now();
    this.now.set(serverTime);
  }
}

export function refreshHeld<T>(
  result: Timed<T>,
  reservations: Reservation[],
  fetch: () => Observable<Timed<T>>,
): Observable<Timed<T>> {
  const delay = nextHoldRefresh(reservations, result.serverTime);
  return delay === null ? EMPTY : timer(delay).pipe(switchMap(fetch));
}

@Component({
  selector: 'app-reservation-status',
  imports: [StatusBadge],
  template: '<app-status-badge [tone]="tones[status()]">{{ label(status()) }}</app-status-badge>',
})
export class ReservationBadge {
  readonly status = input.required<ReservationStatus>();
  protected readonly tones: Record<ReservationStatus, StatusTone> = {
    Held: 'info',
    PaymentPending: 'warning',
    Confirmed: 'success',
    Cancelled: 'neutral',
    Expired: 'danger',
  };
  protected readonly label = statusLabel;
}
