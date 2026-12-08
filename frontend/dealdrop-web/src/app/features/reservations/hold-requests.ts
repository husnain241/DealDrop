import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { Account } from '../auth/auth.service';
import { Deal } from '../deals/deal-api';
import { HoldReceipt, ReservationApi, reservationError } from './reservation-api';
import { canReserve, validQuantity } from './reservation-rules';

interface Intent {
  readonly quantity: number;
  readonly key: string;
  readonly pending: boolean;
  readonly uncertain: boolean;
  readonly error?: string;
  readonly receipt?: HoldReceipt;
}

@Injectable({ providedIn: 'root' })
export class HoldRequests {
  private readonly api = inject(ReservationApi);
  private readonly intents = signal<Record<string, Intent>>({});

  get(user: Account, dealId: string): Intent | undefined {
    return this.intents()[this.scope(user, dealId)];
  }

  submit(user: Account, dealId: string, deal: Deal | undefined, quantity: number | null): void {
    if (user.role !== 'Customer' || !user.isActive) return;
    const scope = this.scope(user, dealId);
    const previous = this.intents()[scope];
    if (previous?.pending || previous?.receipt) return;
    let intent: Intent;
    if (previous?.uncertain) {
      intent = { ...previous, pending: true, error: undefined };
    } else {
      if (!deal || deal.id !== dealId || !canReserve(user, deal) || !validQuantity(quantity, deal))
        return;
      intent = { quantity, key: crypto.randomUUID(), pending: true, uncertain: false };
    }
    this.set(scope, intent);
    // A root-owned request survives route changes while the tab is open.
    this.api.reserve(dealId, intent.quantity, intent.key).subscribe({
      next: (receipt) => this.set(scope, { ...intent, pending: false, uncertain: false, receipt }),
      error: (error: unknown) => {
        const uncertain =
          error instanceof HttpErrorResponse
            ? error.status === 0 ||
              error.status === 408 ||
              error.status >= 500 ||
              (intent.uncertain && !isBusinessRejection(error))
            : true;
        this.set(scope, { ...intent, pending: false, uncertain, error: reservationError(error) });
      },
    });
  }

  takeReceipt(user: Account, dealId: string): HoldReceipt | undefined {
    const scope = this.scope(user, dealId);
    const receipt = this.intents()[scope]?.receipt;
    if (!receipt) return undefined;
    this.intents.update((current) => {
      const remaining = { ...current };
      delete remaining[scope];
      return remaining;
    });
    return receipt;
  }

  private scope(user: Account, dealId: string): string {
    return user.id + '/' + dealId;
  }

  private set(scope: string, value: Intent): void {
    this.intents.update((current) => ({ ...current, [scope]: value }));
  }
}

function isBusinessRejection(error: HttpErrorResponse): boolean {
  return (
    error.status === 409 &&
    ['DEAL_NOT_LIVE', 'INSUFFICIENT_STOCK', 'CUSTOMER_LIMIT_EXCEEDED'].includes(error.error?.code)
  );
}
