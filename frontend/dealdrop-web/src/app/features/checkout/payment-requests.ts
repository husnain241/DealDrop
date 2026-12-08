import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { Subject } from 'rxjs';
import { Account } from '../auth/auth.service';
import { Reservation } from '../reservations/reservation-api';
import { Payment, PaymentApi, paymentError } from './payment-api';
import { canPay, TestCard, TestScenario, testCards } from './payment-rules';

interface Intent {
  key: string;
  scenario: TestScenario;
  paymentId?: string;
}

interface RequestState {
  intent?: Intent;
  submitting?: boolean;
  error?: string;
  conflict?: boolean;
}

const uuid = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i;

@Injectable({ providedIn: 'root' })
export class PaymentRequests {
  private readonly api = inject(PaymentApi);
  private readonly states = signal<Record<string, RequestState>>({});
  private readonly resolved = new Subject<string>();
  readonly completed = this.resolved.asObservable();

  state(user: Account, reservationId: string): RequestState {
    const scope = this.scope(user, reservationId);
    return this.states()[scope] ?? { intent: this.readIntent(scope) };
  }

  submit(user: Account, reservation: Reservation, now: number, card?: TestCard): boolean {
    if (!canPay(user, reservation, now)) return false;
    const scope = this.scope(user, reservation.id);
    const previous = this.state(user, reservation.id);
    if (previous.submitting || previous.intent?.paymentId || previous.conflict) return false;
    if (previous.intent)
      card = testCards.find(({ scenario }) => scenario === previous.intent?.scenario);
    if (!card) return false;

    const intent = previous.intent ?? { key: crypto.randomUUID(), scenario: card.scenario };
    this.save(scope, { intent, submitting: true });
    // Keep the original submission in flight across route changes. Refreshes can recover via GET.
    this.api.pay(reservation.id, card, intent.key).subscribe({
      next: (payment) => {
        this.save(
          scope,
          payment.status === 'Pending' ? { intent: { ...intent, paymentId: payment.id } } : {},
        );
        this.resolved.next(reservation.id);
      },
      error: (error: unknown) => {
        const problem = error instanceof HttpErrorResponse ? error.error?.code : null;
        const declined =
          error instanceof HttpErrorResponse &&
          error.status === 422 &&
          problem === 'PAYMENT_DECLINED';
        const invalid = !previous.intent && problem === 'INVALID_TEST_CARD';
        this.save(scope, {
          intent: declined || invalid ? undefined : intent,
          error: paymentError(error),
          conflict: problem === 'IDEMPOTENCY_CONFLICT',
        });
        this.resolved.next(reservation.id);
      },
    });
    return true;
  }

  observe(user: Account, reservation: Reservation, payment?: Payment): void {
    if (reservation.customerId !== user.id) return;
    const state = this.state(user, reservation.id);
    if (!state.intent || state.submitting) return;
    const terminalReservation = ['Confirmed', 'Cancelled', 'Expired'].includes(reservation.status);
    const terminalPayment =
      payment && payment.id === state.intent.paymentId && payment.status !== 'Pending';
    if (terminalReservation || terminalPayment) this.save(this.scope(user, reservation.id), {});
  }

  private scope(user: Account, reservationId: string): string {
    return 'dealdrop.payment/' + user.id + '/' + reservationId;
  }

  private readIntent(scope: string): Intent | undefined {
    try {
      const intent: Intent | null = JSON.parse(sessionStorage.getItem(scope) ?? 'null');
      if (
        intent &&
        typeof intent.key === 'string' &&
        uuid.test(intent.key) &&
        testCards.some(({ scenario }) => scenario === intent.scenario) &&
        (intent.paymentId === undefined ||
          (typeof intent.paymentId === 'string' && uuid.test(intent.paymentId)))
      )
        return { key: intent.key, scenario: intent.scenario, paymentId: intent.paymentId };
    } catch {
      // In-memory protection still covers the current page when tab storage is unavailable.
    }
    return undefined;
  }

  private save(scope: string, state: RequestState): void {
    this.states.update((states) => ({ ...states, [scope]: state }));
    try {
      if (state.intent) sessionStorage.setItem(scope, JSON.stringify(state.intent));
      else sessionStorage.removeItem(scope);
    } catch {
      // Recover committed attempts from the server if tab storage is unavailable.
    }
  }
}
