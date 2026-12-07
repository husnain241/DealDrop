import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, switchMap, tap } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { DealApi, dealError, Page, StaffDeal } from './deal-api';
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
    DealStatus,
    ScheduleAction,
  ],
  templateUrl: './staff-deal-list.html',
  styleUrls: ['./deal-ui.scss'],
  styles: `
    .deal-row {
      display: grid;
      gap: 0.85rem;
    }
    .row-title {
      display: flex;
      gap: 0.75rem;
      flex-wrap: wrap;
      align-items: center;
    }
    h2 {
      overflow-wrap: anywhere;
    }
  `,
})
export class StaffDealList {
  private readonly api = inject(DealApi);
  protected readonly user = inject(AuthService).user;
  protected readonly actions = staffActions;
  protected readonly result = signal<Page<StaffDeal> | null>(null);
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
