import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, defer, map, Observable, switchMap, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Page, Timed, withServerTime } from '../deals/deal-api';

export type ReservationStatus = 'Held' | 'PaymentPending' | 'Confirmed' | 'Cancelled' | 'Expired';

export interface HoldReceipt {
  id: string;
  quantity: number;
  status: 'Held';
  expiresAt: string;
  unitPrice: number;
  currency: string;
}

export interface Reservation extends Omit<HoldReceipt, 'status'> {
  dealId: string;
  customerId: string;
  dealTitle?: string | null;
  customerName?: string | null;
  status: ReservationStatus;
  createdAt: string;
  updatedAt: string;
  cancelledAt: string | null;
  expiredAt: string | null;
  confirmedAt: string | null;
}

export interface HistoryEntry {
  id: string;
  previousStatus: ReservationStatus | null;
  newStatus: ReservationStatus;
  actorUserId: string | null;
  actorType: 'User' | 'System';
  reason: string;
  createdAt: string;
}

const customerPath = '/api/v1/reservations';
const staffPath = '/api/v1/staff/reservations';

@Injectable({ providedIn: 'root' })
export class ReservationApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  reserve(dealId: string, quantity: number, key: string): Observable<HoldReceipt> {
    return this.mutate(
      this.http.post<HoldReceipt>(
        '/api/v1/deals/' + encodeURIComponent(dealId) + '/reservations',
        { quantity },
        { headers: { 'Idempotency-Key': key } },
      ),
    );
  }

  list(staff: boolean, page: number, pageSize: number): Observable<Timed<Page<Reservation>>> {
    return this.read<Page<Reservation>>(staff ? staffPath : customerPath + '/me', {
      page,
      pageSize,
    });
  }

  get(id: string, staff: boolean): Observable<Timed<Reservation>> {
    return this.read<Reservation>(this.path(id, staff));
  }

  history(id: string, page: number, pageSize: number): Observable<Timed<Page<HistoryEntry>>> {
    return this.read<Page<HistoryEntry>>(this.path(id, false) + '/history', { page, pageSize });
  }

  cancel(id: string): Observable<Reservation> {
    return this.mutate(this.http.post<Reservation>(this.path(id, false) + '/cancel', null));
  }

  private path(id: string, staff: boolean): string {
    return (staff ? staffPath : customerPath) + '/' + encodeURIComponent(id);
  }

  private read<T>(url: string, params?: { page: number; pageSize: number }): Observable<Timed<T>> {
    return this.request(
      this.http.get<T>(url, { params, observe: 'response' }).pipe(map(withServerTime)),
    );
  }

  private mutate<T>(request: Observable<T>): Observable<T> {
    return this.request(defer(() => this.auth.csrf()).pipe(switchMap(() => request)));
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

export function reservationError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse))
    return 'The request could not be completed. Try again.';
  const code: unknown = error.error?.code;
  switch (error.status) {
    case 0:
      return 'The connection was interrupted.';
    case 400:
      return code === 'CSRF_VALIDATION_FAILED'
        ? 'The security token changed. Submit again when ready.'
        : 'Check the requested quantity and try again.';
    case 401:
      return 'Your session has ended. Log in again to continue.';
    case 403:
      return 'You do not have permission to perform this action.';
    case 404:
      return 'This deal or reservation is unavailable to you.';
    case 409:
      switch (code) {
        case 'CUSTOMER_LIMIT_EXCEEDED':
          return 'This quantity exceeds your remaining limit for this deal.';
        case 'INSUFFICIENT_STOCK':
          return 'There is not enough available stock for this quantity.';
        case 'DEAL_NOT_LIVE':
          return 'This deal is no longer open for reservations.';
        case 'HOLD_EXPIRED':
          return 'This hold has expired and can no longer be cancelled.';
        case 'IDEMPOTENCY_CONFLICT':
          return 'The request key was already used for a different reservation.';
        default:
          return 'This reservation can no longer be changed.';
      }
    case 429:
      return 'Too many requests. Wait a minute and try again.';
    default:
      return 'DealDrop could not complete the request. Try again.';
  }
}
