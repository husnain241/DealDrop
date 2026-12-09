import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, Subject } from 'rxjs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { Account, AuthService } from '../auth/auth.service';
import { PaymentApi } from '../checkout/payment-api';
import { DealApi } from '../deals/deal-api';
import { Reservation, ReservationApi } from './reservation-api';
import { ReservationDetail } from './reservation-detail';

const now = Date.parse('2026-12-07T12:00:00Z');
const account: Account = {
  id: 'customer',
  fullName: 'Reviewer',
  email: 'customer@example.test',
  role: 'Customer',
  isActive: true,
};
const held: Reservation = {
  id: 'hold',
  dealId: 'deal',
  customerId: account.id,
  quantity: 1,
  status: 'Held',
  unitPrice: 15,
  currency: 'USD',
  expiresAt: new Date(now + 65_000).toISOString(),
  createdAt: new Date(now).toISOString(),
  updatedAt: new Date(now).toISOString(),
  cancelledAt: null,
  expiredAt: null,
  confirmedAt: null,
};

function setup(staff = false) {
  const confirmation = new Subject<boolean | undefined>();
  const open = vi.spyOn(MatDialog.prototype, 'open').mockReturnValue({
    afterClosed: () => confirmation.asObservable(),
  } as MatDialogRef<unknown, boolean>);
  let current = staff ? { ...held, customerName: 'Reviewer' } : held;
  const get = vi.fn(() => of({ data: current, serverTime: now }));
  const cancel = vi.fn(() => {
    current = { ...held, status: 'Cancelled', cancelledAt: held.updatedAt };
    return of(current);
  });
  const history = vi.fn(() =>
    of({
      data: {
        items: [
          {
            id: 'history',
            newStatus: 'Held',
            reason: 'Initial hold',
            actorType: 'User',
            createdAt: held.createdAt,
          },
        ],
        totalCount: 1,
        page: 1,
        pageSize: 20,
      },
      serverTime: now,
    }),
  );
  const product = vi.fn(() =>
    of({
      data: { title: 'Catalog mug', availableStock: current === held ? 4 : 5 },
      serverTime: now,
    }),
  );

  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'reservation/:id', component: ReservationDetail, data: { staff } }]),
      {
        provide: AuthService,
        useValue: { user: signal(staff ? { ...account, role: 'Admin' } : account) },
      },
      { provide: ReservationApi, useValue: { get, cancel, history } },
      {
        provide: PaymentApi,
        useValue: { history: () => of({ items: [], page: 1, pageSize: 20, totalCount: 0 }) },
      },
      {
        provide: DealApi,
        useValue: { publicDeal: product, staffDeal: () => of({ deal: { title: 'Catalog mug' } }) },
      },
    ],
  });
  return { confirmation, open, get, cancel, history, product };
}

function cancelButton(element: HTMLElement | null): HTMLButtonElement | undefined {
  return Array.from(element?.querySelectorAll('button') ?? []).find(
    (button) => button.textContent.trim() === 'Cancel reservation',
  );
}

describe('Reservation details', () => {
  afterEach(() => vi.restoreAllMocks());

  it('shows the receipt and history and refreshes history and stock after confirmed cancellation', async () => {
    const { confirmation, open, cancel, history, product } = setup();
    const harness = await RouterTestingHarness.create('/reservation/hold?receipt=1');
    expect(harness.routeNativeElement?.textContent).toContain('Initial hold');
    expect(harness.routeNativeElement?.textContent).toContain('1m 5s remaining');
    const button = cancelButton(harness.routeNativeElement)!;
    button.click();
    button.click();
    expect(open).toHaveBeenCalledOnce();
    expect(cancel).not.toHaveBeenCalled();
    confirmation.next(true);
    confirmation.complete();
    harness.detectChanges();
    expect(cancel).toHaveBeenCalledExactlyOnceWith('hold');
    expect(history).toHaveBeenCalledTimes(2);
    expect(product).toHaveBeenCalledTimes(2);
    expect(harness.routeNativeElement?.textContent).toContain('5 available');
    expect(cancelButton(harness.routeNativeElement)).toBeUndefined();
  });

  it('shows staff DTO fields without a cancel action or customer history request', async () => {
    const { get, history, cancel } = setup(true);
    const harness = await RouterTestingHarness.create('/reservation/hold');
    expect(get).toHaveBeenCalledWith('hold', true);
    expect(harness.routeNativeElement?.textContent).toContain('Reviewer');
    expect(harness.routeNativeElement?.textContent).not.toContain('Customer ID');
    expect(cancelButton(harness.routeNativeElement)).toBeUndefined();
    expect(history).not.toHaveBeenCalled();
    expect(cancel).not.toHaveBeenCalled();
  });
});
