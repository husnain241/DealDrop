import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { StaffAnalytics } from '../analytics/staff-analytics';

@Component({
  selector: 'app-staff-dashboard',
  imports: [MatButtonModule, RouterLink, StaffAnalytics],
  styleUrl: '../deals/deal-ui.scss',
  template: `
    <section class="deal-page">
      <header>
        <div>
          <h1>Dashboard</h1>
        </div>
      </header>
      <app-staff-analytics />
      <div class="tools">
        <section class="panel">
          <h2>Deal management</h2>
          <p>Create and schedule deals, review inventory, and open the stock ledger for a deal.</p>
          <div class="actions">
            <a mat-flat-button routerLink="/staff/deals">Manage deals</a>
            <a mat-stroked-button routerLink="/staff/deals/create">Create deal</a>
          </div>
        </section>
        <section class="panel">
          <h2>Reservations</h2>
          <p>Review customer holds and reservation status for deals you can access.</p>
          <a mat-stroked-button routerLink="/staff/reservations">View reservations</a>
        </section>
        @if (user()?.role === 'Admin') {
          <section class="panel">
            <h2>User management</h2>
            <p>Review accounts and manage staff access.</p>
            <a mat-stroked-button routerLink="/staff/users">Manage users</a>
          </section>
        }
      </div>
    </section>
  `,
  styles: `
    .tools {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(100%, 20rem), 1fr));
      gap: 1rem;
    }
    .tools section {
      display: grid;
      align-content: start;
      justify-items: start;
      gap: 0.85rem;
    }
    .tools p {
      color: var(--dd-secondary);
    }
  `,
})
export class StaffDashboard {
  protected readonly user = inject(AuthService).user;
}
