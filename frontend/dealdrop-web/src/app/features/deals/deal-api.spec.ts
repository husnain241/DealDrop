import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { DealApi, dealError, DealInput } from './deal-api';

describe('Deal API', () => {
  let api: DealApi;
  let http: HttpTestingController;
  const csrf = vi.fn(async () => undefined);
  const clearSession = vi.fn();
  const input: DealInput = {
    title: 'Mug',
    description: 'Steel travel mug',
    imageUrl: 'https://example.test/mug.png',
    originalPrice: 40,
    dealPrice: 25,
    currency: 'USD',
    goLiveAt: '2026-12-08T12:00:00Z',
    endAt: '2026-12-08T13:00:00Z',
    customerLimit: 2,
    holdDurationSeconds: 300,
  };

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
    api = TestBed.inject(DealApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    document.cookie = 'XSRF-TOKEN=; Max-Age=0; Path=/';
  });

  it('uses only contract paging parameters and reads the server Date header', async () => {
    const pending = firstValueFrom(api.listPublic(2, 12));
    const timestamp = 'Tue, 08 Dec 2026 12:00:00 GMT';
    http
      .expectOne('/api/v1/deals?page=2&pageSize=12')
      .flush(
        { items: [], totalCount: 20, page: 2, pageSize: 12 },
        { headers: { Date: timestamp } },
      );
    expect(await pending).toEqual({
      data: { items: [], totalCount: 20, page: 2, pageSize: 12 },
      serverTime: Date.parse(timestamp),
    });
  });

  it('reconciles via the protected read endpoint without fetching a CSRF token', async () => {
    const pending = firstValueFrom(api.reconcileInventory('deal/id'));
    const rejection = expect(pending).rejects.toMatchObject({ status: 401 });
    const request = http.expectOne({
      method: 'GET',
      url: '/api/v1/staff/deals/deal%2Fid/inventory/reconciliation',
    });
    request.flush({}, { status: 401, statusText: 'Unauthorized' });
    await rejection;
    expect(csrf).not.toHaveBeenCalled();
    expect(clearSession).toHaveBeenCalledOnce();
  });

  it('uses the analytics routes and preserves UTC filters for overview and deal reads', async () => {
    const allDeals = firstValueFrom(api.analytics(null, { dealId: undefined }));
    http.expectOne({ method: 'GET', url: '/api/v1/staff/analytics/overview' }).flush({});
    await allDeals;

    const id = '674fa625-9a81-49fd-a087-e4e029d68f27';
    const from = '2026-12-01T00:00:00.000Z';
    const to = '2026-12-10T00:00:00.000Z';
    const filtered = firstValueFrom(api.analytics(null, { dealId: id, from, to, status: 'Live' }));
    const overview = http.expectOne((req) => req.url === '/api/v1/staff/analytics/overview');
    expect(overview.request.params.get('dealId')).toBe(id);
    expect(overview.request.params.get('from')).toBe(from);
    expect(overview.request.params.get('to')).toBe(to);
    expect(overview.request.params.get('status')).toBe('Live');
    overview.flush({});
    await filtered;

    const detail = firstValueFrom(api.analytics(id, { from, to, granularity: 'week' }));
    const deal = http.expectOne((req) => req.url === `/api/v1/staff/deals/${id}/analytics`);
    expect(deal.request.method).toBe('GET');
    expect(deal.request.params.keys().sort()).toEqual(['from', 'granularity', 'to']);
    deal.flush({});
    await detail;
    expect(csrf).not.toHaveBeenCalled();
  });

  it('bootstraps CSRF before sending an empty schedule POST or a typed adjustment', async () => {
    document.cookie = 'XSRF-TOKEN=xsrf-test; Path=/';
    const scheduled = firstValueFrom(api.schedule('sample'));
    expect(csrf).toHaveBeenCalledTimes(1);
    http.expectNone('/api/v1/staff/deals/sample/schedule');
    await Promise.resolve();
    const scheduleRequest = http.expectOne({
      method: 'POST',
      url: '/api/v1/staff/deals/sample/schedule',
    });
    expect(scheduleRequest.request.body).toBeNull();
    expect(scheduleRequest.request.headers.get('X-XSRF-TOKEN')).toBe('xsrf-test');
    scheduleRequest.flush({ deal: { status: 'Scheduled' } });
    expect((await scheduled).deal.status).toBe('Scheduled');

    const adjustment = { quantityDelta: -2, reason: 'Inventory count' };
    const adjusted = firstValueFrom(api.adjust('sample', adjustment));
    const rejection = expect(adjusted).rejects.toMatchObject({ status: 409 });
    await Promise.resolve();
    const request = http.expectOne({
      method: 'POST',
      url: '/api/v1/staff/deals/sample/stock-adjustments',
    });
    expect(request.request.body).toEqual(adjustment);
    request.flush({ code: 'INSUFFICIENT_STOCK' }, { status: 409, statusText: 'Conflict' });
    await rejection;
    expect(csrf).toHaveBeenCalledTimes(2);
  });

  it('sends initial stock on create only and keeps the staff data endpoints separate', async () => {
    const creating = firstValueFrom(api.create({ ...input, totalStock: 0 }));
    await Promise.resolve();
    const create = http.expectOne({ method: 'POST', url: '/api/v1/staff/deals' });
    expect(create.request.body).toEqual({ ...input, totalStock: 0 });
    create.flush({ deal: { id: 'sample' } });
    await creating;

    const editing = firstValueFrom(api.edit('sample', input));
    await Promise.resolve();
    const edit = http.expectOne({ method: 'PUT', url: '/api/v1/staff/deals/sample' });
    expect(edit.request.body).toEqual(input);
    edit.flush({});
    await editing;

    const inventory = firstValueFrom(api.inventory('sample'));
    http.expectOne('/api/v1/staff/deals/sample/inventory').flush({ availableStock: 0 });
    expect((await inventory).availableStock).toBe(0);
    const ledger = firstValueFrom(api.ledger('sample', 3, 20));
    http.expectOne('/api/v1/staff/deals/sample/ledger?page=3&pageSize=20').flush({ items: [] });
    expect((await ledger).items).toEqual([]);
  });

  it('clears a revoked staff session and presents useful authorization errors', async () => {
    const detail = firstValueFrom(api.staffDeal('sample'));
    const rejection = detail.catch((error: unknown) => dealError(error));
    http
      .expectOne('/api/v1/staff/deals/sample')
      .flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(await rejection).toContain('Log in again');
    expect(clearSession).toHaveBeenCalledOnce();

    const hidden = firstValueFrom(api.publicDeal('hidden')).catch((error: unknown) =>
      dealError(error),
    );
    http.expectOne('/api/v1/deals/hidden').flush({}, { status: 404, statusText: 'Not Found' });
    expect(await hidden).toContain('unavailable');
    expect(clearSession).toHaveBeenCalledOnce();
  });
});
