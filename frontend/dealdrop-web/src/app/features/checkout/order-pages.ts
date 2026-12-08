import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, map, startWith, Subject, switchMap, tap } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Page } from '../deals/deal-api';
import { OrderSummary } from './order-summary';
import { Order, PaymentApi, paymentError } from './payment-api';

@Component({
  selector: 'app-orders-page',
  imports: [
    OrderSummary,
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
  ],
  styleUrl: '../deals/deal-ui.scss',
  template: `
    <section class="deal-page" [attr.aria-busy]="loading()">
      <h1>My orders</h1>
      @if (loading()) {
        <mat-spinner diameter="30" aria-label="Loading orders" />
      } @else if (error()) {
        <div class="notice" role="alert">
          <p>{{ error() }}</p>
          @if (user()) {
            <button mat-stroked-button type="button" (click)="refresh()">Try again</button>
          } @else {
            <a mat-button routerLink="/login" [queryParams]="{ returnUrl: '/my-orders' }">Log in</a>
          }
        </div>
      } @else if (user() && result(); as page) {
        @for (order of page.items; track order.id) {
          <app-order-summary [order]="order" />
        } @empty {
          <div class="notice">
            <p>You have no orders on this page.</p>
            <a mat-stroked-button routerLink="/deals">Browse deals</a>
          </div>
        }
        @if (page.totalCount > page.pageSize) {
          <mat-paginator
            [length]="page.totalCount"
            [pageIndex]="page.page - 1"
            [pageSize]="page.pageSize"
            (page)="changePage($event)"
            aria-label="Orders pagination"
          />
        }
      }
    </section>
  `,
})
export class OrdersPage {
  private readonly api = inject(PaymentApi);
  protected readonly user = inject(AuthService).user;
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly result = signal<Page<Order> | null>(null);
  private readonly pages = new BehaviorSubject(1);

  constructor() {
    this.pages
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap((page) =>
          this.api.orders(page, 10).pipe(
            catchError((error: unknown) => {
              this.loading.set(false);
              this.error.set(paymentError(error));
              this.result.set(null);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((page) => {
        this.result.set(page);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.pages.next(this.pages.value);
  }

  protected changePage(event: PageEvent): void {
    this.pages.next(event.pageIndex + 1);
  }
}

@Component({
  selector: 'app-order-detail',
  imports: [OrderSummary, RouterLink, MatButtonModule, MatProgressSpinnerModule],
  styleUrl: '../deals/deal-ui.scss',
  template: `
    <section class="deal-page" [attr.aria-busy]="loading()">
      <header>
        <h1>Order details</h1>
        <a mat-button routerLink="/my-orders">My orders</a>
      </header>
      @if (loading()) {
        <mat-spinner diameter="30" aria-label="Loading order" />
      } @else if (error()) {
        <div class="notice" role="alert">
          <p>{{ error() }}</p>
          @if (user()) {
            <button mat-stroked-button type="button" (click)="refresh()">Try again</button>
          } @else {
            <a
              mat-button
              routerLink="/login"
              [queryParams]="{ returnUrl: '/my-orders/' + orderId() }"
              >Log in</a
            >
          }
        </div>
      } @else if (user() && order(); as item) {
        <app-order-summary [order]="item" [detail]="true" />
      }
    </section>
  `,
})
export class OrderDetail {
  private readonly api = inject(PaymentApi);
  private readonly route = inject(ActivatedRoute);
  private readonly reload = new Subject<void>();
  protected readonly user = inject(AuthService).user;
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly order = signal<Order | null>(null);
  protected readonly orderId = signal('');

  constructor() {
    this.route.paramMap
      .pipe(
        map((params) => params.get('id')!),
        tap((id) => this.orderId.set(id)),
        switchMap((id) =>
          this.reload.pipe(
            startWith(undefined),
            tap(() => {
              this.loading.set(true);
              this.error.set('');
              this.order.set(null);
            }),
            switchMap(() =>
              this.api.order(id).pipe(
                catchError((error: unknown) => {
                  this.loading.set(false);
                  this.error.set(paymentError(error));
                  return EMPTY;
                }),
              ),
            ),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((order) => {
        this.order.set(order);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.reload.next();
  }
}
