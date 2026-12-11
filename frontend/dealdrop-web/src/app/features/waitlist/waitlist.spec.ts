import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom, NEVER, of, Subject, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { Account, AuthService } from '../auth/auth.service';
import { Deal, DealApi } from '../deals/deal-api';
import { PublicDeals } from '../deals/public-deals';
import { CustomerWaitlist } from './customer-waitlist';
import { StaffWaitlist } from './staff-waitlist';
import { WaitlistApi, WaitlistEntry } from './waitlist-api';
import { canClaimOffer, offerCountdown } from './waitlist-display';

const time = Date.parse('2026-12-11T09:00:00Z');
const customer: Account = {
  id: 'customer-id',
  role: 'Customer',
  isActive: true,
  fullName: 'Sample Customer',
  email: 'customer@example.test',
};
const deal: Deal = {
  id: 'deal-id',
  status: 'SoldOut',
  title: 'Travel mug',
  description: 'Insulated steel',
  imageUrl: 'https://example.test/mug.png',
  originalPrice: 20,
  dealPrice: 10,
  currency: 'USD',
  availableStock: 0,
  customerLimit: 2,
  holdDurationSeconds: 120,
  goLiveAt: new Date(time - 60_000).toISOString(),
  endAt: new Date(time + 30_000).toISOString(),
};
const waiting: WaitlistEntry = {
  id: 'entry-id',
  dealId: deal.id,
  dealTitle: deal.title,
  imageUrl: deal.imageUrl,
  status: 'Waiting',
  createdAt: new Date(time - 30_000).toISOString(),
  updatedAt: new Date(time - 30_000).toISOString(),
  offeredAt: null,
  offerExpiresAt: null,
  claimedAt: null,
  reservationId: null,
  queuePosition: 2,
  reason: null,
};
const offered: WaitlistEntry = {
  ...waiting,
  status: 'Offered',
  offeredAt: new Date(time).toISOString(),
  offerExpiresAt: new Date(time + 30_000).toISOString(),
  queuePosition: null,
};

@Component({ template: '<h1>Checkout opened</h1>' })
class CheckoutTarget {}

