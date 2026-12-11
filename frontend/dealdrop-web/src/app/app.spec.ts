import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NEVER, of, throwError } from 'rxjs';
import { App } from './app';
import { appConfig } from './app.config';
import { loginDestination } from './features/auth/auth.guards';
import { Account, AuthService, Role } from './features/auth/auth.service';
import { DealApi } from './features/deals/deal-api';
import { UsersApi } from './features/users/users-api';
import { ReservationApi } from './features/reservations/reservation-api';
import { WaitlistApi } from './features/waitlist/waitlist-api';

describe('DealDrop routing and navigation', () => {
  const user = signal<Account | null>(null);
  const state = signal({ status: 'unauthenticated' });
  const checkSession = vi.fn(async () => user());
  const setRole = (role: Role) =>
    user.set({
      id: 'test',
      fullName: 'Sample User',
      email: 'sample@example.test',
      role,
      isActive: true,
    });

  beforeEach(() => {
    user.set(null);
    checkSession.mockReset().mockImplementation(async () => user());
    TestBed.configureTestingModule({
      providers: [
        ...appConfig.providers,
        { provide: AuthService, useValue: { user, state, checkSession } },
        {
          provide: UsersApi,
          useValue: { list: () => of({ items: [], page: 1, pageSize: 20, totalCount: 0 }) },
        },
        {
          provide: ReservationApi,
          useValue: { get: () => throwError(() => new Error('Unavailable')) },
        },
        {
          provide: WaitlistApi,
          useValue: {
            activeOffers: () => of({ count: 1 }),
            changes: NEVER,
            staffList: () => of({
              data: { items: [], page: 1, pageSize: 20, totalCount: 0 },
              serverTime: Date.now(),
            }),
          },
        },
        {
          provide: DealApi,
          useValue: {
            analytics: () => NEVER,
            listStaff: () => of({ items: [], page: 1, pageSize: 50, totalCount: 0 }),
            listPublic: () =>
              of({
                data: { items: [], page: 1, pageSize: 12, totalCount: 0 },
                serverTime: Date.now(),
              }),
            ledger: () => of({ items: [], page: 1, pageSize: 20, totalCount: 0 }),
          },
        },
      ],
    });
  });

  it('restores the session at startup and shows public customer navigation', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/');
    await fixture.whenStable();

    expect(checkSession).toHaveBeenCalled();
    expect(router.url).toBe('/deals');
    expect(fixture.nativeElement.querySelector('main h1').textContent).toBe(
      'Flash deals on DealDrop',
    );
    expect(fixture.nativeElement.querySelector('nav a[href="/login"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('nav a[href="/my-reservations"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('nav a[href="/my-orders"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('nav a[href="/my-waitlist"]')).toBeNull();
  }, 15_000);

  it('waits for session verification and redirects anonymous users with an internal return URL', async () => {
    let finishCheck!: (account: Account | null) => void;
    checkSession.mockImplementationOnce(() => new Promise((resolve) => (finishCheck = resolve)));
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/my-reservations/sample-id');
    await vi.waitFor(() => expect(checkSession).toHaveBeenCalled());
    expect(TestBed.inject(Router).url).not.toContain('/my-reservations');
    finishCheck(null);
    await navigation;
    const router = TestBed.inject(Router);
    expect(router.parseUrl(router.url).queryParams['returnUrl']).toBe('/my-reservations/sample-id');
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe('Log in');
  });

  it('shows customer navigation and redirects after an expired session', async () => {
    setRole('Customer');
    const harness = await RouterTestingHarness.create('/my-reservations/sample-id');
    expect(harness.routeNativeElement?.querySelector('main h1')?.textContent).toBe(
      'Reservation details',
    );
    const accountMenu = harness.routeNativeElement?.querySelector<HTMLButtonElement>(
      'app-account-actions button',
    );
    accountMenu?.click();
    harness.detectChanges();
    expect(accountMenu?.getAttribute('aria-expanded')).toBe('true');
    expect(document.querySelector('[role="menu"] a[href="/account"]')).toBeTruthy();
    expect(document.querySelector('[role="menu"]')?.textContent).toContain('Log out');
    expect(harness.routeNativeElement?.querySelector('nav a[href="/my-orders"]')).toBeTruthy();
    await vi.waitFor(() => {
      harness.detectChanges();
      expect(harness.routeNativeElement?.querySelector('nav a[href="/my-waitlist"]')?.textContent)
        .toContain('1 offer');
    });
    expect(harness.routeNativeElement?.querySelector('nav a[href="/login"]')).toBeNull();
    await harness.navigateByUrl('/staff/users');
    expect(TestBed.inject(Router).url).toBe('/deals');
    user.set(null);
    await harness.navigateByUrl('/checkout/another-id');
    expect(TestBed.inject(Router).url).toMatch(/^\/login\?/);
  });

  it('gives Deal Managers staff navigation and denies the Admin route', async () => {
    setRole('DealManager');
    const harness = await RouterTestingHarness.create('/staff/users');
    expect(TestBed.inject(Router).url).toBe('/staff/dashboard');
    expect(harness.routeNativeElement?.querySelector('nav a[href="/staff/users"]')).toBeNull();
    expect(harness.routeNativeElement?.querySelector('nav a[href="/staff/deals"]')).toBeTruthy();
    const toggle = harness.routeNativeElement!.querySelector<HTMLButtonElement>('.staff-toggle')!;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    toggle.click();
    harness.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    const navigation = harness.routeNativeElement!.querySelector('#staff-navigation');
    expect(navigation?.classList.contains('expanded')).toBe(true);
    for (const path of ['/staff/users/create', '/staff/users/example', '/my-orders', '/my-waitlist']) {
      await harness.navigateByUrl(path);
      expect(TestBed.inject(Router).url).toBe('/staff/dashboard');
    }
  });

  it('shows Admin user management and the staff stock ledger route', async () => {
    setRole('Admin');
    const harness = await RouterTestingHarness.create('/staff/deals/sample-id/ledger');
    expect(harness.routeNativeElement?.querySelector('main h1')?.textContent).toBe('Stock ledger');
    expect(harness.routeNativeElement?.querySelector('nav a[href="/staff/users"]')).toBeTruthy();
    await harness.navigateByUrl('/staff/deals/sample-id/waitlist');
    expect(harness.routeNativeElement?.querySelector('main h1')?.textContent).toBe('Deal waitlist');
    await harness.navigateByUrl('/staff/users');
    expect(harness.routeNativeElement?.querySelector('main h1')?.textContent).toBe(
      'User management',
    );
  });

  it('chooses authorized internal return URLs and rejects external, auth, or role-incompatible URLs', () => {
    const router = TestBed.inject(Router);
    const destination = (url: string, role: Role = 'Customer') =>
      router.serializeUrl(loginDestination(router, role, url));
    expect(destination('/my-reservations/sample?tab=history')).toBe(
      '/my-reservations/sample?tab=history',
    );
    expect(destination('/my-orders/order')).toBe('/my-orders/order');
    expect(destination('/my-waitlist')).toBe('/my-waitlist');
    for (const url of [
      'https://example.test/',
      '//example.test/',
      '/\\example.test',
      '/login',
      '/staff/users',
    ]) {
      expect(destination(url)).toBe('/deals');
    }
    expect(destination('/staff/users', 'DealManager')).toBe('/staff/dashboard');
    expect(destination('/staff/users', 'Admin')).toBe('/staff/users');
  });
});
