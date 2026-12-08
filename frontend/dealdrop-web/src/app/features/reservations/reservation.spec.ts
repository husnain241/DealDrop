import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom, Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Account, AuthService } from '../auth/auth.service';
import { Deal } from '../deals/deal-api';
import { HoldRequests } from './hold-requests';
import { HoldReceipt, Reservation, ReservationApi, reservationError } from './reservation-api';
import {
  canCancel,
  canReserve,
  nextHoldRefresh,
  remainingHold,
  validQuantity,
} from './reservation-rules';

const now = Date.parse('2026-12-07T12:00:00Z');
const customer: Account = {
  id: 'customer',
  fullName: 'Reviewer',
  email: 'customer@example.test',
  role: 'Customer',
  isActive: true,
};
const deal: Deal = {
  id: 'deal',
  title: 'Travel mug',
  description: 'Mug',
  imageUrl: 'https://example.test/mug.png',
  originalPrice: 20,
  dealPrice: 15,
  currency: 'USD',
  customerLimit: 2,
  availableStock: 5,
  goLiveAt: '2026-12-07T11:00:00Z',
  endAt: '2026-12-07T13:00:00Z',
  holdDurationSeconds: 300,
  status: 'Live',
};
const receipt: HoldReceipt = {
  id: 'reservation',
  quantity: 2,
  status: 'Held',
  unitPrice: 15,
  currency: 'USD',
  expiresAt: new Date(now + 65_000).toISOString(),
};
const item: Reservation = {
  ...receipt,
  dealId: deal.id,
  customerId: customer.id,
  createdAt: new Date(now).toISOString(),
  updatedAt: new Date(now).toISOString(),
  cancelledAt: null,
  expiredAt: null,
  confirmedAt: null,
};

describe('Reservation API', () => {
  const csrf = vi.fn(async () => undefined);
  const clearSession = vi.fn();
  let api: ReservationApi;
  let http: HttpTestingController;

  beforeEach(() => {
    csrf.mockClear();
    clearSession.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { csrf, clearSession } },
      ],
    });
    api = TestBed.inject(ReservationApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    document.cookie = 'XSRF-TOKEN=; Max-Age=0; Path=/';
  });

  it('bootstraps CSRF before Reserve and passes exactly the caller’s quantity and key', async () => {
    document.cookie = 'XSRF-TOKEN=reservation-xsrf; Path=/';
    const pending = firstValueFrom(api.reserve('sample', 2, 'reservation-key'));
    http.expectNone('/api/v1/deals/sample/reservations');
    await Promise.resolve();
    const request = http.expectOne({ method: 'POST', url: '/api/v1/deals/sample/reservations' });
    expect(request.request.body).toEqual({ quantity: 2 });
    expect(request.request.headers.get('Idempotency-Key')).toBe('reservation-key');
    expect(request.request.headers.get('X-XSRF-TOKEN')).toBe('reservation-xsrf');
    request.flush(receipt);
    expect(await pending).toEqual(receipt);
    expect(csrf).toHaveBeenCalledOnce();
  });

  it('uses scoped reads with supported pagination and a server clock', async () => {
    const date = new Date(now).toUTCString();
    const customerList = firstValueFrom(api.list(false, 2, 20));
    http
      .expectOne('/api/v1/reservations/me?page=2&pageSize=20')
      .flush({ items: [item], totalCount: 21, page: 2, pageSize: 20 }, { headers: { Date: date } });
    expect((await customerList).serverTime).toBe(now);
    const staffList = firstValueFrom(api.list(true, 1, 20));
    http.expectOne('/api/v1/staff/reservations?page=1&pageSize=20').flush({ items: [] });
    expect((await staffList).data.items).toEqual([]);
    const staffDetail = firstValueFrom(api.get(item.id, true));
    http.expectOne('/api/v1/staff/reservations/reservation').flush(item);
    expect((await staffDetail).data.customerId).toBe(customer.id);
    const history = firstValueFrom(api.history(item.id, 1, 20));
    http
      .expectOne('/api/v1/reservations/reservation/history?page=1&pageSize=20')
      .flush({ items: [{ previousStatus: null, newStatus: 'Held' }] });
    expect((await history).data.items[0].newStatus).toBe('Held');
  });

  it('posts an empty cancel body, surfaces expired holds, and clears a revoked session', async () => {
    const cancelling = firstValueFrom(api.cancel(item.id)).catch(reservationError);
    await Promise.resolve();
    const cancel = http.expectOne({
      method: 'POST',
      url: '/api/v1/reservations/reservation/cancel',
    });
    expect(cancel.request.body).toBeNull();
    cancel.flush({ code: 'HOLD_EXPIRED' }, { status: 409, statusText: 'Conflict' });
    expect(await cancelling).toContain('expired');
    const detail = firstValueFrom(api.get(item.id, false)).catch(reservationError);
    http
      .expectOne('/api/v1/reservations/reservation')
      .flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(await detail).toContain('Log in again');
    expect(clearSession).toHaveBeenCalledOnce();
  });
});

