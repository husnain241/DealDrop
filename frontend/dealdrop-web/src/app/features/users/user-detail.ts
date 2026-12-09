import { Component, DestroyRef, inject, signal, TemplateRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, map, startWith, Subject, switchMap } from 'rxjs';
import { Account, AuthService, Role } from '../auth/auth.service';
import { RecordReference } from '../../shared/record-reference';
import { UserRoleBadge, UserStatusBadge } from './user-badges';
import { UsersApi, userError, userRoleLabel, userRoles } from './users-api';

type Change = { kind: 'role'; role: Role } | { kind: 'status'; isActive: boolean };

@Component({
  selector: 'app-user-detail',
  imports: [
    RouterLink,
    MatButtonModule,
    MatDialogModule,
    MatProgressSpinnerModule,
    UserRoleBadge,
    UserStatusBadge,
    RecordReference,
  ],
  templateUrl: './user-detail.html',
  styleUrl: '../deals/deal-ui.scss',
  styles: `
    section.panel {
      display: grid;
      gap: 1rem;
    }
  `,
})
export class UserDetail {
  private readonly api = inject(UsersApi);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();
  private confirmation?: MatDialogRef<unknown, boolean>;
  protected readonly account = signal<Account | null>(null);
  protected readonly role = signal<Role>('Customer');
  protected readonly roles = userRoles;
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly error = signal('');
  protected readonly failure = signal('');
  protected readonly notice = signal(
    inject(Router).currentNavigation()?.extras.state?.['staffCreated']
      ? 'Staff account created.'
      : '',
  );

  constructor() {
    this.destroyRef.onDestroy(() => this.confirmation?.close());
    this.route.paramMap
      .pipe(
        map((params) => params.get('id')!),
        switchMap((id) =>
          this.reload.pipe(
            startWith(undefined),
            switchMap(() => {
              this.confirmation?.close();
              this.loading.set(true);
              this.error.set('');
              return this.api.get(id).pipe(
                catchError((error: unknown) => {
                  this.account.set(null);
                  this.error.set(userError(error));
                  this.loading.set(false);
                  return EMPTY;
                }),
              );
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((account) => {
        this.account.set(account);
        this.role.set(account.role);
        this.loading.set(false);
      });
  }

  protected selectRole(value: string): void {
    const role = this.roles.find((option) => option.value === value);
    if (role) this.role.set(role.value);
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected confirm(template: TemplateRef<unknown>, account: Account, change: Change): void {
    if (this.pending() || this.confirmation) return;
    this.failure.set('');
    this.notice.set('');
    const title =
      change.kind === 'role'
        ? 'Change role'
        : change.isActive
          ? 'Reactivate account'
          : 'Deactivate account';
    const message =
      change.kind === 'role'
        ? `Change ${account.fullName}'s role to ${userRoleLabel(change.role)}? Their current sessions will be revoked.`
        : change.isActive
          ? `Allow ${account.fullName} to sign in again?`
          : `Deactivate ${account.fullName}? Their current sessions will be revoked and sign-in will be blocked.`;
    const confirmation = this.dialog.open(template, { data: { title, message }, width: '32rem' });
    this.confirmation = confirmation;
    confirmation
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((confirmed) => {
        this.confirmation = undefined;
        if (confirmed && this.route.snapshot.paramMap.get('id') === account.id) {
          this.apply(account, change);
        }
      });
  }

  private apply(account: Account, change: Change): void {
    this.pending.set(true);
    const request =
      change.kind === 'role'
        ? this.api.setRole(account.id, change.role)
        : this.api.setStatus(account.id, change.isActive);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.pending.set(false)),
      )
      .subscribe({
        next: () => {
          if (account.id === this.auth.user()?.id && (change.kind === 'role' || !change.isActive)) {
            this.api.signInAgain();
            return;
          }
          if (this.route.snapshot.paramMap.get('id') !== account.id) return;
          this.notice.set(
            change.kind === 'role'
              ? 'Role updated.'
              : change.isActive
                ? 'Account reactivated.'
                : 'Account deactivated.',
          );
          this.refresh();
        },
        error: (error: unknown) => {
          if (this.route.snapshot.paramMap.get('id') === account.id)
            this.failure.set(userError(error));
        },
      });
  }
}
