import { HttpClient, HttpErrorResponse, HttpParams, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, defer, map, Observable, switchMap, throwError } from 'rxjs';
import { AuthService, Role } from '../auth/auth.service';
import type { AnalyticsFilters, AnalyticsReport } from '../analytics/analytics-models';

export type DealStatus = 'Draft' | 'Scheduled' | 'Live' | 'SoldOut' | 'Ended';

export interface DealInput {
  title: string;
  description: string;
  imageUrl: string;
  originalPrice: number;
  dealPrice: number;
  currency: string;
  goLiveAt: string;
  endAt: string;
  customerLimit: number;
  holdDurationSeconds: number;
}

export interface CreateDealInput extends DealInput {
  totalStock: number;
}

export interface Deal extends DealInput {
  id: string;
  status: DealStatus;
  availableStock: number;
}

export interface Inventory {
  dealId: string;
  totalStock: number;
  availableStock: number;
  heldStock: number;
  soldStock: number;
  updatedAt: string;
}

export interface StaffDeal {
  deal: Deal;
  createdByUserId: string;
  createdAt: string;
  updatedAt: string;
  inventory: Inventory;
}

export interface LedgerEntry {
  id: string;
  dealId: string;
  reservationId: string | null;
  waitlistEntryId?: string | null;
  actorUserId: string | null;
  actorType: 'User' | 'System';
  actorName?: string | null;
  actorRole?: Role | null;
  movementType: string;
  totalDelta: number;
  availableDelta: number;
  heldDelta: number;
  soldDelta: number;
  reason: string;
  createdAt: string;
}

export interface Page<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface LedgerPage extends Page<LedgerEntry> {
  dealTitle?: string;
  inventory?: Inventory;
}

export interface StockBalances {
  totalStock: string;
  availableStock: string;
  heldStock: string;
  soldStock: string;
}

export interface InventoryReconciliation {
  dealId: string;
  dealTitle: string;
  actual: StockBalances | null;
  expected: StockBalances;
  differences: StockBalances | null;
  reservationTotals: Pick<StockBalances, 'heldStock' | 'soldStock'>;
  outstandingOfferStock: string;
  invariants: {
    inventoryPresent: boolean;
    totalBalances: boolean | null;
    quantitiesNonNegative: boolean | null;
    ledgerInitialized: boolean;
    ledgerMatchesInventory: boolean | null;
    heldMatchesReservations: boolean | null;
    soldMatchesReservations: boolean | null;
  };
  isConsistent: boolean;
  discrepancies: string[];
  reconciledAt: string;
}

export interface StockAdjustment {
  quantityDelta: number;
  reason: string;
}

export interface Timed<T> {
  data: T;
  serverTime: number;
}

const publicPath = '/api/v1/deals';
const staffPath = '/api/v1/staff/deals';

@Injectable({ providedIn: 'root' })
export class DealApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  listPublic(page: number, pageSize: number, includeSoldOut = false): Observable<Timed<Page<Deal>>> {
    const params: Record<string, number | boolean> = { page, pageSize };
    if (includeSoldOut) params['includeSoldOut'] = true;
    return this.http
      .get<Page<Deal>>(publicPath, { params, observe: 'response' })
      .pipe(map(withServerTime));
  }

  publicDeal(id: string): Observable<Timed<Deal>> {
    return this.http
      .get<Deal>(itemPath(publicPath, id), { observe: 'response' })
      .pipe(map(withServerTime));
  }

  listStaff(page: number, pageSize: number): Observable<Page<StaffDeal>> {
    return this.staffRequest(
      this.http.get<Page<StaffDeal>>(staffPath, { params: { page, pageSize } }),
    );
  }

  staffDeal(id: string): Observable<StaffDeal> {
    return this.staffRequest(this.http.get<StaffDeal>(itemPath(staffPath, id)));
  }

  create(input: CreateDealInput): Observable<StaffDeal> {
    return this.mutate(this.http.post<StaffDeal>(staffPath, input));
  }

  edit(id: string, input: DealInput): Observable<StaffDeal> {
    return this.mutate(this.http.put<StaffDeal>(itemPath(staffPath, id), input));
  }

  schedule(id: string): Observable<StaffDeal> {
    return this.mutate(this.http.post<StaffDeal>(itemPath(staffPath, id) + '/schedule', null));
  }

  inventory(id: string): Observable<Inventory> {
    return this.staffRequest(this.http.get<Inventory>(itemPath(staffPath, id) + '/inventory'));
  }

  reconcileInventory(id: string): Observable<InventoryReconciliation> {
    return this.staffRequest(
      this.http.get<InventoryReconciliation>(itemPath(staffPath, id) + '/inventory/reconciliation'),
    );
  }

  analytics(id: string | null, filters: AnalyticsFilters): Observable<AnalyticsReport> {
    const path = id ? itemPath(staffPath, id) + '/analytics' : '/api/v1/staff/analytics/overview';
    let params = new HttpParams();
    for (const [name, value] of Object.entries(filters)) {
      if (value) params = params.set(name, value);
    }
    return this.staffRequest(this.http.get<AnalyticsReport>(path, { params }));
  }

  adjust(id: string, input: StockAdjustment): Observable<StaffDeal> {
    return this.mutate(
      this.http.post<StaffDeal>(itemPath(staffPath, id) + '/stock-adjustments', input),
    );
  }

  ledger(id: string, page: number, pageSize: number): Observable<LedgerPage> {
    return this.staffRequest(
      this.http.get<LedgerPage>(itemPath(staffPath, id) + '/ledger', {
        params: { page, pageSize },
      }),
    );
  }

  private mutate(request: Observable<StaffDeal>): Observable<StaffDeal> {
    return this.staffRequest(defer(() => this.auth.csrf()).pipe(switchMap(() => request)));
  }

  private staffRequest<T>(request: Observable<T>): Observable<T> {
    return request.pipe(
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 401) this.auth.clearSession();
        return throwError(() => error);
      }),
    );
  }
}

function itemPath(base: string, id: string): string {
  return base + '/' + encodeURIComponent(id);
}

export function withServerTime<T>(response: HttpResponse<T>): Timed<T> {
  const headerTime = Date.parse(response.headers.get('Date') ?? '');
  return {
    data: response.body!,
    serverTime: Number.isFinite(headerTime) ? headerTime : Date.now(),
  };
}

export function dealError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse))
    return 'Could not load or save this deal. Please try again.';
  const code: unknown = error.error?.code;
  switch (error.status) {
    case 0:
      return 'Could not connect to DealDrop. Check your connection and try again.';
    case 400:
      return code === 'CSRF_VALIDATION_FAILED'
        ? 'The security token changed. Submit again when ready.'
        : 'Check the deal fields and try again.';
    case 401:
      return 'Your session has ended. Log in again to continue.';
    case 403:
      return 'You do not have permission to perform this action.';
    case 404:
      return 'This deal is unavailable or you do not have access to it.';
    case 409:
      if (code === 'INSUFFICIENT_STOCK')
        return 'Available stock changed. Refresh the inventory before adjusting it.';
      if (code === 'STOCK_LIMIT_EXCEEDED')
        return 'The adjustment would exceed the supported stock balance.';
      return 'The deal is no longer eligible for this change. Refresh the deal and try again.';
    case 429:
      return 'Too many requests. Wait a minute and try again.';
    default:
      return 'DealDrop could not complete the request. Please try again.';
  }
}
