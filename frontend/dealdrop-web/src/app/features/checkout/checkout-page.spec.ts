import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { Account, AuthService } from '../auth/auth.service';
import { DealApi } from '../deals/deal-api';
import { Reservation, ReservationApi } from '../reservations/reservation-api';
import { CheckoutPage } from './checkout-page';
import { OrderDetail, OrdersPage } from './order-pages';
import { Order, Payment, PaymentApi } from './payment-api';
import { TestCard } from './payment-rules';

const now = Date.parse('2026-12-08T10:00:00Z');
const user: Account = {
  id: 'customer',
  role: 'Customer',
  isActive: true,
  fullName: 'Customer',
  email: 'customer@example.test',
};
const held: Reservation = {
  id: 'reservation',
  dealId: 'deal',
  customerId: user.id,
  status: 'Held',
  quantity: 2,
  unitPrice: 13.25,
  currency: 'USD',
  expiresAt: new Date(now + 20_000).toISOString(),
  createdAt: new Date(now).toISOString(),
  updatedAt: new Date(now).toISOString(),
  cancelledAt: null,
  confirmedAt: null,
  expiredAt: null,
};
const payment: Payment = {
  id: 'a74b9d6e-f786-4e00-a35b-592b076be26c',
  reservationId: held.id,
  status: 'Pending',
  amount: 26.5,
  currency: 'USD',
  cardLastFour: '4242',
  createdAt: held.createdAt,
  completedAt: null,
};
const order: Order = {
  id: 'order',
  reservationId: held.id,
  paymentAttemptId: payment.id,
  totalAmount: 26.5,
  currency: 'USD',
  createdAt: held.createdAt,
};
const mockDeal = {
  title: 'Travel mug',
  description: 'Insulated steel',
  imageUrl: '',
  availableStock: 4,
};
const storageKey = 'dealdrop.payment/customer/reservation';

function button(root: HTMLElement, text: string): HTMLButtonElement | undefined {
  return [...root.querySelectorAll('button')].find(
    (element) => element.textContent.trim() === text,
  );
}

function submitForm(root: HTMLElement): void {
  root
    .querySelector('form')!
    .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
}

