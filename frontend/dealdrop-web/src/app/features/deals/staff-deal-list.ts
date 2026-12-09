import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, switchMap, tap } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { DealApi, dealError, Page, StaffDeal } from './deal-api';
import { DealImage } from './deal-image';
import { staffActions } from './deal-rules';
import { DealStatus } from './deal-status';
import { ScheduleAction } from './schedule-action';

@Component({
  selector: 'app-staff-deal-list',
  imports: [
    CurrencyPipe,
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    DealImage,
    DealStatus,
    ScheduleAction,
  ],
  templateUrl: './staff-deal-list.html',
  styleUrls: ['./deal-ui.scss'],
  styles: `
    th[scope='row'] {
      min-width: 14rem;
      overflow-wrap: anywhere;
    }
    .deal-cell {
      display: flex;
      align-items: center;
      gap: 0.85rem;
    }
    .deal-thumb {
      width: 4.5rem;
      flex-shrink: 0;
      border: 1px solid var(--dd-border);
      border-radius: 0.5rem;
      --dd-image-padding: 0.25rem;
    }
    td:last-child {
      min-width: 11rem;
    }
    small {
      color: var(--dd-secondary);
    }
  `,
})
export class StaffDealList {
  private readonly api = inject(DealApi);
  protected readonly user = inject(AuthService).user;
  protected readonly actions = staffActions;
  protected readonly result = signal<Page<StaffDeal> | null>(null);
  protected readonly query = signal('');
  protected readonly statusFilter = signal('');
  protected readonly visibleDeals = computed(() => {
    const query = this.query().trim().toLowerCase();
    const status = this.statusFilter();
    return (this.result()?.items ?? []).filter(
      ({ deal }) => (!status || deal.status === status) && deal.title.toLowerCase().includes(query),
    );
  });
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly message = signal('');
  private readonly paging = new BehaviorSubject({ page: 1, pageSize: 20 });

  constructor() {
    this.paging
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap(({ page, pageSize }) =>
          this.api.listStaff(page, pageSize).pipe(
            catchError((error: unknown) => {
              this.result.set(null);
              this.error.set(dealError(error));
              this.loading.set(false);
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
    this.message.set('');
    this.paging.next({ page: event.pageIndex + 1, pageSize: event.pageSize });
  }

  protected refresh(): void {
    this.paging.next(this.paging.value);
  }

  protected scheduled(): void {
    this.message.set('Deal scheduled.');
    this.refresh();
  }
}
