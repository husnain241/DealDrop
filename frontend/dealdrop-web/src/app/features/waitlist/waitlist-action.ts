import { Component, computed, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Deal } from '../deals/deal-api';
import { BrowseWaitlist } from './browse-waitlist';
import { waitlistError } from './waitlist-api';
import { canClaimOffer } from './waitlist-display';

@Component({
  selector: 'app-waitlist-action',
  imports: [MatButtonModule, RouterLink],
  template: `
    @if (entry(); as current) {
      <div class="waitlist-action">
        <a mat-stroked-button routerLink="/my-waitlist">
          {{ offerOpen(current, now()) ? 'View your offer' : 'Joined waitlist' }}
        </a>
        @if (current.status === 'Waiting' && current.queuePosition; as position) {
          <p>Queue position {{ position }}</p>
        }
      </div>
    } @else if (canJoin() && (customer() || auth.state().status === 'unauthenticated')) {
      <div class="waitlist-action">
        @if (customer()) {
          <button
            mat-stroked-button
            type="button"
            [disabled]="pending()"
            [attr.aria-label]="'Join waitlist for ' + deal().title"
            (click)="join()"
          >
            {{ pending() ? 'Joining…' : 'Join waitlist' }}
          </button>
        } @else {
          <a mat-stroked-button routerLink="/login" [queryParams]="{ returnUrl: router.url }">
            Log in to join waitlist
          </a>
        }
      </div>
    }
    @if (notice()) {
      <p class="feedback" role="status">{{ notice() }}</p>
    }
    @if (error()) {
      <p class="feedback error" role="alert">{{ error() }}</p>
    }
  `,
  styles: `
    :host {
      display: contents;
    }
    .waitlist-action {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.6rem;
    }
    p {
      margin: 0;
      color: var(--dd-secondary);
      font-size: 0.875rem;
    }
    .feedback {
      margin-top: 0.4rem;
    }
    .error {
      color: var(--mat-sys-error);
    }
  `,
})
export class WaitlistAction {
  readonly deal = input.required<Deal>();
  readonly now = input.required<number>();
  protected readonly auth = inject(AuthService);
  protected readonly router = inject(Router);
  private readonly waitlist = inject(BrowseWaitlist);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly customer = computed(() => {
    const user = this.auth.user();
    return user?.role === 'Customer' && user.isActive ? user : null;
  });
  protected readonly entry = computed(() => this.customer() && this.waitlist.entry(this.deal().id));
  protected readonly canJoin = computed(
    () => this.deal().status === 'SoldOut' && this.now() < Date.parse(this.deal().endAt),
  );
  protected readonly pending = signal(false);
  protected readonly notice = signal('');
  protected readonly error = signal('');
  protected readonly offerOpen = canClaimOffer;

  protected join(): void {
    const user = this.customer();
    if (!user || this.entry() || !this.canJoin() || this.pending()) return;
    this.pending.set(true);
    this.notice.set('');
    this.error.set('');
    this.waitlist
      .join(user.id, this.deal().id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.pending.set(false)),
      )
      .subscribe({
        next: (entry) => {
          this.notice.set(
            entry.status === 'Waiting' || entry.status === 'Offered'
              ? 'You joined the waitlist.'
              : 'Your previous waitlist entry has closed. Select Join waitlist to try again.',
          );
        },
        error: (error: unknown) => this.error.set(waitlistError(error)),
      });
  }
}
