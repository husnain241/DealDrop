import { Component, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, switchMap, timer } from 'rxjs';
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
  template: '<span [class]="status().toLowerCase()">{{ label(status()) }}</span>',
  styles: `
    span {
      display: inline-block;
      border-radius: 1rem;
      padding: 0.25rem 0.65rem;
      font-size: 0.875rem;
      font-weight: 650;
      background: var(--mat-sys-surface-container-high);
    }
    .held {
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
    }
    .paymentpending {
      background: #ffedce;
      color: #66440b;
    }
    .confirmed {
      background: #d9f4e6;
      color: #145338;
    }
  `,
})
export class ReservationBadge {
  readonly status = input.required<ReservationStatus>();
  protected readonly label = statusLabel;
}
