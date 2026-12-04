import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-customer-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    <header class="customer-header">
      <div class="site-width customer-bar">
        <a class="brand" routerLink="/deals">DealDrop</a>
        <nav aria-label="Customer navigation">
          <a routerLink="/deals" routerLinkActive="active" ariaCurrentWhenActive="page">Deals</a>
          <a routerLink="/my-reservations" routerLinkActive="active" ariaCurrentWhenActive="page">
            My reservations
          </a>
          <a routerLink="/login" routerLinkActive="active" ariaCurrentWhenActive="page">Log in</a>
          <a routerLink="/register" routerLinkActive="active" ariaCurrentWhenActive="page"
            >Register</a
          >
        </nav>
      </div>
    </header>

    <main class="site-width customer-content">
      <router-outlet />
    </main>

    <footer class="customer-footer"><div class="site-width">DealDrop</div></footer>
  `,
})
export class CustomerLayout {}
