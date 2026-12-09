import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, defer, Observable, switchMap, throwError } from 'rxjs';
import { Account, AuthService, Registration, Role } from '../auth/auth.service';
import { homeFor } from '../auth/auth.guards';
import { authError } from '../auth/auth-errors';

export interface UserQuery {
  page: number;
  pageSize: number;
  role?: Role;
  isActive?: boolean;
}

export interface UserPage {
  items: Account[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface StaffRegistration extends Registration {
  role: Exclude<Role, 'Customer'>;
}

export const userRoles = [
  { value: 'Admin', label: 'Admin' },
  { value: 'DealManager', label: 'Deal Manager' },
  { value: 'Customer', label: 'Customer' },
] as const satisfies readonly { value: Role; label: string }[];

export function userRoleLabel(role: Role): string {
  return userRoles.find((option) => option.value === role)?.label ?? role;
}

const usersUrl = '/api/v1/users';

@Injectable({ providedIn: 'root' })
export class UsersApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  list(query: UserQuery): Observable<UserPage> {
    let params = new HttpParams().set('page', query.page).set('pageSize', query.pageSize);
    if (query.role) params = params.set('role', query.role);
    if (query.isActive !== undefined) params = params.set('isActive', query.isActive);
    return this.withSession(this.http.get<UserPage>(usersUrl, { params }));
  }

  get(id: string): Observable<Account> {
    return this.withSession(this.http.get<Account>(this.url(id)));
  }

  createStaff(registration: StaffRegistration): Observable<Account> {
    return this.mutate(this.http.post<Account>(usersUrl + '/staff', registration));
  }

  setRole(id: string, role: Role): Observable<Account> {
    return this.mutate(this.http.patch<Account>(this.url(id) + '/role', { role }));
  }

  setStatus(id: string, isActive: boolean): Observable<Account> {
    return this.mutate(this.http.patch<Account>(this.url(id) + '/status', { isActive }));
  }

  signInAgain(): void {
    this.auth.clearSession();
    void this.router.navigate(['/login'], {
      queryParams: { returnUrl: this.router.url },
      replaceUrl: true,
    });
  }

  private url(id: string): string {
    return usersUrl + '/' + encodeURIComponent(id);
  }

  private mutate(request: Observable<Account>): Observable<Account> {
    return this.withSession(defer(() => this.auth.csrf()).pipe(switchMap(() => request)));
  }

  private withSession<T>(request: Observable<T>): Observable<T> {
    return request.pipe(
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 401) {
          this.signInAgain();
        } else if (error instanceof HttpErrorResponse && error.status === 403) {
          void this.auth.checkSession().then((user) => {
            if (this.auth.state().status === 'unauthenticated') this.signInAgain();
            else if (user && user.role !== 'Admin')
              void this.router.navigateByUrl(homeFor(user.role));
          });
        }
        return throwError(() => error);
      }),
    );
  }
}

export function userError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const problem = error.error;
    if (error.status === 404) return 'This account could not be found.';
    if (error.status === 413) return 'The submitted account information is too large.';
    if (problem?.code === 'EMAIL_ALREADY_EXISTS')
      return 'An account already uses that email address.';
    if (
      (problem?.code === 'ADMIN_STATE_CONFLICT' || problem?.code === 'VALIDATION_FAILED') &&
      typeof problem.title === 'string'
    )
      return problem.title;
  }
  return authError(error, 'register');
}
