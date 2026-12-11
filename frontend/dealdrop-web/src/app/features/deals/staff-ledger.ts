import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, switchMap, tap } from 'rxjs';
import { InventorySummary } from '../../shared/inventory-summary';
import { StatusBadge } from '../../shared/status-badge';
import { userRoleLabel } from '../users/users-api';
import { DealApi, dealError, LedgerPage } from './deal-api';

const movements = new Map([
  ['InitialStock', 'Initial stock'],
  ['Reserve', 'Reservation held'],
  ['Cancel', 'Hold cancelled'],
  ['Expire', 'Hold expired'],
  ['Confirm', 'Purchase confirmed'],
  ['Adjustment', 'Stock adjusted'],
  ['WaitlistOffer', 'Waitlist offer allocated'],
  ['WaitlistRelease', 'Waitlist offer released'],
  ['WaitlistClaim', 'Waitlist offer claimed'],
]);

@Component({
  selector: 'app-staff-ledger',
  imports: [
    DatePipe,
    DecimalPipe,
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    InventorySummary,
    StatusBadge,
  ],
  templateUrl: './staff-ledger.html',
  styleUrls: ['./deal-ui.scss'],
  styles: `
    .number {
      text-align: right;
      white-space: nowrap;
      font-variant-numeric: tabular-nums;
    }
    .actor-role {
      display: block;
      color: var(--dd-secondary);
    }
  `,
})
export class StaffLedger {
  private readonly api = inject(DealApi);
  private readonly route = inject(ActivatedRoute);
  protected readonly id = signal(this.route.snapshot.paramMap.get('id')!);
  protected readonly result = signal<LedgerPage | null>(null);
  protected readonly roleLabel = userRoleLabel;
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  private readonly paging = new BehaviorSubject({ page: 1, pageSize: 20 });

  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id')!;
      if (id !== this.id()) {
        this.id.set(id);
        this.result.set(null);
        this.paging.next({ page: 1, pageSize: this.paging.value.pageSize });
      }
    });
    this.paging
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap(({ page, pageSize }) =>
          this.api.ledger(this.id(), page, pageSize).pipe(
            catchError((error: unknown) => {
              this.loading.set(false);
              this.result.set(null);
              this.error.set(dealError(error));
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  protected changePage(event: PageEvent): void {
    this.paging.next({ page: event.pageIndex + 1, pageSize: event.pageSize });
  }

  protected refresh(): void {
    this.paging.next(this.paging.value);
  }

  protected movement(value: string): string {
    return movements.get(value) ?? 'Stock movement';
  }
}
