import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  catchError,
  defer,
  EMPTY,
  expand,
  map,
  Observable,
  reduce,
  Subject,
  switchMap,
  tap,
  throwError,
} from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Page, Timed, withServerTime } from '../deals/deal-api';
import { Reservation } from '../reservations/reservation-api';

export type WaitlistStatus = 'Waiting' | 'Offered' | 'Claimed' | 'Expired' | 'Cancelled';

export interface WaitlistEntry {
  id: string;
  dealId: string;
  customerId?: string | null;
  dealTitle: string;
  imageUrl: string;
  status: WaitlistStatus;
  createdAt: string;
  offeredAt: string | null;
  offerExpiresAt: string | null;
  claimedAt: string | null;
  reservationId: string | null;
  updatedAt: string;
  queuePosition: number | null;
  reason: string | null;
}

const customerPath = '/api/v1/waitlist';
const activePageSize = 50;
export const waitlistRefreshMs = 15_000;

@Injectable({ providedIn: 'root' })
export class WaitlistApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly change = new Subject<void>();
  readonly changes = this.change.asObservable();

  list(page: number, pageSize: number, activeOnly = false): Observable<Timed<Page<WaitlistEntry>>> {
    const params: Record<string, number | boolean> = { page, pageSize };
    if (activeOnly) params['activeOnly'] = true;
    return this.readPage(customerPath, params);
  }

  activeEntries(): Observable<WaitlistEntry[]> {
    return this.list(1, activePageSize, true).pipe(
      expand(({ data }) =>
        data.page * data.pageSize < data.totalCount
          ? this.list(data.page + 1, activePageSize, true)
          : EMPTY,
      ),
      reduce((entries, { data }) => entries.concat(data.items), [] as WaitlistEntry[]),
    );
  }

  activeOffers(): Observable<{ count: number }> {
    return this.request(this.http.get<{ count: number }>(customerPath + '/offers'));
  }

  join(dealId: string, key: string): Observable<WaitlistEntry> {
    const url = '/api/v1/deals/' + encodeURIComponent(dealId) + '/waitlist';
    return this.mutate(
      this.http.post<WaitlistEntry>(url, null, { headers: { 'Idempotency-Key': key } }),
    );
  }

  claim(id: string): Observable<Reservation> {
    return this.mutate(this.http.post<Reservation>(this.entryPath(id) + '/claim', null));
  }

  leave(id: string): Observable<WaitlistEntry> {
    return this.mutate(this.http.delete<WaitlistEntry>(this.entryPath(id)));
  }

  staffList(
    dealId: string,
    page: number,
    pageSize: number,
  ): Observable<Timed<Page<WaitlistEntry>>> {
    return this.readPage('/api/v1/staff/deals/' + encodeURIComponent(dealId) + '/waitlist', {
      page,
      pageSize,
    });
  }

  private entryPath(id: string): string {
    return customerPath + '/' + encodeURIComponent(id);
  }

  private readPage(
    path: string,
    params: Record<string, number | boolean>,
  ): Observable<Timed<Page<WaitlistEntry>>> {
    return this.request(
      this.http
        .get<Page<WaitlistEntry>>(path, { params, observe: 'response' })
        .pipe(map(withServerTime)),
    );
  }

  private mutate<T>(request: Observable<T>): Observable<T> {
    return this.request(defer(() => this.auth.csrf()).pipe(switchMap(() => request))).pipe(
      tap(() => this.change.next()),
    );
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

export function waitlistError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) return 'The waitlist request failed. Try again.';
  const code: unknown = error.error?.code;
  if (error.status === 0) return 'The connection was interrupted. Try again to check the result.';
  if (error.status === 401) return 'Your session has ended. Log in again to continue.';
  if (error.status === 403) return 'You do not have permission to view or change this waitlist.';
  if (error.status === 404) return 'This deal or waitlist entry is unavailable to you.';
  if (error.status === 429) return 'Too many requests. Wait a minute and try again.';
  switch (code) {
    case 'WAITLIST_OFFER_EXPIRED':
      return 'This offer has expired.';
    case 'WAITLIST_OFFER_UNAVAILABLE':
      return 'This offer is no longer available.';
    case 'WAITLIST_NOT_SOLD_OUT':
      return 'This deal has stock available again. Check its details to reserve.';
    case 'DEAL_NOT_LIVE':
      return 'This deal is no longer accepting waitlist requests.';
    case 'CUSTOMER_LIMIT_EXCEEDED':
      return 'You have reached your limit for this deal.';
    case 'CSRF_VALIDATION_FAILED':
      return 'The security token changed. Submit again when ready.';
    default:
      return 'The waitlist request failed. Try again.';
  }
}
