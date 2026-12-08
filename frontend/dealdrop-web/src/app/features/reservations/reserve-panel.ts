import { CurrencyPipe } from '@angular/common';
import { Component, computed, effect, inject, input } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { Deal } from '../deals/deal-api';
import { HoldRequests } from './hold-requests';
import { canReserve, quantityLimit } from './reservation-rules';

@Component({
  selector: 'app-reserve-panel',
  imports: [
    CurrencyPipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressSpinnerModule,
    RouterLink,
  ],
  template: `
    @if (deal() || intent()?.uncertain || intent()?.pending) {
      <section
        class="panel"
        aria-labelledby="reserve-title"
        [attr.aria-busy]="intent()?.pending ?? false"
      >
        <h2 id="reserve-title">Reserve this deal</h2>
        @if (intent()?.uncertain) {
          <p>
            The result is unconfirmed. Retry the same request for {{ intent()?.quantity }} units.
          </p>
          <button mat-flat-button type="button" (click)="submit()" [disabled]="intent()?.pending">
            Retry reservation
          </button>
        } @else if (intent()?.pending) {
          <p role="status">Creating your hold…</p>
        } @else if (deal(); as item) {
          @if (item.status !== 'Live' || max() < 1) {
            <p>
              @switch (item.status) {
                @case ('Scheduled') {
                  Reservations open when the deal goes live.
                }
                @case ('SoldOut') {
                  All available units are currently held or sold.
                }
                @default {
                  This deal is currently unavailable for reservations.
                }
              }
            </p>
          } @else if (!user() && auth.state().status !== 'loading') {
            <a
              mat-flat-button
              routerLink="/login"
              [queryParams]="{ returnUrl: '/deals/' + dealId() }"
              >Log in to reserve</a
            >
          } @else if (eligible()) {
            <form (submit)="$event.preventDefault(); submit()">
              <p>{{ item.availableStock }} available · {{ item.customerLimit }} per customer</p>
              <mat-form-field appearance="outline">
                <mat-label>Quantity</mat-label>
                <input
                  matInput
                  type="number"
                  [formControl]="quantity"
                  min="1"
                  [max]="max()"
                  step="1"
                  required
                />
              </mat-form-field>
              <p>
                <strong>Total</strong>
                {{ (quantity.value ?? 0) * item.dealPrice | currency: item.currency }}
              </p>
              <button mat-flat-button type="submit" [disabled]="intent()?.pending">
                Reserve now
              </button>
            </form>
            @if (quantity.touched && !validInput()) {
              <p class="error" role="alert">Enter a whole number from 1 to {{ max() }}.</p>
            }
          } @else if (user()) {
            <p>Reservations are available to Customers.</p>
          }
        }
        @if (intent()?.error; as error) {
          <p class="error" role="alert">{{ error }}</p>
        }
        @if (intent()?.pending) {
          <mat-spinner diameter="22" aria-label="Submitting reservation" />
        }
      </section>
    }
  `,
  styleUrl: '../deals/deal-ui.scss',
  styles: `
    section,
    form {
      display: grid;
      gap: 0.8rem;
      justify-items: start;
    }
    mat-form-field {
      max-width: 10rem;
    }
  `,
})
export class ReservePanel {
  readonly dealId = input.required<string>();
  readonly deal = input<Deal>();
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly requests = inject(HoldRequests);
  protected readonly user = this.auth.user;
  protected readonly quantity = new FormControl<number | null>(1);
  protected readonly max = computed(() => {
    const deal = this.deal();
    return deal ? quantityLimit(deal) : 0;
  });
  protected readonly eligible = computed(() => {
    const deal = this.deal();
    return !!deal && canReserve(this.user(), deal);
  });
  protected readonly intent = computed(() => {
    const user = this.user();
    return user ? this.requests.get(user, this.dealId()) : undefined;
  });

  constructor() {
    effect(() => {
      const user = this.user();
      if (!user || !this.intent()?.receipt) return;
      const receipt = this.requests.takeReceipt(user, this.dealId());
      if (receipt)
        void this.router.navigate(['/my-reservations', receipt.id], {
          queryParams: { receipt: '1' },
        });
    });
  }

  protected validInput(): boolean {
    const quantity = this.quantity.value;
    return (
      quantity !== null && Number.isInteger(quantity) && quantity >= 1 && quantity <= this.max()
    );
  }

  protected submit(): void {
    this.quantity.markAsTouched();
    const user = this.user();
    if (user) this.requests.submit(user, this.dealId(), this.deal(), this.quantity.value);
  }
}
