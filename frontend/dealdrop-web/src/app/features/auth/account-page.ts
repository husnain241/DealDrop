import { Component, inject } from '@angular/core';
import { AuthService } from './auth.service';
import { userRoleLabel } from '../users/users-api';

@Component({
  selector: 'app-account-page',
  template: `
    <section class="page-panel" aria-labelledby="account-title">
      <h1 id="account-title">Account</h1>
      @if (user(); as account) {
        <dl>
          <dt>Full name</dt>
          <dd>{{ account.fullName }}</dd>
          <dt>Email address</dt>
          <dd>{{ account.email }}</dd>
          <dt>Role</dt>
          <dd>{{ roleLabel(account.role) }}</dd>
        </dl>
      }
    </section>
  `,
  styles: `
    dt {
      font-weight: 650;
    }
    dd {
      margin: 0 0 1rem;
      overflow-wrap: anywhere;
    }
  `,
})
export class AccountPage {
  protected readonly user = inject(AuthService).user;
  protected readonly roleLabel = userRoleLabel;
}
