import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountActions } from '../../features/auth/account-actions';
import { AuthService } from '../../features/auth/auth.service';
import { WaitlistNav } from '../../features/waitlist/waitlist-nav';

@Component({
  selector: 'app-customer-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, AccountActions, WaitlistNav],
  template: `
    <a class="skip-link" href="#main-content" (click)="$event.preventDefault(); mainContent.focus()"
      >Skip to content</a
    >
    <header class="customer-header">
      <div class="site-width customer-bar">
        <a class="brand" routerLink="/deals"
          ><span class="brand-mark" aria-hidden="true">&#9889;</span>DealDrop</a
        >
        <nav aria-label="Main navigation">
          @if (auth.user(); as user) {
            @if (user.role === 'Customer') {
              <a routerLink="/deals" routerLinkActive="active" ariaCurrentWhenActive="page"
                >Deals</a
              >
              <app-waitlist-nav />
              <a
                routerLink="/my-reservations"
                routerLinkActive="active"
                ariaCurrentWhenActive="page"
              >
                My reservations
              </a>
              <a routerLink="/my-orders" routerLinkActive="active" ariaCurrentWhenActive="page">
                My orders
              </a>
            } @else {
              <a routerLink="/staff/dashboard">Staff dashboard</a>
              <a routerLink="/staff/deals">Deal management</a>
              @if (user.role === 'Admin') {
                <a routerLink="/staff/users">User management</a>
              }
            }
            <app-account-actions />
          } @else {
            <a routerLink="/deals" routerLinkActive="active" ariaCurrentWhenActive="page">Deals</a>
            @if (auth.state().status !== 'loading') {
              <a routerLink="/login" routerLinkActive="active" ariaCurrentWhenActive="page"
                >Log in</a
              >
              <a routerLink="/register" routerLinkActive="active" ariaCurrentWhenActive="page"
                >Register</a
              >
            }
          }
        </nav>
      </div>
    </header>

    <main #mainContent id="main-content" tabindex="-1" class="site-width customer-content">
      <router-outlet />
    </main>

    <footer class="customer-footer"><div class="site-width">DealDrop</div></footer>
  `,
})
export class CustomerLayout {
  protected readonly auth = inject(AuthService);
}
