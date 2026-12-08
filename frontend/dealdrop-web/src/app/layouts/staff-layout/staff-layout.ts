import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountActions } from '../../features/auth/account-actions';
import { AuthService } from '../../features/auth/auth.service';

@Component({
  selector: 'app-staff-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, AccountActions],
  template: `
    <div class="staff-layout">
      <aside class="staff-sidebar">
        <a class="brand" routerLink="/staff/dashboard">DealDrop Staff</a>
        <nav aria-label="Staff navigation">
          <a routerLink="/staff/dashboard" routerLinkActive="active" ariaCurrentWhenActive="page"
            >Dashboard</a
          >
          <a routerLink="/staff/deals" routerLinkActive="active" ariaCurrentWhenActive="page"
            >Deal management</a
          >
          <a routerLink="/staff/reservations" routerLinkActive="active" ariaCurrentWhenActive="page"
            >Reservations</a
          >
          @if (user()?.role === 'Admin') {
            <a routerLink="/staff/users" routerLinkActive="active" ariaCurrentWhenActive="page"
              >User management</a
            >
          }
          <app-account-actions />
        </nav>
      </aside>

      <main class="staff-content">
        <router-outlet />
      </main>
    </div>
  `,
})
export class StaffLayout {
  protected readonly user = inject(AuthService).user;
}
