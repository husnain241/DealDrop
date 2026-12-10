import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService, Account } from './auth.service';

const prefix = '/api/v1/auth';
const customer: Account = {
  id: 'test',
  fullName: 'Sample Customer',
  email: 'customer@example.test',
  role: 'Customer',
  isActive: true,
};
const credentials = { email: customer.email, password: 'A synthetic test passphrase' };
const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    document.cookie = 'XSRF-TOKEN=; Max-Age=0; Path=/';
  });

  it('coalesces initial session checks and clears a subsequently revoked session', async () => {
    expect(auth.state().status).toBe('loading');
    const restore = auth.checkSession();
    expect(auth.checkSession()).toBe(restore);
    http.expectOne({ method: 'GET', url: prefix + '/me' }).flush(customer);
    await expect(restore).resolves.toEqual(customer);
    expect(auth.user()).toEqual(customer);

    const recheck = auth.checkSession();
    http.expectOne(prefix + '/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    await expect(recheck).resolves.toBeNull();
    expect(auth.state().status).toBe('unauthenticated');
  });

  it('bootstraps before registration and delegates the XSRF header to Angular', async () => {
    const registration = { ...credentials, fullName: customer.fullName };
    const creating = auth.register(registration);
    document.cookie = 'XSRF-TOKEN=test-xsrf; Path=/';
    http.expectOne({ method: 'GET', url: prefix + '/csrf' }).flush(null);
    await settle();
    const request = http.expectOne({ method: 'POST', url: prefix + '/register' });
    expect(request.request.headers.get('X-XSRF-TOKEN')).toBe('test-xsrf');
    expect(request.request.body).toEqual(registration);
    request.flush(customer);
    await creating;
    expect(auth.user()).toBeNull();
  });

  it('refreshes CSRF and uses /me after login', async () => {
    const login = auth.login(credentials);
    await settle();
    http.expectOne(prefix + '/csrf').flush(null);
    await settle();
    http
      .expectOne({ method: 'POST', url: prefix + '/login' })
      .flush({ ...customer, fullName: 'Old name' });
    await settle();
    http.expectOne(prefix + '/csrf').flush(null);
    await settle();
    http.expectOne(prefix + '/me').flush(customer);
    await expect(login).resolves.toEqual(customer);
    expect(auth.user()).toEqual(customer);
  });

  it.each([401, 429])(
    'surfaces failed login status %i without retrying the mutation',
    async (status) => {
      const login = auth.login(credentials);
      const result = expect(login).rejects.toMatchObject({ status });
      await settle();
      http.expectOne(prefix + '/csrf').flush(null);
      await settle();
      http.expectOne(prefix + '/login').flush(null, { status, statusText: 'Rejected' });
      await result;
      expect(auth.user()).toBeNull();
    },
  );

  it('retains state after an unconfirmed logout and clears it after revocation', async () => {
    const restore = auth.checkSession();
    http.expectOne(prefix + '/me').flush(customer);
    await restore;

    const firstLogout = auth.logout();
    const failed = expect(firstLogout).rejects.toMatchObject({ status: 0 });
    await settle();
    http.expectOne(prefix + '/csrf').flush(null);
    await settle();
    http.expectOne(prefix + '/logout').error(new ProgressEvent('error'));
    await failed;
    expect(auth.user()).toEqual(customer);

    const secondLogout = auth.logout();
    await settle();
    http.expectOne(prefix + '/csrf').flush(null);
    await settle();
    http.expectOne({ method: 'POST', url: prefix + '/logout' }).flush(null);
    await settle();
    expect(auth.state().status).toBe('unauthenticated');
    http.expectOne(prefix + '/csrf').flush(null);
    await secondLogout;
  });
});
