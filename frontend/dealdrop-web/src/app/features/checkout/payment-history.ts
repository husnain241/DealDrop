import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { catchError, EMPTY, startWith, Subject, switchMap, tap } from 'rxjs';
import { StatusBadge } from '../../shared/status-badge';
import { RecordReference } from '../../shared/record-reference';
import { Page } from '../deals/deal-api';
import { Payment, PaymentApi, paymentError } from './payment-api';

@Component({
  selector: 'app-payment-history',
  imports: [
    CurrencyPipe,
    DatePipe,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    StatusBadge,
    RecordReference,
  ],
  styleUrl: '../deals/deal-ui.scss',
  styles: `
    .payment-history,
    article {
      display: grid;
      gap: 0.9rem;
    }
    article {
      padding-block: 0.75rem;
      border-block-start: 1px solid var(--dd-border);
    }
  `,
  template: `
    <section
      class="panel payment-history"
      aria-labelledby="payment-history-title"
      [attr.aria-busy]="loading()"
    >
      <h2 id="payment-history-title">Payment attempts</h2>
      @if (loading()) {
        <mat-spinner diameter="24" aria-label="Loading payment attempts" />
      } @else if (error()) {
        <p class="error" role="alert">{{ error() }}</p>
        <button mat-button type="button" (click)="refresh()">Retry payments</button>
      } @else if (result(); as page) {
        @for (payment of page.items; track payment.id) {
          <article>
            <h3>
              <app-status-badge
                [tone]="
                  payment.status === 'Approved'
                    ? 'success'
                    : payment.status === 'Declined'
                      ? 'danger'
                      : 'warning'
                "
                >{{ payment.status }}</app-status-badge
              >
            </h3>
            <dl class="facts">
              <div>
                <dt>Payment reference</dt>
                <dd>
                  <app-record-reference [id]="payment.id" entity="payment" [copyable]="true" />
                </dd>
              </div>
              <div>
                <dt>Amount</dt>
                <dd>{{ payment.amount | currency: payment.currency }}</dd>
              </div>
              <div>
                <dt>Submitted</dt>
                <dd>{{ payment.createdAt | date: 'medium' }}</dd>
              </div>
              @if (payment.cardLastFour) {
                <div>
                  <dt>Test card</dt>
                  <dd>Ending in {{ payment.cardLastFour }}</dd>
                </div>
              }
            </dl>
          </article>
        } @empty {
          <p>No payment attempts.</p>
        }
        @if (page.totalCount > page.pageSize) {
          <mat-paginator
            [length]="page.totalCount"
            [pageIndex]="page.page - 1"
            [pageSize]="page.pageSize"
            (page)="changePage($event)"
            aria-label="Payment attempts pagination"
          />
        }
      }
    </section>
  `,
})
export class PaymentHistory {
  private readonly api = inject(PaymentApi);
  readonly reservationId = input.required<string>();
  readonly revision = input.required<string>();
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly result = signal<Page<Payment> | null>(null);
  private readonly pages = new Subject<number>();
  private readonly lookup = toObservable(
    computed(() => ({
      id: this.reservationId(),
      revision: this.revision(),
    })),
  );
  private page = 1;

  constructor() {
    this.lookup
      .pipe(
        switchMap(({ id }) => {
          this.page = 1;
          return this.pages.pipe(
            startWith(1),
            tap(() => {
              this.loading.set(true);
              this.error.set('');
            }),
            switchMap((page) =>
              this.api.history(id, page, 20).pipe(
                catchError((error: unknown) => {
                  this.result.set(null);
                  this.error.set(paymentError(error));
                  this.loading.set(false);
                  return EMPTY;
                }),
              ),
            ),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.pages.next(this.page);
  }

  protected changePage(event: PageEvent): void {
    this.page = event.pageIndex + 1;
    this.refresh();
  }
}
