import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountActions } from '../../features/auth/account-actions';
import { AuthService } from '../../features/auth/auth.service';

@Component({
  selector: 'app-staff-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, AccountActions, MatButtonModule],
  template: `
    <a class="skip-link" href="#main-content" (click)="$event.preventDefault(); mainContent.focus()"
      >Skip to content</a
    >
    <div class="staff-layout">
      <aside class="staff-sidebar">
        <div class="staff-brand-row">
          <a class="brand" routerLink="/staff/dashboard"
            ><span class="brand-mark" aria-hidden="true">&#9889;</span>DealDrop</a
          >
          <button
            mat-stroked-button
            class="staff-toggle"
            type="button"
            aria-controls="staff-navigation"
            [attr.aria-expanded]="expanded()"
            (click)="expanded.update(toggle)"
          >
            Menu
          </button>
        </div>
        <div id="staff-navigation" class="staff-navigation" [class.expanded]="expanded()">
          <p class="staff-role">
            {{ user()?.role === 'Admin' ? 'Admin workspace' : 'Deal Manager workspace' }}
          </p>
          <nav aria-label="Staff navigation">
            <a routerLink="/staff/dashboard" (click)="expanded.set(false)" routerLinkActive="active" ariaCurrentWhenActive="page"
              >Dashboard</a
            >
            <a routerLink="/staff/deals" (click)="expanded.set(false)" routerLinkActive="active" ariaCurrentWhenActive="page"
              >Deal management</a
            >
            <a
              routerLink="/staff/reservations"
              (click)="expanded.set(false)"
              routerLinkActive="active"
              ariaCurrentWhenActive="page"
              >Reservations</a
            >
            @if (user()?.role === 'Admin') {
              <a routerLink="/staff/users" (click)="expanded.set(false)" routerLinkActive="active" ariaCurrentWhenActive="page"
                >User management</a
              >
            }
          </nav>
          <app-account-actions />
        </div>
      </aside>

      <main #mainContent id="main-content" tabindex="-1" class="staff-content">
        <router-outlet />
      </main>
    </div>
  `,
})
export class StaffLayout {
  protected readonly expanded = signal(false);
  protected readonly toggle = (open: boolean) => !open;
  protected readonly user = inject(AuthService).user;
}
