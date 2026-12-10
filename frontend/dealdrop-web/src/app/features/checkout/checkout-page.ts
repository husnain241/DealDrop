import { CurrencyPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  catchError,
  defaultIfEmpty,
  distinctUntilChanged,
  EMPTY,
  expand,
  filter,
  map,
  merge,
  Observable,
  of,
  retry,
  startWith,
  Subject,
  switchMap,
  tap,
  throwError,
  timer,
} from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Deal, DealApi, Timed } from '../deals/deal-api';
import { DealImage } from '../deals/deal-image';
import { Reservation, ReservationApi } from '../reservations/reservation-api';
import { remainingHold } from '../reservations/reservation-rules';
import { HoldClock, refreshHeld, ReservationBadge } from '../reservations/reservation-ui';
import { Order, Payment, PaymentApi, paymentError } from './payment-api';
import { PaymentRequests } from './payment-requests';
import { canPay, findTestCard, testCards } from './payment-rules';

interface CheckoutState {
  reservation: Reservation;
  payment: Payment | undefined;
}

const pendingPollMs = 3000;

@Component({
  selector: 'app-checkout-page',
  imports: [
    CurrencyPipe,
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    DealImage,
    ReservationBadge,
  ],
  templateUrl: './checkout-page.html',
  styleUrls: ['../deals/deal-ui.scss', './checkout.scss'],
})
export class CheckoutPage {
  private readonly reservationApi = inject(ReservationApi);
  private readonly payments = inject(PaymentApi);
  private readonly requests = inject(PaymentRequests);
  private readonly deals = inject(DealApi);
  private readonly route = inject(ActivatedRoute);
  private readonly reload = new Subject<void>();
  private readonly readProduct = new Subject<string | null>();
  private readonly findOrder = new Subject<string | null>();
  protected readonly user = inject(AuthService).user;
  protected readonly checkout = signal<CheckoutState | null>(null);
  protected readonly product = signal<Deal | null>(null);
  protected readonly order = signal<Order | null>(null);
  protected readonly reservationId = signal('');
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly cardNumber = new FormControl('', { nonNullable: true });
  protected readonly cardError = signal('');
  protected readonly testCards = testCards;
  protected readonly clock = new HoldClock();
  protected readonly countdown = remainingHold;
  protected readonly request = computed(() => {
    const user = this.user();
    const current = this.checkout();
    return user && current ? this.requests.state(user, current.reservation.id) : {};
  });
  protected readonly pending = computed(() => {
    const current = this.checkout();
    return (
      current?.reservation.status === 'PaymentPending' ||
      current?.payment?.status === 'Pending' ||
      !!this.request().intent?.paymentId
    );
  });
  protected readonly eligible = computed(() => {
    const current = this.checkout();
    return (
      !!current &&
      !this.loading() &&
      !this.error() &&
      !this.pending() &&
      !this.request().submitting &&
      current.payment?.status !== 'Approved' &&
      canPay(this.user(), current.reservation, this.clock.now())
    );
  });

  constructor() {
    this.readProduct
      .pipe(
        switchMap((id) =>
          id
            ? this.deals.publicDeal(id).pipe(
                map(({ data }) => data),
                catchError(() => of(null)),
              )
            : of(null),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((product) => this.product.set(product));

    this.findOrder
      .pipe(
        switchMap((id) =>
          id
            ? this.payments.orderForPayment(id).pipe(
                defaultIfEmpty(null),
                catchError(() => of(null)),
              )
            : of(null),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((order) => this.order.set(order));

    this.route.paramMap
      .pipe(
        map((params) => params.get('reservationId')!),
        distinctUntilChanged(),
        tap((id) => {
          this.reservationId.set(id);
          this.checkout.set(null);
          this.readProduct.next(null);
          this.findOrder.next(null);
          this.cardNumber.reset();
          this.cardError.set('');
        }),
        switchMap((id) =>
          merge(
            this.reload,
            this.requests.completed.pipe(filter((reservationId) => reservationId === id)),
          ).pipe(
            startWith(undefined),
            switchMap(() => this.watch(id)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        const before = this.checkout();
        const current = result.data;
        const explicit = this.loading();
        this.checkout.set(current);
        this.clock.sync(result.serverTime);
        this.loading.set(false);
        const user = this.user();
        if (user) this.requests.observe(user, current.reservation, current.payment);

        if (
          explicit ||
          before?.reservation.status !== current.reservation.status ||
          before.payment?.status !== current.payment?.status
        ) {
          this.readProduct.next(current.reservation.dealId);
        }
        if (
          current.reservation.status === 'Confirmed' &&
          current.payment?.status === 'Approved' &&
          (explicit ||
            before?.reservation.status !== 'Confirmed' ||
            before.payment?.id !== current.payment.id)
        ) {
          this.findOrder.next(current.payment.id);
        }
      });
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected submit(resend = false): void {
    const current = this.checkout();
    const user = this.user();
    if (!current || !user || !this.eligible()) return;
    const card = resend ? undefined : findTestCard(this.cardNumber.value);
    this.cardNumber.reset();
    if (!resend && !card) {
      this.cardError.set('Enter a supported test card number.');
      return;
    }
    this.cardError.set('');
    this.requests.submit(user, current.reservation, this.clock.now(), card);
  }

  private watch(id: string): Observable<Timed<CheckoutState>> {
    this.loading.set(true);
    this.error.set('');
    const fetch = () => this.fetch(id);
    return fetch().pipe(
      expand((snapshot) => {
        const { reservation, payment } = snapshot.data;
        if (reservation.status === 'PaymentPending' || payment?.status === 'Pending') {
          return timer(pendingPollMs).pipe(switchMap(fetch));
        }
        return refreshHeld(snapshot, [reservation], fetch);
      }),
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && [401, 403, 404].includes(error.status)) {
          this.checkout.set(null);
          this.readProduct.next(null);
          this.findOrder.next(null);
          this.cardNumber.reset();
        }
        this.error.set(paymentError(error));
        this.loading.set(false);
        return EMPTY;
      }),
    );
  }

  private fetch(id: string): Observable<Timed<CheckoutState>> {
    return this.reservationApi.get(id, false).pipe(
      switchMap(({ data: reservation, serverTime }) =>
        this.payments.history(id, 1, 1).pipe(
          switchMap(({ items }) => {
            const latest = items[0];
            return latest?.status === 'Pending' ? this.payments.payment(latest.id) : of(latest);
          }),
          map((payment) => ({ data: { reservation, payment }, serverTime })),
        ),
      ),
      retry({
        count: 2,
        delay: (error: unknown, attempt) =>
          error instanceof HttpErrorResponse &&
          (error.status === 0 || error.status === 408 || error.status >= 500)
            ? timer(pendingPollMs * attempt)
            : throwError(() => error),
      }),
    );
  }
}
