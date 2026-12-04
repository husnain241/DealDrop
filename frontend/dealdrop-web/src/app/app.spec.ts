import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { App } from './app';
import { appConfig } from './app.config';

describe('DealDrop foundation', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: appConfig.providers });
  });

  it('boots the root component and renders the default customer page', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();

    const router = TestBed.inject(Router);
    await router.navigateByUrl('/');
    await fixture.whenStable();

    expect(router.url).toBe('/deals');
    expect(fixture.nativeElement.querySelector('main h1')?.textContent?.trim()).toBe('Deals');
  });

  it('offers customer navigation and renders nested reservation routes', async () => {
    const harness = await RouterTestingHarness.create('/my-reservations/sample-id');
    const layout = harness.routeNativeElement;

    expect(layout?.querySelector('main h1')?.textContent?.trim()).toBe('Reservation details');
    expect(layout?.querySelector('nav a[href="/login"]')?.textContent?.trim()).toBe('Log in');
    expect(layout?.querySelector('nav a[href="/register"]')?.textContent?.trim()).toBe('Register');
    expect(layout?.querySelector('footer')?.textContent?.trim()).toBe('DealDrop');
  });

  it('renders the staff shell and dashboard with its operational navigation', async () => {
    const harness = await RouterTestingHarness.create('/staff');
    const layout = harness.routeNativeElement;

    expect(TestBed.inject(Router).url).toBe('/staff/dashboard');
    expect(layout?.querySelector('main h1')?.textContent?.trim()).toBe('Dashboard');
    expect(
      Array.from(layout?.querySelectorAll('aside nav a') ?? [], (link) => link.textContent?.trim()),
    ).toEqual([
      'Dashboard',
      'Deal management',
      'Reservations',
      'Stock ledger',
      'Reconciliation',
      'User management',
    ]);
  });

  it('renders deal-specific staff reporting routes', async () => {
    const harness = await RouterTestingHarness.create('/staff/deals/sample-id/ledger');

    expect(harness.routeNativeElement?.querySelector('main h1')?.textContent?.trim()).toBe(
      'Stock ledger',
    );
  });

  it('renders a recovery link for an unknown customer route', async () => {
    const harness = await RouterTestingHarness.create('/unknown-page');
    const layout = harness.routeNativeElement;

    expect(layout?.querySelector('main h1')?.textContent?.trim()).toBe('Page not found');
    expect(layout?.querySelector('main a')?.getAttribute('href')).toBe('/deals');
  });

  it('keeps unknown staff routes within the staff layout', async () => {
    const harness = await RouterTestingHarness.create('/staff/unknown-page');
    const layout = harness.routeNativeElement;

    expect(layout?.querySelector('main h1')?.textContent?.trim()).toBe('Page not found');
    expect(layout?.querySelector('main a')?.getAttribute('href')).toBe('/staff/dashboard');
  });
});
