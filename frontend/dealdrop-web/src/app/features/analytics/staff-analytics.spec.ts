import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { DealApi } from '../deals/deal-api';
import { calendarDate, moneyLabel, trendHeights, utcCalendarRange } from './analytics-display';
import { AnalyticsFilters, AnalyticsReport } from './analytics-models';
import { StaffAnalytics } from './staff-analytics';

const report: AnalyticsReport = {
  observedAt: '2026-12-04T08:00:00Z',
  period: { from: '2026-12-01T00:00:00Z', to: '2026-12-03T00:00:00Z', granularity: 'day' },
  deal: null,
  totalDeals: 1,
  totalReservations: 3,
  confirmedOrders: 2,
  reservationConversionRate: 66.67,
  reservationExpirationRate: 0,
  paymentFailureRate: 33.33,
  inventoryUtilization: 50,
  offerClaimConversionRate: 25,
  dealStatuses: [{ status: 'Live', count: 1 }],
  reservationStatuses: [
    { status: 'Confirmed', count: 2 },
    { status: 'PaymentPending', count: 1 },
  ],
  payments: { approved: 2, declined: 1, pending: 1 },
  waitlist: { totalEntries: 7, offersIssued: 4, offersClaimed: 1, offersExpired: 2 },
  inventory: { totalStock: 4, availableStock: 1, heldStock: 1, soldStock: 2 },
  revenueByCurrency: [
    { currency: 'EUR', revenue: '10.50', confirmedOrders: 1 },
    { currency: 'USD', revenue: '20.00', confirmedOrders: 1 },
  ],
  trendCurrency: 'EUR',
  trends: [
    { startsAt: '2026-12-01T00:00:00Z', reservations: 2, revenue: '10.50' },
    { startsAt: '2026-12-02T00:00:00Z', reservations: 1, revenue: '0' },
  ],
  topDeals: [
    {
      dealId: 'test-deal',
      dealTitle: 'Canvas bag',
      confirmedOrders: 2,
      revenueByCurrency: [{ currency: 'EUR', revenue: '10.50', confirmedOrders: 1 }],
    },
  ],
};

async function open(
  analytics: (id: string | null, filters: AnalyticsFilters) => Observable<AnalyticsReport>,
  path = '/staff/dashboard',
) {
  const listStaff = vi.fn(() => of({ items: [], page: 1, pageSize: 50, totalCount: 0 }));
  TestBed.configureTestingModule({
    providers: [
      provideRouter([
        { path: 'staff/dashboard', component: StaffAnalytics },
        { path: 'staff/deals/:id/analytics', component: StaffAnalytics },
      ]),
      { provide: DealApi, useValue: { analytics, listStaff } },
    ],
  });
  return { harness: await RouterTestingHarness.create(path), listStaff };
}

function control(page: Element, name: string, value: string): void {
  const element = page.querySelector<HTMLInputElement | HTMLSelectElement>(
    `[formcontrolname="${name}"]`,
  )!;
  element.value = value;
  element.dispatchEvent(
    new Event(element instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }),
  );
}

