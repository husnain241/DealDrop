import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, EMPTY, expand, switchMap, tap } from 'rxjs';
import { Page } from '../deals/deal-api';
import { shortReference } from '../../shared/record-reference';
import { Reservation, ReservationApi, reservationError } from './reservation-api';
import { remainingHold } from './reservation-rules';
import { HoldClock, refreshHeld, ReservationBadge } from './reservation-ui';

@Component({
  selector: 'app-reservation-list',
  imports: [
    CurrencyPipe,
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    ReservationBadge,
  ],
  templateUrl: './reservation-list.html',
  styleUrls: ['../deals/deal-ui.scss', './reservations.scss'],
})
export class ReservationList {
  private readonly api = inject(ReservationApi);
  protected readonly staff = inject(ActivatedRoute).snapshot.data['staff'] === true;
  protected readonly base = this.staff ? '/staff/reservations' : '/my-reservations';
  protected readonly result = signal<Page<Reservation> | null>(null);
  protected readonly error = signal('');
  protected readonly loading = signal(true);
  protected readonly clock = new HoldClock();
  protected readonly countdown = remainingHold;
  protected readonly reference = shortReference;
  private readonly paging = new BehaviorSubject({ page: 1, pageSize: 20 });

  constructor() {
    this.paging
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap(({ page, pageSize }) => {
          const fetch = () => this.api.list(this.staff, page, pageSize);
          return fetch().pipe(
            expand((result) => refreshHeld(result, result.data.items, fetch)),
            catchError((error: unknown) => {
              this.error.set(reservationError(error));
              this.loading.set(false);
              this.result.set(null);
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result.data);
        this.clock.sync(result.serverTime);
        this.loading.set(false);
      });
  }

  protected refresh(): void {
    this.paging.next(this.paging.value);
  }

  protected changePage(event: PageEvent): void {
    this.paging.next({ page: event.pageIndex + 1, pageSize: event.pageSize });
  }
}
