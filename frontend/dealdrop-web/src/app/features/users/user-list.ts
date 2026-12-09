import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { RouterLink } from '@angular/router';
import { catchError, EMPTY, switchMap, tap } from 'rxjs';
import { UserRoleBadge, UserStatusBadge } from './user-badges';
import { UserPage, UserQuery, UsersApi, userError, userRoles } from './users-api';

@Component({
  selector: 'app-user-list',
  imports: [
    RouterLink,
    MatButtonModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
    UserRoleBadge,
    UserStatusBadge,
  ],
  templateUrl: './user-list.html',
  styleUrl: '../deals/deal-ui.scss',
})
export class UserList {
  private readonly api = inject(UsersApi);
  protected readonly query = signal<UserQuery>({ page: 1, pageSize: 20 });
  protected readonly roles = userRoles;
  protected readonly search = signal('');
  protected readonly result = signal<UserPage | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly users = computed(() => {
    const term = this.search().trim().toLowerCase();
    return (this.result()?.items ?? []).filter(
      ({ fullName, email }) =>
        fullName.toLowerCase().includes(term) || email.toLowerCase().includes(term),
    );
  });

  constructor() {
    toObservable(this.query)
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.error.set('');
        }),
        switchMap((query) =>
          this.api.list(query).pipe(
            catchError((error: unknown) => {
              this.result.set(null);
              this.error.set(userError(error));
              this.loading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  protected setRole(role: string): void {
    this.query.update((query) => ({
      ...query,
      page: 1,
      role: userRoles.find((option) => option.value === role)?.value,
    }));
  }

  protected setStatus(status: string): void {
    this.query.update((query) => ({
      ...query,
      page: 1,
      isActive: status ? status === 'active' : undefined,
    }));
  }

  protected changePage(event: PageEvent): void {
    this.query.update((query) => ({
      ...query,
      page: event.pageIndex + 1,
      pageSize: event.pageSize,
    }));
  }

  protected refresh(): void {
    this.query.update((query) => ({ ...query }));
  }
}