describe('Analytics presentation', () => {
  it('converts calendar dates to UTC midnight and preserves precision in revenue labels', () => {
    const from = new Date(2026, 2, 7, 23);
    const through = new Date(2026, 2, 8, 23);
    const range = utcCalendarRange(from, through)!;
    expect(range).toEqual({ from: '2026-03-07T00:00:00.000Z', to: '2026-03-09T00:00:00.000Z' });
    expect(calendarDate(range.to, true).getDate()).toBe(8);
    expect(utcCalendarRange(through, from)).toBeNull();
    expect(moneyLabel('9007199254740993.05', 'USD', 'en').replace(/\s/g, ' ')).toBe(
      'USD 9,007,199,254,740,993.05',
    );
    expect(trendHeights(['0', '4.00', '8.00'])).toEqual([0, 50, 100]);
    expect(trendHeights([0, null])).toEqual([0, 0]);
  });

  it('loads then shows KPIs, independent currencies, chart data and ranking links', async () => {
    const pending = new Subject<AnalyticsReport>();
    const analytics = vi.fn(() => pending);
    const { harness } = await open(analytics);
    const page = harness.routeNativeElement!;
    expect(page.textContent).toContain('Loading analytics');
    expect(page.querySelector('.kpis')).toBeNull();
    pending.next(report);
    pending.complete();
    harness.detectChanges();
    expect(analytics).toHaveBeenCalledExactlyOnceWith(null, {});
    expect(page.textContent).toContain('66.67%');
    expect(page.textContent).toContain('USD');
    const waitlist = [...page.querySelectorAll('section')].find(
      (section) => section.querySelector('h2')?.textContent === 'Waitlist',
    )!;
    const waitlistCounts = [...waitlist.querySelectorAll('dt, dd')].map((item) =>
      item.textContent.trim(),
    );
    expect(waitlistCounts).toEqual([
      'Entries joined',
      '7',
      'Offers issued',
      '4',
      'Offers claimed',
      '1',
      'Offers expired',
      '2',
      'Offer claim conversion',
      '25%',
    ]);
    expect(page.querySelectorAll('app-analytics-trend details table tbody tr')).toHaveLength(4);
    expect(page.querySelector('a[href="/staff/deals/test-deal/analytics"]')?.textContent).toContain(
      'Canvas bag',
    );
    expect(page.querySelector('time')?.getAttribute('datetime')).toBe(report.observedAt);
  });

  it('sends calendar, status, and trend filters and refreshes the submitted selection', async () => {
    const analytics = vi.fn(() => of(report));
    const { harness } = await open(analytics);
    const page = harness.routeNativeElement!;
    control(page, 'from', '12/5/2026');
    control(page, 'through', '12/6/2026');
    control(page, 'granularity', 'week');
    control(page, 'status', 'Live');
    control(page, 'trendCurrency', 'EUR');
    page
      .querySelector<HTMLFormElement>('form')!
      .dispatchEvent(new Event('submit', { cancelable: true }));
    const expected = {
      from: '2026-12-05T00:00:00.000Z',
      to: '2026-12-07T00:00:00.000Z',
      granularity: 'week',
      status: 'Live',
      trendCurrency: 'EUR',
    };
    expect(analytics).toHaveBeenLastCalledWith(null, expect.objectContaining(expected));
    const refresh = [...page.querySelectorAll('button')].find(
      (button) => button.textContent.trim() === 'Refresh',
    )!;
    refresh.click();
    expect(analytics).toHaveBeenCalledTimes(3);
    expect(analytics).toHaveBeenLastCalledWith(null, expect.objectContaining(expected));
    control(page, 'through', '12/4/2026');
    page
      .querySelector<HTMLFormElement>('form')!
      .dispatchEvent(new Event('submit', { cancelable: true }));
    harness.detectChanges();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain(
      'Choose both dates in order',
    );
    expect(analytics).toHaveBeenCalledTimes(3);
  });

  it('shows missing data and API errors without displaying fake results', async () => {
    const analytics = vi
      .fn<(id: string | null, filters: AnalyticsFilters) => Observable<AnalyticsReport>>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })))
      .mockReturnValue(of({ ...report, totalDeals: 0, inventory: null, topDeals: [] }));
    const { harness } = await open(analytics);
    const page = harness.routeNativeElement!;
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('Analytics unavailable');
    expect(page.querySelector('.kpis')).toBeNull();
    [...page.querySelectorAll('button')]
      .find((button) => button.textContent.trim() === 'Refresh')!
      .click();
    harness.detectChanges();
    expect(page.querySelector('[role="status"]')?.textContent).toContain(
      'No deals match these filters',
    );
    expect(page.querySelector('.kpis')).toBeNull();
  });

  it('uses the per-deal endpoint and shows its status and unavailable sell-out time', async () => {
    const analytics = vi.fn(() =>
      of({
        ...report,
        deal: {
          id: 'test-deal',
          title: 'Canvas bag',
          status: 'Live' as const,
          goLiveAt: report.period.from,
          firstSoldOutAt: null,
          minutesToFirstSellOut: null,
        },
      }),
    );
    const { harness, listStaff } = await open(analytics, '/staff/deals/test-deal/analytics');
    expect(analytics).toHaveBeenCalledExactlyOnceWith('test-deal', {});
    expect(listStaff).not.toHaveBeenCalled();
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toContain('Canvas bag');
    expect(harness.routeNativeElement?.textContent).toContain('First sell-out N/A');
    expect(
      harness.routeNativeElement?.querySelector('select[formcontrolname="dealId"]'),
    ).toBeNull();
  });

  it('distinguishes a missing API route from an inaccessible deal and invalid filters', async () => {
    const analytics = vi
      .fn<(id: string | null, filters: AnalyticsFilters) => Observable<AnalyticsReport>>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404, error: null })))
      .mockReturnValueOnce(
        throwError(() => new HttpErrorResponse({ status: 404, error: { code: 'RESOURCE_NOT_FOUND' } })),
      )
      .mockReturnValueOnce(
        throwError(() => new HttpErrorResponse({ status: 400, error: { code: 'VALIDATION_FAILED' } })),
      );
    const { harness } = await open(analytics, '/staff/deals/test-deal/analytics');
    const page = harness.routeNativeElement!;
    const alert = () => page.querySelector('[role="alert"]')?.textContent;
    const refresh = () => {
      [...page.querySelectorAll('button')].find((button) => button.textContent.trim() === 'Refresh')!.click();
      harness.detectChanges();
    };

    expect(alert()).toContain('Analytics endpoints are missing from the running API');
    refresh();
    expect(alert()).toContain('This deal is unavailable or you do not have access to it');
    refresh();
    expect(alert()).toContain('Check the analytics filters and date range');
  });
});
