import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { catchError, map, of, switchMap, tap } from 'rxjs';
import { StatusBadge } from '../../shared/status-badge';
import { DealApi } from '../deals/deal-api';
import { Reservation, ReservationApi } from '../reservations/reservation-api';
import { Order } from './payment-api';

@Component({
  selector: 'app-order-summary',
  imports: [CurrencyPipe, DatePipe, MatButtonModule, RouterLink, StatusBadge],
  styleUrls: ['../deals/deal-ui.scss', './checkout.scss'],
  template: `
    <article class="panel checkout-panel">
      <header class="order-heading">
        <h2>{{ title() ?? 'Deal order' }}</h2>
        <app-status-badge tone="success">Confirmed</app-status-badge>
      </header>
      <dl class="facts">
        <div>
          <dt>Order ID</dt>
          <dd>{{ order().id }}</dd>
        </div>
        <div>
          <dt>Confirmed</dt>
          <dd>{{ order().createdAt | date: 'medium' }}</dd>
        </div>
        <div>
          <dt>Total</dt>
          <dd>{{ order().totalAmount | currency: order().currency }}</dd>
        </div>
        <div>
          <dt>Currency</dt>
          <dd>{{ order().currency }}</dd>
        </div>
        @if (reservation(); as held) {
          <div>
            <dt>Deal</dt>
            <dd>{{ held.dealId }}</dd>
          </div>
          <div>
            <dt>Quantity</dt>
            <dd>{{ held.quantity }}</dd>
          </div>
          <div>
            <dt>Reserved unit price</dt>
            <dd>{{ held.unitPrice | currency: held.currency }}</dd>
          </div>
        }
      </dl>
      @if (detail()) {
        <a mat-button [routerLink]="['/my-reservations', order().reservationId]"
          >View reservation</a
        >
      } @else {
        <a
          mat-button
          [routerLink]="['/my-orders', order().id]"
          [attr.aria-label]="'View order ' + order().id"
        >
          View order
        </a>
      }
    </article>
  `,
})
export class OrderSummary {
  private readonly reservations = inject(ReservationApi);
  private readonly deals = inject(DealApi);
  readonly order = input.required<Order>();
  readonly detail = input(false);
  protected readonly reservation = signal<Reservation | null>(null);
  protected readonly title = signal<string | null>(null);

  constructor() {
    toObservable(this.order)
      .pipe(
        tap(() => {
          this.reservation.set(null);
          this.title.set(null);
        }),
        switchMap((order) =>
          this.reservations.get(order.reservationId, false).pipe(
            tap(({ data }) => this.reservation.set(data)),
            switchMap(({ data }) => this.deals.publicDeal(data.dealId)),
            map(({ data }) => data.title),
            catchError(() => of(null)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((title) => this.title.set(title));
  }
}
