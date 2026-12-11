import { DatePipe } from '@angular/common';
import { Component, inject, LOCALE_ID, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  combineLatest,
  distinctUntilChanged,
  EMPTY,
  map,
  switchMap,
} from 'rxjs';
import { StatusBadge } from '../../shared/status-badge';
import { DealApi, dealError, InventoryReconciliation, StockBalances } from './deal-api';

@Component({
  selector: 'app-staff-reconciliation',
  imports: [DatePipe, RouterLink, MatButtonModule, MatProgressSpinnerModule, StatusBadge],
  templateUrl: './staff-reconciliation.html',
  styleUrls: ['./deal-ui.scss', './staff-reconciliation.scss'],
})
export class StaffReconciliation {
  private readonly api = inject(DealApi);
  private readonly route = inject(ActivatedRoute);
  private readonly locale = inject(LOCALE_ID);
  private readonly counts = new Intl.NumberFormat(this.locale);
  private readonly signedCounts = new Intl.NumberFormat(this.locale, { signDisplay: 'exceptZero' });
  private readonly refreshes = new BehaviorSubject<void>(undefined);
  protected readonly id = signal(this.route.snapshot.paramMap.get('id')!);
  protected readonly result = signal<InventoryReconciliation | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly balances = [
    { key: 'totalStock', label: 'Total' },
    { key: 'availableStock', label: 'Available' },
    { key: 'heldStock', label: 'Held' },
    { key: 'soldStock', label: 'Sold' },
  ] satisfies { key: keyof StockBalances; label: string }[];
  protected readonly checks = [
    { key: 'inventoryPresent', label: 'Inventory record exists' },
    { key: 'totalBalances', label: 'Total equals available plus held plus sold' },
    { key: 'quantitiesNonNegative', label: 'All actual quantities are non-negative' },
    { key: 'ledgerInitialized', label: 'Ledger has one initial stock movement' },
    { key: 'ledgerMatchesInventory', label: 'Ledger totals match actual inventory' },
    {
      key: 'heldMatchesReservations',
      label: 'Held stock matches active reservations and outstanding waitlist offers',
    },
    { key: 'soldMatchesReservations', label: 'Sold stock matches Confirmed reservations' },
  ] satisfies { key: keyof InventoryReconciliation['invariants']; label: string }[];

  constructor() {
    const dealId = this.route.paramMap.pipe(
      map((params) => params.get('id')!),
      distinctUntilChanged(),
    );
    combineLatest([dealId, this.refreshes])
      .pipe(
        switchMap(([id]) => {
          this.id.set(id);
          this.loading.set(true);
          this.result.set(null);
          this.error.set('');
          return this.api.reconcileInventory(id).pipe(
            catchError((error: unknown) => {
              this.loading.set(false);
              this.error.set(dealError(error));
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.refreshes.next();
  }

  protected format(value: string | null | undefined, signed = false): string {
    return value == null
      ? 'Unavailable'
      : (signed ? this.signedCounts : this.counts).format(BigInt(value));
  }
}
