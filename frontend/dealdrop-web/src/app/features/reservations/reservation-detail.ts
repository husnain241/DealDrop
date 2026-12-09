import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  EMPTY,
  expand,
  finalize,
  map,
  of,
  Subject,
  switchMap,
  tap,
  timer,
} from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { RecordReference } from '../../shared/record-reference';
import { Deal, DealApi, Page } from '../deals/deal-api';
import { DealImage } from '../deals/deal-image';
import { PaymentHistory } from '../checkout/payment-history';
import { PaymentRequests } from '../checkout/payment-requests';
import { HistoryEntry, Reservation, ReservationApi, reservationError } from './reservation-api';
import { canCancel, remainingHold, statusLabel } from './reservation-rules';
import { HoldClock, refreshHeld, ReservationBadge } from './reservation-ui';

@Component({
  selector: 'app-cancel-reservation-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>Cancel this reservation?</h2>
    <mat-dialog-content
      >The held units will be released if the reservation is still eligible.</mat-dialog-content
    >
    <mat-dialog-actions align="end">
      <button mat-button [mat-dialog-close]="false" cdkFocusInitial>Keep reservation</button>
      <button mat-flat-button [mat-dialog-close]="true">Confirm cancellation</button>
    </mat-dialog-actions>
  `,
})
class CancelReservationDialog {}

@Component({
  selector: 'app-reservation-detail',
  imports: [
    CurrencyPipe,
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    MatDialogModule,
    DealImage,
    ReservationBadge,
    PaymentHistory,
    RecordReference,
  ],
  templateUrl: './reservation-detail.html',
  styleUrls: ['../deals/deal-ui.scss', './reservations.scss'],
})
export class ReservationDetail {
  private readonly api = inject(ReservationApi);
  private readonly deals = inject(DealApi);
  private readonly dialog = inject(MatDialog);
  private readonly paymentRequests = inject(PaymentRequests);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly staff = this.route.snapshot.data['staff'] === true;
  protected readonly receipt =
    !this.staff && this.route.snapshot.queryParamMap.get('receipt') === '1';
  protected readonly item = signal<Reservation | null>(null);
  protected readonly product = signal<Deal | null>(null);
  protected readonly history = signal<Page<HistoryEntry> | null>(null);
  protected readonly clock = new HoldClock();
  protected readonly user = inject(AuthService).user;
  protected readonly countdown = remainingHold;
  protected readonly statusLabel = statusLabel;
  protected readonly canCancel = canCancel;
  protected readonly loading = signal(true);
  protected readonly historyLoading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly historyError = signal('');
  protected readonly mutationError = signal('');
  protected readonly notice = signal('');
  private readonly request = new BehaviorSubject(this.route.snapshot.paramMap.get('id')!);
  private readonly productRequest = new Subject<string>();
  private readonly historyRequest = new Subject<{ id: string; page: number; pageSize: number }>();
  private historyPaging = { page: 1, pageSize: 20 };

  constructor() {
    this.productRequest
      .pipe(
        switchMap((dealId) =>
          (this.staff
            ? this.deals.staffDeal(dealId).pipe(map((result) => result.deal))
            : this.deals.publicDeal(dealId).pipe(map((result) => result.data))
          ).pipe(catchError(() => of(null))),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((product) => this.product.set(product));

    this.historyRequest
      .pipe(
        tap(() => {
          this.historyLoading.set(true);
          this.historyError.set('');
        }),
        switchMap(({ id, page, pageSize }) =>
          this.api.history(id, page, pageSize).pipe(
            catchError((error: unknown) => {
              this.historyLoading.set(false);
              this.history.set(null);
              this.historyError.set(reservationError(error));
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.history.set(result.data);
        this.historyLoading.set(false);
      });

    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id')!;
      if (id !== this.request.value) {
        this.item.set(null);
        this.product.set(null);
        this.history.set(null);
        this.notice.set('');
        this.mutationError.set('');
        this.historyPaging = { page: 1, pageSize: 20 };
        this.request.next(id);
      }
    });

    this.request
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap((id) => {
          const fetch = () => this.api.get(id, this.staff);
          return fetch().pipe(
            expand((result) =>
              !this.staff && result.data.status === 'PaymentPending'
                ? timer(3000).pipe(switchMap(fetch))
                : refreshHeld(result, [result.data], fetch),
            ),
            catchError((error: unknown) => {
              this.error.set(reservationError(error));
              this.item.set(null);
              this.loading.set(false);
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        const before = this.item();
        const explicit = this.loading();
        this.item.set(result.data);
        this.clock.sync(result.serverTime);
        this.loading.set(false);
        if (explicit || before?.id !== result.data.id || before.status !== result.data.status) {
          this.productRequest.next(result.data.dealId);
          this.loadHistory();
        }
      });
  }

  protected refresh(): void {
    this.request.next(this.request.value);
  }

  protected loadHistory(): void {
    if (!this.staff && this.item())
      this.historyRequest.next({ id: this.request.value, ...this.historyPaging });
  }

  protected changePage(event: PageEvent): void {
    this.historyPaging = { page: event.pageIndex + 1, pageSize: event.pageSize };
    this.loadHistory();
  }

  protected paymentInProgress(item: Reservation): boolean {
    const user = this.user();
    return !!user && !!this.paymentRequests.state(user, item.id).intent;
  }

  protected cancel(): void {
    const item = this.item();
    if (
      this.staff ||
      this.busy() ||
      !item ||
      this.paymentInProgress(item) ||
      !canCancel(this.user(), item, this.clock.now())
    )
      return;
    this.busy.set(true);
    this.mutationError.set('');
    this.notice.set('');
    this.dialog
      .open(CancelReservationDialog, { autoFocus: 'first-tabbable' })
      .afterClosed()
      .pipe(
        switchMap((confirmed) =>
          confirmed && this.request.value === item.id && !this.paymentInProgress(item)
            ? this.api.cancel(item.id)
            : EMPTY,
        ),
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => {
          if (this.request.value !== item.id) return;
          this.notice.set('Reservation cancelled. The held stock was released.');
          this.refresh();
        },
        error: (error: unknown) => {
          if (this.request.value !== item.id) return;
          this.mutationError.set(reservationError(error));
          this.refresh();
        },
      });
  }
}
