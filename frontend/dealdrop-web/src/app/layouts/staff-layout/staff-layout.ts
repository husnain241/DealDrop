import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-staff-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    <div class="staff-layout">
      <aside class="staff-sidebar">
        <a class="brand" routerLink="/staff/dashboard">DealDrop Staff</a>
        <nav aria-label="Staff navigation">
          @for (item of navigation; track item.url) {
            <a [routerLink]="item.url" routerLinkActive="active" ariaCurrentWhenActive="page">{{
              item.label
            }}</a>
          }
        </nav>
      </aside>

      <main class="staff-content">
        <router-outlet />
      </main>
    </div>
  `,
})
export class StaffLayout {
  protected readonly navigation = [
    { url: '/staff/dashboard', label: 'Dashboard' },
    { url: '/staff/deals', label: 'Deal management' },
    { url: '/staff/reservations', label: 'Reservations' },
    { url: '/staff/stock-ledger', label: 'Stock ledger' },
    { url: '/staff/reconciliation', label: 'Reconciliation' },
    { url: '/staff/users', label: 'User management' },
  ];
}
