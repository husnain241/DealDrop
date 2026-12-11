import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router, RouterLink } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  EMPTY,
  finalize,
  merge,
  Observable,
  Subject,
  switchMap,
  tap,
  timer,
} from 'rxjs';
import { StatusBadge } from '../../shared/status-badge';
import { Page } from '../deals/deal-api';
import { DealImage } from '../deals/deal-image';
import { WaitlistApi, WaitlistEntry, waitlistError, waitlistRefreshMs } from './waitlist-api';
import { canClaimOffer, offerCountdown, waitlistReason, waitlistTones } from './waitlist-display';

@Component({
  selector: 'app-customer-waitlist',
  imports: [
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    RouterLink,
    DealImage,
    StatusBadge,
  ],
  templateUrl: './customer-waitlist.html',
  styleUrls: ['../deals/deal-ui.scss', './customer-waitlist.scss'],
})
export class CustomerWaitlist {
  private readonly api = inject(WaitlistApi);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly request = new BehaviorSubject({ page: 1, pageSize: 10 });
  private readonly refreshRequest = new Subject<void>();
  private clock = { time: Date.now(), origin: performance.now() };

  protected readonly result = signal<Page<WaitlistEntry> | null>(null);
  protected readonly activeOnly = signal(true);
  protected readonly now = signal(this.clock.time);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly pending = signal<string | null>(null);
  protected readonly problem = signal('');
  protected readonly canClaim = canClaimOffer;
  protected readonly countdown = offerCountdown;
  protected readonly reason = waitlistReason;
  protected readonly tones = waitlistTones;

  constructor() {
    this.request
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.result.set(null);
          this.error.set('');
        }),
        switchMap(({ page, pageSize }) =>
          merge(timer(0, waitlistRefreshMs), this.refreshRequest).pipe(
            switchMap(() =>
              this.api.list(page, pageSize, this.activeOnly()).pipe(
                catchError((error: unknown) => {
                  if (error instanceof HttpErrorResponse && [401, 403].includes(error.status)) {
                    this.result.set(null);
                  }
                  this.loading.set(false);
                  this.error.set(waitlistError(error));
                  return EMPTY;
                }),
              ),
            ),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe(({ data, serverTime }) => {
        this.clock = { time: serverTime, origin: performance.now() };
        this.now.set(serverTime);
        this.result.set(data);
        this.error.set('');
        this.loading.set(false);
      });

    timer(1_000, 1_000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.now.set(this.clock.time + performance.now() - this.clock.origin));
  }

  protected refresh(): void {
    if (!this.result()) this.loading.set(true);
    this.refreshRequest.next();
  }

  protected changePage(event: PageEvent): void {
    this.request.next({ page: event.pageIndex + 1, pageSize: event.pageSize });
  }

  protected changeFilter(activeOnly: boolean): void {
    if (this.activeOnly() === activeOnly) return;
    this.activeOnly.set(activeOnly);
    this.request.next({ page: 1, pageSize: this.request.value.pageSize });
  }

  protected act(entry: WaitlistEntry, action: 'claim' | 'leave'): void {
    if (this.pending()) return;
    if (action === 'claim' && !canClaimOffer(entry, this.now())) return;
    if (action === 'leave' && entry.status !== 'Offered' && entry.status !== 'Waiting') return;

    this.pending.set(entry.id);
    this.problem.set('');
    this.notice.set('');
    const request: Observable<{ id: string }> =
      action === 'claim' ? this.api.claim(entry.id) : this.api.leave(entry.id);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.pending.set(null)),
      )
      .subscribe({
        next: (value) => {
          this.refresh();
          if (action === 'claim') {
            this.notice.set('Offer claimed. Your reservation is ready.');
            void this.router.navigate(['/checkout', value.id]);
          } else {
            this.notice.set(
              entry.status === 'Offered' ? 'Offer declined.' : 'You left the waitlist.',
            );
          }
        },
        error: (error: unknown) => {
          this.problem.set(
            action === 'claim' &&
              error instanceof HttpErrorResponse &&
              (error.status === 0 || error.status >= 500)
              ? 'The claim result is uncertain. Check All entries for your reservation or try again.'
              : waitlistError(error),
          );
          this.refresh();
        },
      });
  }
}