describe('Waitlist', () => {
  it('reuses the registration key after a lost response and prevents simultaneous submissions', async () => {
    const response = new Subject<WaitlistEntry>();
    const join = vi
      .fn()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 0 })))
      .mockReturnValueOnce(response);
    const activeEntries = vi.fn(() => of([]));
    const listPublic = vi.fn(() =>
      of({ data: { items: [deal], page: 1, pageSize: 12, totalCount: 1 }, serverTime: time }),
    );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'deals', component: PublicDeals }]),
        { provide: AuthService, useValue: { user: signal(customer) } },
        { provide: DealApi, useValue: { listPublic } },
        { provide: WaitlistApi, useValue: { changes: NEVER, activeEntries, join } },
      ],
    });
    const harness = await RouterTestingHarness.create('/deals');
    await vi.waitFor(() => expect(activeEntries).toHaveBeenCalledOnce());
    const page = harness.routeNativeElement!;
    const button = page.querySelector<HTMLButtonElement>(
      'button[aria-label="Join waitlist for Travel mug"]',
    )!;
    button.click();
    harness.detectChanges();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain(
      'connection was interrupted',
    );
    button.click();
    harness.detectChanges();
    expect(button.disabled).toBe(true);
    button.click();
    expect(join).toHaveBeenCalledTimes(2);
    expect(join.mock.calls[0]).toEqual(join.mock.calls[1]);
    expect(join.mock.calls[0][0]).toBe(deal.id);
    response.next(waiting);
    response.complete();
    harness.detectChanges();
    expect(page.textContent).toContain('Joined waitlist');
    expect(page.textContent).toContain('Queue position 2');
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'You joined the waitlist.',
    );
  }, 15_000);

  it('uses a normal checkout route after claiming an offer and prevents duplicate UI claims', async () => {
    const response = new Subject<{ id: string }>();
    const claim = vi.fn(() => response);
    const list = vi.fn(() =>
      of({ data: { items: [offered], page: 1, pageSize: 10, totalCount: 1 }, serverTime: time }),
    );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'my-waitlist', component: CustomerWaitlist },
          { path: 'checkout/:reservationId', component: CheckoutTarget },
        ]),
        { provide: WaitlistApi, useValue: { claim, list } },
      ],
    });
    const harness = await RouterTestingHarness.create('/my-waitlist');
    await vi.waitFor(() => expect(list).toHaveBeenCalledExactlyOnceWith(1, 10, true));
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    expect(page.textContent).toContain('Travel mug');
    expect(page.textContent).toContain('0m 30s to claim');
    const button = Array.from(page.querySelectorAll('button')).find(
      (control) => control.textContent.trim() === 'Claim offer',
    )!;
    button.click();
    button.click();
    expect(claim).toHaveBeenCalledExactlyOnceWith(offered.id);
    response.next({ id: 'reservation-id' });
    response.complete();
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/checkout/reservation-id'));
  });

  it('loads staff histories with every waitlist status and advances pagination', async () => {
    const statuses = ['Waiting', 'Offered', 'Claimed', 'Expired', 'Cancelled'] as const;
    const staffList = vi.fn((_dealId: string, page: number, pageSize: number) =>
      of({
        data: {
          page,
          pageSize,
          totalCount: 25,
          items: statuses.map((status) => ({
            ...waiting,
            id: status,
            status,
            customerId: customer.id,
          })),
        },
        serverTime: time,
      }),
    );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'staff/deals/:id/waitlist', component: StaffWaitlist }]),
        { provide: WaitlistApi, useValue: { staffList } },
      ],
    });
    const harness = await RouterTestingHarness.create('/staff/deals/deal-id/waitlist');
    const page = harness.routeNativeElement!;
    expect(staffList).toHaveBeenCalledExactlyOnceWith('deal-id', 1, 20);
    expect(page.querySelectorAll('tbody tr')).toHaveLength(5);
    for (const status of statuses)
      expect(page.querySelector('tbody')?.textContent).toContain(status);
    page.querySelector<HTMLButtonElement>('button.mat-mdc-paginator-navigation-next')!.click();
    expect(staffList).toHaveBeenLastCalledWith('deal-id', 2, 20);
  });

  it('declines an offer, refreshes active entries, and exposes the cancellation in history', async () => {
    const cancelled: WaitlistEntry = { ...offered, status: 'Cancelled', reason: 'OfferDeclined' };
    const leave = vi.fn(() => of(cancelled));
    const list = vi.fn((_page: number, _pageSize: number, activeOnly: boolean) => {
      const items = activeOnly ? (leave.mock.calls.length ? [] : [offered]) : [cancelled];
      return of({
        data: { items, page: 1, pageSize: 10, totalCount: items.length },
        serverTime: time,
      });
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'my-waitlist', component: CustomerWaitlist }]),
        { provide: WaitlistApi, useValue: { leave, list } },
      ],
    });
    const harness = await RouterTestingHarness.create('/my-waitlist');
    await vi.waitFor(() => expect(list).toHaveBeenCalledExactlyOnceWith(1, 10, true));
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    page
      .querySelector<HTMLButtonElement>('button[aria-label="Decline offer for Travel mug"]')!
      .click();
    expect(leave).toHaveBeenCalledExactlyOnceWith(offered.id);
    harness.detectChanges();
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Offer declined.');
    expect(page.textContent).toContain('You have no active waitlist entries.');

    Array.from(page.querySelectorAll('button'))
      .find((button) => button.textContent.trim() === 'All entries')!
      .click();
    await vi.waitFor(() => expect(list).toHaveBeenLastCalledWith(1, 10, false));
    harness.detectChanges();
    expect(page.textContent).toContain('Cancelled');
    expect(page.textContent).toContain('Customer declined the offer');
  });

  it('treats the exact offer deadline as closed in the customer UI', () => {
    expect(canClaimOffer(offered, time + 29_999)).toBe(true);
    expect(offerCountdown(offered, time + 29_999)).toBe('0m 1s to claim');
    expect(canClaimOffer(offered, time + 30_000)).toBe(false);
    expect(offerCountdown(offered, time + 30_000)).toBe('Offer window ended');
    expect(canClaimOffer(waiting, time)).toBe(false);
  });

  it('bootstraps CSRF for join, claim and leave and encodes route identifiers', async () => {
    const csrf = vi.fn(async () => undefined);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { csrf } },
      ],
    });
    const api = TestBed.inject(WaitlistApi);
    const http = TestBed.inject(HttpTestingController);
    const join = firstValueFrom(api.join('deal/id', 'request-key'));
    await Promise.resolve();
    const joinRequest = http.expectOne({ method: 'POST', url: '/api/v1/deals/deal%2Fid/waitlist' });
    expect(joinRequest.request.headers.get('Idempotency-Key')).toBe('request-key');
    joinRequest.flush(waiting);
    expect(await join).toEqual(waiting);

    const claim = firstValueFrom(api.claim('entry/id'));
    await Promise.resolve();
    const claimRequest = http.expectOne({
      method: 'POST',
      url: '/api/v1/waitlist/entry%2Fid/claim',
    });
    expect(claimRequest.request.body).toBeNull();
    claimRequest.flush({ id: 'reservation-id' });
    expect(await claim).toMatchObject({ id: 'reservation-id' });

    const leave = firstValueFrom(api.leave('entry/id'));
    await Promise.resolve();
    http.expectOne({ method: 'DELETE', url: '/api/v1/waitlist/entry%2Fid' }).flush(waiting);
    expect(await leave).toEqual(waiting);
    expect(csrf).toHaveBeenCalledTimes(3);
    http.verify();
  });
});
