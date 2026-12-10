import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { describe, expect, it, vi } from 'vitest';
import { of } from 'rxjs';
import { Account, AuthService } from '../auth/auth.service';
import { UserDetail } from './user-detail';
import { UsersApi } from './users-api';

describe('Admin user details', () => {
  it('requires confirmation, then refreshes the account after deactivation', async () => {
    let account: Account = {
      id: 'managed',
      fullName: 'Staff Member',
      email: 'staff@example.test',
      role: 'DealManager',
      isActive: true,
    };
    const get = vi.fn(() => of(account));
    const setStatus = vi.fn(() => {
      account = { ...account, isActive: false };
      return of(account);
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'users/:id', component: UserDetail }]),
        { provide: UsersApi, useValue: { get, setStatus } },
        { provide: AuthService, useValue: { user: signal({ id: 'acting-admin' }) } },
      ],
    });
    const harness = await RouterTestingHarness.create('/users/managed');
    expect(harness.routeNativeElement?.querySelector('app-user-role')?.textContent?.trim()).toBe(
      'Deal Manager',
    );
    const button = (root: ParentNode, label: string) =>
      Array.from(root.querySelectorAll('button')).find(
        (node) => node.textContent.trim() === label,
      )!;
    button(harness.routeNativeElement!, 'Deactivate account').click();
    harness.detectChanges();
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain('Their current sessions will be revoked');
    expect(setStatus).not.toHaveBeenCalled();
    button(dialog, 'Deactivate account').click();
    await vi.waitFor(() => expect(setStatus).toHaveBeenCalledExactlyOnceWith('managed', false));
    harness.detectChanges();
    expect(get).toHaveBeenCalledTimes(2);
    expect(harness.routeNativeElement?.textContent).toContain('Account deactivated.');
    expect(button(harness.routeNativeElement!, 'Reactivate account')).toBeTruthy();
  });
});
