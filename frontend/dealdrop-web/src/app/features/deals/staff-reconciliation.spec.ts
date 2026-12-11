import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { DealApi, InventoryReconciliation } from './deal-api';
import { StaffReconciliation } from './staff-reconciliation';

const zero = { totalStock: '0', availableStock: '0', heldStock: '0', soldStock: '0' };
const actual = { totalStock: '5', availableStock: '1', heldStock: '2', soldStock: '2' };
const consistent: InventoryReconciliation = {
  dealId: 'deal-id',
  dealTitle: 'Travel mug',
  actual,
  expected: actual,
  differences: zero,
  reservationTotals: { heldStock: '2', soldStock: '2' },
  outstandingOfferStock: '0',
  invariants: {
    inventoryPresent: true,
    totalBalances: true,
    quantitiesNonNegative: true,
    ledgerInitialized: true,
    ledgerMatchesInventory: true,
    heldMatchesReservations: true,
    soldMatchesReservations: true,
  },
  isConsistent: true,
  discrepancies: [],
  reconciledAt: '2026-12-08T12:00:00Z',
};

async function open(reconcileInventory: (id: string) => Observable<InventoryReconciliation>) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([{ path: 'staff/deals/:id/reconciliation', component: StaffReconciliation }]),
      { provide: DealApi, useValue: { reconcileInventory } },
    ],
  });
  return RouterTestingHarness.create('/staff/deals/deal-id/reconciliation');
}

describe('Staff inventory reconciliation', () => {
  it('loads the authorized deal, displays all inventory checks and refreshes on demand', async () => {
    const pending = new Subject<InventoryReconciliation>();
    const reconcile = vi.fn(() => pending);
    const harness = await open(reconcile);
    const page = harness.routeNativeElement!;
    const run = page.querySelector('button')!;

    expect(reconcile).toHaveBeenCalledExactlyOnceWith('deal-id');
    expect(page.textContent).toContain('Checking inventory');
    expect(page.querySelector('table')).toBeNull();
    expect(run.disabled).toBe(true);
    pending.next(consistent);
    pending.complete();
    harness.detectChanges();

    expect(page.querySelector('[role="status"]')?.textContent).toContain('Inventory consistent');
    expect(page.textContent).toContain('Travel mug');
    expect(page.querySelector('time')?.getAttribute('datetime')).toBe(consistent.reconciledAt);
    expect(page.querySelectorAll('tbody tr')).toHaveLength(4);
    expect(page.querySelectorAll('[data-tone="success"]')).toHaveLength(8);
    expect(page.textContent).toContain('Outstanding waitlist offers account for 0 held units.');
    expect(Array.from(page.querySelectorAll('nav a'), (link) => link.getAttribute('href'))).toEqual(
      ['/staff/deals/deal-id', '/staff/deals/deal-id/ledger'],
    );
    run.click();
    expect(reconcile).toHaveBeenCalledTimes(2);
  });

  it('shows differences exactly and explains failed checks', async () => {
    const report: InventoryReconciliation = {
      ...consistent,
      expected: { ...actual, totalStock: '9007199254740993', availableStock: '0' },
      differences: { ...zero, totalStock: '-9007199254740988', availableStock: '1' },
      invariants: { ...consistent.invariants, ledgerMatchesInventory: false },
      isConsistent: false,
      discrepancies: ['Actual stock differs from ledger movements.'],
    };
    const harness = await open(() => of(report));
    const page = harness.routeNativeElement!;
    expect(page.querySelector('[role="status"]')?.textContent).toContain('Discrepancies detected');
    expect(page.textContent).toContain('Actual stock differs from ledger movements.');
    expect(page.textContent).toContain('9,007,199,254,740,993');
    expect(page.textContent).toContain('-9,007,199,254,740,988');
    expect(page.textContent).toContain('+1');
    expect(page.textContent).toContain('Failed');
  });

  it('marks missing inventory as unavailable and lets staff retry an API failure', async () => {
    const report: InventoryReconciliation = {
      ...consistent,
      actual: null,
      differences: null,
      invariants: {
        inventoryPresent: false,
        totalBalances: null,
        quantitiesNonNegative: null,
        ledgerInitialized: true,
        ledgerMatchesInventory: null,
        heldMatchesReservations: null,
        soldMatchesReservations: null,
      },
      isConsistent: false,
      discrepancies: ['This deal has no inventory record.'],
    };
    const reconcile = vi
      .fn<(id: string) => Observable<InventoryReconciliation>>()
      .mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 404 })))
      .mockReturnValue(of(report));
    const harness = await open(reconcile);
    const page = harness.routeNativeElement!;
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('This deal is unavailable');
    expect(page.querySelector('table')).toBeNull();
    page.querySelector('button')!.click();
    harness.detectChanges();

    expect(page.querySelector('[role="alert"]')).toBeNull();
    expect(page.textContent).toContain('This deal has no inventory record.');
    expect(page.querySelector('tbody tr')?.textContent).toMatch(
      /Total\s*Unavailable\s*5\s*Unavailable/,
    );
    expect(reconcile).toHaveBeenCalledTimes(2);
  });
});
