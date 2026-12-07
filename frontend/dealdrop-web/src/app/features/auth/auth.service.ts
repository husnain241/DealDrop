import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type Role = 'Admin' | 'DealManager' | 'Customer';

export interface Account {
  id: string;
  fullName: string;
  email: string;
  role: Role;
  isActive: boolean;
}

export interface Credentials {
  email: string;
  password: string;
}

export interface Registration extends Credentials {
  fullName: string;
}

type AuthState =
  | { status: 'loading' | 'unauthenticated' | 'unavailable' }
  | { status: 'authenticated'; user: Account };

const authUrl = '/api/v1/auth';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly session = signal<AuthState>({ status: 'loading' });
  private pendingCheck?: Promise<Account | null>;

  readonly state = this.session.asReadonly();
  readonly user = computed(() => {
    const session = this.session();
    return session.status === 'authenticated' ? session.user : null;
  });

  checkSession(): Promise<Account | null> {
    this.pendingCheck ??= this.readCurrentUser().finally(() => (this.pendingCheck = undefined));
    return this.pendingCheck;
  }

  async register(registration: Registration): Promise<void> {
    await this.csrf();
    await firstValueFrom(this.http.post<Account>(authUrl + '/register', registration));
  }

  async login(credentials: Credentials): Promise<Account> {
    await this.pendingCheck;
    await this.csrf();
    await firstValueFrom(this.http.post<Account>(authUrl + '/login', credentials));
    await this.refreshCsrf();
    await this.pendingCheck;
    const user = await this.checkSession();
    if (!user) {
      throw new Error('Session could not be confirmed');
    }
    return user;
  }

  async logout(): Promise<void> {
    await this.pendingCheck;
    await this.csrf();
    try {
      await firstValueFrom(this.http.post<void>(authUrl + '/logout', null));
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) {
        throw error;
      }
    }
    await this.pendingCheck;
    this.clearSession();
    await this.refreshCsrf();
  }

  clearSession(): void {
    this.session.set({ status: 'unauthenticated' });
  }

  private async readCurrentUser(): Promise<Account | null> {
    const previous = this.session();
    try {
      const user = await firstValueFrom(this.http.get<Account>(authUrl + '/me'));
      this.session.set({ status: 'authenticated', user });
      return user;
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 401) {
        this.clearSession();
      } else {
        this.session.set(
          previous.status === 'authenticated' ? previous : { status: 'unavailable' },
        );
      }
      return null;
    }
  }

  private csrf(): Promise<void> {
    return firstValueFrom(this.http.get<void>(authUrl + '/csrf'));
  }

  private async refreshCsrf(): Promise<void> {
    try {
      await this.csrf();
    } catch {
      // The identity change already succeeded. The next mutation requires a fresh bootstrap.
    }
  }
}
