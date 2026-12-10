import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  catchError,
  defer,
  EMPTY,
  expand,
  filter,
  map,
  Observable,
  switchMap,
  take,
  throwError,
} from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Page } from '../deals/deal-api';
import { TestCard } from './payment-rules';

export interface Payment {
  id: string;
  reservationId: string;
  status: 'Pending' | 'Approved' | 'Declined';
  amount: number;
  currency: string;
  cardLastFour: string | null;
  createdAt: string;
  completedAt: string | null;
}

export interface Order {
  id: string;
  reservationId: string;
  paymentAttemptId: string;
  totalAmount: number;
  currency: string;
  createdAt: string;
  dealTitle?: string | null;
  quantity?: number | null;
  unitPrice?: number | null;
}

const base = '/api/v1';

@Injectable({ providedIn: 'root' })
export class PaymentApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  pay(reservationId: string, card: TestCard, key: string): Observable<Payment> {
    return this.request(
      defer(() => this.auth.csrf()).pipe(
        switchMap(() =>
          this.http.post<Payment>(
            this.paymentPath(reservationId),
            { testCardNumber: card.number },
            { headers: { 'Idempotency-Key': key } },
          ),
        ),
      ),
    );
  }

  history(reservationId: string, page: number, pageSize: number): Observable<Page<Payment>> {
    return this.request(
      this.http.get<Page<Payment>>(this.paymentPath(reservationId), { params: { page, pageSize } }),
    );
  }

  payment(id: string): Observable<Payment> {
    return this.request(this.http.get<Payment>(base + '/payments/' + encodeURIComponent(id)));
  }

  orders(page: number, pageSize: number): Observable<Page<Order>> {
    return this.request(
      this.http.get<Page<Order>>(base + '/orders/me', { params: { page, pageSize } }),
    );
  }

  order(id: string): Observable<Order> {
    return this.request(this.http.get<Order>(base + '/orders/' + encodeURIComponent(id)));
  }

  orderForPayment(paymentId: string): Observable<Order> {
    const find = (page: Page<Order>) =>
      page.items.find((order) => order.paymentAttemptId === paymentId);
    return this.orders(1, 100).pipe(
      expand((page) =>
        find(page) || page.page * page.pageSize >= page.totalCount
          ? EMPTY
          : this.orders(page.page + 1, page.pageSize),
      ),
      map(find),
      filter((order): order is Order => order !== undefined),
      take(1),
    );
  }

  private paymentPath(reservationId: string): string {
    return base + '/reservations/' + encodeURIComponent(reservationId) + '/payments';
  }

  private request<T>(request: Observable<T>): Observable<T> {
    return request.pipe(
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 401) this.auth.clearSession();
        return throwError(() => error);
      }),
    );
  }
}

export function paymentError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) return 'DealDrop could not confirm the result.';
  const code: unknown = error.error?.code;
  if (error.status === 0 || error.status === 408 || error.status >= 500)
    return 'DealDrop could not confirm the result. Check the current status before continuing.';
  if (error.status === 401) return 'Your session has ended. Log in again to continue.';
  if (error.status === 403) return 'You do not have permission to perform this action.';
  if (error.status === 404) return 'This reservation, payment or order is unavailable to you.';
  if (error.status === 429) return 'Too many requests. Wait a minute and try again.';
  switch (code) {
    case 'CSRF_VALIDATION_FAILED':
      return 'The security token changed. Try again when ready.';
    case 'INVALID_TEST_CARD':
      return 'Choose one of the supported test cards.';
    case 'PAYMENT_DECLINED':
      return 'The test payment was declined.';
    case 'PAYMENT_ALREADY_PENDING':
      return 'A payment for this reservation is already pending.';
    case 'HOLD_EXPIRED':
      return 'The reservation hold has expired.';
    case 'IDEMPOTENCY_CONFLICT':
      return 'This payment request conflicts with an earlier request. Check payment history.';
    case 'INVALID_STATE_TRANSITION':
      return 'This reservation is no longer eligible for payment.';
    default:
      return 'DealDrop could not complete the request. Try again.';
  }
}
