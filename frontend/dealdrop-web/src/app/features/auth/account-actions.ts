import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { authError } from './auth-errors';
import { AuthService } from './auth.service';

@Component({
  selector: 'app-account-actions',
  imports: [MatButtonModule, RouterLink, RouterLinkActive],
  template: `
    <a routerLink="/account" routerLinkActive="active" ariaCurrentWhenActive="page">Account</a>
    <button mat-button type="button" [disabled]="pending()" (click)="logout()">
      {{ pending() ? 'Logging out…' : 'Log out' }}
    </button>
    @if (error()) {
      <span class="logout-error" role="alert">{{ error() }}</span>
    }
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      flex-wrap: wrap;
      gap: 0.5rem;
    }
    button {
      min-height: 44px;
      --mat-button-text-label-text-color: currentColor;
    }
    .logout-error {
      flex-basis: 100%;
      font-size: 0.875rem;
    }
  `,
})
export class AccountActions {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly pending = signal(false);
  protected readonly error = signal('');

  protected async logout(): Promise<void> {
    if (this.pending()) return;
    this.pending.set(true);
    this.error.set('');
    try {
      await this.auth.logout();
      await this.router.navigate(['/login'], { replaceUrl: true });
    } catch (error) {
      this.error.set(authError(error, 'logout'));
    } finally {
      this.pending.set(false);
    }
  }
}