describe('Hold intent', () => {
  it('does not duplicate an in-flight submission and retries an uncertain outcome with the original payload and UUID', () => {
    const first = new Subject<HoldReceipt>();
    const second = new Subject<HoldReceipt>();
    const reserve = vi.fn().mockReturnValueOnce(first).mockReturnValueOnce(second);
    TestBed.configureTestingModule({
      providers: [{ provide: ReservationApi, useValue: { reserve } }],
    });
    const holds = TestBed.inject(HoldRequests);
    holds.submit(customer, deal.id, deal, 2);
    holds.submit(customer, deal.id, deal, 1);
    expect(reserve).toHaveBeenCalledOnce();
    const key = reserve.mock.calls[0][2];
    expect(key).toMatch(/^[\da-f]{8}-[\da-f]{4}-4[\da-f]{3}-[\da-f]{4}-[\da-f]{12}$/i);
    first.error(new HttpErrorResponse({ status: 0 }));
    expect(holds.get(customer, deal.id)?.uncertain).toBe(true);
    expect(holds.get({ ...customer, id: 'other' }, deal.id)).toBeUndefined();
    holds.submit(customer, deal.id, undefined, 1);
    expect(reserve.mock.calls[1]).toEqual([deal.id, 2, key]);
    second.next(receipt);
    second.complete();
    expect(holds.takeReceipt(customer, deal.id)).toEqual(receipt);
    expect(holds.get(customer, deal.id)).toBeUndefined();
  });

  it('preserves an unresolved key through a rate-limited retry, then permits a new intent after a definitive stock rejection', () => {
    const original = new Subject<HoldReceipt>();
    const limited = new Subject<HoldReceipt>();
    const rejected = new Subject<HoldReceipt>();
    const next = new Subject<HoldReceipt>();
    const reserve = vi
      .fn()
      .mockReturnValueOnce(original)
      .mockReturnValueOnce(limited)
      .mockReturnValueOnce(rejected)
      .mockReturnValueOnce(next);
    TestBed.configureTestingModule({
      providers: [{ provide: ReservationApi, useValue: { reserve } }],
    });
    const holds = TestBed.inject(HoldRequests);
    holds.submit(customer, deal.id, deal, 1);
    original.error(new HttpErrorResponse({ status: 503 }));
    holds.submit(customer, deal.id, deal, 2);
    limited.error(new HttpErrorResponse({ status: 429 }));
    holds.submit(customer, deal.id, deal, 2);
    expect(reserve.mock.calls[2]).toEqual(reserve.mock.calls[0]);
    rejected.error(new HttpErrorResponse({ status: 409, error: { code: 'INSUFFICIENT_STOCK' } }));
    holds.submit(customer, deal.id, deal, 2);
    expect(reserve.mock.calls[3].slice(0, 2)).toEqual([deal.id, 2]);
    expect(reserve.mock.calls[3][2]).not.toBe(reserve.mock.calls[0][2]);
  });
});

describe('Reservation rules', () => {
  it('bounds quantity by stock and the deal limit and checks customer eligibility', () => {
    expect(validQuantity(2, deal)).toBe(true);
    for (const invalid of [0, -1, 1.5, 3, null]) expect(validQuantity(invalid, deal)).toBe(false);
    expect(validQuantity(2, { ...deal, availableStock: 1 })).toBe(false);
    expect(canReserve(customer, deal)).toBe(true);
    expect(canReserve({ ...customer, role: 'Admin' }, deal)).toBe(false);
    expect(canReserve(customer, { ...deal, status: 'SoldOut' })).toBe(false);
  });

  it('reports zero without changing the authoritative state and refreshes only held reservations', () => {
    expect(remainingHold(item, now)).toBe('1m 5s remaining');
    const deadline = Date.parse(item.expiresAt);
    expect(nextHoldRefresh([item], now)).toBe(30_000);
    expect(nextHoldRefresh([item], deadline - 2500)).toBe(2500);
    expect(remainingHold(item, deadline)).toBe('Checking hold status…');
    expect(nextHoldRefresh([item], deadline)).toBe(5000);
    expect(nextHoldRefresh([{ ...item, status: 'Expired' }], deadline)).toBeNull();
    expect(item.status).toBe('Held');
  });

  it('only shows cancellation to the owner before expiry', () => {
    expect(canCancel(customer, item, now)).toBe(true);
    expect(canCancel(customer, item, Date.parse(item.expiresAt))).toBe(false);
    expect(canCancel(customer, { ...item, status: 'PaymentPending' }, now)).toBe(false);
    expect(canCancel({ ...customer, role: 'Admin' }, item, now)).toBe(false);
    expect(canCancel({ ...customer, id: 'another' }, item, now)).toBe(false);
  });
});
