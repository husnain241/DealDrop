import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { RecordReference, shortReference } from '../../shared/record-reference';
import { StatusBadge } from '../../shared/status-badge';
import { Order } from './payment-api';

@Component({
  selector: 'app-order-summary',
  imports: [CurrencyPipe, DatePipe, MatButtonModule, RouterLink, StatusBadge, RecordReference],
  styleUrls: ['../deals/deal-ui.scss', './checkout.scss'],
  template: `
    <article class="panel checkout-panel">
      <header class="order-heading">
        <h2>{{ order().dealTitle ?? 'Deal order' }}</h2>
        <app-status-badge tone="success">Confirmed</app-status-badge>
      </header>
      <dl class="facts">
        <div>
          <dt>Order reference</dt>
          <dd><app-record-reference [id]="order().id" entity="order" [copyable]="detail()" /></dd>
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
        @if (order().quantity != null) {
          <div>
            <dt>Quantity</dt>
            <dd>{{ order().quantity }}</dd>
          </div>
          <div>
            <dt>Reserved unit price</dt>
            <dd>{{ order().unitPrice | currency: order().currency }}</dd>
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
          [attr.aria-label]="'View order ' + reference(order().id)"
        >
          View order
        </a>
      }
    </article>
  `,
})
export class OrderSummary {
  readonly order = input.required<Order>();
  readonly detail = input(false);
  protected readonly reference = shortReference;
}
