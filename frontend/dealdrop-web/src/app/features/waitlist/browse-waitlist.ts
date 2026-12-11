import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, EMPTY, merge, Observable, switchMap, tap, timer } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { WaitlistApi, WaitlistEntry, waitlistRefreshMs } from './waitlist-api';

@Injectable()
export class BrowseWaitlist {
  private readonly api = inject(WaitlistApi);
  private readonly auth = inject(AuthService);
  private readonly entries = signal(new Map<string, WaitlistEntry>());
  private readonly joinKeys = new Map<string, string>();

  constructor() {
    toObservable(this.auth.user)
      .pipe(
        switchMap((user) => {
          this.entries.set(new Map());
          if (user?.role !== 'Customer' || !user.isActive) return EMPTY;
          return merge(timer(0, waitlistRefreshMs), this.api.changes).pipe(
            switchMap(() => this.api.activeEntries().pipe(catchError(() => EMPTY))),
            tap((entries) => {
              this.entries.set(new Map(entries.map((entry) => [entry.dealId, entry])));
              for (const entry of entries) this.clearJoinKey(this.scope(user.id, entry.dealId));
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe();
  }

  entry(dealId: string): WaitlistEntry | undefined {
    return this.entries().get(dealId);
  }

  join(userId: string, dealId: string): Observable<WaitlistEntry> {
    const scope = this.scope(userId, dealId);
    const key = this.joinKey(scope);
    return this.api.join(dealId, key).pipe(
      tap({
        next: (entry) => {
          this.clearJoinKey(scope);
          if (this.auth.user()?.id === userId && ['Waiting', 'Offered'].includes(entry.status)) {
            this.entries.update((entries) => new Map(entries).set(dealId, entry));
          }
        },
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500) {
            this.clearJoinKey(scope);
          }
        },
      }),
    );
  }

  private scope(userId: string, dealId: string): string {
    return 'dealdrop.waitlist/' + userId + '/' + dealId;
  }

  private joinKey(scope: string): string {
    let key = this.joinKeys.get(scope) ?? crypto.randomUUID();
    try {
      key = sessionStorage.getItem(scope) ?? key;
      sessionStorage.setItem(scope, key);
    } catch {
      // Retain the key in memory if tab storage is unavailable.
    }
    this.joinKeys.set(scope, key);
    return key;
  }

  private clearJoinKey(scope: string): void {
    this.joinKeys.delete(scope);
    try {
      sessionStorage.removeItem(scope);
    } catch {
      // Tab storage is optional.
    }
  }
}
