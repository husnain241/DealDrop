import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { catchError, EMPTY, merge, switchMap, timer } from 'rxjs';
import { WaitlistApi, waitlistRefreshMs } from './waitlist-api';

@Component({
  selector: 'app-waitlist-nav',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <a routerLink="/my-waitlist" routerLinkActive="active" ariaCurrentWhenActive="page">
      My waitlist
      @if (count(); as available) {
        <span class="offer-count">{{ available }} {{ available === 1 ? 'offer' : 'offers' }}</span>
      }
    </a>
    <span class="visually-hidden" aria-live="polite">
      @if (count(); as available) {
        {{ available }} waitlist {{ available === 1 ? 'offer' : 'offers' }} available.
      }
    </span>
  `,
  styles: `
    :host {
      display: contents;
    }
    a {
      gap: 0.4rem;
    }
    .offer-count {
      padding: 0.13rem 0.38rem;
      border-radius: 1rem;
      background: var(--dd-gold);
      color: #201807;
      font-size: 0.75rem;
      font-weight: 700;
      white-space: nowrap;
    }
    .visually-hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
      white-space: nowrap;
    }
  `,
})
export class WaitlistNav {
  private readonly api = inject(WaitlistApi);
  protected readonly count = signal(0);

  constructor() {
    merge(timer(0, waitlistRefreshMs), this.api.changes)
      .pipe(
        switchMap(() => this.api.activeOffers().pipe(catchError(() => EMPTY))),
        takeUntilDestroyed(),
      )
      .subscribe(({ count }) => this.count.set(count));
  }
}
