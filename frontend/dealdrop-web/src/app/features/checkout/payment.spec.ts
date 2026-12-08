import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom, Subject, throwError } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Account, AuthService } from '../auth/auth.service';
import { Reservation } from '../reservations/reservation-api';
import { Payment, PaymentApi, paymentError } from './payment-api';
import { PaymentRequests } from './payment-requests';
import { canPay, findTestCard, TestCard, testCards } from './payment-rules';

const now = Date.parse('2026-12-08T10:00:00Z');
const customer: Account = {
  id: 'customer',
  role: 'Customer',
  isActive: true,
  fullName: 'Customer',
  email: 'customer@example.test',
};
const reservation: Reservation = {
  id: 'reservation',
  dealId: 'deal',
  customerId: customer.id,
  status: 'Held',
  quantity: 2,
  unitPrice: 15,
  currency: 'USD',
  expiresAt: new Date(now + 10_000).toISOString(),
  createdAt: new Date(now).toISOString(),
  updatedAt: new Date(now).toISOString(),
  cancelledAt: null,
  confirmedAt: null,
  expiredAt: null,
};
const mockPayment: Payment = {
  id: '6b71384b-5319-459b-9972-ba4c1a63b965',
  reservationId: reservation.id,
  status: 'Pending',
  amount: 30,
  currency: 'USD',
  cardLastFour: '4242',
  createdAt: reservation.createdAt,
  completedAt: null,
};
const storageKey = 'dealdrop.payment/customer/reservation';

describe('Payment API', () => {
  const csrf = vi.fn(async () => {});
  const clearSession = vi.fn();
  let api: PaymentApi;
  let http: HttpTestingController;
  beforeEach(() => {
    vi.clearAllMocks();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { csrf, clearSession } },
      ],
    });
    api = TestBed.inject(PaymentApi);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('bootstraps CSRF before posting only a test card and the original request key', async () => {
    const result = firstValueFrom(api.pay('reservation', testCards[0], 'same-key'));
    expect(csrf).toHaveBeenCalledOnce();
    await Promise.resolve();
    const post = http.expectOne('/api/v1/reservations/reservation/payments');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ testCardNumber: testCards[0].number });
    expect(post.request.headers.get('Idempotency-Key')).toBe('same-key');
    post.flush(mockPayment, { status: 202, statusText: 'Accepted' });
    expect(await result).toEqual(mockPayment);
  });

  it('uses relative payment and order paths and clears an expired session', async () => {
    const attempt = firstValueFrom(api.payment('payment'));
    http.expectOne('/api/v1/payments/payment').flush(mockPayment);
    expect(await attempt).toEqual(mockPayment);
    const history = firstValueFrom(api.history('reservation', 2, 20));
    http
      .expectOne('/api/v1/reservations/reservation/payments?page=2&pageSize=20')
      .flush({ items: [] });
    await history;
    const order = firstValueFrom(api.order('order'));
    const rejected = expect(order).rejects.toMatchObject({ status: 401 });
    http.expectOne('/api/v1/orders/order').flush({}, { status: 401, statusText: 'Unauthorized' });
    await rejected;
    expect(clearSession).toHaveBeenCalledOnce();
  });

  it('locates the order using the approved attempt rather than guessing the order identifier', async () => {
    const result = firstValueFrom(api.orderForPayment('approved'));
    http.expectOne('/api/v1/orders/me?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 101,
    });
    http.expectOne('/api/v1/orders/me?page=2&pageSize=100').flush({
      items: [{ id: 'order', paymentAttemptId: 'approved' }],
      page: 2,
      pageSize: 100,
      totalCount: 101,
    });
    expect(await result).toMatchObject({ id: 'order' });
  });
});