function setupCheckout(initial = held, initialPayment?: Payment) {
  let current = initial;
  let latest = initialPayment;
  const submissions: Subject<Payment>[] = [];
  const pay = vi.fn((_id: string, _card: TestCard, _key: string) => {
    const response = new Subject<Payment>();
    submissions.push(response);
    return response;
  });
  const get = vi.fn(() => of({ data: current, serverTime: now }));
  const getPayment = vi.fn(() => of(latest));
  const publicDeal = vi.fn(() => of({ data: mockDeal }));
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      {
        provide: ActivatedRoute,
        useValue: { paramMap: of(convertToParamMap({ reservationId: held.id })) },
      },
      { provide: AuthService, useValue: { user: signal(user) } },
      { provide: ReservationApi, useValue: { get } },
      { provide: DealApi, useValue: { publicDeal } },
      {
        provide: PaymentApi,
        useValue: {
          pay,
          payment: getPayment,
          history: () => of({ items: latest ? [latest] : [] }),
          orderForPayment: () => of(order),
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(CheckoutPage);
  fixture.detectChanges();
  return {
    fixture,
    root: fixture.nativeElement as HTMLElement,
    submissions,
    pay,
    get,
    getPayment,
    publicDeal,
    update(next: Reservation, attempt?: Payment) {
      current = next;
      latest = attempt;
    },
  };
}

afterEach(() => {
  vi.useRealTimers();
  sessionStorage.removeItem(storageKey);
});

describe('Checkout page', () => {
  it('validates input, clears the card, prevents duplicate clicks and links the confirmed order', () => {
    const { root, fixture, submissions, pay, update, publicDeal } = setupCheckout();
    expect(root.textContent).toContain('$26.50');
    submitForm(root);
    fixture.detectChanges();
    expect(root.textContent).toContain('Enter a supported test card number');
    expect(pay).not.toHaveBeenCalled();
    button(root, 'Approved')!.click();
    const input = root.querySelector('input')!;
    submitForm(root);
    submitForm(root);
    expect(input.value).toBe('');
    expect(pay).toHaveBeenCalledOnce();
    update({ ...held, status: 'Confirmed' }, { ...payment, status: 'Approved' });
    submissions[0].next({ ...payment, status: 'Approved' });
    submissions[0].complete();
    fixture.detectChanges();
    expect(root.textContent).toContain('Payment approved');
    expect(root.querySelector('a[href="/my-orders/order"]')?.textContent?.trim()).toBe(
      'View order',
    );
    expect(publicDeal).toHaveBeenCalledTimes(2);
    expect(button(root, 'Submit test payment')).toBeUndefined();
  });

  it('allows a fresh key after a definitive decline while keeping the original countdown', () => {
    const { root, fixture, submissions, pay, update } = setupCheckout();
    const countdown = root.querySelector('.hold-clock')?.textContent;
    button(root, 'Declined')!.click();
    submitForm(root);
    update(held, { ...payment, status: 'Declined', cardLastFour: '0002' });
    submissions[0].error(
      new HttpErrorResponse({ status: 422, error: { code: 'PAYMENT_DECLINED' } }),
    );
    fixture.detectChanges();
    expect(root.textContent).toContain('The test payment was declined');
    expect(root.querySelector('.hold-clock')?.textContent).toBe(countdown);
    button(root, 'Approved')!.click();
    submitForm(root);
    expect(pay.mock.calls[1][2]).not.toBe(pay.mock.calls[0][2]);
  });

  it('restores Pending with no stored intent, polls past the hold deadline, and stops on approval', async () => {
    vi.useFakeTimers();
    const expiredDeadline = new Date(now - 1000).toISOString();
    const pending = { ...held, status: 'PaymentPending' as const, expiresAt: expiredDeadline };
    const { root, fixture, pay, get, getPayment, update } = setupCheckout(pending, payment);
    expect(root.textContent).toContain('Payment pending');
    expect(root.querySelector('.hold-clock')).toBeNull();
    expect(button(root, 'Submit test payment')).toBeUndefined();
    expect(getPayment).toHaveBeenCalledWith(payment.id);
    await vi.advanceTimersByTimeAsync(3000);
    expect(getPayment).toHaveBeenCalledTimes(2);
    update({ ...pending, status: 'Confirmed' }, { ...payment, status: 'Approved' });
    await vi.advanceTimersByTimeAsync(3000);
    fixture.detectChanges();
    expect(root.textContent).toContain('Payment approved');
    expect(pay).not.toHaveBeenCalled();
    const reads = get.mock.calls.length;
    await vi.advanceTimersByTimeAsync(9000);
    expect(get).toHaveBeenCalledTimes(reads);
  });

  it('refreshes the hold when it reaches zero and removes the payment form on Expired', async () => {
    vi.useFakeTimers();
    const { root, fixture, get, update } = setupCheckout();
    expect(button(root, 'Submit test payment')).toBeDefined();
    update({ ...held, status: 'Expired' });
    await vi.advanceTimersByTimeAsync(20_000);
    fixture.detectChanges();
    expect(get).toHaveBeenCalledTimes(2);
    expect(root.textContent).toContain('Expired');
    expect(button(root, 'Submit test payment')).toBeUndefined();
  });
});

describe('Order pages', () => {
  function setupOrders(forbidden = false) {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { paramMap: of(convertToParamMap({ id: order.id })) },
        },
        { provide: AuthService, useValue: { user: signal(user) } },
        { provide: ReservationApi, useValue: { get: () => of({ data: held }) } },
        { provide: DealApi, useValue: { publicDeal: () => of({ data: mockDeal }) } },
        {
          provide: PaymentApi,
          useValue: {
            orders: () => of({ items: [order], page: 1, pageSize: 10, totalCount: 1 }),
            order: () =>
              forbidden ? throwError(() => new HttpErrorResponse({ status: 404 })) : of(order),
          },
        },
      ],
    });
  }

  it('shows orders with totals and reservation price snapshots', async () => {
    setupOrders();
    const fixture = TestBed.createComponent(OrdersPage);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Travel mug');
    expect(fixture.nativeElement.textContent).toContain('$26.50');
    expect(fixture.nativeElement.textContent).toContain('$13.25');
    expect(fixture.nativeElement.querySelector('a[href="/my-orders/order"]')).toBeTruthy();
  });

  it('shows a safe denial when an order belongs to another customer', () => {
    setupOrders(true);
    const fixture = TestBed.createComponent(OrderDetail);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('unavailable to you');
    expect(fixture.nativeElement.querySelector('app-order-summary')).toBeNull();
  });
});
