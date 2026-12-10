import { Component, computed, input } from '@angular/core';
import { Account } from '../auth/auth.service';
import { StatusBadge } from '../../shared/status-badge';
import { userRoleLabel } from './users-api';

@Component({
  selector: 'app-user-role',
  imports: [StatusBadge],
  template: `<app-status-badge [tone]="role() === 'Admin' ? 'info' : 'neutral'">
    {{ label() }}
  </app-status-badge>`,
})
export class UserRoleBadge {
  readonly role = input.required<Account['role']>();
  protected readonly label = computed(() => userRoleLabel(this.role()));
}

@Component({
  selector: 'app-user-status',
  imports: [StatusBadge],
  template: `<app-status-badge [tone]="active() ? 'success' : 'neutral'">
    {{ active() ? 'Active' : 'Deactivated' }}
  </app-status-badge>`,
})
export class UserStatusBadge {
  readonly active = input.required<boolean>();
}