describe('Payment request intent', () => {
  beforeEach(() => sessionStorage.removeItem(storageKey));
  afterEach(() => sessionStorage.removeItem(storageKey));

  it('blocks concurrent submissions and restores only the same key and scenario after reload', () => {
    const response = new Subject<Payment>();
    const pay = vi.fn((_id: string, _card: TestCard, _key: string) => response);
    TestBed.configureTestingModule({ providers: [{ provide: PaymentApi, useValue: { pay } }] });
    const requests = TestBed.inject(PaymentRequests);
    expect(requests.submit(customer, reservation, now, testCards[0])).toBe(true);
    expect(requests.submit(customer, reservation, now, testCards[1])).toBe(false);
    response.error(new HttpErrorResponse({ status: 0 }));
    const [id, card, key] = pay.mock.calls[0];
    expect(pay).toHaveBeenCalledOnce();
    expect(sessionStorage.getItem(storageKey)).not.toContain(card.number);
    expect(JSON.parse(sessionStorage.getItem(storageKey)!)).toEqual({ key, scenario: 'approve' });

    TestBed.resetTestingModule();
    const retry = vi.fn(() => new Subject<Payment>());
    TestBed.configureTestingModule({
      providers: [{ provide: PaymentApi, useValue: { pay: retry } }],
    });
    const restored = TestBed.inject(PaymentRequests);
    expect(restored.state({ ...customer, id: 'other' }, reservation.id).intent).toBeUndefined();
    expect(restored.submit(customer, reservation, now, testCards[1])).toBe(true);
    expect(retry).toHaveBeenCalledExactlyOnceWith(id, card, key);
  });

  it('keeps a pending payment locked and permits a new key only after a terminal decline', () => {
    const response = new Subject<Payment>();
    const pay = vi.fn((_id: string, _card: TestCard, _key: string) => response);
    TestBed.configureTestingModule({ providers: [{ provide: PaymentApi, useValue: { pay } }] });
    const requests = TestBed.inject(PaymentRequests);
    requests.submit(customer, reservation, now, testCards[0]);
    response.next(mockPayment);
    response.complete();
    expect(requests.state(customer, reservation.id).intent?.paymentId).toBe(mockPayment.id);
    expect(requests.submit(customer, reservation, now, testCards[1])).toBe(false);
    requests.observe(customer, reservation, { ...mockPayment, status: 'Declined' });
    expect(sessionStorage.getItem(storageKey)).toBeNull();
    expect(requests.submit(customer, reservation, now, testCards[1])).toBe(true);
    const keys = pay.mock.calls.map(([, , key]) => key);
    expect(new Set(keys).size).toBe(2);
  });

  it('keeps an uncertain intent across an expired session or rate limit', () => {
    const pay = vi
      .fn()
      .mockImplementationOnce(() => throwError(() => new HttpErrorResponse({ status: 0 })))
      .mockImplementationOnce(() => throwError(() => new HttpErrorResponse({ status: 401 })))
      .mockImplementationOnce(() => throwError(() => new HttpErrorResponse({ status: 429 })));
    TestBed.configureTestingModule({ providers: [{ provide: PaymentApi, useValue: { pay } }] });
    const requests = TestBed.inject(PaymentRequests);
    requests.submit(customer, reservation, now, testCards[2]);
    requests.submit(customer, reservation, now);
    expect(requests.state(customer, reservation.id).error).toContain('session');
    requests.submit(customer, reservation, now);
    expect(requests.state(customer, reservation.id).error).toContain('Too many requests');
    expect(new Set(pay.mock.calls.map(([, , key]) => key)).size).toBe(1);
  });
});

describe('Checkout rules', () => {
  it('accepts formatted test cards and rejects other numbers', () => {
    expect(findTestCard(' 4242 4242 4242 4242 ')).toBe(testCards[0]);
    expect(findTestCard('4000-0000-0000-0119')).toBe(testCards[2]);
    expect(findTestCard('4111111111111111')).toBeUndefined();
    expect(findTestCard('card 4242424242424242')).toBeUndefined();
  });

  it('allows only the active customer who owns a Held reservation strictly before its deadline', () => {
    expect(canPay(customer, reservation, now)).toBe(true);
    expect(canPay(customer, reservation, Date.parse(reservation.expiresAt))).toBe(false);
    expect(canPay(customer, { ...reservation, status: 'PaymentPending' }, now)).toBe(false);
    expect(canPay({ ...customer, id: 'different' }, reservation, now)).toBe(false);
    expect(canPay({ ...customer, role: 'Admin' }, reservation, now)).toBe(false);
    expect(canPay({ ...customer, isActive: false }, reservation, now)).toBe(false);
  });

  it('renders safe error messages for conflicts, throttling, and uncertain outcomes', () => {
    expect(
      paymentError(new HttpErrorResponse({ status: 409, error: { code: 'HOLD_EXPIRED' } })),
    ).toContain('expired');
    expect(
      paymentError(
        new HttpErrorResponse({ status: 409, error: { code: 'PAYMENT_ALREADY_PENDING' } }),
      ),
    ).toContain('pending');
    expect(
      paymentError(new HttpErrorResponse({ status: 503, error: { detail: 'Internal data' } })),
    ).toContain('could not confirm');
  });
});
